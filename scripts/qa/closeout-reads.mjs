// Owner order 18 Dec 2026 (Consolidated Final Engineering Closeout). READ-ONLY production reads for the closeout, run only by the manual
// workflow `closeout-reads` (AGENTS.md owner-ordered carve-out of 18 Dec 2026), ONE phase per run, with the stored admin login.
//   whop-state       the Whop gateway row as booleans (secrets are never read out), and Whop webhook events counted by status
//   order-trace      one order found by the last 6 characters of its id: statuses, timestamps, amounts and event TYPES only
//   marketing-state  the marketing.* tunables, the integration switches and the purchase reconcile endpoint in PREVIEW mode only
//   tunables         the current value of the named non-secret tunables
//   writing-export   the published Writing Factory tasks and the two Pharmacy letters, for qualified academic review
// It calls no model or payment provider, changes no order, payment, access or setting and creates no learner. The only request that is not a GET is the reconcile
// PREVIEW (see allowed()); "apply" cannot be sent from here. The log carries shortened ids, statuses, timestamps, counts, hashes and
// codes only: never a name, e-mail address, receipt, payment address, token, secret or any case-note or letter text. Everything that
// is text goes ONLY into an AES-256-GCM box whose key is wrapped with QA_EVIDENCE_PUBLIC_KEY (RSA-OAEP), as in reading-closeout.mjs.
import { createCipheriv, createHash, publicEncrypt, randomBytes, constants } from 'node:crypto';
import { writeFileSync } from 'node:fs';

const API = process.env.OET_API_BASE || 'https://api.oetwithdrhesham.co.uk';
const AICC = '/v1/admin/ai-command-centre';
const RECONCILE = '/v1/admin/marketing-analytics/reconcile-purchases';
const PHASE = (process.env.QA_PHASE || '').trim();
const SECRET_NAME = /secret|key|token|password/i;
// The two reviewed Pharmacy letter versions (the same ids as approve-pharmacy in aicc-acceptance-7dec.mjs).
const PHARMACY = [['inhaler', 'd92745497c7e494f964d0d5ca76f205d'], ['ankle', 'cfba9c44160b4575a9d1dd68766148fd']];

const sleep = (ms) => new Promise((res) => setTimeout(res, ms));
const say = (line) => console.log(line);
const short = (id) => {
  const s = String(id ?? '');
  return !s ? '-' : s.length > 16 ? `${s.slice(0, 8)}..${s.slice(-6)}` : s;
};
const redact = (text) => String(text ?? '').replace(/[\w.+-]+@[\w.-]+/g, '[email]').replace(/[0-9a-f-]{24,}/gi, (m) => short(m));
const code = (value, max = 40) => redact(value ?? '-').slice(0, max);
const hex = (value) => (value ? String(value).slice(0, 16) : '-');
const sha = (data) => createHash('sha256').update(data).digest('hex');
const words = (text) => {
  const t = String(text ?? '').trim();
  return t ? t.split(/\s+/).length : 0;
};
const same = (a, b) => String(a ?? '').replace(/-/g, '').toLowerCase() === String(b ?? '').replace(/-/g, '').toLowerCase();
const endsWith = (value, suffix) => String(value ?? '').toLowerCase().endsWith(suffix.toLowerCase());
const tally = (rows, pick) => {
  const out = {};
  for (const row of rows) {
    const k = String(pick(row) ?? '-').slice(0, 40);
    out[k] = (out[k] ?? 0) + 1;
  }
  return out;
};
const show = (counts) => Object.entries(counts).sort().map(([k, n]) => `${k}:${n}`).join(', ') || 'none';
const latest = (rows, pick) => rows.map(pick).filter(Boolean).sort().at(-1) ?? '-';
const rawPageCount = (bytes) => (bytes.toString('latin1').match(/\/Type\s*\/Page(?![s\w])/g) ?? []).length;

