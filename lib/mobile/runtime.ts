'use client';

import { Capacitor } from '@capacitor/core';

type AppModule = typeof import('@capacitor/app');
type KeyboardModule = typeof import('@capacitor/keyboard');
type NetworkModule = typeof import('@capacitor/network');
type SplashScreenModule = typeof import('@capacitor/splash-screen');
type StatusBarModule = typeof import('@capacitor/status-bar');

let appModulePromise: Promise<AppModule> | null = null;
let keyboardModulePromise: Promise<KeyboardModule> | null = null;
let networkModulePromise: Promise<NetworkModule> | null = null;
let splashScreenModulePromise: Promise<SplashScreenModule> | null = null;
let statusBarModulePromise: Promise<StatusBarModule> | null = null;

function loadAppModule(): Promise<AppModule> {
  appModulePromise ??= import('@capacitor/app');
  return appModulePromise;
}

function loadKeyboardModule(): Promise<KeyboardModule> {
  keyboardModulePromise ??= import('@capacitor/keyboard');
  return keyboardModulePromise;
}

function loadNetworkModule(): Promise<NetworkModule> {
  networkModulePromise ??= import('@capacitor/network');
  return networkModulePromise;
}

function loadSplashScreenModule(): Promise<SplashScreenModule> {
  splashScreenModulePromise ??= import('@capacitor/splash-screen');
  return splashScreenModulePromise;
}

function loadStatusBarModule(): Promise<StatusBarModule> {
  statusBarModulePromise ??= import('@capacitor/status-bar');
  return statusBarModulePromise;
}

/** How long after a back press at the root a second press exits the app. */
const EXIT_CONFIRM_WINDOW_MS = 2000;

export interface MobileRuntimeHandlers {
  onResume?: () => void;
  onPause?: () => void;
  onNetworkChange?: (connected: boolean) => void;
  onBackButton?: () => void;
}
function isBrowser() {
  return typeof window !== 'undefined';
}

function getPreferredColorScheme() {
  if (!isBrowser()) {
    return 'light' as const;
  }

  return window.matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light';
}

/**
 * The scheme the app is actually showing: the in-app theme toggle (next-themes puts `dark` or
 * `light` on <html>) wins over the OS preference, so the status-bar icons match the header
 * behind them even when the learner overrides the system theme.
 */
function isDarkChrome() {
  if (!isBrowser()) {
    return false;
  }

  const root = document.documentElement;
  if (root.classList.contains('dark')) {
    return true;
  }
  if (root.classList.contains('light')) {
    return false;
  }

  return getPreferredColorScheme() === 'dark';
}

/**
 * Marks whether the soft keyboard is covering the viewport. The bottom nav is
 * hidden while this is true, so a missed plugin event would leave the learner
 * with no navigation at all — which is why `setViewportMetrics` re-derives it.
 */
function setKeyboardVisible(visible: boolean) {
  if (!isBrowser()) {
    return;
  }

  document.documentElement.dataset.keyboardVisible = visible ? 'true' : 'false';
}

/**
 * A viewport shortfall this large can only be the soft keyboard. Smaller
 * differences are URL-bar and scroll noise and must not hide the navigation.
 */
const KEYBOARD_VISIBLE_THRESHOLD_PX = 120;

/**
 * The plugin's hide events and the viewport restore both land while the IME is
 * still visually sliding away (~300ms). Revealing the nav at that instant
 * dropped it onto the closing keypad — with adjustResize the WebView has
 * snapped back to full height, so the "docked" nav renders exactly where the
 * keypad still is (device report 14 Sep 2026: tap Check → focus leaves the
 * input → nav flashes mid-screen over the button that was just tapped). Hold
 * the hidden state for this long after the last hide evidence; any show or
 * focus clears the latch immediately so opening is never delayed.
 */
const KEYBOARD_REVEAL_LATCH_MS = 250;
let keyboardHideLatchedAt = 0;

