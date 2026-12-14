// OET with Dr. Hesham desktop shell (Tauri 2) — remote-only thin client.
//
// The window loads a tiny bundled splash, which probes reachability and then
// navigates to the live web app over HTTPS. No frontend source, .NET backend, or
// Node renderer is bundled. The injected inject/desktop-bridge.js implements the
// same window.desktopBridge contract the renderer already expects, so the live
// app runs unchanged. A navigation guard locks the window to the trusted origin
// and routes any other link to the system browser.

mod attestation;
mod commands;
mod runtime;
mod shell;

use tauri::menu::{CheckMenuItem, CheckMenuItemBuilder, MenuBuilder, MenuItemBuilder, PredefinedMenuItem};
use tauri::tray::TrayIconBuilder;
use tauri::window::Color;
use tauri::{AppHandle, Emitter, Manager, Url, WebviewUrl, WebviewWindowBuilder, WindowEvent, Wry};
use tauri_plugin_autostart::ManagerExt as AutostartExt;
use tauri_plugin_deep_link::DeepLinkExt;
use tauri_plugin_global_shortcut::{GlobalShortcutExt, ShortcutState};

use runtime::RuntimeState;

const BRIDGE_JS: &str = include_str!("../inject/desktop-bridge.js");

fn emit_window_state(app: &AppHandle) {
    let snapshot = commands::window_state_snapshot(app);
    // Delivered to the page as a CustomEvent so no event-plugin capability is
    // needed from the remote origin; the bridge re-dispatches it to
    // onWindowStateChange listeners.
    if let Some(win) = app.get_webview_window("main") {
        if let Ok(detail) = serde_json::to_string(&snapshot) {
            let _ = win.eval(format!(
                "window.dispatchEvent(new CustomEvent('desktop:window-state-changed', {{ detail: {detail} }}))"
            ));
        }
        let _ = app.emit("desktop:window-state-changed", snapshot);
    }
}

fn navigate_to_route(app: &AppHandle, route: &str) {
    let state = app.state::<RuntimeState>();
    let renderer = state.renderer_url.lock().unwrap().clone();
    if let (Some(base), Some(win)) = (renderer, app.get_webview_window("main")) {
        if let Ok(url) = format!("{base}{route}").parse() {
            let _ = win.navigate(url);
        }
    }
    shell::show_main(app);
}

/// oet-prep://pair?code=X → /pair?code=X on the renderer origin.
fn handle_deep_link_url(app: &AppHandle, url: &str) {
    let Some(rest) = url.strip_prefix("oet-prep://") else {
        return;
    };
    let route = format!("/{}", rest.trim_start_matches('/'));
    navigate_to_route(app, &route);
}

/// Hosts the trusted page embeds in an <iframe> that must load IN the window.
/// On macOS wry runs the navigation guard for iframe loads too (WKWebView's
/// decidePolicyForNavigationAction has no main-frame filter; WebView2 only
/// reports main-frame navigations), so without this the protected Bunny player
/// was cancelled and its signed URL handed to Safari (0.7.8 P0).
// Mirrors the Bunny entries of the web CSP frame-src (proxy.ts bunnyPlayerOrigins).
const EMBED_HOSTS: &[&str] = &["iframe.mediadelivery.net", "player.mediadelivery.net"];

/// HTTPS-only origin lock. Allows the bundled splash, the trusted remote origin
/// (and its sub-paths — same-origin SPA routing), the embedded video player host,
/// and the local dev server in dev builds. Everything else is blocked; external
/// http(s) links open in the system browser instead.
fn is_allowed_origin(url: &Url, remote_base: &str) -> bool {
    match url.scheme() {
        // Bundled splash / Tauri internal asset origin.
        "tauri" => return true,
        // Blank/srcdoc child frames (macOS reports them to the guard as well).
        "about" => return matches!(url.as_str(), "about:blank" | "about:srcdoc"),
        "http" | "https" => {}
        _ => return false,
    }
    let Some(host) = url.host_str() else {
        return false;
    };
    // Tauri serves bundled assets from tauri.localhost on some platforms.
    if host == "tauri.localhost" {
        return true;
    }
    if url.scheme() == "https" && EMBED_HOSTS.contains(&host) {
        return true;
    }
    // The trusted remote origin (scheme + host + port must match).
    if let Ok(remote) = Url::parse(remote_base) {
        if url.scheme() == remote.scheme()
            && url.host_str() == remote.host_str()
            && url.port_or_known_default() == remote.port_or_known_default()
        {
            return true;
        }
    }
    // Dev only: the local Next.js dev server.
    if tauri::is_dev() && (host == "localhost" || host == "127.0.0.1") {
        return true;
    }
    false
}