const publicKey = Buffer.from((process.env.QA_EVIDENCE_PUBLIC_KEY || '').trim(), 'base64').toString('utf8');
if (!publicKey.includes('PUBLIC KEY')) { say('QA_EVIDENCE_PUBLIC_KEY is missing'); process.exit(2); }

const evidence = { capturedAt: new Date().toISOString(), phase: PHASE, api: API, run: process.env.GITHUB_RUN_ID ?? 'adhoc' };
let problems = 0;
const problem = (line) => {
  problems += 1;
  say(`PROBLEM ${redact(line)}`.slice(0, 400));
};
const describe = (error) => redact(`${error?.message ?? error}${error?.code ? ` (${error.code})` : ''}`).slice(0, 240);

// ONE sign-in for the whole run: a second admin sign-in revokes the first session.
let token = null;
async function signIn() {
  const res = await fetch(`${API}/v1/auth/sign-in`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', 'X-OET-Client-Platform': 'web' },
    body: JSON.stringify({ email: process.env.OET_ADMIN_EMAIL, password: process.env.OET_ADMIN_PASSWORD, rememberMe: false }),
  });
  const body = await res.json().catch(() => null);
  if (!res.ok || !body?.accessToken) { say(`sign-in HTTP ${res.status} ${body?.code ?? ''}`); process.exit(1); }
  token = body.accessToken;
}

/** A read-only harness: every GET, and the one reconcile PREVIEW (never mode "apply", never confirmApply). Nothing else leaves this script. */
function allowed(method, path, body) {
  if (method === 'GET') return true;
  return method === 'POST' && path === RECONCILE && body?.mode === 'preview' && body?.confirmApply === false;
}

async function call(method, path, body, { bytes = false } = {}) {
  if (!allowed(method, path, body)) throw new Error(`refused ${method} ${path.split('?')[0]}: this harness is read-only`);
  let renewed = false;
  for (let tries = 0; ; tries += 1) {
    if (!token) await signIn();
    const res = await fetch(`${API}${path}`, {
      method,
      headers: {
        'X-OET-Client-Platform': 'web',
        Authorization: `Bearer ${token}`,
        ...(body === undefined ? {} : { 'Content-Type': 'application/json' }),
      },
      body: body === undefined ? undefined : JSON.stringify(body),
      signal: AbortSignal.timeout(120_000),
    });
    if (res.status === 401 && !renewed) { renewed = true; token = null; continue; }
    if (res.status === 429 && tries < 8) { await sleep(15_000); continue; }
    if (!res.ok) {
      const json = await res.json().catch(() => null);
      const error = new Error(`${method} ${path.split('?')[0]}: HTTP ${res.status}`);
      error.status = res.status;
      error.code = json?.code ?? json?.errorCode ?? 'request_failed';
      throw error;
    }
    return bytes ? Buffer.from(await res.arrayBuffer()) : res.json().catch(() => null);
  }
}

/** A GET that reports its failure as data (status and API code only). */
async function attempt(path) {
  try {
    return { data: await call('GET', path), status: 200 };
  } catch (error) {
    return { data: null, status: error.status ?? 0, code: error.code ?? 'error' };
  }
}
/** A GET whose failure is a PROBLEM line. */
async function read(label, path) {
  try {
    return await call('GET', path);
  } catch (error) {
    problem(`${label}: ${describe(error)}`);
    return null;
  }
}

/** Webhook events of one gateway, newest first, up to 25 pages of 200; `keep` filters what is held. */
async function webhookEvents(gateway, keep) {
  const events = [];
  let total = 0;
  let pages = 0;
  for (let page = 1; page <= 25; page += 1) {
    const r = await attempt(`/v1/admin/webhooks?gateway=${encodeURIComponent(gateway)}&page=${page}&pageSize=200`);
    if (!r.data) return { events, total, pages, complete: false, status: r.status, code: r.code };
    total = r.data.total ?? total;
    pages += 1;
    const items = r.data.items ?? [];
    events.push(...items.filter(keep));
    if (items.length < 200 || page * 200 >= total) return { events, total, pages, complete: true };
  }
  return { events, total, pages, complete: false };
}

