// Remote-only thin-client bootstrap. Probes the live web app and navigates to
// it; if the network is down, shows an offline/retry screen instead of a blank
// window. The remote URL is injected by the Rust shell as globalThis.__OET_REMOTE__
// (see src-tauri/src/lib.rs::bridge_script).
(() => {
  'use strict';

  const REMOTE = (globalThis.__OET_REMOTE__ || 'https://app.oetwithdrhesham.co.uk').replace(/\/+$/, '');
  const PROBE_URL = REMOTE + '/api/health';
  // Generous per-attempt timeout plus retries: a cold WebView2 start, slow DNS,
  // a proxy or HTTPS-scanning antivirus can make the first request slow, and a
  // single 8 s attempt turned that into a false "offline" screen.
  const PROBE_TIMEOUT_MS = 15000;
  const RETRY_DELAYS_MS = [0, 1500, 4000];

  const loading = document.getElementById('loading');
  const offline = document.getElementById('offline');
  const status = document.getElementById('status');
  const detail = document.getElementById('offline-detail');
  const retry = document.getElementById('retry');
  const unsupported = document.getElementById('unsupported');
  const unsupportedDetail = document.getElementById('unsupported-detail');
  const recheck = document.getElementById('recheck');
  const continueAnyway = document.getElementById('continue-anyway');
  const openAnyway = document.getElementById('open-anyway');
  const copyDiagnostics = document.getElementById('copy-diagnostics');

  let probing = false;
  let lastDiagnostics = '';
  let offlineShown = false;

  // Desktop 0.8.0: the splash is its own small window and the app loads hidden
  // in the main window. Tell the shell what happened instead of navigating here.
  function tellShell(reason) {
    const t = window.__TAURI_INTERNALS__;
    if (t && typeof t.invoke === 'function') {
      return t.invoke('splash_continue', { reason: reason }).catch(function () {});
    }
    return Promise.resolve();
  }

  const version = document.getElementById('app-version');
  if (version && globalThis.__OET_VERSION__) version.textContent = 'Version ' + globalThis.__OET_VERSION__;
  document.querySelectorAll('[data-quit]').forEach(function (btn) {
    btn.addEventListener('click', function () { tellShell('quit'); });
  });

  function showLoading(message) {
    if (status) status.textContent = message || 'Connecting…';
    if (loading) loading.hidden = false;
    if (offline) offline.hidden = true;
    if (unsupported) unsupported.hidden = true;
  }

  function showOffline(reason) {
    offlineShown = true;
    tellShell('offline');
    if (loading) loading.hidden = true;
    if (offline) offline.hidden = false;
    if (unsupported) unsupported.hidden = true;
    if (detail) detail.textContent = reason || '';
    if (retry) retry.disabled = false;
  }

  function showUnsupported(reason) {
    tellShell('offline');
    if (loading) loading.hidden = true;
    if (offline) offline.hidden = true;
    if (unsupported) unsupported.hidden = false;
    if (unsupportedDetail) unsupportedDetail.textContent = reason || '';
  }

  // A stylesheet-presence check cannot detect @property: engines that lack
  // support drop the unknown at-rule silently, so a successful parse proves
  // nothing. The only reliable signal is that a registered typed custom
  // property actually resolves its initial-value through var().
  function supportsAtProperty() {
    let styleEl = null;
    let probeEl = null;

    try {
      styleEl = document.createElement('style');
      styleEl.textContent =
        '@property --oet-probe { syntax: "<color>"; inherits: false; initial-value: rgb(1, 2, 3); }'
        + ' .oet-at-property-probe { color: var(--oet-probe); }';
      document.head.appendChild(styleEl);

      probeEl = document.createElement('div');
      probeEl.className = 'oet-at-property-probe';
      document.body.appendChild(probeEl);

      return getComputedStyle(probeEl).color === 'rgb(1, 2, 3)';
    } catch (err) {
      return false;
    } finally {
      if (probeEl && probeEl.parentNode) probeEl.parentNode.removeChild(probeEl);
      if (styleEl && styleEl.parentNode) styleEl.parentNode.removeChild(styleEl);
    }
  }

  // The remote content is a Next.js 16 + Tailwind v4 build, which requires
  // Safari 16.4+. macOS ships that engine with Safari rather than with the OS
  // version, so a supported macOS release can still be too old. Detect it and
  // explain the fix instead of navigating into a half-rendered UI. This is a
  // macOS/WebKit-only concern — Windows renders through WebView2 (Chromium),
  // which isn't tied to the OS version and always has these features — so the
  // gate must not run there (see bridge_script() in src-tauri/src/lib.rs for
  // the __OET_DESKTOP__.platform injection). Plain ES2017 on purpose: the
  // probe runs before any modern content is loaded, so it must not throw on
  // the very engines it is meant to catch.
  function detectUnsupportedEngine() {
    const platform = globalThis.__OET_DESKTOP__ && globalThis.__OET_DESKTOP__.platform;
    if (platform !== 'darwin') return null;

    const missing = [];

    try {
      if (typeof CSS === 'undefined' || typeof CSS.supports !== 'function') {
        return 'This WebKit build does not support CSS feature detection.';
      }
      if (!CSS.supports('color', 'oklch(0 0 0)')) missing.push('wide-gamut colours');
      if (!CSS.supports('color', 'color-mix(in oklab, red, blue)')) missing.push('colour mixing');
      if (!supportsAtProperty()) missing.push('typed CSS custom properties');
      if (typeof globalThis.crypto === 'undefined' || typeof globalThis.crypto.randomUUID !== 'function') {
        missing.push('secure random identifiers');
      }
      if (typeof globalThis.structuredClone !== 'function') missing.push('structured cloning');
      if (typeof [].at !== 'function') missing.push('array helpers');
    } catch (err) {
      return 'Engine feature detection could not run.';
    }

    if (missing.length === 0) return null;
    return 'Missing support for: ' + missing.join(', ') + '.';
  }

  async function probe() {
    if (probing) return;
    probing = true;
    if (retry) retry.disabled = true;
    showLoading('Connecting…');

    // navigator.onLine is only a hint (it can be false behind some VPNs and
    // virtual adapters), so it never skips the real request.
    const started = Date.now();
    const failures = [];
    for (let i = 0; i < RETRY_DELAYS_MS.length; i += 1) {
      if (RETRY_DELAYS_MS[i]) {
        showLoading('Still connecting… (attempt ' + (i + 1) + ' of ' + RETRY_DELAYS_MS.length + ')');
        await new Promise((resolve) => setTimeout(resolve, RETRY_DELAYS_MS[i]));
      }
      const controller = new AbortController();
      const timer = setTimeout(() => controller.abort(), PROBE_TIMEOUT_MS);
      const attemptStart = Date.now();
      try {
        // no-cors: a reachable server resolves (opaque response); only a real
        // network failure rejects — exactly the reachability signal we need.
        await fetch(PROBE_URL, { method: 'GET', cache: 'no-store', mode: 'no-cors', signal: controller.signal });
        clearTimeout(timer);
        showLoading('Loading your dashboard…');
        probing = false;
        tellShell(offlineShown ? 'retry' : 'reachable');
        return;
      } catch (err) {
        clearTimeout(timer);
        const kind = err && err.name === 'AbortError' ? 'timeout' : (err && (err.name + ': ' + err.message)) || 'unknown';
        failures.push('attempt ' + (i + 1) + ': ' + kind + ' after ' + (Date.now() - attemptStart) + ' ms');
      }
    }

    probing = false;
    lastDiagnostics = [
      'OET with Dr. Hesham desktop startup check',
      'time: ' + new Date().toISOString(),
      'target: ' + PROBE_URL,
      'platform: ' + ((globalThis.__OET_DESKTOP__ && globalThis.__OET_DESKTOP__.platform) || 'unknown')
        + ', tauri ' + ((globalThis.__OET_DESKTOP__ && globalThis.__OET_DESKTOP__.tauri) || 'unknown'),
      'navigator.onLine: ' + (typeof navigator !== 'undefined' ? navigator.onLine : 'n/a'),
      'user agent: ' + (typeof navigator !== 'undefined' ? navigator.userAgent : 'n/a'),
      'total: ' + (Date.now() - started) + ' ms',
    ].concat(failures).join('\n');
    const timedOut = failures.every((f) => f.indexOf('timeout') !== -1);
    showOffline(timedOut ? 'The server took too long to respond.' : 'Could not reach the OET with Dr. Hesham servers.');
  }

  async function copyText(text) {
    try {
      await navigator.clipboard.writeText(text);
      return true;
    } catch (err) {
      // Fallback for WebViews without the async clipboard API.
      const area = document.createElement('textarea');
      area.value = text;
      document.body.appendChild(area);
      area.select();
      const ok = document.execCommand('copy');
      document.body.removeChild(area);
      return ok;
    }
  }

  function run() {
    const reason = detectUnsupportedEngine();
    if (reason) {
      showUnsupported(reason);
      return;
    }
    probe();
  }

  if (retry) retry.addEventListener('click', probe);
  // Direct-navigation fallback: the probe can fail (proxy, firewall rule on
  // /api/health) while the app itself loads fine.
  if (openAnyway) {
    openAnyway.addEventListener('click', () => {
      showLoading('Loading your dashboard…');
      tellShell('open-anyway');
    });
  }
  if (copyDiagnostics) {
    copyDiagnostics.addEventListener('click', async () => {
      const ok = await copyText(lastDiagnostics);
      if (detail) detail.textContent = ok ? 'Details copied. Paste them into your message to support.' : lastDiagnostics;
    });
  }
  if (recheck) recheck.addEventListener('click', run);
  if (continueAnyway) {
    // Explicit override: a misdetected engine must never permanently block the
    // app. Degraded rendering is the user's informed choice at this point.
    continueAnyway.addEventListener('click', () => {
      if (unsupported) unsupported.hidden = true;
      probe();
    });
  }
  // Auto-retry when the OS reports the network is back.
  window.addEventListener('online', () => { if (offline && !offline.hidden) probe(); });

  run();
})();
