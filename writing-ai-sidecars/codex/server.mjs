// Codex writing sidecar — serves OpenAI chat-completions-compatible responses
// from the Codex/ChatGPT subscription signed into this container's `codex` CLI.
//
// Wire contract consumed by the .NET RegistryBackedProvider (OpenAiCompatible):
//   POST /v1/chat/completions  →  OpenAI chat.completion shape
//   GET  /usage                →  quota snapshot for the subscription selector
//   GET  /readyz               →  login (`codex login status`) + queue state, for display only
//
// Uses `codex exec` (non-interactive headless mode) with a JSON event stream.
// Tools are sandboxed off; the prompt travels on stdin. CLI session/rollout
// persistence is unverified.

import { mkdtemp, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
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
} from '../shared/engine.mjs';

// Owner 15 Dec 2026: GPT-6.3 Astra at Medium reasoning is the default for every Codex seat.
// The backend always sends the model; this is only the fallback used by admin credential checks.
const MODEL = process.env.WRITING_CODEX_MODEL || 'gpt-6.3-astra';
const EFFORT = (process.env.WRITING_CODEX_EFFORT || 'medium').toLowerCase();
const ALLOWED_EFFORTS = new Set(['low', 'medium', 'high', 'xhigh', 'max']);
const TIMEOUT_MS = Number(process.env.WRITING_CLI_TIMEOUT_MS || 300000);
const mutex = new Mutex();
// This container is ONE ChatGPT Business account (owner directive 2026-10-10): its own credential
// volume and its own counters. The backend rotates between the accounts from these numbers.
const accountUsage = new SubscriptionUsageTracker({
  fiveHourCap: Number(process.env.WRITING_CODEX_5H_TOKEN_CAP || 0),
  weeklyCap: Number(process.env.WRITING_CODEX_WEEKLY_TOKEN_CAP || 0),
});

/** `codex login status` prints "Logged in using ChatGPT" (exit 0) or "Not logged in" (exit 1), a
 * local auth-file read. Anything else is unknown (null), never false. */
export function parseCodexLoginStatus({ code, stdout, stderr }) {
  const text = `${stdout}\n${stderr}`;
  if (/\bnot logged in\b/i.test(text)) return { authOk: false, plan: null };
  if (code === 0 && /\blogged in\b/i.test(text)) return { authOk: true, plan: null };
  return { authOk: null, plan: null };
}

const login = loginProbe('codex', ['login', 'status'], parseCodexLoginStatus);

// Codex access token (owner directive 2026-10-21). An admin pastes a ChatGPT Business "Codex access token" in the
// dashboard; the backend sends it on each call as `x-oet-access-token`. It reaches the CLI ONLY as the child's
// CODEX_ACCESS_TOKEN, with a throwaway CODEX_HOME so a stored login can never be mistaken for it. Nothing is written
// to the credential volume and the token is stripped from every error text. With no token (or one the CLI refuses),
// the container's own device-code login serves the call exactly as before, unless the owner switches that off.
const FALLBACK_TO_LOGIN = !/^(0|false|no|off)$/i.test(String(process.env.WRITING_CODEX_TOKEN_FALLBACK_TO_LOGIN ?? 'true'));
const lastServed = { credential: null, at: null, tokenFallbackAt: null };

/** Removes the pasted token from any text that may leave this process (error tails, logs). */
function redact(text, token) {
  return token && typeof text === 'string' ? text.split(token).join('[redacted]') : text;
}

/** One `codex exec` run. With a token it runs on a private empty CODEX_HOME (deleted afterwards). */
async function runCodex(args, prompt, { accessToken, signal }) {
  if (!accessToken) return runCli('codex', args, { timeoutMs: TIMEOUT_MS, cwd: '/tmp', input: prompt, signal });
  const home = await mkdtemp(path.join(tmpdir(), 'codex-run-'));
  try {
    return await runCli('codex', args, {
      timeoutMs: TIMEOUT_MS,
      cwd: '/tmp',
      input: prompt,
      signal,
      env: { CODEX_HOME: home, CODEX_ACCESS_TOKEN: accessToken },
    });
  } finally {
    await rm(home, { recursive: true, force: true }).catch(() => { /* scratch only */ });
  }
}