// ───────────────────────── 1. whop-state ─────────────────────────
// Routes: GET /v1/admin/billing/payment-gateways, GET /v1/admin/webhooks?gateway=whop (paged).
async function whopState() {
  const list = await read('payment gateways', '/v1/admin/billing/payment-gateways');
  const rows = (Array.isArray(list) ? list : list?.items ?? []).filter((g) => String(g?.name ?? '').toLowerCase() === 'whop');
  say(`whop gateway rows: ${rows.length}`);
  if (list && !rows.length) problem('the gateway list has no Whop row');
  evidence.gateways = [];
  rows.forEach((g, i) => {
    const webhook = String(g.webhookSecretMasked ?? '').trim();
    const unreadable = /^unreadable/i.test(webhook);
    const state = {
      region: code(g.region), mode: code(g.mode), enabled: g.isEnabled === true, primary: g.isPrimary === true, configured: g.isConfigured === true,
      apiKeyPresent: String(g.apiKeyMasked ?? '').trim().length > 0, webhookSecretPresent: webhook.length > 0 && !unreadable,
      webhookSecretUnreadable: unreadable, companyIdPresent: Boolean(g.companyId),
    };
    evidence.gateways.push(state);
    say(`whop[${i + 1}] region=${state.region} mode=${state.mode} enabled=${state.enabled} primary=${state.primary} configured=${state.configured}`
      + ` apiKeyPresent=${state.apiKeyPresent} webhookSecretPresent=${state.webhookSecretPresent} webhookSecretUnreadable=${state.webhookSecretUnreadable} companyIdPresent=${state.companyIdPresent}`);
  });

  const seen = await webhookEvents('whop', () => true);
  if (!seen.pages) { problem(`webhook events: HTTP ${seen.status} (${seen.code})`); return; }
  const e = seen.events;
  say(`whop webhook events: total=${seen.total} scanned=${e.length} pages=${seen.pages} complete=${seen.complete}`);
  say(`  by verification status: ${show(tally(e, (x) => x.verificationStatus))}`);
  say(`  by processing status: ${show(tally(e, (x) => x.processingStatus))}`);
  say(`  by event type: ${show(tally(e, (x) => x.eventType))}`);
  for (const status of new Set(e.map((x) => String(x.verificationStatus ?? '-')))) {
    say(`  latest received with verification ${code(status)}: ${latest(e.filter((x) => String(x.verificationStatus ?? '-') === status), (x) => x.receivedAt)}`);
  }
  evidence.webhooks = { total: seen.total, scanned: e.length, complete: seen.complete };
}

// ───────────────────────── 2. order-trace ─────────────────────────
// Routes: GET /v1/admin/billing/orders-ledger/?search=<suffix>&scope=all, GET /v1/admin/billing/orders-ledger/{orderId}, GET /v1/admin/webhooks?gateway=<g>.
async function orderTrace() {
  const suffix = (process.env.QA_ORDER_SUFFIX || '').trim();
  if (!/^[0-9A-Za-z_-]{6}$/.test(suffix)) { problem('order_suffix must be exactly the last 6 characters of an order or quote id'); return; }
  const found = await read('orders ledger search', `/v1/admin/billing/orders-ledger/?search=${encodeURIComponent(suffix)}&scope=all&page=1&pageSize=20`);
  const hits = (found?.items ?? []).slice(0, 8);
  say(`ledger matches for the suffix: total=${found?.total ?? 'n/a'} read=${hits.length}`);
  let shown = 0;
  for (const hit of hits) {
    const detail = await read(`order ${short(hit.orderId)}`, `/v1/admin/billing/orders-ledger/${encodeURIComponent(hit.orderId)}`);
    if (!detail) continue;
    const txs = detail.transactions ?? [];
    if (!endsWith(hit.orderId, suffix) && !txs.some((t) => endsWith(t.gatewayTransactionId, suffix) || endsWith(t.id, suffix))) continue;
    shown += 1;
    await traceOne(shown, detail, suffix);
  }
  if (!shown && found) problem(`no order id or payment id ends with the suffix (${hits.length} loose match(es) not shown)`);
}

