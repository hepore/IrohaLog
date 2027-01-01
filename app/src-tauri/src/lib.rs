use tauri::menu::{Menu, MenuItem};
use tauri::tray::TrayIconBuilder;
use tauri::{Emitter, Manager, WebviewUrl, WebviewWindowBuilder};

static CHIME: &[u8] = include_bytes!("../chime.wav");

#[cfg(windows)]
#[link(name = "winmm")]
unsafe extern "system" {
    fn PlaySoundW(sound: *const u16, hmod: *mut std::ffi::c_void, flags: u32) -> i32;
}

/// 播放提示音（嵌在 exe 里，不依赖外部文件）
#[tauri::command]
fn play_chime() {
    #[cfg(windows)]
    unsafe {
        // SND_ASYNC | SND_NODEFAULT | SND_MEMORY
        PlaySoundW(CHIME.as_ptr() as *const u16, std::ptr::null_mut(), 0x0001 | 0x0002 | 0x0004);
    }
}

/// 一次性设置窗口位置和大小（原子操作），避免先改大小再挪位造成的一帧闪烁
#[tauri::command]
fn set_pet_geometry(window: tauri::WebviewWindow, x: f64, y: f64, w: f64, h: f64) -> Result<(), String> {
    #[cfg(windows)]
    {
        use windows::Win32::UI::WindowsAndMessaging::{SWP_NOACTIVATE, SWP_NOZORDER, SetWindowPos};
        let hwnd = window.hwnd().map_err(|e| e.to_string())?;
        unsafe {
            SetWindowPos(
                hwnd,
                None,
                x.round() as i32,
                y.round() as i32,
                w.round() as i32,
                h.round() as i32,
                SWP_NOZORDER | SWP_NOACTIVATE,
            )
            .map_err(|e| e.to_string())?;
        }
        Ok(())
    }
    #[cfg(not(windows))]
    {
        let _ = (window, x, y, w, h);
        Ok(())
    }
}

/// 打开账本主窗口：已存在就显示并聚焦，否则新建
fn open_dashboard(app: &tauri::AppHandle) {
    if let Some(w) = app.get_webview_window("main") {
        let _ = w.show();
        let _ = w.unminimize();
        let _ = w.set_focus();
        return;
    }

    let res = WebviewWindowBuilder::new(app, "main", WebviewUrl::App("index.html#/main".into()))
        .title("鲸账 · IrohaLog")
        .inner_size(960.0, 660.0)
        .min_inner_size(760.0, 520.0)
        .center()
        .build();

    if let Err(e) = res {
        let path = std::env::temp_dir().join("irohalog-open-error.txt");
        let _ = std::fs::write(path, format!("{e:?}"));
    }
}

fn toggle_pet(app: &tauri::AppHandle) {
    if let Some(p) = app.get_webview_window("pet") {
        let visible = p.is_visible().unwrap_or(true);
        if visible {
            let _ = p.hide();
        } else {
            let _ = p.show();
            let _ = p.set_focus();
        }
    }
}

#[cfg_attr(mobile, tauri::mobile_entry_point)]
pub fn run() {
    // 进程级设置：禁用 WebView2 后台定时器节流（隐藏时也要按时提醒）。
    // 注意：不能写在某个窗口的 additionalBrowserArgs 里——WebView2 环境是进程共用的，
    // 参数不一致会导致后续新窗口创建失败（0x8007139F）。
    #[cfg(windows)]
    unsafe {
        std::env::set_var(
            "WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS",
            "--disable-background-timer-throttling --disable-backgrounding-occluded-windows --disable-renderer-backgrounding",
        );
    }

    let mut builder = tauri::Builder::default();

    // 单实例必须最先注册：开机自启 + 手动点击不应该出现两只她
    #[cfg(desktop)]
    {
        builder = builder.plugin(tauri_plugin_single_instance::init(|app, _args, _cwd| {
            if let Some(p) = app.get_webview_window("pet") {
                let _ = p.show();
                let _ = p.set_focus();
            }
        }));
    }

    builder
        .plugin(tauri_plugin_opener::init())
        .plugin(tauri_plugin_sql::Builder::default().build())
        .setup(|app| {
            let ledger = MenuItem::with_id(app, "ledger", "打开账本", true, None::<&str>)?;
            let fast = MenuItem::with_id(app, "fast", "演示速度（20×）", true, None::<&str>)?;
            let show = MenuItem::with_id(app, "show", "显示 / 隐藏她", true, None::<&str>)?;
            let quit = MenuItem::with_id(app, "quit", "退出", true, None::<&str>)?;
            let menu = Menu::with_items(app, &[&ledger, &fast, &show, &quit])?;

            TrayIconBuilder::new()
                .icon(app.default_window_icon().unwrap().clone())
                .tooltip("鲸伊吕波 · 鲸账")
                .menu(&menu)
                .show_menu_on_left_click(false)
                .on_menu_event(|app, event| {
                    let id = event.id.as_ref().to_string();
                    match id.as_str() {
                        "quit" => app.exit(0),
                        "ledger" => open_dashboard(app),
                        "show" => toggle_pet(app),
                        _ => {
                            // 其余交给前端（目前只有演示速度）
                            let _ = app.emit_to("pet", "tray", id);
                        }
                    }
                })
                .build(app)?;

            // 开发辅助：设 IROHALOG_OPEN_DASHBOARD=1 启动即开账本，省去点托盘
            if std::env::var("IROHALOG_OPEN_DASHBOARD").ok().as_deref() == Some("1") {
                open_dashboard(app.handle());
            }
            // 开发辅助：设 IROHALOG_HIDE_PET=1 启动即隐藏她，用来验证"隐藏时仍会提醒"
            if std::env::var("IROHALOG_HIDE_PET").ok().as_deref() == Some("1") {
                if let Some(p) = app.get_webview_window("pet") {
                    let _ = p.hide();
                }
            }

            Ok(())
        })
        .invoke_handler(tauri::generate_handler![play_chime, set_pet_geometry])
        .run(tauri::generate_context!())
        .expect("error while running tauri application");
}