function buildPrompt(body) {
  const parts = [];
  for (const msg of body.messages || []) {
    if (!msg) continue;
    if (typeof msg.content === 'string') parts.push(msg.content);
    else if (Array.isArray(msg.content)) {
      for (const c of msg.content) {
        if (c && typeof c.text === 'string') parts.push(c.text);
        else if (c && c.type === 'text' && typeof c.text === 'string') parts.push(c.text);
      }
    }
  }
  return parts.filter(Boolean).join('\n\n');
}

/**
 * `accessToken`: the pasted Codex access token for this call (null = the container's stored login).
 * `probe`: an admin credential check - low reasoning effort, never falls back to the stored login (that would
 * hide a bad token) and never parks the account or counts towards its usage.
 */
async function complete(body, { signal, lane, accessToken = null, probe = false } = {}) {
  return mutex.run(async () => {
    const model = typeof body.model === 'string' && body.model ? body.model : MODEL;
    const prompt = buildPrompt(body);
    // The backend pins each row's effort (default medium for every Codex seat). Honour that value; fall back to
    // the container's default for callers that omit it. Credential probes stay cheap at low.
    const requestedEffort = typeof body.reasoning_effort === 'string' ? body.reasoning_effort.trim().toLowerCase() : '';
    const effort = probe ? 'low' : (ALLOWED_EFFORTS.has(requestedEffort) ? requestedEffort : EFFORT);
    // Validated live 2026-09-29 against codex-cli 0.157.1. `--ignore-user-config`
    // escapes the agent-console's /etc/codex/requirements.toml (which forces
    // approval_policy=UnlessTrusted and would hang headless `exec`); we then set a
    // self-contained config: never ask for approval, read-only sandbox, high
    // reasoning. `--json` emits item.completed(agent_message.text) + a final
    // turn.completed{usage:{input_tokens, output_tokens, ...}}.
    const args = [
      'exec',
      '--skip-git-repo-check',
      '--ignore-user-config',
      '--json',
      '--model', model,
      '-c', `model_reasoning_effort="${effort}"`,
      '-c', 'approval_policy="never"',
      '-c', 'sandbox_mode="read-only"',
      '-',
    ];

    // One attempt on one credential (`token` null = the stored login).
    const attempt = async (token) => {
      const result = await runCodex(args, prompt, { accessToken: token, signal });
      const events = parseJsonLines(result.stdout);
      // Error text only, and only for a failed run: stderr plus `error` / `turn.failed` events. The
      // agent's text and the usage numbers are never scanned: a clean grade can quote "429" or
      // "You have reached ...", and a false quota error hard-opens the shared Codex circuit.
      const errors = events
        .filter((e) => e?.type === 'error' || e?.type === 'turn.failed')
        .map((e) => e.message ?? e.error?.message ?? e.error ?? e);
      if (result.code !== 0 || errors.length) {
        const err = cliError(
          'Codex',
          result.code !== 0 ? `codex exited ${result.code}` : 'codex error',
          redact(errorText(result.stderr, ...errors), token),
        );
        const failure = isAccountFailure(err);
        // A refused token is the token's problem, not the account's (the stored login may still be fine),
        // and an admin probe never parks an account.
        if (failure !== null && !probe && !(token && failure === 'auth')) {
          accountUsage.noteFailure(failure, parseQuotaResetHint(err.message));
        }
        if (!token && err instanceof AuthExpiredError) login.failed();
        throw err;
      }
      if (!token) login.succeeded();
      return { result, events };
    };

    let served = accessToken ? 'access_token' : 'login';
    let ran;
    try {
      ran = await attempt(accessToken);
    } catch (err) {
      if (!(accessToken && err instanceof AuthExpiredError && FALLBACK_TO_LOGIN && !probe)) throw err;
      lastServed.tokenFallbackAt = new Date().toISOString();
      // eslint-disable-next-line no-console
      console.error('[writing-ai:codex] access token refused; serving this call on the stored login');
      served = 'login';
      ran = await attempt(null);
    }
    const { result, events } = ran;

    let text = '';
    let usage = null;
    for (const e of events) {
      if (!e) continue;
      // codex --json emits { type: "item.completed", item: { type:"agent_message", text } }
      // and a final { type: "turn.completed", usage: {...} }.
      if (e.type === 'item.completed' && e.item && typeof e.item.text === 'string' && e.item.type === 'agent_message') {
        text += (text ? '\n' : '') + e.item.text;
      } else if (e.type === 'turn.completed' && e.usage) {
        usage = e.usage;
      }
    }
    if (!text.trim()) {
      // Fallback: last non-json stdout text (codex without --json would print the answer).
      const tail = result.stdout.trim().split('\n').filter((l) => l.trim() && !l.trim().startsWith('{')).pop();
      text = tail || '';
    }
    if (!text.trim()) throw new Error('codex returned empty completion');

    const inputTokens = Number(usage?.input_tokens ?? usage?.inputTokens ?? 0) || 0;
    const outputTokens = Number(usage?.output_tokens ?? usage?.completion_tokens ?? 0) || 0;

    if (!probe) accountUsage.record(inputTokens, outputTokens);
    lastServed.credential = served;
    lastServed.at = new Date().toISOString();

    // OpenAI chat.completion shape (+ `oet_credential`, lifted into a response header by the HTTP shell).
    return {
      oet_credential: served,
      id: `chatcmpl-sidecar-${Date.now().toString(36)}`,
      object: 'chat.completion',
      created: Math.floor(Date.now() / 1000),
      model,
      choices: [
        {
          index: 0,
          message: { role: 'assistant', content: text },
          finish_reason: 'stop',
        },
      ],
      usage: { prompt_tokens: inputTokens, completion_tokens: outputTokens, total_tokens: inputTokens + outputTokens },
    };
  }, { signal, lane });
}

