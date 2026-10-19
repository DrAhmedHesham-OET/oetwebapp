export type AppRuntimeKind = 'web' | 'desktop' | 'capacitor-native';

export interface DesktopWindowStateSnapshot {
  isFocused: boolean;
  isVisible: boolean;
  isMinimized: boolean;
  isMaximized: boolean;
  isFullScreen: boolean;
}

export interface DesktopRuntimeInfo {
  isPackaged: boolean;
  activeBackendUrl: string | null;
  ignoredPackagedLoopbackApiTarget: string | null;
  /** Shell version (CARGO_PKG_VERSION). Optional: shells < 0.6.0 omit it. */
  appVersion?: string;
  windowState: DesktopWindowStateSnapshot;
}

type NativeCapacitorBridge = {
  isNativePlatform?: () => boolean;
  getPlatform?: () => string;
};

type RuntimeWindow = Window & {
  desktopBridge?: {
    platform: NodeJS.Platform;
    runtime?: {
      info?: () => Promise<DesktopRuntimeInfo>;
      onWindowStateChange?: (listener: (windowState: DesktopWindowStateSnapshot) => void) => () => void;
    };
  };
  Capacitor?: NativeCapacitorBridge;
};

function isRuntimeKind(value: string | null | undefined): value is AppRuntimeKind {
  return value === 'web' || value === 'desktop' || value === 'capacitor-native';
}

export function getAppRuntimeKind(): AppRuntimeKind {
  if (typeof document !== 'undefined') {
    const runtimeKind = document.documentElement.dataset.runtimeKind;
    if (isRuntimeKind(runtimeKind)) {
      return runtimeKind;
    }

    if (document.documentElement.dataset.desktopNative === 'true') {
      return 'desktop';
    }

    if (document.documentElement.dataset.capacitorNative === 'true') {
      return 'capacitor-native';
    }
  }

  if (typeof window !== 'undefined') {
    const runtimeWindow = window as RuntimeWindow;

    if (runtimeWindow.desktopBridge) {
      return 'desktop';
    }

    if (runtimeWindow.Capacitor?.isNativePlatform?.()) {
      return 'capacitor-native';
    }
  }

  return 'web';
}

/**
 * Underlying Capacitor OS platform ('ios' | 'android' | 'electron' | …), or
 * `null` when not running inside a Capacitor shell. Used by the App Store
 * compliance gate so iOS never renders in-app purchase surfaces
 * (docs/IOS-PURCHASE-COMPLIANCE.md).
 */
export function getCapacitorPlatform(): string | null {
  if (typeof window === 'undefined') return null;
  if (getAppRuntimeKind() !== 'capacitor-native') return null;
  const runtimeWindow = window as RuntimeWindow;
  return runtimeWindow.Capacitor?.getPlatform?.() ?? null;
}

export function getRuntimeBootstrapScript() {
  return `(() => {
  const root = document.documentElement;
  const desktopBridge = window.desktopBridge;
  const capacitor = window.Capacitor;

  if (desktopBridge) {
    root.dataset.runtimeKind = 'desktop';
    root.dataset.desktopNative = 'true';
    root.dataset.desktopPlatform = desktopBridge.platform;
    return;
  }

  if (capacitor?.isNativePlatform?.()) {
    root.dataset.runtimeKind = 'capacitor-native';
    root.dataset.capacitorNative = 'true';
    root.dataset.capacitorPlatform = capacitor.getPlatform?.() ?? 'native';
    // Android's WebView does not fill env(safe-area-inset-*), and the native bridge only pushes the real
    // values after the page has finished loading, so without this every document load (cold start, a
    // redirect, a reload) painted its first frame with a 0 inset: header under the status bar, bottom
    // nav under the gesture bar. Apply the native value when it already exists, else the last one seen
    // on this device (cached by lib/mobile/runtime.ts), before anything paints.
    if (root.dataset.capacitorPlatform === 'android') {
      try {
        var insets = window.__oetSafeAreaInsets;
        if (!insets) {
          var cached = window.localStorage.getItem('oet.safeAreaInsets');
          insets = cached ? JSON.parse(cached) : null;
        }
        if (insets && insets.top >= 0 && insets.top <= 120 && insets.bottom >= 0 && insets.bottom <= 120) {
          root.style.setProperty('--safe-area-inset-top', insets.top + 'px');
          root.style.setProperty('--safe-area-inset-right', (insets.right || 0) + 'px');
          root.style.setProperty('--safe-area-inset-bottom', insets.bottom + 'px');
          root.style.setProperty('--safe-area-inset-left', (insets.left || 0) + 'px');
        }
      } catch (error) {}
    }
    return;
  }

  root.dataset.runtimeKind = 'web';
})();`;
}