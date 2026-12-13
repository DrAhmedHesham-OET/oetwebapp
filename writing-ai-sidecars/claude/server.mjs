// Claude writing sidecar — serves Anthropic Messages-compatible completions
// from the DEDICATED Claude Max subscription already signed into this
// container's `claude` CLI (see docker-compose.writing-ai.yml).
//
// Wire contract consumed by the .NET AnthropicProvider:
//   POST /v1/messages  →  Anthropic Messages response shape
//   GET  /usage        →  quota snapshot for the subscription selector
//   GET  /readyz       →  login (`claude auth status`) + queue state, for display only
//
// The CLI runs with every built-in tool removed (--tools ""), session persistence off
// (--no-session-persistence) and auto-memory off (CLAUDE_CODE_DISABLE_AUTO_MEMORY=1), so a graded
// prompt and reply are not written to $CLAUDE_CONFIG_DIR/projects/-tmp on the volume shared with
// the owner console. Effort is pinned by env (WRITING_CLAUDE_EFFORT) for grading; an interactive
// assistant conversation (marked by the backend with metadata.user_id) may choose its own effort and
// is sent as a role-labelled transcript. The prompt travels on stdin,
// never on argv. Any other bookkeeping the CLI keeps under CLAUDE_CONFIG_DIR (credential refresh,
// caches) is outside those switches. The Codex sidecar is different: see codex/server.mjs.

import { createSidecarServer } from '../shared/http.mjs';
import {
  AuthExpiredError,
  Mutex,
  SubscriptionUsageTracker,
  cliError,
  errorText,
  isAccountFailure,
  loginProbe,
  parseJsonLines,
  parseQuotaResetHint,
  runCli,
  runCliStream,
} from '../shared/engine.mjs';

const MODEL = process.env.WRITING_CLAUDE_MODEL || 'claude-opus-5-5';
const EFFORT = (process.env.WRITING_CLAUDE_EFFORT || 'high').toLowerCase();
// The depth a call falls back to when the effort it ran at answers nothing. "max" thinking can spend
// the whole completion budget and return an empty grade (2026-09-29), so the fallback is the
// proven-working depth. It applies to EVERY call, grading included: an empty answer is retried
// once here instead of failing the grade. Owner-tunable per container (WRITING_CLAUDE_SAFE_EFFORT).
const SAFE_EFFORT = (process.env.WRITING_CLAUDE_SAFE_EFFORT || 'high').toLowerCase();
const TIMEOUT_MS = Number(process.env.WRITING_CLI_TIMEOUT_MS || 300000);
const mutex = new Mutex();
// This container is ONE Claude Max account (owner directive 2026-10-10): its own credential home
// and its own counters. The primary sidecar's home is shared with the agent console, so its
// counters see only the sidecar's own traffic — a lower bound of the account's real usage.
const accountUsage = new SubscriptionUsageTracker({
  fiveHourCap: Number(process.env.WRITING_CLAUDE_5H_TOKEN_CAP || 0),
  weeklyCap: Number(process.env.WRITING_CLAUDE_WEEKLY_TOKEN_CAP || 0),
});

/** `claude auth status` (see agent-console/src/auth/claude.ts): JSON on stdout, exit 0 signed in /
 * 1 signed out, e.g. {"loggedIn":true,"authMethod":"claude.ai","subscriptionType":"max",...}. Only an
 * explicit boolean loggedIn decides; anything else is unknown (null), never false. */
export function parseClaudeAuthStatus({ stdout }) {
  try {
    const status = JSON.parse(stdout.slice(stdout.indexOf('{'), stdout.lastIndexOf('}') + 1));
    if (typeof status?.loggedIn === 'boolean') {
      const plan = typeof status.subscriptionType === 'string' && status.subscriptionType ? status.subscriptionType : null;
      return { authOk: status.loggedIn, plan };
    }
  } catch { /* unreadable: unknown */ }
  return { authOk: null, plan: null };
}

const login = loginProbe('claude', ['auth', 'status'], parseClaudeAuthStatus);