async function traceOne(n, detail, suffix) {
  const row = detail.row ?? {};
  const txs = detail.transactions ?? [];
  say(`order ${n}: id=${short(row.orderId)} source=${code(row.source)} created=${row.createdAt ?? '-'} paid=${row.paidAt ?? '-'}`);
  say(`  paymentStatus=${code(row.paymentStatus)} subscriptionFulfilment=${code(row.fulfilmentStatus)} method=${code(row.method)} amount=${row.amount ?? '-'} ${code(row.currency)}`
    + ` payable=${row.payableAmount ?? '-'} ${code(row.payableCurrency)} refunded=${row.refundedAmount ?? 0} duplicatePayments=${row.duplicatePayments ?? 0} gatewayRef=${short(row.gatewayReference)}`);
  for (const t of txs) {
    say(`  payment id=${short(t.id)} gateway=${code(t.gateway)} status=${code(t.status)} amount=${t.amount ?? '-'} ${code(t.currency)} created=${t.createdAt ?? '-'} updated=${t.updatedAt ?? '-'} gatewayId=${short(t.gatewayTransactionId)}`);
  }
  for (const p of detail.proofs ?? []) {
    say(`  manual proof kind=${code(p.kind)} status=${code(p.status)} method=${code(p.method)} submitted=${p.submittedAt ?? '-'} approvedOrReviewed=${p.reviewedAt ?? '-'} hasFile=${p.hasFile === true}`);
  }
  for (const m of detail.emails ?? []) {
    say(`  email code=${code(m.code)} status=${code(m.status)} created=${m.createdAt ?? '-'} sent=${m.sentAt ?? '-'} failed=${Boolean(m.failureReason)}`);
  }
  for (const a of detail.alerts ?? []) say(`  alert kind=${code(a.kind)} channel=${code(a.channel)} status=${code(a.status)} created=${a.createdAt ?? '-'}`);
  for (const t of detail.timeline ?? []) say(`  timeline ${t.at ?? '-'} ${code(t.action, 80)}`);

  const gateways = [...new Set(txs.map((t) => String(t.gateway ?? '').toLowerCase()).filter(Boolean))];
  if (!gateways.length) gateways.push('whop');
  const ids = new Set(txs.flatMap((t) => [t.gatewayTransactionId, t.id]).filter(Boolean).map(String));
  for (const gateway of gateways) {
    const seen = await webhookEvents(gateway, (x) => ids.has(String(x.gatewayTransactionId)) || endsWith(x.gatewayTransactionId, suffix));
    if (!seen.pages) { problem(`webhook events of ${code(gateway)}: HTTP ${seen.status} (${seen.code})`); continue; }
    say(`  webhook events of ${code(gateway)}: matched=${seen.events.length} scanned-of=${seen.total} complete=${seen.complete}`);
    for (const x of [...seen.events].sort((a, b) => String(a.receivedAt).localeCompare(String(b.receivedAt)))) {
      say(`  event ${x.receivedAt ?? '-'} type=${code(x.eventType)} verification=${code(x.verificationStatus)} processing=${code(x.processingStatus)}`
        + ` normalized=${code(x.normalizedStatus)} attempts=${x.attemptCount ?? 0} processed=${x.processedAt ?? '-'}`);
    }
  }
}

