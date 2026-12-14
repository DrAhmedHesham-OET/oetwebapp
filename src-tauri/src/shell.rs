// Desktop feel (plan 14 Dec 2026): splash -> hidden main window -> reveal on first
// paint, close-to-tray, tray state, native notifications from the page, theme and
// taskbar progress. Everything the remote page can ask for here only affects this
// app's OWN window, tray and notifications.

use std::path::PathBuf;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::Mutex;
use std::time::{Duration, Instant};

use serde::{Deserialize, Serialize};
use serde_json::json;
use tauri::{AppHandle, Manager};
use tauri_plugin_notification::NotificationExt;

use crate::runtime::RuntimeState;

/// Local preferences kept in `<app_data>/desktop-settings.json`.
#[derive(Serialize, Deserialize, Clone)]
#[serde(rename_all = "camelCase", default)]
pub struct DesktopSettings {
    /// None until the learner answers the first close question.
    pub close_to_tray: Option<bool>,
    pub global_hotkey: bool,
    pub maximized: bool,
    pub last_route: Option<String>,
}

impl Default for DesktopSettings {
    fn default() -> Self {
        Self { close_to_tray: None, global_hotkey: true, maximized: false, last_route: None }
    }
}

pub struct ShellState {
    pub settings: Mutex<DesktopSettings>,
    path: PathBuf,
    pub started: Instant,
    pub revealed: AtomicBool,
    /// Set while the startup update downloads and installs; the main window waits.
    pub updating: AtomicBool,
    reveal_pending: Mutex<Option<String>>,
    /// Set once the splash has reported anything (reachable, offline, ...).
    splash_reported: AtomicBool,
    /// Set while the close question is on screen; a second X click then quits.
    close_question_since: Mutex<Option<Instant>>,
    notify_times: Mutex<Vec<Instant>>,
}

pub const HOTKEY: &str = "CommandOrControl+Shift+O";
const READY_TIMEOUT: Duration = Duration::from_secs(25);
const SPLASH_SILENT_TIMEOUT: Duration = Duration::from_secs(60);

impl ShellState {
    pub fn load(app_data: &std::path::Path) -> Self {
        let path = app_data.join("desktop-settings.json");
        let settings = std::fs::read_to_string(&path)
            .ok()
            .and_then(|raw| serde_json::from_str(&raw).ok())
            .unwrap_or_default();
        Self {
            settings: Mutex::new(settings),
            path,
            started: Instant::now(),
            revealed: AtomicBool::new(false),
            updating: AtomicBool::new(false),
            reveal_pending: Mutex::new(None),
            splash_reported: AtomicBool::new(false),
            close_question_since: Mutex::new(None),
            notify_times: Mutex::new(Vec::new()),
        }
    }

    pub fn save(&self) {
        let snapshot = self.settings.lock().unwrap().clone();
        if let Ok(raw) = serde_json::to_string_pretty(&snapshot) {
            if let Some(dir) = self.path.parent() {
                let _ = std::fs::create_dir_all(dir);
            }
            let _ = std::fs::write(&self.path, raw);
        }
    }
}

fn dispatch(app: &AppHandle, event: &str, detail: serde_json::Value) {
    if let Some(win) = app.get_webview_window("main") {
        if let Ok(detail) = serde_json::to_string(&detail) {
            let _ = win.eval(format!(
                "window.dispatchEvent(new CustomEvent('{event}', {{ detail: {detail} }}))"
            ));
        }
    }
}

pub fn is_revealed(app: &AppHandle) -> bool {
    app.state::<ShellState>().revealed.load(Ordering::SeqCst)
}

/// If the splash never reports at all (its script failed), show the app anyway
/// rather than leaving the learner on a splash forever.
pub fn start_splash_watchdog(app: &AppHandle) {
    let handle = app.clone();
    std::thread::spawn(move || {
        std::thread::sleep(SPLASH_SILENT_TIMEOUT);
        if !handle.state::<ShellState>().splash_reported.load(Ordering::SeqCst) {
            reveal_main(&handle, "splash-silent");
        }
    });
}

/// Brings the main window to the front (tray, hotkey, dock icon, second launch).
pub fn show_main(app: &AppHandle) {
    let state = app.state::<ShellState>();
    if !state.revealed.load(Ordering::SeqCst) {
        if let Some(splash) = app.get_webview_window("splash") {
            let _ = splash.set_focus();
        }
        return;
    }
    if let Some(win) = app.get_webview_window("main") {
        let _ = win.show();
        let _ = win.unminimize();
        let _ = win.set_focus();
    }
}