/** `POST /v1/credential/check`: one tiny real call on the pasted token ALONE (no stored-login fallback), so an
 * admin sees whether the token itself works. The CLI's own error text (token removed) comes back on a failure. */
async function credentialCheck({ signal, lane, accessToken }) {
  const started = Date.now();
  const reply = await complete(
    { model: MODEL, messages: [{ role: 'user', content: 'Reply with the single word OK.' }] },
    { signal, lane, accessToken, probe: true },
  );
  return { ok: true, credential: reply.oet_credential, model: reply.model, durationMs: Date.now() - started };
}

async function usageSnapshot() {
  const snapshot = accountUsage.snapshot();
  const weekly = snapshot.windows.find((w) => w.label === 'weekly');
  const cap = weekly?.cap ?? null;
  return {
    engine: 'codex',
    model: MODEL,
    effort: EFFORT,
    source: 'estimated', // subscription CLIs expose no official allowance counter
    account: process.env.WRITING_ACCOUNT_LABEL || 'codex-primary',
    requestsThisWeek: weekly?.requests ?? 0,
    inputTokensThisWeek: weekly?.inputTokens ?? 0,
    outputTokensThisWeek: weekly?.outputTokens ?? 0,
    weeklyTokenCap: cap,
    utilisation: weekly?.usedPct ?? null,
    weekStartedAt: weekly?.windowStartedAt ?? null,
    windows: snapshot.windows,
    lastQuotaErrorAt: snapshot.lastQuotaErrorAt,
    lastQuotaErrorKind: snapshot.lastQuotaErrorKind,
    lastQuotaErrorResetsAt: snapshot.lastQuotaErrorResetsAt,
    // Which credential served the most recent real call: 'access_token' (a pasted token) or 'login' (the stored
    // device-code login), and when a refused token last fell back to the login. Display only.
    credential: lastServed.credential,
    credentialAt: lastServed.at,
    tokenFallbackAt: lastServed.tokenFallbackAt,
    // Priority lane (x-oet-lane): `lanePriority` tells operators (curl /usage) that this image honours it
    // (deploy skew; no backend consumer yet); the waiting counters are the current queue split.
    lanePriority: true,
    waitingPriority: mutex.waitingPriority,
    waitingNormal: mutex.waitingNormal,
  };
}

createSidecarServer({
  engineName: 'codex',
  completionPath: '/v1/chat/completions',
  onCompletion: complete,
  onUsage: usageSnapshot,
  onCredentialCheck: credentialCheck,
  lane: mutex,
  login,
  port: Number(process.env.PORT || 8080),
});