/// WebView2 startup arguments (see the long note in run()). Every webview in the
/// process MUST use the same set: WebView2 refuses to create a second webview whose
/// environment options differ from the first one's, and wry then drops that window
/// silently. 0.8.1 gave the splash the defaults and the main window these, so the
/// main window never existed on Windows.
#[cfg(windows)]
const WEBVIEW2_ARGS: &str = "--disable-features=msWebOOUI,msPdfOOUI,msSmartScreenProtection --disable-gpu-compositing --disable-direct-composition-video-overlays --use-fake-ui-for-media-stream";

/// Brand background shown before the first paint, instead of white.
const BRAND_BG: Color = Color(0xee, 0xf4, 0xff, 0xff);
const TRAY_TOOLTIP: &str = "OET with Dr. Hesham";

/// Tray check items, kept so their ticks can follow the saved settings.
struct TrayChecks {
    autostart: CheckMenuItem<Wry>,
    hotkey: CheckMenuItem<Wry>,
    close_to_tray: CheckMenuItem<Wry>,
}

pub(crate) fn set_tray_unread(app: &AppHandle, unread: u32) {
    if let Some(tray) = app.tray_by_id("main-tray") {
        let tip = match unread {
            0 => TRAY_TOOLTIP.to_string(),
            1 => format!("{TRAY_TOOLTIP} - 1 unread notification"),
            n => format!("{TRAY_TOOLTIP} - {n} unread notifications"),
        };
        let _ = tray.set_tooltip(Some(tip));
    }
}

fn notify(app: &AppHandle, title: &str, body: &str) {
    use tauri_plugin_notification::NotificationExt;
    let _ = app.notification().builder().title(title).body(body).show();
}

fn setup_tray(app: &AppHandle) -> tauri::Result<()> {
    let settings = app.state::<shell::ShellState>().settings.lock().unwrap().clone();
    let open = MenuItemBuilder::with_id("open", "Open OET with Dr. Hesham").build(app)?;
    let resume = MenuItemBuilder::with_id("continue", "Continue where I left off").build(app)?;
    let dashboard = MenuItemBuilder::with_id("dashboard", "Dashboard").build(app)?;
    let study_plan = MenuItemBuilder::with_id("study-plan", "Study Plan").build(app)?;
    let recalls = MenuItemBuilder::with_id("recalls", "Recalls").build(app)?;
    let materials = MenuItemBuilder::with_id("materials", "Course Materials").build(app)?;
    let updates = MenuItemBuilder::with_id("check-updates", "Check for updates").build(app)?;
    let logs = MenuItemBuilder::with_id("open-logs", "Open support log folder").build(app)?;
    let autostart = CheckMenuItemBuilder::with_id("toggle-autostart", "Open when I sign in to my computer")
        .checked(app.autolaunch().is_enabled().unwrap_or(false))
        .build(app)?;
    let hotkey = CheckMenuItemBuilder::with_id(
        "toggle-hotkey",
        if cfg!(target_os = "macos") { "Shortcut Cmd+Shift+O opens the app" } else { "Shortcut Ctrl+Shift+O opens the app" },
    )
    .checked(settings.global_hotkey)
    .build(app)?;
    let close_to_tray = CheckMenuItemBuilder::with_id("toggle-close-to-tray", "Keep running in the tray when closed")
        .checked(settings.close_to_tray.unwrap_or(false))
        .build(app)?;
    let quit = MenuItemBuilder::with_id("quit", "Quit OET with Dr. Hesham").build(app)?;
    let menu = MenuBuilder::new(app)
        .items(&[&open, &resume, &PredefinedMenuItem::separator(app)?])
        .items(&[&dashboard, &study_plan, &recalls, &materials, &PredefinedMenuItem::separator(app)?])
        .items(&[&autostart, &hotkey, &close_to_tray, &PredefinedMenuItem::separator(app)?])
        .items(&[&updates, &logs, &PredefinedMenuItem::separator(app)?, &quit])
        .build()?;
    app.manage(TrayChecks { autostart, hotkey, close_to_tray });

    TrayIconBuilder::with_id("main-tray")
        .icon(
            app.default_window_icon()
                .expect("bundled icon missing")
                .clone(),
        )
        .tooltip(TRAY_TOOLTIP)
        .menu(&menu)
        .show_menu_on_left_click(true)
        .on_menu_event(|app, event| on_tray_menu(app, event.id().as_ref()))
        .build(app)?;
    Ok(())
}