/**
 * Tallest viewport height observed without a keyboard, and the last keyboard
 * state the Capacitor Keyboard plugin reported. Native IME behavior differs by
 * mode and ALL must read as "keyboard open":
 *  - adjustPan (Android default under edge-to-edge): the window pans, NO
 *    viewport metric changes — only the plugin state can see the keyboard.
 *  - native WebView resize (Keyboard plugin resizeOnFullScreen path):
 *    innerHeight and visualViewport.height shrink TOGETHER, so the offset
 *    reads 0 — the baseline-shrinkage comparison catches it.
 *  - overlay modes (iOS body resize, mobile browsers): innerHeight stays full
 *    while visualViewport.height shrinks — the offset test catches it.
 * The plugin state outranks the metrics tests (see setViewportMetrics).
 */
let keyboardFreeBaselineHeight = 0;
let pluginKeyboardVisible = false;

/**
 * The DOM focus fallback, third round of the 13 Sep 2026 Practice Spelling
 * defect. Both prior signals can be silently absent on the Android shell: the
 * plugin's show/hide events only fire from WindowInsetsAnimation callbacks
 * (OEM-dependent — they never fired on the reporting device), and under
 * adjustPan/adjustUnspecified with edge-to-edge the window PANS, so no viewport
 * metric ever changes. `focusin`/`focusout` on a text entry are the only events
 * guaranteed to exist in every WebView and every soft-input mode, so while a
 * text entry holds focus we treat the IME as open unless hard evidence says
 * otherwise. Evidence of open: the viewport shrinks past the threshold while
 * focused (resize modes). Evidence of closed: focus leaves the entry, the
 * plugin reports a hide, or the viewport returns to the keyboard-free baseline
 * after having shrunk (resize-mode back-button IME dismiss keeps DOM focus).
 * `orientationchange` drops the whole conclusion for the same reason it resets
 * the baseline — rotation invalidates every height comparison at once.
 */
let textEntryKeyboardVisible = false;
let viewportShrankWhileTextEntryFocused = false;

function clearTextEntryKeyboardEvidence() {
  textEntryKeyboardVisible = false;
  viewportShrankWhileTextEntryFocused = false;
}

function resetKeyboardBaseline() {
  keyboardFreeBaselineHeight = 0;
  clearTextEntryKeyboardEvidence();
}

function isTextEntryElement(target: EventTarget | null): target is HTMLElement {
  if (target instanceof HTMLInputElement || target instanceof HTMLTextAreaElement) return true;
  return target instanceof HTMLElement && target.isContentEditable === true;
}

function isTextEntryFocused(): boolean {
  return isTextEntryElement(document.activeElement);
}

function setViewportMetrics() {
  if (!isBrowser()) {
    return;
  }

  const viewport = window.visualViewport;
  const viewportHeight = viewport?.height ?? window.innerHeight;
  const keyboardOffset = Math.max(0, window.innerHeight - viewportHeight);

  document.documentElement.style.setProperty('--app-viewport-height', `${viewportHeight}px`);
  document.documentElement.style.setProperty('--app-keyboard-offset', `${keyboardOffset}px`);

  if (viewportHeight > keyboardFreeBaselineHeight) {
    keyboardFreeBaselineHeight = viewportHeight;
  }
  // The plugin's keyboard state is AUTHORITATIVE on native shells. Under
  // adjustPan (the Android default with edge-to-edge) NOTHING changes in the
  // viewport metrics while the IME opens — innerHeight, visualViewport.height
  // and the baseline all stay identical and the window merely pans up — so
  // only the plugin can see the keyboard there. This was the second half of
  // the 13 Sep 2026 Practice Spelling defect: the plugin flag was folded into
  // the shrinkage prong, every resize-triggered metrics pass re-derived
  // "no keyboard", and the bottom nav resurrected mid-screen over the
  // spelling input in the Android app while mobile web behaved fine.
  // Metrics can still SET the flag (missed show events, plugin-less browsers,
  // native WebView resize) but must never CLEAR it while the plugin says the
  // IME is open. A focused text entry plus below-baseline shrinkage only
  // counts as a keyboard with focus (split-screen resize cannot hide the nav).
  if (textEntryKeyboardVisible) {
    const baselineShortfall = keyboardFreeBaselineHeight - viewportHeight;
    if (baselineShortfall > KEYBOARD_VISIBLE_THRESHOLD_PX) {
      // Resize mode: the shrinking viewport is hard evidence the IME is up.
      viewportShrankWhileTextEntryFocused = true;
    } else if (viewportShrankWhileTextEntryFocused) {
      // Resize mode close: the viewport returned to the keyboard-free baseline
      // while the field kept DOM focus (e.g. back-button IME dismiss). The
      // keyboard is demonstrably gone, so stop holding the nav hidden.
      clearTextEntryKeyboardEvidence();
    }
  }
  const keyboardVisible =
    pluginKeyboardVisible
    || textEntryKeyboardVisible
    || keyboardOffset > KEYBOARD_VISIBLE_THRESHOLD_PX
    || (keyboardFreeBaselineHeight - viewportHeight > KEYBOARD_VISIBLE_THRESHOLD_PX
      && isTextEntryFocused())
    // IME slide-down latch: the metrics pass right after a hide event must not
    // resurrect the nav while the keypad is still visually closing. A pass
    // scheduled after the latch expires (see the hide listeners) clears it.
    || Date.now() - keyboardHideLatchedAt < KEYBOARD_REVEAL_LATCH_MS;
  // Re-derived on every metrics pass (resize, orientation change, visualViewport
  // resize/scroll) so the state self-corrects for plugin-less surfaces: a
  // keyboardWillHide that never arrives clears as soon as the viewport returns
  // to the baseline, and a keyboardWillShow that never arrives is caught by
  // the offset/shrinkage tests.
  setKeyboardVisible(keyboardVisible);
}