// Validated live 2026-09-29 against claude-code 2.1.283: `-p` (print) requires
// the prompt on STDIN (a positional prompt is rejected), and the result event is
//   { type:"result", subtype:"success", is_error:false, result:"<text>",
//     modelUsage:{ <model>:{ costUSD, contextWindow, ... } } }
// The facade reads `result` for text and sums modelUsage for tokens/cost.

// Interactive Sami conversation (staff assistants). The .NET adapter sets metadata.user_id to this
// value only for a chat session; Writing/Speaking grading never does, so grading is untouched.
const CHAT_USER_ID = 'oet-assistant-chat';
// The reasoning efforts the Claude CLI accepts. `output_config.effort` in the request body carries the
// effort the API resolved for the call: a chat session may pick its own, and a GRADING call carries
// the stage's effort, so the paid API hop and this sidecar grade at ONE depth (never a different
// depth depending on which route served the run).
const EFFORTS = new Set(['low', 'medium', 'high', 'xhigh', 'max']);

function isChat(body) {
  return Boolean(body && body.metadata && body.metadata.user_id === CHAT_USER_ID);
}

/** The effort the request asks for, or null when it asks for none (the pinned effort then applies). */
function requestedEffort(body) {
  const effort = String((body && body.output_config && body.output_config.effort) || '').toLowerCase();
  return EFFORTS.has(effort) ? effort : null;
}

function blockText(content) {
  if (typeof content === 'string') return content;
  if (!Array.isArray(content)) return '';
  return content
    .filter((c) => c && typeof c.text === 'string')
    .map((c) => c.text)
    .join('\n');
}

// A conversation needs who said what: grading concatenates, chat labels each turn.
function buildChatPrompt(body) {
  const system = body.system;
  const systemText = Array.isArray(system)
    ? system.filter((b) => b && typeof b.text === 'string').map((b) => b.text).join('\n\n')
    : (typeof system === 'string' ? system : '');
  const turns = [];
  for (const msg of body.messages || []) {
    if (!msg) continue;
    const text = blockText(msg.content).trim();
    if (!text) continue;
    turns.push(`${msg.role === 'assistant' ? 'Assistant' : 'User'}: ${text}`);
  }
  return [
    systemText,
    'Conversation so far (reply only as the Assistant, to the last User message):',
    turns.join('\n\n'),
    'Assistant:',
  ].filter(Boolean).join('\n\n');
}

function buildPrompt(body) {
  const parts = [];
  const system = body.system;
  if (Array.isArray(system)) {
    for (const block of system) {
      if (block && typeof block.text === 'string') parts.push(block.text);
    }
  } else if (typeof system === 'string') {
    parts.push(system);
  }
  for (const msg of body.messages || []) {
    if (!msg) continue;
    if (typeof msg.content === 'string') parts.push(msg.content);
    else if (Array.isArray(msg.content)) {
      for (const c of msg.content) if (c && typeof c.text === 'string') parts.push(c.text);
    }
  }
  return parts.filter(Boolean).join('\n\n');
}

/**
 * One CLI run: `claude -p` with the prompt on stdin, every built-in tool removed, no session
 * persistence and no auto-memory. Returns { text, inputTokens, outputTokens, effort, servedModel }.
 * `servedModel` is the model the CLI really used (it reports it per model in `modelUsage`): a model the
 * subscription silently substituted shows up there instead of the requested id.
 */