fn on_tray_menu(app: &AppHandle, id: &str) {
    let state = app.state::<shell::ShellState>();
    let checks = app.state::<TrayChecks>();
    match id {
        "open" => shell::show_main(app),
        "continue" => {
            let route = state.settings.lock().unwrap().last_route.clone();
            navigate_to_route(app, route.as_deref().unwrap_or("/dashboard"));
        }
        "dashboard" => navigate_to_route(app, "/dashboard"),
        "study-plan" => navigate_to_route(app, "/study-plan"),
        "recalls" => navigate_to_route(app, "/recalls"),
        "materials" => navigate_to_route(app, "/materials"),
        "check-updates" => check_updates_from_tray(app),
        "open-logs" => {
            if let Ok(dir) = app.path().app_data_dir() {
                let logs = dir.join("logs");
                let _ = std::fs::create_dir_all(&logs);
                let _ = tauri_plugin_opener::open_path(logs, None::<&str>);
            }
        }
        "toggle-autostart" => {
            let manager = app.autolaunch();
            let on = !manager.is_enabled().unwrap_or(false);
            let _ = if on { manager.enable() } else { manager.disable() };
            let _ = checks.autostart.set_checked(manager.is_enabled().unwrap_or(false));
        }
        "toggle-hotkey" => {
            let on = {
                let mut settings = state.settings.lock().unwrap();
                settings.global_hotkey = !settings.global_hotkey;
                settings.global_hotkey
            };
            state.save();
            let _ = if on {
                app.global_shortcut().register(shell::HOTKEY)
            } else {
                app.global_shortcut().unregister(shell::HOTKEY)
            };
            let _ = checks.hotkey.set_checked(on);
        }
        "toggle-close-to-tray" => {
            let on = {
                let mut settings = state.settings.lock().unwrap();
                let on = !settings.close_to_tray.unwrap_or(false);
                settings.close_to_tray = Some(on);
                on
            };
            state.save();
            let _ = checks.close_to_tray.set_checked(on);
        }
        "quit" => {
            state.save();
            app.exit(0);
        }
        _ => {}
    }
}

fn check_updates_from_tray(app: &AppHandle) {
    use tauri_plugin_updater::UpdaterExt;
    let handle = app.clone();
    tauri::async_runtime::spawn(async move {
        let result = match handle.updater() {
            Ok(updater) => updater.check().await.map_err(|e| e.to_string()),
            Err(e) => Err(e.to_string()),
        };
        match result {
            Ok(Some(update)) => notify(
                &handle,
                "An update is ready",
                &format!("Version {} installs automatically the next time you open the app.", update.version),
            ),
            Ok(None) => notify(&handle, "You're up to date", &format!("Version {} is the latest.", env!("CARGO_PKG_VERSION"))),
            Err(_) => notify(&handle, "Couldn't check for updates", "Please check your internet connection and try again."),
        }
    });
}

/// macOS-only native application menu. Restores the standard menu bar so that
/// the WebView gets working Edit shortcuts (Cmd+C/V/X/A/Z) — without an Edit
/// submenu, WKWebView-based apps silently lose clipboard keyboard shortcuts —
/// plus About, Services, Hide/Quit, a Cmd+R Reload, Fullscreen and Window
/// controls. Windows/Linux are intentionally left with no app menu so the
/// chromeless thin-client UX is unchanged (the tray menu still applies there).
#[cfg(target_os = "macos")]
fn setup_app_menu(app: &AppHandle) -> tauri::Result<()> {
    use tauri::menu::SubmenuBuilder;

    let app_menu = SubmenuBuilder::new(app, "OET with Dr. Hesham")
        .about(None)
        .separator()
        .services()
        .separator()
        .hide()
        .hide_others()
        .show_all()
        .separator()
        .quit()
        .build()?;

    let edit_menu = SubmenuBuilder::new(app, "Edit")
        .undo()
        .redo()
        .separator()
        .cut()
        .copy()
        .paste()
        .select_all()
        .build()?;

    let reload = MenuItemBuilder::with_id("menu-reload", "Reload")
        .accelerator("CmdOrCtrl+R")
        .build(app)?;
    let view_menu = SubmenuBuilder::new(app, "View")
        .item(&reload)
        .separator()
        .fullscreen()
        .build()?;

    let window_menu = SubmenuBuilder::new(app, "Window")
        .minimize()
        .separator()
        .close_window()
        .build()?;

    let menu = MenuBuilder::new(app)
        .items(&[&app_menu, &edit_menu, &view_menu, &window_menu])
        .build()?;
    app.set_menu(menu)?;

    app.on_menu_event(|app, event| {
        if event.id().as_ref() == "menu-reload" {
            if let Some(win) = app.get_webview_window("main") {
                let _ = win.eval("location.reload()");
            }
        }
    });
    Ok(())
}