/// Shows the main window once (first paint, timeout or "Open anyway") and closes the splash.
pub fn reveal_main(app: &AppHandle, reason: &str) {
    let state = app.state::<ShellState>();
    if app.get_webview_window("main").is_none() {
        // Never close the splash with nothing to show (that quits the app). Still
        // check for updates: start_update_check installs natively when there is no page.
        eprintln!("[oet-desktop] main window missing at reveal ({reason})");
        crate::start_update_check(app);
        return;
    }
    if state.updating.load(Ordering::SeqCst) {
        // An update is installing: keep the splash up, reveal afterwards if it fails.
        *state.reveal_pending.lock().unwrap() = Some(reason.to_string());
        return;
    }
    if state.revealed.swap(true, Ordering::SeqCst) {
        return;
    }
    if let Some(win) = app.get_webview_window("main") {
        let _ = win.show();
        if state.settings.lock().unwrap().maximized {
            let _ = win.maximize();
        }
        let _ = win.set_focus();
    }
    if let Some(splash) = app.get_webview_window("splash") {
        let _ = splash.close();
    }
    let ms = state.started.elapsed().as_millis() as u64;
    dispatch(
        app,
        "desktop:startup",
        json!({ "ms": ms, "reason": reason, "appVersion": env!("CARGO_PKG_VERSION"), "platform": std::env::consts::OS }),
    );
    crate::start_update_check(app);
}

fn navigate_main_home(app: &AppHandle) {
    let base = app.state::<RuntimeState>().renderer_url.lock().unwrap().clone();
    if let (Some(base), Some(win)) = (base, app.get_webview_window("main")) {
        if let Ok(url) = base.parse() {
            let _ = win.navigate(url);
        }
    }
}

/// Called by the bundled splash: the server answered ("reachable"), the learner
/// retried after an offline screen ("retry"), chose "Open anyway", quit, or the
/// splash is showing its offline card ("offline").
#[tauri::command]
pub fn splash_continue(app: AppHandle, reason: String) {
    app.state::<ShellState>().splash_reported.store(true, Ordering::SeqCst);
    match reason.as_str() {
        "quit" => app.exit(0),
        // The offline / old-Safari card is on screen: wait for the learner.
        "offline" => {}
        "open-anyway" => {
            navigate_main_home(&app);
            reveal_main(&app, "open-anyway");
        }
        other => {
            if other == "retry" {
                navigate_main_home(&app);
            }
            let handle = app.clone();
            std::thread::spawn(move || {
                std::thread::sleep(READY_TIMEOUT);
                reveal_main(&handle, "timeout");
            });
        }
    }
}

/// Called by the injected bridge once the live app has painted.
#[tauri::command]
pub fn window_ready(app: AppHandle) {
    reveal_main(&app, "ready");
}

#[derive(Deserialize, Default)]
#[serde(rename_all = "camelCase", default)]
pub struct ShellReport {
    route: Option<String>,
    theme: Option<String>,
    unread: Option<u32>,
    notify: Option<Notify>,
    /// The learner's answer to the first close question: true = keep running in the tray.
    close_choice: Option<bool>,
    toggle_fullscreen: Option<bool>,
    /// Taskbar/dock progress 0-100; anything else clears it.
    progress: Option<i64>,
}

#[derive(Deserialize)]
struct Notify {
    title: String,
    body: String,
}

fn clean_route(route: &str) -> Option<String> {
    let ok = route.starts_with('/')
        && !route.starts_with("//")
        && route.len() <= 300
        && route.chars().all(|c| c.is_ascii_alphanumeric() || "/-_.[]".contains(c));
    let skip = ["/sign-in", "/sign-up", "/login", "/register", "/verify", "/reset", "/forgot"]
        .iter()
        .any(|p| route.starts_with(p));
    (ok && !skip && route != "/").then(|| route.to_string())
}

fn clip(text: &str, max: usize) -> String {
    text.chars().take(max).collect()
}