async function runAttempt({ model, effort, prompt, signal, timeoutMs, maxTokens }) {
  const args = [
    '-p',
    '--output-format', 'json',
    '--model', model,
    '--effort', effort,
    '--no-session-persistence',
    '--tools', '',
    '--allowedTools', '',
  ];

  const result = await runCli('claude', args, {
    timeoutMs: Math.max(timeoutMs || 0, TIMEOUT_MS),
    input: prompt,
    // Aborted when the backend gives up on the request: the CLI is killed, not left running.
    signal,
    // cwd is always /tmp, so an auto-memory dir would be ONE store shared by every learner
    // and by Writing and Speaking alike.
    // A long call also lifts the CLI's own request timeout and output-token default.
    env: {
      CLAUDE_CODE_DISABLE_AUTO_MEMORY: '1',
      ...(timeoutMs && { API_TIMEOUT_MS: String(timeoutMs) }),
      ...(timeoutMs && maxTokens > 0 && { CLAUDE_CODE_MAX_OUTPUT_TOKENS: String(maxTokens) }),
    },
  });

  const events = parseJsonLines(result.stdout);
  const final = events.find((e) => e && (e.type === 'result' || e.result)) || events[events.length - 1];
  const failed = final && (final.is_error === true || final.subtype === 'error') ? final : null;
  if (result.code !== 0 || failed) {
    // Error text only: stderr plus the CLI's error result (or its plain-text stdout when there
    // is no JSON). A successful result's model text and usage numbers are never scanned.
    const err = cliError(
      'Claude',
      result.code !== 0 ? `claude exited ${result.code}` : 'claude error',
      errorText(result.stderr, failed?.result, failed?.error, final ? null : result.stdout),
    );
    const failure = isAccountFailure(err);
    if (failure !== null) accountUsage.noteFailure(failure, parseQuotaResetHint(err.message));
    if (err instanceof AuthExpiredError) login.failed();
    throw err;
  }
  if (!final) throw new Error('claude returned no parseable result event');
  login.succeeded();

  const text = typeof final.result === 'string'
    ? final.result
    : (typeof final.text === 'string' ? final.text : '');
  const usage = final.usage || final.modelUsage || {};
  const inputTokens = Number(usage.input_tokens ?? usage.inputTokens ?? 0) || 0;
  const outputTokens = Number(usage.output_tokens ?? usage.outputTokens ?? 0) || 0;
  const usageModels = final.modelUsage && typeof final.modelUsage === 'object' ? Object.keys(final.modelUsage) : [];
  const servedModel = usageModels.includes(model) ? model : (usageModels[0] || null);
  return { text, inputTokens, outputTokens, effort, servedModel };
}

async function complete(body, { signal, lane, timeoutMs } = {}) {
  return mutex.run(async () => {
    const model = typeof body.model === 'string' && body.model ? body.model : MODEL;
    const chat = isChat(body);
    const prompt = chat ? buildChatPrompt(body) : buildPrompt(body);
    // The effort the API resolved for this call (output_config.effort). For a GRADING call it is the
    // stage's effort, which the API sends to EVERY hop of that stage, so the paid API and this
    // sidecar grade at one depth. A request that carries none runs at the container's pinned effort.
    const effortToUse = requestedEffort(body) || EFFORT;

    const limits = { timeoutMs, maxTokens: Number(body.max_tokens) || 0 };
    let out = await runAttempt({ model, effort: effortToUse, prompt, signal, ...limits });
    let usedEffort = effortToUse;
    // Max reasoning can spend the whole budget and answer nothing; for EVERY call - grading included -
    // retry once at the safe effort rather than fail the grade on an empty answer. The fallback is
    // reported to the backend (x-oet-effort-fallback), so it is never invisible.
    // A long call asked for its depth on purpose: it fails instead of being quietly answered at a lower one.
    if (!out.text.trim() && effortToUse !== SAFE_EFFORT && !timeoutMs) {
      out = await runAttempt({ model, effort: SAFE_EFFORT, prompt, signal });
      usedEffort = SAFE_EFFORT;
    }
    if (!out.text.trim()) throw new Error('claude returned empty completion');

    accountUsage.record(out.inputTokens, out.outputTokens);

    // Anthropic Messages shape.
    return {
      id: `msg_sidecar_${Date.now().toString(36)}`,
      type: 'message',
      role: 'assistant',
      // The REQUESTED model, as before: the served model is reported by the model check only, so the
      // backend's usage rows keep naming the model the owner configured.
      model,
      content: [{ type: 'text', text: out.text }],
      stop_reason: 'end_turn',
      usage: { input_tokens: out.inputTokens, output_tokens: out.outputTokens },
      // The effort the call actually ran at.
      effort: usedEffort,
      // Set ONLY when the call fell back: the shared shell turns it into the x-oet-effort-fallback header.
      ...(usedEffort !== effortToUse ? { oet_effort_fallback: usedEffort } : {}),
    };
  }, { signal, lane, waitMs: timeoutMs });
}

