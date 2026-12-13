// Minimal shared HTTP shell for the writing AI sidecars. No framework — the
// surface is four routes (the completion endpoint, /usage, /healthz, /readyz)
// so express is not worth the dependency.

import http from 'node:http';
import { AuthExpiredError, LaneBusyError, QuotaExceededError } from './engine.mjs';

const MAX_BODY_BYTES = 4 * 1024 * 1024; // 4 MiB — a tier-1 writing prompt is ~36k tokens.
const LANE_BUSY_RETRY_AFTER_S = '30'; // the backend honours at most 30 s

// Per-request account credential (Codex access token, owner directive 2026-10-21). The .NET backend decrypts
// the token an admin pasted and sends it on the one call it belongs to; the sidecar never stores it, never
// logs it and never echoes it. Trusted the same way as `x-oet-lane`: the sidecars publish no ports and sit
// on the internal control network. A missing or malformed header is simply "no token": the container's own
// stored login serves the request exactly as before.
const ACCESS_TOKEN_HEADER = 'x-oet-access-token';
const MAX_ACCESS_TOKEN_CHARS = 8192;

function readAccessToken(req) {
  const raw = req.headers[ACCESS_TOKEN_HEADER];
  const value = (Array.isArray(raw) ? raw[0] : raw)?.trim();
  if (!value || value.length > MAX_ACCESS_TOKEN_CHARS || /\s/.test(value)) return null;
  return value;
}

// A caller that needs longer than the engine's default limit for ONE call (the AI Command Centre at a deep effort)
// says so per request; grading sends nothing and keeps the default. Trusted like `x-oet-lane`.
const MAX_CALL_TIMEOUT_MS = 3600000;
function readCallTimeout(req) {
  const value = Number(req.headers['x-oet-timeout-ms']);
  return Number.isInteger(value) && value > 0 ? Math.min(value, MAX_CALL_TIMEOUT_MS) : null;
}

function readBody(req) {
  return new Promise((resolve, reject) => {
    let size = 0;
    const chunks = [];
    req.on('data', (c) => {
      size += c.length;
      if (size > MAX_BODY_BYTES) {
        reject(new Error('payload_too_large'));
        req.destroy();
        return;
      }
      chunks.push(c);
    });
    req.on('end', () => resolve(Buffer.concat(chunks).toString('utf8')));
    req.on('error', reject);
  });
}

function sendJson(res, status, obj, headers = {}) {
  const body = JSON.stringify(obj);
  res.writeHead(status, { 'content-type': 'application/json', 'content-length': Buffer.byteLength(body), ...headers });
  res.end(body);
}

// Typed engine failures -> [status, code, type] in shapes the .NET AiProviderErrorParser classifies:
// quota_exceeded = QuotaExhausted and 401 auth_expired/authentication_error = Auth (the grade moves to its
// next route; the Claude Max provider's circuit is exempt and never opens, rule MAX-ALWAYS-ON);
// 503 lane_busy/overloaded_error = Overloaded (retried, then failed over). All are per-request answers;
// the sidecar keeps serving.
function failure(err) {
  if (err instanceof QuotaExceededError || err?.quotaExceeded) return [429, 'quota_exceeded', 'rate_limit_error'];
  if (err instanceof AuthExpiredError) return [401, 'auth_expired', 'authentication_error'];
  if (err instanceof LaneBusyError) return [503, 'lane_busy', 'overloaded_error'];
  return [502, 'engine_error'];
}

// One line per failed request so `docker logs` explains a 502/429: method, path, status, error
// code and duration ONLY. err.message can carry a tail of the CLI output (model text, prompt
// quotes, learner content), so it is never logged here; a duration near the CLI timeout means
// the engine timed out.
function logFailure(engineName, req, url, status, code, startedAt) {
  // eslint-disable-next-line no-console
  console.error(`[writing-ai:${engineName}] ${req.method} ${url.pathname} -> ${status} ${code} in ${Date.now() - startedAt}ms`);
}