pub fn run() {
    let app = tauri::Builder::default()
        // single-instance must be the first plugin registered.
        .plugin(tauri_plugin_single_instance::init(|app, argv, _cwd| {
            shell::show_main(app);
            for arg in argv {
                if arg.starts_with("oet-prep://") {
                    handle_deep_link_url(app, &arg);
                }
            }
        }))
        .plugin(tauri_plugin_deep_link::init())
        .plugin(tauri_plugin_notification::init())
        .plugin(tauri_plugin_opener::init())
        .plugin(tauri_plugin_updater::Builder::new().build())
        // Size and position only: visibility and maximise are applied by shell::reveal_main,
        // so a hidden main window is never shown (or maximised) before its first paint.
        .plugin(
            tauri_plugin_window_state::Builder::default()
                .with_state_flags(
                    tauri_plugin_window_state::StateFlags::all()
                        - tauri_plugin_window_state::StateFlags::VISIBLE
                        - tauri_plugin_window_state::StateFlags::MAXIMIZED
                        - tauri_plugin_window_state::StateFlags::FULLSCREEN,
                )
                .with_denylist(&["splash"])
                .build(),
        )
        .plugin(tauri_plugin_autostart::init(
            tauri_plugin_autostart::MacosLauncher::LaunchAgent,
            None,
        ))
        .plugin(
            tauri_plugin_global_shortcut::Builder::new()
                .with_handler(|app, _shortcut, event| {
                    if event.state == ShortcutState::Pressed {
                        shell::show_main(app);
                    }
                })
                .build(),
        )
        .manage(RuntimeState::default())
        .manage(commands::SpeakingAudioState::default())
        .invoke_handler(tauri::generate_handler![
            attestation::sign_video_challenge,
            commands::runtime_info,
            commands::open_external,
            commands::secret_get,
            commands::secret_set,
            commands::secret_delete,
            commands::secret_status,
            commands::offline_cache_store,
            commands::offline_cache_get,
            commands::offline_cache_delete,
            commands::offline_cache_list,
            commands::offline_cache_clear,
            commands::show_notification,
            commands::get_dropped_file_info,
            commands::speaking_audio_start,
            commands::speaking_audio_stop,
            commands::speaking_audio_get_blob,
            commands::speaking_audio_discard,
            commands::updater_check,
            commands::updater_install,
            commands::app_relaunch,
            commands::hard_reload,
            commands::set_capture_protection,
            shell::splash_continue,
            shell::window_ready,
            shell::shell_update,
        ])
        .on_window_event(|window, event| {
            if let WindowEvent::CloseRequested { api, .. } = event {
                match window.label() {
                    "main" => {
                        if shell::on_close_requested(window.app_handle()) {
                            api.prevent_close();
                        }
                    }
                    // Alt+F4 / Cmd+Q on the splash before the app appeared: quit, so a
                    // hidden main window is never left running with no way back.
                    "splash" if !shell::is_revealed(window.app_handle()) => window.app_handle().exit(0),
                    _ => {}
                }
            }
            if matches!(
                event,
                WindowEvent::Focused(_) | WindowEvent::Resized(_) | WindowEvent::Moved(_)
            ) {
                emit_window_state(&window.app_handle().clone());
            }
        })
        .setup(|app| {
            let handle = app.handle().clone();

            let user_data = app
                .path()
                .app_data_dir()
                .unwrap_or_else(|_| std::env::temp_dir());

            // Capture Rust panics to <app_data>/logs/desktop.log. Packaged builds
            // run with windows_subsystem="windows" (no console), so without this a
            // panic would vanish silently.
            {
                let log_dir = user_data.join("logs");
                let _ = std::fs::create_dir_all(&log_dir);
                let panic_log = log_dir.join("desktop.log");
                let default_hook = std::panic::take_hook();
                std::panic::set_hook(Box::new(move |info| {
                    if let Ok(mut f) = std::fs::OpenOptions::new()
                        .create(true)
                        .append(true)
                        .open(&panic_log)
                    {
                        use std::io::Write;
                        let _ = writeln!(f, "[oet-desktop panic] {info}");
                    }
                    default_hook(info);
                }));
            }

            app.manage(shell::ShellState::load(&user_data));

            // Resolve the remote URLs (bundled config, overridable by env).
            let resource_dir = app
                .path()
                .resource_dir()
                .unwrap_or_else(|_| std::env::temp_dir());
            let config = runtime::load_runtime_config(&resource_dir, &user_data);
            let remote_url = runtime::resolve_web_url(&config);
            {
                let state = handle.state::<RuntimeState>();
                *state.renderer_url.lock().unwrap() = Some(remote_url.clone());
                *state.active_backend_url.lock().unwrap() = config.public_api_base_url.clone();
                *state.agent_gateway_url.lock().unwrap() = config.agent_gateway_base_url.clone();
            }

            // A small bundled splash (index.html) appears at once and probes the
            // server (or shows the offline/retry screen). Meanwhile the main window
            // loads the live app HIDDEN on the brand background; the bridge calls
            // window_ready after the first paint and shell::reveal_main swaps them,
            // so the learner never sees a white page.
            #[cfg_attr(not(windows), allow(unused_mut))]
            let mut splash =
                WebviewWindowBuilder::new(app, "splash", WebviewUrl::App("index.html".into()))
                    .title("OET with Dr. Hesham")
                    .inner_size(640.0, 520.0)
                    .resizable(false)
                    .decorations(false)
                    .center()
                    .background_color(BRAND_BG)
                    .initialization_script(splash_script(&remote_url));
            #[cfg(windows)]
            {
                splash = splash.additional_browser_args(WEBVIEW2_ARGS);
            }
            splash.build()?;

            let guard_remote = remote_url.clone();
            let start_url: Url = remote_url
                .parse()
                .map_err(|e| format!("invalid remote url {remote_url}: {e}"))?;
            #[cfg_attr(not(windows), allow(unused_mut))]
            let mut builder =
                WebviewWindowBuilder::new(app, "main", WebviewUrl::External(start_url))
                    .title("OET with Dr. Hesham")
                    .inner_size(1440.0, 980.0)
                    .min_inner_size(1200.0, 800.0)
                    .visible(false)
                    .background_color(BRAND_BG)
                    .zoom_hotkeys_enabled(true)
                    .initialization_script(bridge_script(&remote_url))
                    .on_navigation(move |url| {
                        if is_allowed_origin(url, &guard_remote) {
                            return true;
                        }
                        // External http(s) link → open in the system browser, block
                        // the in-app navigation (treat the remote page as untrusted).
                        if matches!(url.scheme(), "http" | "https") {
                            let _ = tauri_plugin_opener::open_url(url.as_str(), None::<&str>);
                        }
                        false
                    });

            // WebView2 (Windows) tuning. NOTE: additional_browser_args REPLACES
            // Tauri's defaults, so the default --disable-features set is re-specified
            // here before appending ours.
            //
            //  • --use-fake-ui-for-media-stream: Speaking-module mic capture. WebView2
            //    denies getUserMedia by default unless the host grants it. The window
            //    is already locked to the trusted origin + bundled splash (see
            //    is_allowed_origin / on_navigation), so auto-accepting the media prompt
            //    for this first-party app is safe.
            //
            //  • --disable-gpu-compositing + --disable-direct-composition-video-overlays:
            //    CRITICAL for video playback under screen-capture protection. By default
            //    Chromium promotes hardware-decoded video onto a SEPARATE DirectComposition
            //    overlay/swapchain plane (MPO) that DWM scans out INDEPENDENTLY of the
            //    window's composited surface. Our SetWindowDisplayAffinity(
            //    WDA_EXCLUDEFROMCAPTURE) protection (commands::set_capture_protection)
            //    applies to the window surface, so that separate plane is dropped from the
            //    protected path — the user sees a BLACK rectangle where the video should be
            //    (stream loads, duration/controls/watermark render, only the frame is black).
            //    --disable-gpu-compositing removes the GPU compositor so there is NO
            //    independent video plane: the frame composites INTO the window surface that
            //    WDA protects — the user sees the video AND capture stays black. It keeps
            //    hardware DECODE (unlike --disable-gpu, which would also risk the native-HLS
            //    black-screen regression). --disable-direct-composition-video-overlays is
            //    kept as belt-and-suspenders. NOTE the overlay switch ALONE is NOT enough on
            //    WebView2/Edge (MicrosoftEdge/WebView2Feedback#5574: video still routes
            //    through a DComp swapchain; --disable-gpu-compositing is the lever proven to
            //    fix it there). Do NOT add --disable-gpu or --disable-direct-composition
            //    (WebView2 blank-screen / perf risk). A bare
            //    --disable-features=DirectCompositionVideoOverlays is a NO-OP (no such
            //    base::Feature). macOS uses NSWindow.sharingType and is unaffected.
            // macOS: capture-protected (NSWindow.sharingType = None) from the moment
            // the window exists and for its whole life — never dependent on the
            // remote page asking; commands::set_capture_protection refuses to lift
            // it. Windows keeps per-playback protection: WDA_EXCLUDEFROMCAPTURE
            // makes the window vanish from shares, which would break screen sharing
            // in the in-app Zoom classes on every page.
            #[cfg(target_os = "macos")]
            {
                builder = builder.content_protected(true);
            }

            #[cfg(windows)]
            {
                builder = builder.additional_browser_args(WEBVIEW2_ARGS);
            }

            #[cfg_attr(not(target_os = "macos"), allow(unused_variables))]
            let window = builder.build()?;
            #[cfg(target_os = "macos")]
            disable_picture_in_picture(&window);

            shell::start_splash_watchdog(&handle);
            startup_update(&handle);

            if handle.state::<shell::ShellState>().settings.lock().unwrap().global_hotkey {
                // Another app may own the shortcut already; the app works without it.
                let _ = handle.global_shortcut().register(shell::HOTKEY);
            }

            // Deep links arriving while the app runs (macOS open-url & runtime registration).
            {
                let handle = handle.clone();
                app.deep_link().on_open_url(move |event| {
                    for url in event.urls() {
                        handle_deep_link_url(&handle, url.as_str());
                    }
                });
            }
            #[cfg(any(windows, target_os = "linux"))]
            {
                // Dev builds aren't registered by an installer — register at runtime.
                if tauri::is_dev() {
                    let _ = app.deep_link().register_all();
                }
            }

            // Hosted Windows CI runners do not expose an interactive shell tray.
            // The launch smoke opts out of tray registration only for that
            // headless probe; production builds retain the native tray menu.
            if std::env::var_os("OET_DESKTOP_SKIP_TRAY").is_none() {
                setup_tray(&handle)?;
            }

            // macOS: install the native app menu (Edit shortcuts, About, Reload).
            // Windows/Linux keep the chromeless UX (no app menu).
            #[cfg(target_os = "macos")]
            setup_app_menu(&handle)?;

            Ok(())
        })
        .build(tauri::generate_context!())
        .expect("error while building OET with Dr. Hesham desktop");

    app.run(|_handle, _event| {
        // macOS: clicking the Dock icon while the window is hidden in the tray brings it back.
        #[cfg(target_os = "macos")]
        if let tauri::RunEvent::Reopen { .. } = _event {
            shell::show_main(_handle);
        }
    });
}