// Live streaming of an INTERACTIVE assistant turn (owner directive 12 Oct 2026). Taken only when the
// request sets stream:true AND is marked as a chat (metadata.user_id) - grading never does either, so
// it keeps the buffered route above untouched. The CLI is run with stream-json + partial messages and
// every text delta is forwarded as an Anthropic messages server-sent event. It uses the same lane,
// the same CLI switches (no tools, no persistence, no auto-memory), the same typed failures and the
// same quota accounting. Returns false to decline (a non-chat request is served buffered).
async function stream(body, { signal, emit, lane }) {
  if (!isChat(body)) return false;

  await mutex.run(async () => {
    const model = typeof body.model === 'string' && body.model ? body.model : MODEL;
    const prompt = buildChatPrompt(body);
    const effortToUse = requestedEffort(body) || EFFORT;
    const id = `msg_sidecar_${Date.now().toString(36)}`;
    let started = false;

    const begin = () => {
      if (started) return;
      started = true;
      emit('message_start', {
        type: 'message_start',
        message: { id, type: 'message', role: 'assistant', model, content: [], stop_reason: null, usage: { input_tokens: 0, output_tokens: 0 } },
      });
      emit('content_block_start', { type: 'content_block_start', index: 0, content_block: { type: 'text', text: '' } });
    };

    const attempt = async (effort) => {
      let text = '';
      let final = null;
      const push = (piece) => {
        begin();
        text += piece;
        emit('content_block_delta', { type: 'content_block_delta', index: 0, delta: { type: 'text_delta', text: piece } });
      };

      const args = [
        '-p',
        '--output-format', 'stream-json',
        '--verbose',
        '--include-partial-messages',
        '--model', model,
        '--effort', effort,
        '--no-session-persistence',
        '--tools', '',
        '--allowedTools', '',
      ];

      const result = await runCliStream('claude', args, {
        timeoutMs: TIMEOUT_MS,
        input: prompt,
        signal,
        env: { CLAUDE_CODE_DISABLE_AUTO_MEMORY: '1' },
        onLine: (line) => {
          let event;
          try { event = JSON.parse(line); } catch { return; }
          if (event && event.type === 'stream_event') {
            const inner = event.event;
            if (inner && inner.type === 'content_block_delta' && inner.delta && inner.delta.type === 'text_delta'
                && typeof inner.delta.text === 'string' && inner.delta.text) {
              push(inner.delta.text);
            }
          } else if (event && (event.type === 'result' || event.result)) {
            final = event;
          }
        },
      });

      const failed = final && (final.is_error === true || final.subtype === 'error') ? final : null;
      if (result.code !== 0 || failed) {
        const err = cliError(
          'Claude',
          result.code !== 0 ? `claude exited ${result.code}` : 'claude error',
          errorText(result.stderr, failed?.result, failed?.error, final ? null : result.stdout),
        );
        const failure = isAccountFailure(err);
        if (failure !== null) accountUsage.noteFailure(failure, parseQuotaResetHint(err.message));
        if (err instanceof AuthExpiredError) login.failed();
        throw err;
      }
      login.succeeded();

      // A CLI without partial messages still ends with the full result: send it as one delta.
      if (!text.trim() && final && typeof final.result === 'string' && final.result.trim()) push(final.result);

      const usage = (final && (final.usage || final.modelUsage)) || {};
      return {
        text,
        inputTokens: Number(usage.input_tokens ?? usage.inputTokens ?? 0) || 0,
        outputTokens: Number(usage.output_tokens ?? usage.outputTokens ?? 0) || 0,
      };
    };

    let out = await attempt(effortToUse);
    // As on the buffered route: max reasoning can spend the whole budget and say nothing; retry once at
    // the safe effort. Nothing has been sent to the client in that case, so it is safe.
    if (!out.text.trim() && effortToUse !== SAFE_EFFORT) out = await attempt(SAFE_EFFORT);
    if (!out.text.trim()) throw new Error('claude returned empty completion');

    accountUsage.record(out.inputTokens, out.outputTokens);
    emit('content_block_stop', { type: 'content_block_stop', index: 0 });
    emit('message_delta', {
      type: 'message_delta',
      delta: { stop_reason: 'end_turn', stop_sequence: null },
      usage: { input_tokens: out.inputTokens, output_tokens: out.outputTokens },
    });
    emit('message_stop', { type: 'message_stop' });
  }, { signal, lane });
  return true;
}