#[tauri::command]
pub fn shell_update(app: AppHandle, report: ShellReport) {
    let state = app.state::<ShellState>();
    let main = app.get_webview_window("main");

    if let Some(route) = report.route.as_deref().and_then(clean_route) {
        state.settings.lock().unwrap().last_route = Some(route);
    }
    if let (Some(theme), Some(win)) = (report.theme.as_deref(), main.as_ref()) {
        let theme = match theme {
            "dark" => Some(tauri::Theme::Dark),
            "light" => Some(tauri::Theme::Light),
            _ => None,
        };
        let _ = win.set_theme(theme);
    }
    if let Some(unread) = report.unread {
        crate::set_tray_unread(&app, unread);
        #[cfg(target_os = "macos")]
        if let Some(win) = main.as_ref() {
            let _ = win.set_badge_count(if unread > 0 { Some(unread as i64) } else { None });
        }
    }
    if let Some(n) = report.notify {
        // At most 5 notifications per 10 minutes, whatever the page asks for.
        let mut times = state.notify_times.lock().unwrap();
        times.retain(|t| t.elapsed() < Duration::from_secs(600));
        if times.len() < 5 {
            times.push(Instant::now());
            let _ = app.notification().builder().title(clip(&n.title, 120)).body(clip(&n.body, 400)).show();
        }
    }
    if let Some(keep) = report.close_choice {
        *state.close_question_since.lock().unwrap() = None;
        state.settings.lock().unwrap().close_to_tray = Some(keep);
        state.save();
        if keep {
            hide_to_tray(&app, true);
        } else {
            app.exit(0);
        }
    }
    if report.toggle_fullscreen == Some(true) {
        if let Some(win) = main.as_ref() {
            let on = win.is_fullscreen().unwrap_or(false);
            let _ = win.set_fullscreen(!on);
        }
    }
    if let (Some(p), Some(win)) = (report.progress, main.as_ref()) {
        use tauri::window::{ProgressBarState, ProgressBarStatus};
        let bar = if (0..=100).contains(&p) {
            ProgressBarState { status: Some(ProgressBarStatus::Normal), progress: Some(p as u64) }
        } else {
            ProgressBarState { status: Some(ProgressBarStatus::None), progress: None }
        };
        let _ = win.set_progress_bar(bar);
    }
}

fn hide_to_tray(app: &AppHandle, first_time: bool) {
    if let Some(win) = app.get_webview_window("main") {
        let _ = win.hide();
    }
    if first_time {
        let _ = app
            .notification()
            .builder()
            .title("OET with Dr. Hesham is still running")
            .body("Open it again from the tray icon. To quit, use Quit in the tray menu.")
            .show();
    }
}

/// X on the main window: keep running in the tray, quit, or ask once.
/// Returns true when the close must be prevented.
pub fn on_close_requested(app: &AppHandle) -> bool {
    let state = app.state::<ShellState>();
    if let Some(win) = app.get_webview_window("main") {
        state.settings.lock().unwrap().maximized = win.is_maximized().unwrap_or(false);
    }
    state.save();
    let choice = state.settings.lock().unwrap().close_to_tray;
    match choice {
        Some(true) => {
            hide_to_tray(app, false);
            true
        }
        Some(false) => {
            app.exit(0);
            false
        }
        None => {
            let mut asked = state.close_question_since.lock().unwrap();
            let pending = asked.is_some_and(|t| t.elapsed() < Duration::from_secs(120));
            if pending || !state.revealed.load(Ordering::SeqCst) {
                // Second X while the question is open (or the page never loaded): quit.
                drop(asked);
                app.exit(0);
                return false;
            }
            *asked = Some(Instant::now());
            drop(asked);
            dispatch(app, "desktop:close-choice", json!({}));
            true
        }
    }
}

/// Shows a line of text on the splash (used by the automatic startup update).
pub fn splash_status(app: &AppHandle, text: &str) {
    if let Some(splash) = app.get_webview_window("splash") {
        if let Ok(js) = serde_json::to_string(text) {
            let _ = splash.eval(format!(
                "(function(){{var s=document.getElementById('status');if(s)s.textContent={js};}})()"
            ));
        }
    }
}

/// The startup update finished without restarting: let the app open normally.
pub fn update_finished(app: &AppHandle) {
    let state = app.state::<ShellState>();
    state.updating.store(false, Ordering::SeqCst);
    let pending = state.reveal_pending.lock().unwrap().take();
    if let Some(reason) = pending {
        reveal_main(app, &reason);
    }
}
