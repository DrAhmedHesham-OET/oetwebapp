// window.desktopBridge for the Tauri shell — implements the same contract
// (types/desktop.d.ts) the renderer already expects. Injected via
// initialization_script, so it exists before any app JS runs. Frontend
// consumers need zero changes.
(() => {
  'use strict';
  if (window.desktopBridge) return;

  const internals = () => window.__TAURI_INTERNALS__;
  const invoke = (cmd, args) => {
    const t = internals();
    if (!t || typeof t.invoke !== 'function') {
      return Promise.reject(new Error('Tauri IPC unavailable for this origin.'));
    }
    return t.invoke(cmd, args);
  };

  // bridge_script() (src-tauri/src/lib.rs) prepends the authoritative
  // __OET_DESKTOP__ assignment to this same initialization script, so the
  // fallback below only fires if that injection ever regresses. It must not
  // hardcode a platform (0.7.7 shipped a hardcoded win32 here, so a macOS
  // binary would have reported itself as win32): detect from the WebView UA.
  // Android before Linux and iOS before Mac — their UAs embed those tokens.
  const ua = navigator.userAgent || '';
  const fallbackPlatform = /Android/.test(ua) ? 'android'
    : /iPhone|iPad|iPod/.test(ua) ? 'ios'
      : /Windows/.test(ua) ? 'win32'
        : /Mac OS X|Macintosh/.test(ua) ? 'darwin'
          : /Linux|X11/.test(ua) ? 'linux'
            : 'unknown';
  const meta = globalThis.__OET_DESKTOP__ || { platform: fallbackPlatform, tauri: '2' };
  const chromeVersion = (navigator.userAgent.match(/Chrom(?:e|ium)\/([0-9.]+)/) || [])[1] || '';

  const toBase64 = (bytes) => {
    let binary = '';
    const CHUNK = 0x8000;
    for (let i = 0; i < bytes.length; i += CHUNK) {
      binary += String.fromCharCode.apply(null, bytes.subarray(i, i + CHUNK));
    }
    return btoa(binary);
  };
  const fromBase64 = (b64) => {
    const binary = atob(b64);
    const bytes = new Uint8Array(binary.length);
    for (let i = 0; i < binary.length; i += 1) bytes[i] = binary.charCodeAt(i);
    return bytes.buffer;
  };
  const chunkToBytes = (chunk) => {
    if (chunk instanceof ArrayBuffer) return new Uint8Array(chunk);
    if (ArrayBuffer.isView(chunk)) return new Uint8Array(chunk.buffer, chunk.byteOffset, chunk.byteLength);
    return new Uint8Array(0);
  };

  window.desktopBridge = {
    platform: meta.platform,
    versions: {
      // chrome/node preserved for contract parity; flavor/tauri are additive.
      chrome: chromeVersion,
      node: '',
      tauri: meta.tauri,
      flavor: 'tauri',
    },
    openExternal: (url) => invoke('open_external', { url }),
    runtime: {
      info: () => invoke('runtime_info'),
      onWindowStateChange: (listener) => {
        const handler = (event) => listener(event.detail);
        window.addEventListener('desktop:window-state-changed', handler);
        return () => window.removeEventListener('desktop:window-state-changed', handler);
      },
    },
    updater: {
      // Manual update flow. check() reports availability without installing;
      // install() downloads + verifies + stages (progress via onProgress);
      // relaunch() restarts into the new version.
      check: () => invoke('updater_check'),
      install: () => invoke('updater_install'),
      relaunch: () => invoke('app_relaunch'),
      onProgress: (listener) => {
        const handler = (event) => listener(event.detail);
        window.addEventListener('desktop:update-progress', handler);
        window.addEventListener('desktop:update-available', handler);
        return () => {
          window.removeEventListener('desktop:update-progress', handler);
          window.removeEventListener('desktop:update-available', handler);
        };
      },
    },
    reload: {
      // Ctrl+F5 equivalent: native clear browsing data + re-navigate to origin.
      hard: () => invoke('hard_reload'),
    },
    captureProtection: {
      // OS-level screen-capture exclusion for the whole window (Windows
      // WDA_EXCLUDEFROMCAPTURE / macOS NSWindow sharingType None). On macOS (0.7.10+)
      // the window is protected from creation and set(false) is refused; Windows
      // toggles it per playback. Resolves { ok: boolean }.
      set: (enabled) => invoke('set_capture_protection', { enabled: !!enabled }),
    },
    window: {
      // Native fullscreen of THIS window (0.7.10, granted on macOS only by
      // capabilities/app-remote-macos.json). The macOS video player uses it
      // instead of WebKit element fullscreen, which would move the web view into
      // a separate NSWindow that capture protection does not cover.
      setFullscreen: (enabled) =>
        invoke('plugin:window|set_fullscreen', { label: 'main', value: !!enabled }),
    },
    secureSecrets: {
      get: (namespace, key) => invoke('secret_get', { namespace, key }),
      set: (namespace, key, value) => invoke('secret_set', { namespace, key, value }),
      delete: (namespace, key) => invoke('secret_delete', { namespace, key }),
      status: () => invoke('secret_status'),
    },
    offlineCache: {
      store: (key, data) => invoke('offline_cache_store', { key, data }),
      get: (key) => invoke('offline_cache_get', { key }),
      delete: (key) => invoke('offline_cache_delete', { key }),
      list: () => invoke('offline_cache_list'),
      clear: () => invoke('offline_cache_clear'),
    },
    notifications: {
      show: (title, body, route) => invoke('show_notification', { title, body, route }),
    },
    fileInfo: {
      getDroppedFileInfo: (filePath) => invoke('get_dropped_file_info', { filePath }),
    },
    print: {
      // WebView2 shows the system print dialog for window.print(); WKWebView
      // parity is tracked in the migration plan (with_webview print op).
      printPage: () => {
        try {
          window.print();
          return Promise.resolve({ ok: true });
        } catch (err) {
          return Promise.resolve({ ok: false, error: (err && err.message) || 'PRINT_FAILED' });
        }
      },
    },
    attestation: {
      // Native HMAC signer for app-only video playback. Tauri 2 invoke maps
      // camelCase JS arg keys onto the snake_case Rust params (same convention
      // as filePath/sessionId above). Returns { signature, platform: 'tauri',
      // keyId, appVersion }; the secret never leaves the Rust side.
      signVideoChallenge: (nonce, videoId, userId) =>
        invoke('sign_video_challenge', { nonce, videoId, userId }),
    },
    speakingAudio: {
      start: (sessionId, mimeType) => invoke('speaking_audio_start', { sessionId, mimeType }),
      stop: (sessionId, chunks) => {
        const list = Array.isArray(chunks) ? chunks : [];
        const chunksBase64 = list.map((c) => toBase64(chunkToBytes(c)));
        return invoke('speaking_audio_stop', { sessionId, chunksBase64 });
      },
      getBlob: (sessionId) =>
        invoke('speaking_audio_get_blob', { sessionId }).then((res) => {
          if (res && res.ok && typeof res.dataBase64 === 'string') {
            const { dataBase64, ...rest } = res;
            return { ...rest, data: fromBase64(dataBase64) };
          }
          return res;
        }),
      discard: (sessionId) => invoke('speaking_audio_discard', { sessionId }),
      getPlatform: () => meta.platform,
    },
  };

  // ── Desktop feel (shell 0.8.0, plan 14 Dec 2026) ────────────────────────────
  const REMOTE_ORIGIN = (() => {
    try { return new URL(globalThis.__OET_REMOTE__ || '').origin; } catch (e) { return ''; }
  })();
  const onRemote = () => !!REMOTE_ORIGIN && window.location.origin === REMOTE_ORIGIN;
  const shellUpdate = (report) => invoke('shell_update', { report: report || {} });

  let startupDetail = null;
  const startupListeners = [];
  window.addEventListener('desktop:startup', (event) => {
    startupDetail = event.detail || null;
    startupListeners.splice(0).forEach((fn) => { try { fn(startupDetail); } catch (e) { /* ignore */ } });
  });

  window.desktopBridge.shell = {
    update: shellUpdate,
    // Calls back once with this launch's startup timing (now, or when it arrives).
    onStartup: (listener) => {
      if (startupDetail) { listener(startupDetail); return () => {}; }
      startupListeners.push(listener);
      return () => {
        const i = startupListeners.indexOf(listener);
        if (i >= 0) startupListeners.splice(i, 1);
      };
    },
  };

  if (onRemote()) {
    // The main window loads hidden; tell the shell once this page has rendered.
    // setTimeout, not requestAnimationFrame: a hidden window gets no animation frames.
    let signalled = false;
    const ready = () => {
      if (signalled) return;
      signalled = true;
      setTimeout(() => { invoke('window_ready').catch(() => {}); }, 60);
    };
    window.addEventListener('load', ready, { once: true });
    document.addEventListener('DOMContentLoaded', () => setTimeout(ready, 4000), { once: true });
  }

  // App update download progress on the taskbar / dock.
  window.addEventListener('desktop:update-progress', (event) => {
    const d = event.detail || {};
    if (d.phase === 'downloading' && typeof d.progress === 'number') shellUpdate({ progress: d.progress }).catch(() => {});
    else if (d.phase === 'ready' || d.phase === 'error') shellUpdate({ progress: -1 }).catch(() => {});
  });

  const el = (tag, style, text) => {
    const node = document.createElement(tag);
    node.setAttribute('style', style);
    if (text) node.textContent = text;
    return node;
  };

  // First click on the window's X: ask once whether to keep running in the tray.
  window.addEventListener('desktop:close-choice', () => {
    if (!document.body || document.getElementById('oet-close-choice')) return;
    const overlay = el('div', 'position:fixed;inset:0;z-index:2147483647;display:flex;align-items:center;justify-content:center;background:rgba(30,36,92,0.35);font-family:system-ui,-apple-system,"Segoe UI",Roboto,sans-serif;');
    overlay.id = 'oet-close-choice';
    overlay.setAttribute('role', 'dialog');
    overlay.setAttribute('aria-modal', 'true');
    overlay.setAttribute('aria-labelledby', 'oet-close-choice-title');
    const card = el('div', 'width:420px;max-width:90vw;padding:28px 28px 22px;border-radius:20px;background:#fff;color:#1e245c;box-shadow:0 28px 80px rgba(88,87,161,0.25);text-align:center;');
    const title = el('h2', 'margin:0 0 10px;font-size:19px;font-weight:700;', 'Keep OET with Dr. Hesham running?');
    title.id = 'oet-close-choice-title';
    const body = el('p', 'margin:0 0 22px;font-size:14px;line-height:1.55;color:#66708f;', 'It can stay in the tray so reminders still reach you and it opens instantly. You can change this any time from the tray icon.');
    const keep = el('button', 'display:block;width:100%;padding:12px 18px;border:0;border-radius:999px;font-size:14px;font-weight:600;color:#fff;cursor:pointer;background:linear-gradient(135deg,#7c3aed,#7b79ff);', 'Keep running in the tray');
    const quit = el('button', 'display:block;width:100%;margin-top:10px;padding:10px 18px;border:0;border-radius:999px;font-size:14px;font-weight:600;color:#66708f;cursor:pointer;background:transparent;', 'Quit the app');
    keep.type = 'button';
    quit.type = 'button';
    const answer = (keepRunning) => {
      overlay.remove();
      shellUpdate({ closeChoice: keepRunning }).catch(() => {});
    };
    keep.addEventListener('click', () => answer(true));
    quit.addEventListener('click', () => answer(false));
    overlay.addEventListener('keydown', (e) => { if (e.key === 'Escape') overlay.remove(); });
    card.append(title, body, keep, quit);
    overlay.append(card);
    document.body.append(overlay);
    keep.focus();
  });

  // Keyboard shortcuts. Module jumps and reload work only on hub pages, never
  // inside a test, task or session, so a key press can never leave an exam.
  const SAFE_PAGE = /^\/(dashboard|study-plan|listening|reading|writing|speaking|recalls|materials|progress|history|videos|webinars|mock-exams|settings(\/[a-z-]+)?)?\/?$/;
  const JUMPS = { 1: '/listening', 2: '/reading', 3: '/writing', 4: '/speaking', d: '/dashboard' };
  window.addEventListener('keydown', (e) => {
    if (!onRemote() || e.defaultPrevented) return;
    const mod = meta.platform === 'darwin' ? e.metaKey : e.ctrlKey;
    if (e.key === 'F11' && !mod && !e.altKey && !e.shiftKey) {
      e.preventDefault();
      shellUpdate({ toggleFullscreen: true }).catch(() => {});
      return;
    }
    if (!mod || e.altKey || e.shiftKey || !SAFE_PAGE.test(window.location.pathname)) return;
    const t = e.target;
    if (t && (t.isContentEditable || /^(INPUT|TEXTAREA|SELECT)$/.test(t.tagName || ''))) return;
    const key = String(e.key || '').toLowerCase();
    if (JUMPS[key]) {
      e.preventDefault();
      if (window.location.pathname !== JUMPS[key]) window.location.assign(JUMPS[key]);
    } else if (key === 'r') {
      e.preventDefault();
      window.location.reload();
    }
  });

  // Network drops: say so, never reload (that could lose unsaved answers).
  let offlineToast = null;
  const toast = (text, sticky) => {
    if (!document.body) return null;
    const node = el('div', 'position:fixed;left:50%;bottom:24px;transform:translateX(-50%);z-index:2147483646;padding:10px 18px;border-radius:999px;background:#1e245c;color:#fff;font:500 13px system-ui,-apple-system,"Segoe UI",Roboto,sans-serif;box-shadow:0 12px 30px rgba(30,36,92,0.3);', text);
    node.setAttribute('role', 'status');
    document.body.append(node);
    if (!sticky) setTimeout(() => node.remove(), 4000);
    return node;
  };
  window.addEventListener('offline', () => {
    if (!onRemote() || offlineToast) return;
    offlineToast = toast("You're offline. Your work stays on this page - we'll reconnect automatically.", true);
  });
  window.addEventListener('online', () => {
    if (!onRemote()) return;
    if (offlineToast) { offlineToast.remove(); offlineToast = null; toast('Back online.'); }
  });
})();