/**
 * `POST /v1/model/check`: ONE tiny real call on ONE model id and effort, so the owner can prove that a
 * model (for example claude-haiku-5-5) is really served by this account's subscription before it is
 * saved as a pipeline hop. It answers which model really served the call, so a silent substitution is
 * visible. Admin click only; never on a schedule and never in CI.
 */
async function modelCheck(body, { signal, lane } = {}) {
  const model = typeof body?.model === 'string' && body.model.trim() ? body.model.trim() : MODEL;
  const effort = requestedEffort(body) || EFFORT;
  const startedAt = Date.now();
  return mutex.run(async () => {
    try {
      const out = await runAttempt({ model, effort, prompt: 'Reply with the single word OK.', signal });
      if (!out.text.trim()) {
        return {
          ok: false, status: 'empty', model, effort,
          message: 'The model answered with nothing.',
          durationMs: Date.now() - startedAt,
        };
      }
      return {
        ok: true,
        status: 'ok',
        model,
        servedModel: out.servedModel ?? model,
        effort,
        reply: out.text.trim().slice(0, 120),
        durationMs: Date.now() - startedAt,
      };
    } catch (err) {
      const message = String(err?.message || 'The model check failed.');
      // The CLI refused this model id (unknown model, not on this plan, ...). Quota and dead-login
      // answers are already typed by now, so they keep their own HTTP status.
      if (isModelRefusal(message)) {
        return {
          ok: false, status: 'unsupported_model', model, effort,
          message: message.slice(0, 300),
          durationMs: Date.now() - startedAt,
        };
      }
      throw err;
    }
  }, { signal, lane });
}

/** True when the CLI's error text says it refused the MODEL (not the quota, not the login). */
function isModelRefusal(message) {
  const text = String(message || '').toLowerCase();
  if (!text.includes('model')) return false;
  return /not found|invalid|unknown|unsupported|does not exist|no such|unavailable|not available/.test(text);
}

async function usageSnapshot() {
  const snapshot = accountUsage.snapshot();
  const weekly = snapshot.windows.find((w) => w.label === 'weekly');
  const cap = weekly?.cap ?? null;
  return {
    engine: 'claude',
    model: MODEL,
    effort: EFFORT,
    source: 'estimated', // subscription CLIs don't expose raw allowance counters
    account: process.env.WRITING_ACCOUNT_LABEL || 'claude-primary',
    requestsThisWeek: weekly?.requests ?? 0,
    inputTokensThisWeek: weekly?.inputTokens ?? 0,
    outputTokensThisWeek: weekly?.outputTokens ?? 0,
    weeklyTokenCap: cap,
    utilisation: weekly?.usedPct ?? null, // 0..1 when a cap is configured, else null
    weekStartedAt: weekly?.windowStartedAt ?? null,
    resetsAt: weekly?.resetsAt ?? null,
    windows: snapshot.windows,
    lastQuotaErrorAt: snapshot.lastQuotaErrorAt,
    lastQuotaErrorKind: snapshot.lastQuotaErrorKind,
    lastQuotaErrorResetsAt: snapshot.lastQuotaErrorResetsAt,
    // Priority lane (x-oet-lane): `lanePriority` tells operators (curl /usage) that this image honours it
    // (deploy skew; no backend consumer yet); the waiting counters are the current queue split.
    lanePriority: true,
    waitingPriority: mutex.waitingPriority,
    waitingNormal: mutex.waitingNormal,
  };
}

createSidecarServer({
  engineName: 'claude',
  completionPath: '/v1/messages',
  onCompletion: complete,
  onStream: stream,
  onUsage: usageSnapshot,
  onModelCheck: modelCheck,
  lane: mutex,
  login,
  port: Number(process.env.PORT || 8080),
});