/**
 * @param {object} opts
 * @param {string} opts.engineName            e.g. "claude" | "codex"
 * @param {(req:object, ctx:{signal:AbortSignal, lane:'priority'|'normal'}) => Promise<object>} opts.onCompletion  returns the provider-native body; `signal` aborts when the client goes away; `lane` is 'priority' only when the request carries `x-oet-lane: priority`
 * @param {() => Promise<object>} opts.onUsage                returns the quota snapshot
 * @param {{full:boolean, queueDepth:number}} [opts.lane]     the engine lane, for /readyz
 * @param {{status:() => Promise<{authOk:boolean|null, plan:string|null}>}} [opts.login]  login probe, for /readyz
 * @param {string} [opts.completionPath]      e.g. "/v1/messages" or "/v1/chat/completions"
 * @param {(req:object, ctx:{signal:AbortSignal, lane:'priority'|'normal', emit:(event:string, data:object) => void}) => Promise<boolean>} [opts.onStream]
 *   OPTIONAL. Called only for a request that sets `stream: true`. It writes server-sent events through
 *   `emit` and resolves true when it handled the request, or resolves false (before emitting anything)
 *   to decline, in which case the request is served by `onCompletion` exactly as before. An engine that
 *   passes no `onStream` (Codex) is unaffected, and so is every request without `stream: true`.
 * @param {(ctx:{signal:AbortSignal, lane:'priority'|'normal', accessToken:string}) => Promise<object>} [opts.onCredentialCheck]
 *   OPTIONAL. Serves `POST /v1/credential/check`: proves that the access token in `x-oet-access-token` (required)
 *   really authenticates a call, with no fallback to the stored login. An engine that passes none answers 404.
 * @param {(body:object, ctx:{signal:AbortSignal, lane:'priority'|'normal'}) => Promise<object>} [opts.onModelCheck]
 *   OPTIONAL. Serves `POST /v1/model/check`: one tiny real call on ONE model id and effort, so the owner can
 *   prove that a model is really served by this account's subscription before saving it as a pipeline hop.
 *   An engine that passes none answers 404.
 * @param {number} [opts.port]
 */