/// Startup update check (production updater config lives in tauri.conf.json;
/// OET_UPDATER_URL overrides for testing). Runs once the main window is shown,
/// so the page is there to receive the "update available" event.
/// Automatic update at every launch, while the splash is on screen: if the feed
/// has a newer signed build it is downloaded, installed and the app restarts, so
/// nobody depends on a working page (or a click) to get a fix. A slow or offline
/// check gives up after 10 s and the app opens normally.
fn startup_update(handle: &AppHandle) {
    if cfg!(debug_assertions) || std::env::var("OET_UPDATER_TEST").is_ok() {
        return;
    }
    use tauri_plugin_updater::UpdaterExt;
    let handle = handle.clone();
    tauri::async_runtime::spawn(async move {
        let checked = match handle
            .updater_builder()
            .timeout(std::time::Duration::from_secs(10))
            .build()
        {
            Ok(updater) => updater.check().await,
            Err(e) => {
                eprintln!("[oet-desktop] startup update: build error: {e}");
                return;
            }
        };
        let mut update = match checked {
            Ok(Some(update)) => update,
            Ok(None) => return,
            Err(e) => return eprintln!("[oet-desktop] startup update: check error: {e}"),
        };
        let state = handle.state::<shell::ShellState>();
        if state.revealed.load(std::sync::atomic::Ordering::SeqCst) {
            return; // already in use: the in-app prompt handles it
        }
        state.updating.store(true, std::sync::atomic::Ordering::SeqCst);
        let version = update.version.clone();
        eprintln!("[oet-desktop] startup update: installing {version}");
        shell::splash_status(&handle, &format!("Updating to version {version}…"));
        update.timeout = Some(std::time::Duration::from_secs(300));
        let progress_handle = handle.clone();
        let progress_version = version.clone();
        let mut received: u64 = 0;
        let mut last_pct: u64 = 0;
        let result = update
            .download_and_install(
                move |chunk, total| {
                    received += chunk as u64;
                    if let Some(total) = total.filter(|t| *t > 0) {
                        let pct = (received * 100 / total).min(100);
                        if pct >= last_pct + 5 {
                            last_pct = pct;
                            shell::splash_status(
                                &progress_handle,
                                &format!("Updating to version {progress_version}… {pct}%"),
                            );
                        }
                    }
                },
                || {},
            )
            .await;
        match result {
            Ok(()) => {
                shell::splash_status(&handle, "Restarting…");
                handle.restart();
            }
            Err(e) => {
                eprintln!("[oet-desktop] startup update failed: {e}");
                shell::update_finished(&handle);
            }
        }
    });
}