// ───────────────────────── tunable printing (marketing-state and tunables) ─────────────────────────
function shownValue(value) {
  if (value === null || value === undefined || value === '') return '-';
  const text = typeof value === 'string' ? value : JSON.stringify(value);
  if (text.includes('@')) return `[${text.split(/[,;\s]+/).filter(Boolean).length} address-like entries hidden]`;
  if (/[,;\n]/.test(text) && text.length > 60) return `[${text.split(/[,;\n]+/).filter(Boolean).length} entries, ${text.length} characters]`;
  return text.length > 80 ? `${text.slice(0, 77)}...` : text;
}
const hasValue = (v) => v !== null && v !== undefined && v !== '';
const sourceOf = (t) => (hasValue(t.storedValue) ? 'admin' : hasValue(t.deploymentValue) ? 'deployment' : 'default');
// The evidence holds the full non-secret value, except anything that holds an address (a test-account list): that is counted, never kept.
const keep = (v) => (typeof v === 'string' && v.includes('@') ? shownValue(v) : v);
function printTunable(t) {
  say(`  ${code(t.key, 80)} = ${shownValue(t.effectiveValue)} (kind ${code(t.kind)}, source ${sourceOf(t)}, built-in default ${shownValue(t.defaultValue)}, changed ${t.updatedAt ?? '-'})`);
  evidence.tunables.push({
    key: t.key, kind: t.kind, effectiveValue: keep(t.effectiveValue), storedValue: keep(t.storedValue),
    deploymentValue: keep(t.deploymentValue), defaultValue: keep(t.defaultValue), updatedAt: t.updatedAt,
  });
}

// ───────────────────────── 3. marketing-state ─────────────────────────
// Routes: GET /v1/admin/tunables, GET /v1/admin/marketing-analytics/connections, POST /v1/admin/marketing-analytics/reconcile-purchases (mode preview only).
async function marketingState() {
  evidence.tunables = [];
  const all = await read('tunables', '/v1/admin/tunables');
  const items = (all?.items ?? []).filter((t) => String(t.key ?? '').startsWith('marketing.')).sort((a, b) => String(a.key).localeCompare(String(b.key)));
  const refused = items.filter((t) => SECRET_NAME.test(String(t.key))).length;
  say(`marketing.* tunables: ${items.length} (${refused} refused by name)`);
  for (const t of items) if (!SECRET_NAME.test(String(t.key))) printTunable(t);

  const c = await read('integration connections', '/v1/admin/marketing-analytics/connections');
  if (c) {
    const present = (v) => String(v ?? '').trim().length > 0;
    say(`integrations: ga4MeasurementIdSet=${present(c.ga4MeasurementId)} metaPixelIdSet=${present(c.metaPixelId)} tiktokPixelIdSet=${present(c.tiktokPixelId)}`
      + ` metaServerEnabled=${c.metaServerEnabled === true} ga4ServerEnabled=${c.ga4ServerEnabled === true} tiktokServerEnabled=${c.tiktokServerEnabled === true}`
      + ` metaTestEventCodeSet=${present(c.metaTestEventCode)} tiktokTestEventCodeSet=${present(c.tiktokTestEventCode)}`
      + ` testAccountEntries=${String(c.testAccounts ?? '').split(/[,;\s]+/).filter(Boolean).length}`);
    for (const s of c.secrets ?? []) say(`  credential ${code(s.name)}: configured=${s.configured === true} updated=${s.updatedAt ?? '-'}`);
    say(`  outbox: ${(c.outbox ?? []).map((o) => `${code(o.status)}:${o.count}`).join(', ') || 'none'}`);
    evidence.connections = { ...c, testAccounts: undefined, secrets: (c.secrets ?? []).map((s) => ({ name: s.name, configured: s.configured, updatedAt: s.updatedAt })) };
  }

  // Contract K2: counts only. The body is fixed here: preview mode, no apply, no confirmation.
  const body = { mode: 'preview', fromUtc: null, toUtc: null, maxOrders: null, confirmApply: false };
  try {
    printPreview(await call('POST', RECONCILE, body));
  } catch (error) {
    if (error.status === 404 || error.status === 405) problem(`reconcile-purchases is not deployed yet (HTTP ${error.status}); there are no purchase counts to report`);
    else problem(`reconcile-purchases preview: ${describe(error)}`);
  }
}

