// API sign-in for the owner's stored TEST accounts (owner request 28 Nov 2026: "API based login for all testing").
// Credentials come only from the environment (GitHub Actions secrets in a manual-dispatch workflow); they are never
// printed. Reuse from any owner-ordered check:  const learner = await signIn('CI');
export const API = process.env.OET_API_BASE || 'https://api.oetwithdrhesham.co.uk';

/** Account name -> environment prefix. A stored device id is sent when the account has one. */
export const ACCOUNTS = {
  ADMIN: 'OET_ADMIN',
  CI: 'OET_CI_LEARNER',
  LISTENING: 'LISTENING_TEST_LEARNER',
  SPEAKING: 'QA_SPEAKING_LEARNER',
  WRITING: 'WRITING_REV8_QA',
  PAPER: 'PAPER_QA_LEARNER', // Medicine, Paper-enabled, 4 Writing credits (created by aicc-acceptance-7dec phase paper-qa-account)
};

export const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

export const configured = (name) =>
  Boolean(process.env[`${ACCOUNTS[name]}_EMAIL`] && process.env[`${ACCOUNTS[name]}_PASSWORD`]);

/** Sign in and return `call(method, path, body)` bound to that session; retries rate limits. */
export async function signIn(name) {
  const prefix = ACCOUNTS[name];
  const deviceId = process.env[`${prefix}_DEVICE_ID`];
  const headers = { 'Content-Type': 'application/json', 'X-OET-Client-Platform': 'web' };
  if (deviceId) headers['X-OET-Device-Id'] = deviceId;
  const response = await fetch(`${API}/v1/auth/sign-in`, {
    method: 'POST',
    headers,
    body: JSON.stringify({
      email: process.env[`${prefix}_EMAIL`],
      password: process.env[`${prefix}_PASSWORD`],
      rememberMe: false,
    }),
  });
  const body = await response.json().catch(() => null);
  // Only the status and error code: the body of a sign-in answer can name the account.
  if (!response.ok || !body?.accessToken) {
    throw new Error(`sign-in HTTP ${response.status} ${body?.code ?? ''}`.trim());
  }
  headers.Authorization = `Bearer ${body.accessToken}`;

  return async function call(method, path, payload, attempt = 0) {
    const result = await fetch(`${API}${path}`, {
      method,
      headers,
      body: payload === undefined ? undefined : JSON.stringify(payload),
    });
    if (result.status === 429 && attempt < 8) {
      await sleep(15_000);
      return call(method, path, payload, attempt + 1);
    }
    const text = await result.text();
    let json = null;
    try {
      json = text ? JSON.parse(text) : null;
    } catch {
      // Audio and other non-JSON answers: the status is what matters.
    }
    return { ok: result.ok, status: result.status, json };
  };
}
