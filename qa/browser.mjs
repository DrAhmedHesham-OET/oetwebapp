import { chromium } from 'playwright-core';
import { createInterface } from 'node:readline';
import { readFile, stat } from 'node:fs/promises';

const app = 'https://app.oetwithdrhesham.co.uk';
const api = 'https://api.oetwithdrhesham.co.uk';
const incoming = createInterface({ input: process.stdin, terminal: false });
const lines = incoming[Symbol.asyncIterator]();
const send = data => process.stdout.write(JSON.stringify(data) + '\n');
const receive = async () => JSON.parse((await lines.next()).value);
const { mobile, sha } = await receive();
const password = (await readFile('/run/fixtures/password', 'utf8')).trim();
const secret = /\b(?:eyJ[\w.-]{20,}|[\da-f]{40,}|\d{6})\b/gi;
const clean = (s, limit = 400) => String(s ?? '').replaceAll(password, '[private]').replace(secret, '[private]').slice(0, limit);
const checks = [];
const browser = await chromium.launch({ headless: true, args: ['--disable-background-networking', '--disable-dev-shm-usage'] });
const emails = { learner: 'learner@oet-prep.dev', admin: 'admin@oet-prep.dev', tutor: 'expert@oet-prep.dev' };
let page, context, role, view, image;
let outcome = 'blocked';
let reason = 'Browser check incomplete';
const delay = ms => new Promise(resolve => setTimeout(resolve, ms));
const sessions = new Map();
const mailboxTime = () => stat('/run/mailbox/code').then(file => file.mtimeMs).catch(() => 0);
class LoginUnavailable extends Error {}

async function login(name) {
  if (name !== 'guest' && !Object.hasOwn(emails, name)) throw new LoginUnavailable();
  if (context) {
    if (role && role !== 'guest') sessions.set(role, await context.storageState());
    await context.close();
  }
  role = null;
  const narrow = view === 'Mobile';
  context = await browser.newContext({
    storageState: sessions.get(name),
    viewport: narrow ? { width: 390, height: 844 } : { width: 1280, height: 800 },
    hasTouch: narrow, isMobile: narrow, ignoreHTTPSErrors: true, serviceWorkers: 'block',
    acceptDownloads: false, permissions: ['microphone'],
  });
  await context.route('**/*', route => {
    const url = new URL(route.request().url());
    return [app, api].includes(url.origin) && !url.username && !url.password ? route.continue() : route.abort();
  });
  page = await context.newPage();
  page.setDefaultTimeout(10000);
  const authenticated = async response => {
    const body = await response.json().catch(() => ({}));
    const expected = name === 'tutor' ? 'expert' : name;
    return response.ok() && body.currentUser?.role === expected && body.currentUser?.email === emails[name];
  };
  if (sessions.has(name)) {
    await page.goto(app + (name === 'admin' ? '/admin' : name === 'tutor' ? '/expert' : '/dashboard'), { waitUntil: 'domcontentloaded' });
    const restored = await page.waitForResponse(r => r.url().endsWith('/v1/auth/refresh'), { timeout: 3500 }).catch(() => null);
    if (restored && await authenticated(restored)) { role = name; return; }
    await context.clearCookies();
    await page.evaluate(() => { localStorage.clear(); sessionStorage.clear(); });
  }
  await page.goto(app + '/sign-in', { waitUntil: 'domcontentloaded', timeout: 30000 });
  if (name === 'guest') { role = name; return; }
  const previous = await mailboxTime();
  await page.waitForLoadState('load');
  await page.locator('input[name=email]').fill(emails[name]);
  await page.locator('input[name=password]').fill(password);
  if (!await page.locator('#remember').isChecked()) await page.locator('#remember').check();
  const submit = async path => (await Promise.all([
    page.waitForResponse(r => r.url().endsWith('/v1/auth/' + path) && r.request().method() === 'POST', { timeout: 25000 }),
    page.locator('button[type=submit]:visible').last().click(),
  ]))[0];
  let response = await submit('sign-in');
  if (!response.ok()) {
    await page.waitForURL(u => u.pathname === '/device/verify', { timeout: 12000 });
    const replacement = page.locator('input[name=replacementDevice]').first();
    for (let i = 0; i < 40 && await mailboxTime() <= previous; i++) {
      if (await replacement.isVisible() && !await replacement.isChecked()) await replacement.check();
      await delay(500);
    }
    if (await mailboxTime() <= previous) throw new LoginUnavailable();
    const code = (await readFile('/run/mailbox/code', 'utf8')).trim();
    const digits = page.locator('input[autocomplete=one-time-code]');
    await digits.first().waitFor();
    for (const [i, digit] of [...code].entries()) await digits.nth(i).fill(digit);
    response = await submit('device/verify');
  }
  if (!await authenticated(response)) throw new LoginUnavailable();
  await page.waitForURL(u => !/^\/(sign-in|device|mfa|verify-|auth)/.test(u.pathname));
  role = name;
}