function printPreview(r) {
  const counts = {};
  for (const [k, v] of Object.entries(r ?? {})) if (typeof v === 'number' || typeof v === 'boolean') counts[code(k)] = v;
  const rows = Array.isArray(r?.unrecoverable) ? r.unrecoverable : [];
  if (Array.isArray(r?.unrecoverable)) counts.unrecoverable = rows.length;
  const reasons = {};
  for (const [k, v] of Object.entries(r?.reasonCounts ?? {})) if (typeof v === 'number') reasons[code(k, 60)] = v;
  say(`purchase reconcile PREVIEW: ${Object.entries(counts).map(([k, v]) => `${k}=${v}`).join(' ') || 'no counts returned'}`);
  say(`  reasonCounts: ${show(reasons)}`);
  const clean = rows.map((u) => ({ orderKey: String(u?.orderKey ?? ''), reason: code(u?.reason, 120), paidAtUtc: String(u?.paidAtUtc ?? '-').slice(0, 40) }));
  for (const u of clean.slice(0, 50)) say(`  unrecoverable order=${short(u.orderKey)} reason=${u.reason.slice(0, 60)} paid=${u.paidAtUtc}`);
  if (clean.length > 50) say(`  ... ${clean.length - 50} more unrecoverable row(s) are in the evidence file`);
  evidence.preview = { counts, reasons, unrecoverable: clean };
}

// ───────────────────────── 4. tunables ─────────────────────────
// Route: GET /v1/admin/tunables.
async function tunablePhase() {
  const wanted = (process.env.QA_TUNABLE_KEYS || '').split(',').map((s) => s.trim()).filter(Boolean).slice(0, 100);
  if (!wanted.length) { problem('tunable_keys is empty'); return; }
  evidence.tunables = [];
  const all = await read('tunables', '/v1/admin/tunables');
  const byKey = new Map((all?.items ?? []).map((t) => [String(t.key ?? '').toLowerCase(), t]));
  for (const key of wanted) {
    if (SECRET_NAME.test(key)) { say('  refused: a key containing secret, key, token or password is never read'); continue; }
    const t = byKey.get(key.toLowerCase());
    if (!t) { say(`  ${code(key, 80)}: no such tunable`); continue; }
    printTunable(t);
  }
}