pub(crate) fn start_update_check(handle: &AppHandle) {
    use tauri_plugin_updater::UpdaterExt;
    let handle = handle.clone();
    tauri::async_runtime::spawn(async move {
        let builder = match std::env::var("OET_UPDATER_URL") {
            Ok(url) => match url.parse() {
                Ok(parsed) => match handle.updater_builder().endpoints(vec![parsed]) {
                    Ok(b) => b,
                    Err(e) => return eprintln!("[oet-desktop] updater endpoints error: {e}"),
                },
                Err(e) => return eprintln!("[oet-desktop] updater url parse error: {e}"),
            },
            Err(_) => handle.updater_builder(),
        };
        let updater = match builder.build() {
            Ok(u) => u,
            Err(e) => return eprintln!("[oet-desktop] updater build error: {e}"),
        };
        // OET_UPDATER_TEST=1 downloads + verifies the minisign
        // signature but stops before the NSIS install (so the
        // round-trip can be proven without mutating the system).
        let test_mode = std::env::var("OET_UPDATER_TEST").as_deref() == Ok("1");
        match updater.check().await {
            Ok(Some(update)) => {
                eprintln!(
                    "[oet-desktop] update available: {} -> {}",
                    update.current_version, update.version
                );
                if test_mode {
                    let downloaded = std::sync::atomic::AtomicUsize::new(0);
                    match update
                        .download(
                            |chunk, total| {
                                let prev = downloaded.fetch_add(chunk, std::sync::atomic::Ordering::Relaxed);
                                // Log roughly every 10 MB to avoid per-chunk spam.
                                if prev / 10_485_760 != (prev + chunk) / 10_485_760 {
                                    eprintln!("[oet-desktop] update download: {}/{total:?}", prev + chunk);
                                }
                            },
                            || eprintln!("[oet-desktop] UPDATER-TEST: download+verify finished (signature valid)"),
                        )
                        .await
                    {
                        Ok(bytes) => eprintln!(
                            "[oet-desktop] UPDATER-TEST: PASS — downloaded+verified {} bytes (install skipped)",
                            bytes.len()
                        ),
                        Err(e) => eprintln!("[oet-desktop] UPDATER-TEST: FAIL download/verify error: {e}"),
                    }
                } else if handle.get_webview_window("main").is_none() {
                    // No page to drive the update (the main window failed to start):
                    // install natively and restart, so a broken build can heal itself.
                    eprintln!("[oet-desktop] no main window: installing {} natively", update.version);
                    if update.download_and_install(|_, _| {}, || {}).await.is_ok() {
                        handle.restart();
                    }
                } else {
                    // Prompt-first (no silent install): signal the page that an
                    // update exists. The in-app UI (Check-for-updates dialog and,
                    // when the server gate forces it, the forced-update overlay)
                    // drives the actual download+install via the updater_* commands.
                    if let Some(win) = handle.get_webview_window("main") {
                        let detail = serde_json::json!({
                            "phase": "available",
                            "version": update.version,
                            "currentVersion": update.current_version,
                            "notes": update.body,
                        });
                        if let Ok(detail_str) = serde_json::to_string(&detail) {
                            let _ = win.eval(format!(
                                "window.dispatchEvent(new CustomEvent('desktop:update-available', {{ detail: {detail_str} }}))"
                            ));
                        }
                    }
                }
            }
            Ok(None) => eprintln!("[oet-desktop] updater: no update available"),
            Err(e) => eprintln!("[oet-desktop] updater check error: {e}"),
        }
    });
}