async function observe() {
  await delay(650);
  if (new URL(page.url()).origin !== app) throw Error('outside private app');
  const screen = await page.evaluate(() => {
    document.querySelectorAll('[data-qa-ref]').forEach(el => el.removeAttribute('data-qa-ref'));
    const controls = [];
    const states = [];
    for (const el of document.querySelectorAll('a,button,input,textarea,select,[role=button],[role=tab],[contenteditable=true],[role=checkbox],[role=radio]')) {
      if (!el.getClientRects().length && el.type !== 'file') continue;
      if (el.disabled || el.type === 'hidden' || el.type === 'password') continue;
      const n = controls.length + 1;
      el.setAttribute('data-qa-ref', String(n));
      const label = el.getAttribute('aria-label') || el.labels?.[0]?.innerText || el.innerText || el.placeholder || el.name || el.getAttribute('title');
      if (['radio','checkbox'].includes(el.type) || el.hasAttribute('aria-checked'))
        states.push(n + ' checked=' + (el.getAttribute('aria-checked') ?? el.checked));
      else if (el.matches('select,textarea,input[type=text],input:not([type]),input[type=number]') && el.autocomplete !== 'one-time-code')
        states.push(n + ' value=' + String(el.value).slice(0, 100));
      controls.push([n, el.type || el.getAttribute('role') || el.localName, label?.trim().slice(0, 95),
        el.options ? Array.from(el.options).slice(0, 20).map(o => [o.value, o.text]) : undefined]);
      if (n === 120) break;
    }
    return { path: location.pathname, text: document.body.innerText, controls, states, overflow: document.documentElement.scrollWidth > innerWidth + 2 };
  });
  return { role, view, path: clean(screen.path), visible: clean(screen.text, 11000),
    controls: clean(JSON.stringify(screen.controls), 11000), controlState: screen.states.map(s => clean(s, 120)), horizontalOverflow: screen.overflow };
}

async function capture() {
  return (await page.screenshot({ type: 'jpeg', quality: 65, timeout: 5000,
    mask: [page.locator('input[type=password],input[autocomplete=one-time-code]')] })).toString('base64');
}

async function purchaseCheck() {
  await login('learner');
  const eventId = 'qa-shared-' + crypto.randomUUID();
  await context.addCookies([{ name: 'oet_cookie_consent', url: app,
    value: encodeURIComponent(JSON.stringify({ marketing: true, analytics: false, ts: Date.now() })) }]);
  let eligible = true;
  await page.route('**/v1/**', async route => {
    const url = new URL(route.request().url());
    if (![app, api].includes(url.origin)) return route.abort();
    const respond = json => route.fulfill({ json, headers: {
      'access-control-allow-origin': app, 'access-control-allow-credentials': 'true',
      'access-control-allow-headers': route.request().headers()['access-control-request-headers'] || 'authorization',
    } });
    if (url.pathname.endsWith('/public/marketing-config')) return respond({ tiktokPixelId: 'QATEST123' });
    if (url.pathname.endsWith('/billing/payment-status')) {
      await page.waitForFunction(() => window.ttq?.track != null, null, {timeout: 8000}).catch(() => {});
      return respond({ status: 'completed', quoteId: url.searchParams.get('quoteId') });
    }
    if (url.pathname.endsWith('/marketing/purchase-event')) return respond({
      eligible, eventId, orderKey: 'qa-order', currency: 'GBP', value: 10, itemId: 'qa-item',
    });
    return route.fallback();
  });
  for (eligible of [true, false]) {
    const response = page.waitForResponse(r => r.url().includes('/marketing/purchase-event?') && r.request().method() === 'GET', {timeout: 20000});
    await Promise.all([response, page.goto(app + '/go/thank-you?quoteId=qa-' + eligible, {waitUntil:'domcontentloaded'})]);
    await delay(1200);
    const events = await page.evaluate(() => window.ttq?.filter(e => e[0] === 'track' && e[1] === 'Purchase').map(e => e[3]?.event_id));
    if (!events) return ['blocked', 'Test pixel did not initialize.'];
    const ok = eligible ? events.length === 1 && events[0] === eventId : events.length === 0;
    const quote = JSON.stringify({eligible, simulatedServerId: eventId, browserPurchaseIds: events});
    checks.push({view, step: 'Inspect the isolated TikTok queue', quote, actual: quote,
      expected: eligible ? 'One Purchase with the shared ID' : 'No ineligible Purchase', result: ok ? 'passed' : 'failed'});
    image = await capture();
    if (!ok) return ['failed', 'The browser queue disagrees with the simulated order.'];
  }
  send({snapshot: JSON.stringify({view, role, history: checks, visible: 'Browser queue checks complete. Review the recorded evidence and finish. The server event is simulated.'}),
    detail: view + ' · Reviewing purchase evidence'});
  const reply = await receive();
  if (reply.error) return [reply.retry ? 'queued' : 'blocked', clean(reply.error)];
  const review = JSON.parse(reply.action.trim().replace(/^\x60\x60\x60(?:json)?/i, '').replace(/\x60\x60\x60$/, ''));
  checks.push({view, step: clean(review.reason)});
  if (review.op !== 'finish' || review.value !== 'passed') return ['blocked', 'Model review inconclusive. Inspect the captured queue evidence.'];
  return ['passed', 'Shared event ID and ineligible order verified in the browser with a simulated payment.'];
}