function scheduleViewportMetrics() {
  if (!isBrowser()) {
    return;
  }

  window.requestAnimationFrame(() => {
    setViewportMetrics();
  });
}

interface NativeSafeAreaInsets {
  top: number;
  right: number;
  bottom: number;
  left: number;
}

/**
 * Placeholder used ONLY until MainActivity's real push lands (see below).
 * app/globals.css's :root default is `env(safe-area-inset-*)`, which Android's
 * WebView never populates — MainActivity's native push is the sole source of
 * truth there, and on a cold launch it can land after this module first runs,
 * or (per the "stuck until the app is backgrounded" bug report) not land at
 * all during the session. Without this, that whole window renders at a hard
 * 0 — header under the status bar, bottom nav flush to the edge — instead of
 * merely approximate. Portrait left/right stay 0 (matches reality on virtually
 * every device); only top/bottom, the two edges phones actually cut into, get
 * a non-zero guess.
 * ponytail: hardcoded approximation, not a per-device measurement. Upgrade
 * path if a wrong guess ever visibly clips on some device/nav-bar combo: read
 * WindowInsets natively before first frame instead of guessing in JS.
 */
const ANDROID_FALLBACK_SAFE_AREA_INSETS: NativeSafeAreaInsets = { top: 32, right: 0, bottom: 24, left: 0 };

/**
 * The last real native inset seen on this device. The bootstrap script in lib/runtime-signals.ts applies it before
 * the first paint of every document load, so a cold start or redirect no longer renders one frame at inset 0.
 */
const SAFE_AREA_CACHE_KEY = 'oet.safeAreaInsets';

function isPlausibleInset(value: unknown): value is number {
  return typeof value === 'number' && Number.isFinite(value) && value >= 0 && value <= 120;
}

function readCachedSafeAreaInsets(): NativeSafeAreaInsets | null {
  try {
    const parsed = JSON.parse(window.localStorage.getItem(SAFE_AREA_CACHE_KEY) ?? 'null') as Partial<NativeSafeAreaInsets> | null;
    if (parsed && isPlausibleInset(parsed.top) && isPlausibleInset(parsed.bottom)) {
      return { top: parsed.top, bottom: parsed.bottom, left: parsed.left ?? 0, right: parsed.right ?? 0 };
    }
  } catch {
    // Storage can be unavailable or hold garbage; the fallback constants apply.
  }
  return null;
}

function cacheSafeAreaInsets(insets: NativeSafeAreaInsets) {
  try {
    window.localStorage.setItem(SAFE_AREA_CACHE_KEY, JSON.stringify(insets));
  } catch {
    // Best effort only.
  }
}