/// wry turns WKWebView picture-in-picture ON for every webview (private KVC key
/// `allowsPictureInPictureMediaPlayback`). A PiP window floats outside this
/// capture-protected NSWindow and outside the watermark overlay, and WebKit has no
/// `picture-in-picture` Permissions-Policy, so an iframe `allow` list can't stop
/// it — switch the preference back off natively.
#[cfg(target_os = "macos")]
fn disable_picture_in_picture(window: &tauri::WebviewWindow) {
    let _ = window.with_webview(|webview| {
        use objc2::runtime::AnyObject;
        use objc2::{class, msg_send};
        // SAFETY: inner() is the live WKWebView*; with_webview runs this on the main
        // thread. configuration/preferences return the webview's live WKPreferences.
        unsafe {
            let wk_webview = webview.inner() as *mut AnyObject;
            let configuration: *mut AnyObject = msg_send![wk_webview, configuration];
            let preferences: *mut AnyObject = msg_send![configuration, preferences];
            let no: *mut AnyObject = msg_send![class!(NSNumber), numberWithBool: false];
            let key: *mut AnyObject = msg_send![
                class!(NSString),
                stringWithUTF8String: c"allowsPictureInPictureMediaPlayback".as_ptr()
            ];
            let _: () = msg_send![preferences, setValue: no, forKey: key];
        }
    });
}