async function exercise() {
  if (sha === '1b22ada83a5a75fad283c3beb1a8f1dff898bc03') return purchaseCheck();
  await login('guest');
  const start = checks.length;
  let errors = 0;
  for (let i = 0; i < 50; i++) {
    const current = await observe();
    send({ snapshot: JSON.stringify({ ...current, history: checks.slice(start).slice(-15) }).slice(0, 49000),
      detail: view + ' · Step ' + (i + 1) + ' · ' + current.path });
    const reply = await receive();
    if (reply.error) return [reply.retry ? 'queued' : 'blocked', clean(reply.error)];
    let a;
    try {
      a = JSON.parse(reply.action.trim().replace(/^\x60\x60\x60(?:json)?/i, '').replace(/\x60\x60\x60$/, '').trim());
      const value = String(a.value ?? '').slice(0, 4000);
      const target = page.locator('[data-qa-ref="' + Number(a.target) + '"]');
      const entry = { view: view + ' · ' + role + ' · ' + current.path, step: clean(a.reason || a.op) };
      switch (a.op) {
        case 'visit': {
          const dest = new URL(value, app);
          if (!value.startsWith('/') || dest.origin !== app || dest.username || dest.password || /^\/api\//i.test(dest.pathname))
            throw Error('unsupported destination');
          await page.goto(dest.href, { waitUntil: 'domcontentloaded' });
          break;
        }
        case 'role': await login(value).catch(() => { throw new LoginUnavailable(); }); break;
        case 'click': await target.click(); break;
        case 'fill': await target.fill(value); break;
        case 'select': await target.selectOption(value); break;
        case 'press':
          if (!['Enter', 'Escape', 'Tab'].includes(value)) throw Error('unsupported key');
          await target.press(value);
          break;
        case 'upload':
          await target.setInputFiles({ name: 'sample.png', mimeType: 'image/png',
            buffer: Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=', 'base64') });
          break;
        case 'wait': await delay(2500); break;
        case 'back': await page.goBack({ waitUntil: 'domcontentloaded' }); break;
        case 'check': {
          const quote = clean(a.quote).trim();
          const observed = Number(a.target) > 0 ? current.controlState.some(s => s.startsWith(a.target + ' ') && s === quote) : current.visible.includes(quote);
          if (!quote || !observed || !a.expected || !a.actual || !['passed','failed'].includes(value)) {
            throw Error('missing visible evidence');
          }
          Object.assign(entry, { expected: clean(a.expected), actual: clean(a.actual), quote, result: value });
          image = await capture();
          checks.push(entry);
          if (value === 'failed') return ['failed', entry.actual];
          continue;
        }
        case 'finish':
          return [value === 'passed' && checks.slice(start).some(c => c.result === 'passed') ? 'passed' : 'blocked', entry.step];
        default: throw Error('unsupported step');
      }
      checks.push(entry);
    } catch (error) {
      if (error instanceof LoginUnavailable) return ['blocked', 'Could not verify the disposable account session.'];
      checks.push({ view, step: 'Could not execute the proposed action or verify its quoted text. Recheck current controls and visible evidence.' });
      if (++errors >= 4) return ['blocked', 'The requested action or evidence was unavailable.'];
    }
  }
  return ['blocked', 'The browser could not finish this scenario.'];
}

try {
  for (view of (mobile ? ['Desktop', 'Mobile'] : ['Desktop'])) {
    [outcome, reason] = await exercise();
    if (outcome !== 'passed') break;
  }
} catch (error) {
  outcome = 'blocked';
  reason = 'Browser step unavailable: ' + clean(error.name) + ' at ' + (role || 'login') + ', checks ' + checks.length;
} finally {
  if (outcome === 'blocked' && page) image = await capture().catch(() => undefined);
  await browser.close();
  send({ outcome, detail: reason, checks, image });
  incoming.close();
  process.stdin.unref();
}