/** True when this WebView resolves env(safe-area-inset-*) itself (Android System WebView 140+). */
function envSafeAreaIsPopulated(): boolean {
  const probe = document.createElement('div');
  probe.setAttribute('aria-hidden', 'true');
  probe.style.cssText =
    'position:fixed;left:0;top:0;visibility:hidden;pointer-events:none;'
    + 'padding-top:env(safe-area-inset-top,0px);padding-bottom:env(safe-area-inset-bottom,0px)';
  document.body.appendChild(probe);
  const styles = window.getComputedStyle(probe);
  const populated = Number.parseFloat(styles.paddingTop) > 0 || Number.parseFloat(styles.paddingBottom) > 0;
  probe.remove();
  return populated;
}

/**
 * Android WebView has no `env(safe-area-inset-*)` support, so MainActivity pushes
 * the real insets in as CSS custom properties and mirrors them onto
 * `window.__oetSafeAreaInsets`. That push happens natively while the WebView is
 * still on its initial document, and this app loads its page from a remote URL —
 * so on a cold launch the document that received the values is discarded and the
 * header ends up under the status bar until the next inset change. Re-apply the
 * mirrored values here, once the app has hydrated and on every resume.
 * See android/app/src/main/java/com/oetwithdrhesham/app/MainActivity.java.
 *
 * When the native push hasn't landed yet (window.__oetSafeAreaInsets still
 * undefined), on Android only (iOS's WKWebView resolves env() correctly on its
 * own and needs no help): if this WebView resolves env() itself (140+), do NOT
 * override it with guessed constants; otherwise use the last real value cached
 * on this device, and only then ANDROID_FALLBACK_SAFE_AREA_INSETS. A real pushed
 * value always wins (checked first, every call) and is cached for the next load.
 * MainActivity's later push overwrites the same inline custom properties.
 */
export function setSafeAreaInsets() {
  if (!isBrowser()) {
    return;
  }

  const native = (window as unknown as { __oetSafeAreaInsets?: NativeSafeAreaInsets }).__oetSafeAreaInsets;
  if (native) {
    cacheSafeAreaInsets(native);
  }

  let insets = native;
  if (!insets && Capacitor.getPlatform() === 'android') {
    if (envSafeAreaIsPopulated()) {
      // The platform value is right; drop any cached inline copy the bootstrap script applied so it is used.
      const root = document.documentElement.style;
      root.removeProperty('--safe-area-inset-top');
      root.removeProperty('--safe-area-inset-right');
      root.removeProperty('--safe-area-inset-bottom');
      root.removeProperty('--safe-area-inset-left');
      return;
    }
    insets = readCachedSafeAreaInsets() ?? ANDROID_FALLBACK_SAFE_AREA_INSETS;
  }
  if (!insets) {
    return;
  }

  const root = document.documentElement.style;
  root.setProperty('--safe-area-inset-top', `${insets.top}px`);
  root.setProperty('--safe-area-inset-right', `${insets.right}px`);
  root.setProperty('--safe-area-inset-bottom', `${insets.bottom}px`);
  root.setProperty('--safe-area-inset-left', `${insets.left}px`);
}

async function syncNativeChrome() {
  if (!isBrowser() || !Capacitor.isNativePlatform()) {
    return;
  }

  let statusBarModule: StatusBarModule;
  try {
    statusBarModule = await loadStatusBarModule();
  } catch {
    return;
  }

  const { StatusBar, Style } = statusBarModule;
  const isDark = isDarkChrome();

  document.documentElement.dataset.colorScheme = isDark ? 'dark' : 'light';
  document.documentElement.style.colorScheme = isDark ? 'dark' : 'light';

  await Promise.allSettled([
    // Keep this in sync with capacitor.config.ts's StatusBar.overlaysWebView —
    // both must request the same edge-to-edge overlay state, otherwise this
    // runtime call (fired on every resume/color-scheme change) would flip
    // MainActivity's WindowCompat.setDecorFitsSystemWindows(window, false) back
    // to fits-system-windows and silently break the safe-area inset bridge.
    StatusBar.setOverlaysWebView({ overlay: true }),
    // Capacitor names the style after the BACKGROUND it suits: Style.Dark = light icons for a
    // dark bar, Style.Light = dark icons for a light bar. The header is cream in light mode, so
    // light mode must be Style.Light (dark clock/battery icons); the reverse made them white-on-cream.
    StatusBar.setStyle({ style: isDark ? Style.Dark : Style.Light }),
    StatusBar.setBackgroundColor({ color: isDark ? '#07111d' : '#f7f5ef' }),
  ]);
}