export function createSidecarServer({ engineName, onCompletion, onStream, onUsage, onCredentialCheck, onModelCheck, lane, login, completionPath, port = 8080 }) {
  const server = http.createServer(async (req, res) => {
    const url = new URL(req.url, 'http://x');
    const startedAt = Date.now();
    // Aborted when the client disconnects before the response is written (it timed out or gave up):
    // a queued request is then dropped before it runs and a running CLI is killed.
    const abort = new AbortController();
    res.on('close', () => { if (!res.writableFinished) abort.abort(); });
    // Which lane the request waits in: the .NET backend sends `x-oet-lane: priority` only for a
    // priority-lane owner (Package 32 / OET Mastery). The header is trusted because the sidecars
    // publish no ports and sit on the internal control network. Header names are case-insensitive
    // (Node lower-cases them); ONLY the exact value `priority` counts, a missing header or any other
    // value is the standard lane, which is exactly the old first-come first-served behaviour.
    const requestLane = req.headers['x-oet-lane'] === 'priority' ? 'priority' : 'normal';
    const accessToken = readAccessToken(req);
    try {
      // Liveness only: the container healthcheck stays here, so a dead login never restart-loops it.
      if (req.method === 'GET' && url.pathname === '/healthz') {
        sendJson(res, 200, { ok: true, engine: engineName });
        return;
      }
      // Readiness for display: not ready only on a KNOWN dead login or a full queue (an unknown
      // login is ready). It never changes what the completion route accepts.
      if (req.method === 'GET' && url.pathname === '/readyz') {
        const { authOk, plan } = await login.status();
        const reason = authOk === false ? 'auth_expired' : lane.full ? 'lane_full' : null;
        sendJson(res, reason ? 503 : 200, { ready: !reason, reason, queueDepth: lane.queueDepth, authOk, plan });
        return;
      }
      if (req.method === 'GET' && url.pathname === '/usage') {
        const usage = await onUsage();
        sendJson(res, 200, usage);
        return;
      }
      if (req.method === 'POST' && url.pathname === '/v1/credential/check' && typeof onCredentialCheck === 'function') {
        if (!accessToken) {
          sendJson(res, 400, { error: { code: 'access_token_required', message: 'Send the access token in the x-oet-access-token header.' } });
          return;
        }
        sendJson(res, 200, await onCredentialCheck({ signal: abort.signal, lane: requestLane, accessToken }));
        return;
      }
      // One tiny real call on ONE model id and effort (admin click). The body is { model, effort }.
      if (req.method === 'POST' && url.pathname === '/v1/model/check' && typeof onModelCheck === 'function') {
        let parsed = {};
        try {
          parsed = JSON.parse(await readBody(req) || '{}');
        } catch {
          parsed = {}; // an unreadable body simply means "the defaults"
        }
        sendJson(res, 200, await onModelCheck(parsed, { signal: abort.signal, lane: requestLane }));
        return;
      }
      if (req.method === 'POST' && (url.pathname === completionPath || `/v1${url.pathname}` === completionPath)) {
        let parsed;
        try {
          parsed = JSON.parse(await readBody(req) || '{}');
        } catch (err) {
          sendJson(res, err.message === 'payload_too_large' ? 413 : 400, { error: { code: 'bad_request', message: 'Invalid JSON body' } });
          return;
        }
        if (parsed && parsed.stream === true && typeof onStream === 'function') {
          let started = false;
          const emit = (event, data) => {
            if (res.writableEnded || res.destroyed) return;
            if (!started) {
              started = true;
              res.writeHead(200, {
                'content-type': 'text/event-stream',
                'cache-control': 'no-cache',
                'x-accel-buffering': 'no',
              });
            }
            res.write(`event: ${event}\ndata: ${JSON.stringify(data)}\n\n`);
          };
          let handled;
          try {
            handled = await onStream(parsed, { signal: abort.signal, emit, lane: requestLane, accessToken });
          } catch (err) {
            // Nothing sent yet: the normal JSON error below. Part of an answer already sent: the
            // stream ends with an error event (a status line cannot be changed any more).
            if (!started) throw err;
            logFailure(engineName, req, url, 200, 'stream_failed', startedAt);
            emit('error', { type: 'error', error: { type: 'api_error', message: 'The stream failed.' } });
            res.end();
            return;
          }
          if (handled !== false) {
            if (started) res.end();
            else sendJson(res, 502, { error: { code: 'engine_error', message: 'The stream produced no events.' } });
            return;
          }
        }
        const body = await onCompletion(parsed, { signal: abort.signal, lane: requestLane, accessToken, timeoutMs: readCallTimeout(req) });
        // An engine may name the credential that served the call (`oet_credential`) or the effort it fell
        // back to (`oet_effort_fallback`); they travel as response headers so the OpenAI-shaped body stays
        // exactly what the backend parser expects.
        const { oet_credential: credential, oet_effort_fallback: effortFallback, ...payload } = body ?? {};
        const headers = {};
        if (credential) headers['x-oet-credential'] = String(credential);
        if (effortFallback) headers['x-oet-effort-fallback'] = String(effortFallback);
        sendJson(res, 200, payload, headers);
        return;
      }
      sendJson(res, 404, { error: { code: 'not_found', message: 'Unknown route' } });
    } catch (err) {
      if (abort.signal.aborted) {
        logFailure(engineName, req, url, 499, 'client_closed', startedAt);
        return;
      }
      const [status, code, type] = failure(err);
      logFailure(engineName, req, url, status, code, startedAt);
      sendJson(
        res,
        status,
        { error: { code, message: String(err?.message || err), ...(type && { type }) } },
        status === 503 ? { 'retry-after': LANE_BUSY_RETRY_AFTER_S } : {},
      );
    }
  });
  server.listen(port, '0.0.0.0', () => {
    // eslint-disable-next-line no-console
    console.log(`[writing-ai:${engineName}] listening on :${port}`);
  });
  return server;
}