// ───────────────────────── 5. writing-export ─────────────────────────
// Routes (all GET): /v1/admin/writing/model-answers/register, {AICC}/writing/assets, {AICC}/versions/{id}, {AICC}/versions/{id}/reviews,
// {AICC}/writing/versions/{id}/publish-plan | analysis | website-json, /v1/admin/writing/tasks/{id}, .../model-answer, .../model-answer/editorial,
// /v1/media/{id}/content (the case-note PDF, hashed here and never stored).
async function writingExport() {
  say('NOTE the stored case-note sentences of a learner task have no admin read route (the publish plan gives their count only): the Command Centre version case notes are exported instead');
  say('NOTE the candidate copy of the case-note PDF needs a learner session and is not read: the SHA-256 below is of the admin-session download, beside the hash stored in the register');
  const register = await read('model answer register', '/v1/admin/writing/model-answers/register');
  const regRows = register?.rows ?? [];
  const list = await read('Writing Factory assets', `${AICC}/writing/assets?take=200`);
  const assets = list?.items ?? [];
  const byAsset = new Map(assets.map((a) => [String(a.id), a]));
  const chosen = new Map();
  for (const a of assets) if (a.publishedVersionId) chosen.set(String(a.id), { group: 'factory-published', assetId: String(a.id), versionId: String(a.publishedVersionId) });
  for (const [label, versionId] of PHARMACY) {
    const detail = await read(`pharmacy ${label} version`, `${AICC}/versions/${versionId}`);
    const assetId = detail?.version?.assetId ?? null;
    if (!assetId) { problem(`pharmacy ${label}: the version could not be resolved to its asset`); continue; }
    chosen.set(String(assetId), { group: `pharmacy-${label}`, assetId: String(assetId), versionId: String(byAsset.get(String(assetId))?.publishedVersionId ?? versionId) });
  }
  const picks = [...chosen.values()].slice(0, 40);
  const factory = picks.filter((p) => p.group === 'factory-published').length;
  say(`assets listed=${assets.length} withPublishedVersion=${assets.filter((a) => a.publishedVersionId).length}; selected factory=${factory} pharmacy=${picks.length - factory} (the brief expects 9 and 2)`);
  evidence.register = register ? { generatedAt: register.generatedAt, validatorVersion: register.validatorVersion, editorialVersion: register.editorialVersion, total: register.total, byState: register.byState } : null;
  evidence.items = [];
  for (const [i, pick] of picks.entries()) {
    await exportOne(i + 1, picks.length, pick, regRows);
    await sleep(400);
  }
  say(`exported ${picks.length} item(s); every text is in the encrypted evidence file only`);
}

async function exportOne(n, total, pick, regRows) {
  const item = { group: pick.group, assetId: pick.assetId, versionId: pick.versionId, errors: [] };
  evidence.items.push(item);
  const WR = `${AICC}/writing/versions/${pick.versionId}`;
  const part = async (name, path) => {
    const r = await attempt(path);
    if (!r.data) item.errors.push(`${name}: HTTP ${r.status} ${r.code}`);
    return r.data;
  };
  const detail = await part('version', `${AICC}/versions/${pick.versionId}`);
  const reviews = await part('reviews', `${AICC}/versions/${pick.versionId}/reviews`);
  const plan = await part('publish plan', `${WR}/publish-plan`);
  const analysis = await part('validator analysis', `${WR}/analysis`);
  const website = await part('website data', `${WR}/website-json`);
  const scenarioId = plan?.scenarioId ?? null;
  let task = null;
  let answer = null;
  let editorial = null;
  if (scenarioId) {
    task = await part('task', `/v1/admin/writing/tasks/${scenarioId}`);
    answer = await part('served model answer', `/v1/admin/writing/tasks/${scenarioId}/model-answer`);
    editorial = await part('editorial sign-off', `/v1/admin/writing/tasks/${scenarioId}/model-answer/editorial`);
  } else {
    item.errors.push('task: this version has no learner task');
  }
  const reg = regRows.find((r) => same(r.scenarioId, scenarioId)) ?? null;
  let pdf = null;
  const pdfId = task?.stimulusPdfMediaAssetId ?? null;
  if (pdfId) {
    try {
      const bytes = await call('GET', `/v1/media/${pdfId}/content`, undefined, { bytes: true });
      pdf = { mediaAssetId: pdfId, bytes: bytes.length, pages: rawPageCount(bytes), startsPdf: bytes.subarray(0, 4).toString('latin1') === '%PDF', sha256: sha(bytes), registerSourcePdfSha256: reg?.sourcePdfSha256 ?? null };
    } catch (error) {
      item.errors.push(`case-note PDF: HTTP ${error.status ?? 0} ${error.code ?? 'error'}`);
    }
  } else if (scenarioId) {
    item.errors.push('case-note PDF: the task has no Stimulus PDF');
  }
  Object.assign(item, {
    version: detail, reviews, plan, analysis: analysis ? { ...analysis, contentJson: undefined } : null, websiteData: website,
    task, modelAnswer: answer, editorial, registerRow: reg, pdf,
  });

  const text = answer?.modelAnswerText ?? '';
  const runs = reviews?.runs ?? [];
  const findings = reviews?.findings ?? [];
  const open = findings.filter((f) => f.status === 'open');
  say(`item ${n}/${total} ${pick.group}: asset=${short(pick.assetId)} version=${short(pick.versionId)} v${detail?.version?.versionNumber ?? '?'} status=${code(detail?.version?.status)} hashVerified=${detail?.hashVerified ?? 'n/a'}`);
  say(`  task=${short(scenarioId)} taskStatus=${code(plan?.taskStatus)} profession=${code(plan?.profession)} letterType=${code(plan?.letterType)}`
    + ` noteLines factory=${plan?.factoryNoteLines ?? '-'} task=${plan?.taskNoteLines ?? '-'} signOff=${code(plan?.signOff?.state)}`);
  say(`  modelAnswer status=${code(answer?.status)} candidateVisible=${answer?.isCandidateVisible ?? '-'} verification=${code(answer?.verificationStatus)} validator=${code(answer?.validatorVersion)}`
    + ` bodyWords=${answer?.bodyWordCount ?? '-'} allWordsComputed=${words(text)} textSha256Computed=${text ? sha(text).slice(0, 16) : '-'}`);
  say(`  register state=${code(reg?.state)} openFlags=${reg?.openFlags ?? '-'} answerSha256=${hex(reg?.answerSha256)} servedSha256=${hex(reg?.servedSha256)} sourcePdfSha256=${hex(reg?.sourcePdfSha256)}`);
  say(`  caseNotePdf=${pdf ? `${short(pdf.mediaAssetId)} bytes=${pdf.bytes} pages=${pdf.pages} sha256Computed=${pdf.sha256.slice(0, 16)} equalsRegisterSourceHash=${reg?.sourcePdfSha256 ? pdf.sha256 === String(reg.sourcePdfSha256).toLowerCase() : 'n/a'}` : 'not read'}`);
  say(`  review runs=${runs.length} [${runs.map((r) => `${code(r.profile)}:${code(r.status)}/${code(r.result)}`).join(', ') || 'none'}] findings open=${open.length} total=${findings.length}`
    + ` openBySeverity={${show(tally(open, (f) => f.severity))}} codeValidatorIssues={${show(analysis?.issueCounts ?? {})}}`);
  if (item.errors.length) say(`  unavailable: ${item.errors.map((e) => redact(e)).join('; ')}`);
  if (item.errors.some((e) => !e.startsWith('editorial sign-off'))) problems += 1;
}