function syncOnlineState(connected: boolean, onNetworkChange?: (connected: boolean) => void) {
  if (!isBrowser()) {
    return;
  }

  document.documentElement.dataset.networkConnected = connected ? 'true' : 'false';
  window.dispatchEvent(new Event(connected ? 'online' : 'offline'));
  onNetworkChange?.(connected);
}

export async function initializeMobileRuntime(handlers: MobileRuntimeHandlers = {}): Promise<() => void> {
  if (!isBrowser()) {
    return () => undefined;
  }

  if (window.desktopBridge || document.documentElement.dataset.desktopNative === 'true') {
    return () => undefined;
  }

  // Plain web browser (not a native shell): do NOT stamp capacitor-native.
  // Without this guard the web app is mislabelled as 'capacitor-native'
  // (leaving data-runtime-kind wrong for getAppRuntimeKind), which surfaced
  // shell-only UI like the update toolbar on the website.
  if (!Capacitor.isNativePlatform()) {
    return () => undefined;
  }

  setViewportMetrics();
  setSafeAreaInsets();
  document.documentElement.dataset.runtimeKind = 'capacitor-native';
  // Distinct from data-runtime-kind (which the layout bootstrap script also
  // stamps): proves THIS function ran on the device, not just that a native
  // Capacitor bridge was injected. The runtime diagnostics overlay reads it.
  document.documentElement.dataset.mobileRuntimeActive = 'true';
  document.documentElement.dataset.colorScheme = getPreferredColorScheme();
  document.documentElement.dataset.capacitorPlatform = Capacitor.getPlatform();
  document.documentElement.dataset.capacitorNative = String(Capacitor.isNativePlatform());
  document.documentElement.dataset.appActive = 'true';
  document.documentElement.dataset.windowFocused = 'true';
  document.documentElement.dataset.windowVisible = 'true';
  document.documentElement.dataset.windowMinimized = 'false';
  document.documentElement.dataset.windowMaximized = 'false';
  document.documentElement.dataset.windowFullscreen = 'false';
  document.documentElement.style.colorScheme = getPreferredColorScheme();

  const cleanup: Array<() => Promise<void> | void> = [];

  const resizeHandler = () => scheduleViewportMetrics();
  const orientationChangeHandler = () => {
    // Rotation swaps width/height wholesale: drop the baseline so the shorter
    // landscape height is not read as an open keyboard. The next metrics pass
    // re-establishes it at the new orientation's keyboard-free height.
    resetKeyboardBaseline();
    scheduleViewportMetrics();
  };
  window.addEventListener('resize', resizeHandler);
  window.addEventListener('orientationchange', orientationChangeHandler);
  cleanup.push(() => window.removeEventListener('resize', resizeHandler));
  cleanup.push(() => window.removeEventListener('orientationchange', orientationChangeHandler));

  if (window.visualViewport) {
    const visualViewportResize = () => scheduleViewportMetrics();
    window.visualViewport.addEventListener('resize', visualViewportResize);
    window.visualViewport.addEventListener('scroll', visualViewportResize);
    cleanup.push(() => window.visualViewport?.removeEventListener('resize', visualViewportResize));
    cleanup.push(() => window.visualViewport?.removeEventListener('scroll', visualViewportResize));
  }

  // DOM focus is the last-resort keyboard signal (see the block comment on
  // textEntryKeyboardVisible): it works in every soft-input mode and on every
  // device, including the shells where the plugin events and the viewport
  // metrics are both silent. Registered outside the Keyboard try-block so a
  // missing/failing plugin never takes this path down with it.
  const focusInHandler = (event: FocusEvent) => {
    if (!isTextEntryElement(event.target)) {
      return;
    }
    viewportShrankWhileTextEntryFocused = false;
    textEntryKeyboardVisible = true;
    // Opening is never delayed: a fresh focus cancels any pending reveal latch.
    keyboardHideLatchedAt = 0;
    // Synchronous: the nav must be gone before the IME finishes animating in.
    setKeyboardVisible(true);
  };
  const focusOutHandler = () => {
    if (!textEntryKeyboardVisible) {
      return;
    }
    // Focus may hop straight to another field in multi-field forms; judge
    // only after it has settled.
    window.requestAnimationFrame(() => {
      if (!isTextEntryFocused()) {
        clearTextEntryKeyboardEvidence();
        setViewportMetrics();
      }
    });
  };
  document.addEventListener('focusin', focusInHandler);
  document.addEventListener('focusout', focusOutHandler);
  cleanup.push(() => document.removeEventListener('focusin', focusInHandler));
  cleanup.push(() => document.removeEventListener('focusout', focusOutHandler));

  const colorSchemeQuery = window.matchMedia('(prefers-color-scheme: dark)');
  const colorSchemeListener = () => {
    document.documentElement.dataset.colorScheme = colorSchemeQuery.matches ? 'dark' : 'light';
    document.documentElement.style.colorScheme = colorSchemeQuery.matches ? 'dark' : 'light';
    void syncNativeChrome();
  };
  colorSchemeQuery.addEventListener('change', colorSchemeListener);
  cleanup.push(() => colorSchemeQuery.removeEventListener('change', colorSchemeListener));

  // The in-app theme toggle flips the `dark`/`light` class on <html>; re-sync the status bar then.
  let lastChromeIsDark = isDarkChrome();
  const themeClassObserver = new MutationObserver(() => {
    const nowDark = isDarkChrome();
    if (nowDark !== lastChromeIsDark) {
      lastChromeIsDark = nowDark;
      void syncNativeChrome();
    }
  });
  themeClassObserver.observe(document.documentElement, { attributes: true, attributeFilter: ['class'] });
  cleanup.push(() => themeClassObserver.disconnect());

  try {
    const { Keyboard } = await loadKeyboardModule();
    // Each keyboard transition is handled in both its will* and did* forms.
    // Android emits the pair almost simultaneously, but which of the two is
    // delivered varies by API level, and the nav's hide rule must not depend on
    // that. The raw `event.keyboardHeight` is deliberately NOT written to
    // `--app-keyboard-offset`: with KeyboardResize.Body the layout viewport does
    // not change, so applying a keyboard height as a bottom offset threw the
    // fixed bottom nav into the middle of the screen (issue report 11 Sep 2026).
    // The plugin's state is ALSO mirrored into pluginKeyboardVisible so the
    // metrics re-derivation cannot clobber it while the IME transition runs
    // (see setViewportMetrics — report 13 Sep 2026).
    const keyboardWillShow = await Keyboard.addListener('keyboardWillShow', () => {
      pluginKeyboardVisible = true;
      keyboardHideLatchedAt = 0;
      setKeyboardVisible(true);
      scheduleViewportMetrics();
    });
    const keyboardDidShow = await Keyboard.addListener('keyboardDidShow', () => {
      pluginKeyboardVisible = true;
      keyboardHideLatchedAt = 0;
      setKeyboardVisible(true);
      scheduleViewportMetrics();
    });

    // Both hide forms arm the IME slide-down latch (KEYBOARD_REVEAL_LATCH_MS):
    // the derived state stays "keyboard open" until the latch expires, and the
    // post-latch metrics pass below performs the actual reveal.
    const onKeyboardHide = () => {
      pluginKeyboardVisible = false;
      // A plugin-reported hide is hard evidence the IME is closing, even if
      // the field keeps DOM focus (back-button dismiss) — release the
      // focus-based hold so the nav returns once the latch expires.
      clearTextEntryKeyboardEvidence();
      keyboardHideLatchedAt = Date.now();
      setKeyboardVisible(true);
      document.documentElement.style.setProperty('--app-keyboard-offset', '0px');
      scheduleViewportMetrics();
      window.setTimeout(scheduleViewportMetrics, KEYBOARD_REVEAL_LATCH_MS + 60);
    };
    const keyboardWillHide = await Keyboard.addListener('keyboardWillHide', onKeyboardHide);
    const keyboardDidHide = await Keyboard.addListener('keyboardDidHide', () => {
      onKeyboardHide();
      // iOS (KeyboardResize.Body): focusing a field can scroll the page itself, and WKWebView does not scroll it
      // back when the keyboard closes, leaving the fixed-height app shell shifted up under the status bar.
      // Only the shell pages (#main-content is their own scroller) are reset, so a scrolled auth form keeps its place.
      if (Capacitor.getPlatform() === 'ios' && document.getElementById('main-content') && window.scrollY !== 0) {
        window.scrollTo(0, 0);
      }
    });

    cleanup.push(() => keyboardWillShow.remove());
    cleanup.push(() => keyboardDidShow.remove());
    cleanup.push(() => keyboardWillHide.remove());
    cleanup.push(() => keyboardDidHide.remove());
  } catch {
    // Keyboard plugin is optional on web and some test environments.
  }

  try {
    await Promise.allSettled([
      syncNativeChrome(),
      // capacitor.config.ts keeps the native splash up (safety cap launchShowDuration) until this
      // call, so the learner goes from the logo straight to the hydrated app with no blank frame.
      // fadeOutDuration is iOS only; Android 12+ uses launchFadeOutDuration from the config.
      loadSplashScreenModule().then(({ SplashScreen }) => SplashScreen.hide({ fadeOutDuration: 250 })),
    ]);
  } catch {
    // Ignore shell setup failures in unsupported environments.
  }

  try {
    const { Network } = await loadNetworkModule();
    const networkStatus = await Network.getStatus();
    syncOnlineState(networkStatus.connected, handlers.onNetworkChange);

    const networkListener = await Network.addListener('networkStatusChange', (status) => {
      syncOnlineState(status.connected, handlers.onNetworkChange);
    });

    cleanup.push(() => networkListener.remove());
  } catch {
    const onlineHandler = () => syncOnlineState(true, handlers.onNetworkChange);
    const offlineHandler = () => syncOnlineState(false, handlers.onNetworkChange);

    window.addEventListener('online', onlineHandler);
    window.addEventListener('offline', offlineHandler);
    cleanup.push(() => window.removeEventListener('online', onlineHandler));
    cleanup.push(() => window.removeEventListener('offline', offlineHandler));
  }

  const currentAppModulePromise = loadAppModule();

  try {
    const { App } = await currentAppModulePromise;
    const appStateListener = await App.addListener('appStateChange', (state) => {
      document.documentElement.dataset.appActive = state.isActive ? 'true' : 'false';
      document.documentElement.dataset.windowFocused = state.isActive ? 'true' : 'false';
      document.documentElement.dataset.windowVisible = state.isActive ? 'true' : 'false';
      document.documentElement.dataset.windowMinimized = state.isActive ? 'false' : 'true';
      if (state.isActive) {
        scheduleViewportMetrics();
        setSafeAreaInsets();
        void syncNativeChrome();
        handlers.onResume?.();
      } else {
        handlers.onPause?.();
      }
    });

    cleanup.push(() => appStateListener.remove());
  } catch {
    // If the plugin is unavailable we only rely on browser focus state.
  }

  try {
    const { App } = await currentAppModulePromise;
    let exitArmedAt = 0;
    const backButtonListener = await App.addListener('backButton', async ({ canGoBack }) => {
      // An open modal or drawer closes first, the way native apps behave. Modal/Drawer close on
      // Escape (components/ui/modal.tsx useOverlayLifecycle), so send one to the document.
      if (document.querySelector('[role="dialog"][aria-modal="true"]')) {
        document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
        return;
      }

      if (canGoBack && window.history.length > 1) {
        window.history.back();
        return;
      }

      // Nothing left to go back to: a second press within 2 s exits, so one stray press
      // no longer throws the learner out of the app.
      if (Date.now() - exitArmedAt > EXIT_CONFIRM_WINDOW_MS) {
        exitArmedAt = Date.now();
        try {
          const { toast } = await import('@/components/ui/toaster');
          toast('Press back again to exit', { duration: EXIT_CONFIRM_WINDOW_MS });
        } catch {
          // Toast is best effort; the second press still exits.
        }
        return;
      }

      handlers.onBackButton?.();
      await App.exitApp();
    });

    cleanup.push(() => backButtonListener.remove());
  } catch {
    // Android-only back button handling is optional.
  }

  return () => {
    cleanup.forEach((teardown) => {
      try {
        void teardown();
      } catch {
        // Ignore teardown failures.
      }
    });
  };
}