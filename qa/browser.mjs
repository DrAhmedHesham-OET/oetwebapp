import { chromium } from 'playwright-core';
import { createInterface } from 'node:readline';
import { readFile } from 'node:fs/promises';

const app = 'https://app.oetwithdrhesham.co.uk';
const api = 'https://api.oetwithdrhesham.co.uk';
const incoming = createInterface({ input: process.stdin, terminal: false });
const lines = incoming[Symbol.asyncIterator]();
const send = data => process.stdout.write(JSON.stringify(data) + '\n');
const receive = async () => JSON.parse((await lines.next()).value);
const { mobile } = await receive();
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

async function login(name) {
  await context?.close();
  const narrow = view === 'Mobile';
  context = await browser.newContext({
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
  role = name;
  await page.goto(app + '/sign-in', { waitUntil: 'domcontentloaded', timeout: 30000 });
  if (name === 'guest') return;
  if (!Object.hasOwn(emails, name)) throw Error('role unavailable');
  await page.locator('input[name=email]').fill(emails[name]);
  await page.locator('input[name=password]').fill(password);
  await page.locator('form:has(input[name=password]) button[type=submit]').click();
  await page.waitForURL(u => u.pathname !== '/sign-in', { timeout: 20000 });
  await delay(1000);
  if (/device|challenge|verify/.test(new URL(page.url()).pathname)) {
    const code = (await readFile('/run/mailbox/code', 'utf8')).trim();
    await page.locator('input[autocomplete=one-time-code],input[inputmode=numeric]').first().fill(code);
    await page.locator('button[type=submit]').first().click();
    await delay(1000);
  }
  if (/^\/(sign-in|auth\/|verify-|device-)/.test(new URL(page.url()).pathname)) throw Error('fixture sign-in incomplete');
}

async function observe() {
  await delay(650);
  if (new URL(page.url()).origin !== app) throw Error('outside private app');
  const screen = await page.evaluate(() => {
    document.querySelectorAll('[data-qa-ref]').forEach(el => el.removeAttribute('data-qa-ref'));
    const controls = [];
    for (const el of document.querySelectorAll('a,button,input,textarea,select,[role=button],[role=tab],[contenteditable=true],[role=checkbox],[role=radio]')) {
      if (!el.getClientRects().length && el.type !== 'file') continue;
      if (el.disabled || el.type === 'hidden' || el.type === 'password') continue;
      const n = controls.length + 1;
      el.setAttribute('data-qa-ref', String(n));
      const label = el.getAttribute('aria-label') || el.labels?.[0]?.innerText || el.innerText || el.placeholder || el.name || el.getAttribute('title');
      controls.push([n, el.type || el.getAttribute('role') || el.localName, label?.trim().slice(0, 95),
        el.options ? Array.from(el.options).slice(0, 20).map(o => [o.value, o.text]) : undefined]);
      if (n === 120) break;
    }
    return { path: location.pathname, text: document.body.innerText, controls, overflow: document.documentElement.scrollWidth > innerWidth + 2 };
  });
  return { role, view, path: clean(screen.path), visible: clean(screen.text, 11000),
    controls: clean(JSON.stringify(screen.controls), 11000), horizontalOverflow: screen.overflow };
}

async function capture() {
  return (await page.screenshot({ type: 'jpeg', quality: 65, timeout: 5000,
    mask: [page.locator('input[type=password],input[autocomplete=one-time-code]')] })).toString('base64');
}

async function exercise() {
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
        case 'role': await login(value); break;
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
          if (!quote || !current.visible.includes(quote) || !a.expected || !a.actual || !['passed','failed'].includes(value)) {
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
    } catch {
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
} catch {
  outcome = 'blocked';
  reason = 'The private browser, fixture session or requested page was unavailable.';
} finally {
  if (outcome === 'blocked' && page) image = await capture().catch(() => undefined);
  await browser.close();
  send({ outcome, detail: reason, checks, image });
  incoming.close();
  process.stdin.unref();
}