/// Globals the bundled splash reads: platform, remote URL and app version.
fn splash_script(remote_url: &str) -> String {
    let platform = match std::env::consts::OS {
        "windows" => "win32",
        "macos" => "darwin",
        other => other,
    };
    let remote_literal = serde_json::to_string(remote_url).unwrap_or_else(|_| "\"\"".into());
    format!(
        "globalThis.__OET_DESKTOP__ = {{ platform: '{platform}', tauri: '{}' }};\nglobalThis.__OET_REMOTE__ = {remote_literal};\nglobalThis.__OET_VERSION__ = '{}';\n",
        tauri::VERSION,
        env!("CARGO_PKG_VERSION")
    )
}

fn bridge_script(remote_url: &str) -> String {
    let platform = match std::env::consts::OS {
        "windows" => "win32",
        "macos" => "darwin",
        other => other,
    };
    // serde_json::to_string yields a safely-quoted JS string literal for the URL.
    let remote_literal = serde_json::to_string(remote_url).unwrap_or_else(|_| "\"\"".into());
    format!(
        "globalThis.__OET_DESKTOP__ = {{ platform: '{platform}', tauri: '{}' }};\nglobalThis.__OET_REMOTE__ = {remote_literal};\n{}",
        tauri::VERSION,
        BRIDGE_JS
    )
}

#[cfg(test)]
mod tests {
    use super::is_allowed_origin;
    use tauri::Url;

    const REMOTE: &str = "https://app.oetwithdrhesham.co.uk";

    fn allowed(url: &str) -> bool {
        is_allowed_origin(&Url::parse(url).unwrap(), REMOTE)
    }

    #[test]
    fn keeps_the_protected_bunny_player_in_the_window() {
        assert!(allowed(
            "https://iframe.mediadelivery.net/embed/123/abc?token=t&expires=1"
        ));
        assert!(allowed("https://player.mediadelivery.net/embed/123/abc"));
        assert!(allowed("about:blank"));
        assert!(allowed("about:srcdoc"));
        assert!(allowed("https://app.oetwithdrhesham.co.uk/videos/abc"));
    }

    #[test]
    fn still_routes_everything_else_out() {
        assert!(!allowed("http://iframe.mediadelivery.net/embed/123/abc"));
        assert!(!allowed(
            "https://iframe.mediadelivery.net.evil.example/embed"
        ));
        assert!(!allowed("https://evil.example/?u=iframe.mediadelivery.net"));
        assert!(!allowed("https://www.youtube.com/watch?v=x"));
        assert!(!allowed("http://app.oetwithdrhesham.co.uk/"));
        assert!(!allowed("about:config"));
        assert!(!allowed("file:///etc/passwd"));
    }
}