// ───────────────────────── run ─────────────────────────
function save() {
  const key = randomBytes(32);
  const iv = randomBytes(12);
  const cipher = createCipheriv('aes-256-gcm', key, iv);
  const data = Buffer.concat([cipher.update(JSON.stringify(evidence), 'utf8'), cipher.final()]);
  const wrapped = publicEncrypt({ key: publicKey, padding: constants.RSA_PKCS1_OAEP_PADDING, oaepHash: 'sha256' }, key);
  writeFileSync('closeout-reads-evidence.enc.json', JSON.stringify({ key: wrapped.toString('base64'), iv: iv.toString('base64'), tag: cipher.getAuthTag().toString('base64'), data: data.toString('base64') }));
  say(`evidence file written (${data.length} encrypted bytes)`);
}

const PHASES = { 'whop-state': whopState, 'order-trace': orderTrace, 'marketing-state': marketingState, tunables: tunablePhase, 'writing-export': writingExport };
const run = PHASES[PHASE];
if (!run) { say(`unknown phase "${code(PHASE)}": use one of ${Object.keys(PHASES).join(', ')}`); process.exit(2); }
say(`closeout-reads phase ${PHASE} (read only), run ${evidence.run}`);
try {
  await run();
} catch (error) {
  problem(`${PHASE} stopped: ${describe(error)}`);
}
save();
say(`problems=${problems}`);
process.exitCode = problems ? 1 : 0;
