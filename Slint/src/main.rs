// Ledgerline desktop (Slint) over the C# prototype's local REST API.
// The UI thread never waits on HTTP: calls run on worker threads and come back through the event loop.
#![windows_subsystem = "windows"]

mod ai;
mod bench;
mod chat;
mod dates;
mod desc;
mod http;
mod num;
mod snap;
mod table;
mod user;
mod view;

use std::cell::{Cell, RefCell};
use std::fs::OpenOptions;
use std::io::Write;
use std::rc::Rc;
use std::time::{Duration, Instant, SystemTime, UNIX_EPOCH};

use serde_json::Value;
use slint::{ComponentHandle, ModelRc, RenderingState, SharedString, Timer, VecModel};

slint::include_modules!();

// ---------- app state (UI thread only) ----------

struct App {
    ui: slint::Weak<AppWindow>,
    api: Rc<RefCell<String>>,
    dec: Rc<Cell<u32>>,
    lcy: String,
    last_open: (Instant, String),
    busy: u32,
}

thread_local! {
    static APP: RefCell<Option<App>> = const { RefCell::new(None) };
    static RENDER_MARK: RefCell<Option<(Instant, String)>> = const { RefCell::new(None) };
}

fn app<R>(f: impl FnOnce(&mut App) -> R) -> Option<R> {
    APP.with(|a| a.borrow_mut().as_mut().map(f))
}

pub(crate) fn win() -> Option<AppWindow> {
    app(|a| a.ui.upgrade()).flatten()
}

pub(crate) fn api() -> String {
    app(|a| a.api.borrow().clone()).unwrap_or_default()
}

pub(crate) fn api_rc() -> Rc<RefCell<String>> {
    app(|a| a.api.clone()).unwrap_or_default()
}

pub(crate) fn dec() -> u32 {
    app(|a| a.dec.get()).unwrap_or(2)
}

/// The company's local currency code.
pub(crate) fn lcy() -> String {
    app(|a| a.lcy.clone()).unwrap_or_default()
}

// ---------- background calls ----------

/// Run `job` on a worker thread; `done` runs back on the UI thread.
pub(crate) fn run_bg<T: Send + 'static>(job: impl FnOnce() -> T + Send + 'static, done: impl FnOnce(T) + Send + 'static) {
    std::thread::spawn(move || {
        let r = job();
        let _ = slint::invoke_from_event_loop(move || done(r));
    });
}

pub(crate) fn busy(delta: i32) {
    let n = app(|a| {
        a.busy = (a.busy as i32 + delta).max(0) as u32;
        a.busy
    })
    .unwrap_or(0);
    if let Some(ui) = win() {
        ui.global::<Shell>().set_busy(n > 0);
    }
}

pub(crate) fn status(text: String, error: bool) {
    if error {
        log_line(&format!("ERROR {}", text));
    }
    if let Some(ui) = win() {
        let s = ui.global::<Shell>();
        s.set_status(text.into());
        s.set_status_error(error);
    }
}

/// Mark that the next rendered frame shows `label`; the frame time is logged.
pub(crate) fn mark_render(label: String) {
    RENDER_MARK.with(|m| *m.borrow_mut() = Some((Instant::now(), label)));
}

/// LL_TRACE=1: timing lines on stderr and in metrics.log (grid clicks and edits).
pub(crate) fn tracing() -> bool {
    static ON: std::sync::OnceLock<bool> = std::sync::OnceLock::new();
    *ON.get_or_init(|| std::env::var("LL_TRACE").map(|x| x == "1").unwrap_or(false))
}

/// One timing line: `what` took the time since `t0`.
pub(crate) fn trace(what: &str, t0: Instant) {
    if tracing() {
        let line = format!("trace {}: {:.1} ms", what, ms(t0.elapsed()));
        eprintln!("{}", line);
        log_line(&line);
    }
}

/// Under LL_TRACE: the next rendered frame is logged with the time since `t0`.
pub(crate) fn trace_render(what: &str, t0: Instant) {
    if tracing() {
        RENDER_MARK.with(|m| *m.borrow_mut() = Some((t0, format!("trace {}", what))));
    }
}

pub(crate) fn log_line(s: &str) {
    let path = std::env::current_exe()
        .ok()
        .and_then(|p| p.parent().map(|d| d.join("metrics.log")))
        .unwrap_or_else(|| "metrics.log".into());
    if let Ok(mut f) = OpenOptions::new().create(true).append(true).open(path) {
        let now = SystemTime::now().duration_since(UNIX_EPOCH).map(|d| d.as_millis()).unwrap_or(0);
        let _ = writeln!(f, "[{}] {}", now, s);
    }
}

pub(crate) fn ms(d: Duration) -> f64 {
    d.as_secs_f64() * 1000.0
}

fn s(v: &Value, k: &str) -> String {
    match v.get(k) {
        Some(Value::String(x)) => x.clone(),
        Some(Value::Number(n)) => n.to_string(),
        Some(Value::Bool(b)) => if *b { "是".into() } else { "否".into() },
        _ => String::new(),
    }
}

/// A double-click on a link cell must not open the same thing twice.
pub(crate) fn first_open(key: &str) -> bool {
    app(|a| {
        let again = a.last_open.1 == key && a.last_open.0.elapsed() < Duration::from_millis(600);
        a.last_open = (Instant::now(), key.to_string());
        !again
    })
    .unwrap_or(true)
}

// ---------- companies ----------

fn load_companies(then_reload: bool) {
    let base = api();
    busy(1);
    run_bg(
        move || http::get(&base, "/api/ui/data/companies"),
        move |res| {
            busy(-1);
            let Some(ui) = win() else { return };
            match res {
                Err(e) => status(format!("公司列表：{}", e), true),
                Ok(r) => {
                    let list = r.json["rows"].as_array().cloned().unwrap_or_default();
                    let companies: Vec<Company> = list.iter().map(|c| Company { code: s(c, "code").into(), name: s(c, "name").into(), currency: s(c, "currency").into() }).collect();
                    let sh = ui.global::<Shell>();
                    sh.set_companies(ModelRc::new(VecModel::from(companies)));
                    if let Some(open) = list.iter().find(|c| c.get("open").and_then(|b| b.as_bool()).unwrap_or(false)) {
                        let d = open.get("amountDecimals").and_then(|x| x.as_u64()).unwrap_or(2) as u32;
                        let cur = s(open, "currency");
                        app(|a| {
                            a.dec.set(d);
                            a.lcy = cur.clone();
                        });
                        sh.set_company_code(s(open, "code").into());
                        sh.set_company_name(s(open, "name").into());
                        sh.set_right_text(format!("{} · 本位币 {} · 金额 {} 位小数", s(open, "code"), cur, d).into());
                        user::load(s(open, "code"));
                        chat::set_company(s(open, "code"));
                    }
                    log_line(&format!("companies: {:.0} ms", r.ms));
                    if then_reload {
                        view::refresh();
                    }
                }
            }
        },
    );
}

fn open_company(code: String) {
    let base = api();
    busy(1);
    status(format!("正在打开公司 {}…", code), false);
    run_bg(
        move || http::post_json(&base, "/api/ui/run/company-open", &serde_json::json!({ "params": { "code": code }, "preview": false })).map_err(|e| e.error),
        move |res| {
            busy(-1);
            match res {
                Err(e) => status(format!("打开公司：{}", e), true),
                Ok(r) => {
                    status(format!("已打开 {}（{:.0} ms）", s(&r.json["result"], "name"), r.ms), false);
                    load_companies(true);
                }
            }
        },
    );
}

// ---------- startup ----------

fn arg_value(args: &[String], name: &str) -> Option<String> {
    args.iter().position(|a| a == name).and_then(|i| args.get(i + 1).cloned())
}

fn main() -> Result<(), slint::PlatformError> {
    let t0 = Instant::now();
    let args: Vec<String> = std::env::args().collect();
    let api_base = arg_value(&args, "--api").unwrap_or_else(|| "http://localhost:5187".into());
    let _ = slint::BackendSelector::new().backend_name("winit".into()).renderer_name("femtovg".into()).select();
    log_line(&format!("---- start pid={} api={}", std::process::id(), api_base));
    http::set_force_json(args.iter().any(|a| a == "--json"));

    // 1. Window and shared state.
    let ui = AppWindow::new()?;
    let api = Rc::new(RefCell::new(api_base.clone()));
    let dec = Rc::new(Cell::new(2u32));
    APP.with(|a| {
        *a.borrow_mut() = Some(App {
            ui: ui.as_weak(),
            api,
            dec,
            lcy: String::new(),
            last_open: (Instant::now() - Duration::from_secs(5), String::new()),
            busy: 0,
        })
    });

    // AI chat on the home page (key only from env / %APPDATA%\Ledgerline\config.toml; never logged).
    if let Some((api_rc, dec_rc)) = app(|a| (a.api.clone(), a.dec.clone())) {
        chat::init(&ui, ai::load_config(arg_value(&args, "--model")), api_rc, dec_rc);
    }

    // 2. Dates: one parser and one set of presets for every date field.
    let work = dates::work_date();
    ui.global::<DateLogic>().on_parse(move |t| dates::parse(&t, work).into());
    ui.global::<DateLogic>().on_preset(move |i| {
        let (from, to) = dates::preset(i, work);
        DateRange { from: from.into(), to: to.into() }
    });

    // 3. Callbacks: tables, menu and described pages, company switch, current user.
    wire_tables(&ui);
    view::init(&ui);
    ui.global::<Shell>().on_open_company(|code| open_company(code.to_string()));
    ui.global::<Shell>().on_pick_user(|id| user::pick(id.to_string()));

    // 4. Frame timing: first frame, and the first frame after each data load.
    {
        let first = Rc::new(Cell::new(false));
        let frame_start = Rc::new(Cell::new(None::<Instant>));
        let res = ui.window().set_rendering_notifier(move |state, _| match state {
            RenderingState::BeforeRendering => frame_start.set(Some(Instant::now())),
            RenderingState::AfterRendering => {
                let frame = frame_start.take().map(|s| ms(s.elapsed())).unwrap_or(0.0);
                if tracing() && frame > 30.0 {
                    eprintln!("trace slow frame: {:.1} ms", frame);
                }
                if !first.get() {
                    first.set(true);
                    log_line(&format!("first frame after {:.1} ms (from main), frame {:.1} ms", ms(t0.elapsed()), frame));
                }
                if let Some((t, label)) = RENDER_MARK.with(|m| m.borrow_mut().take()) {
                    let line = format!("render {}: {:.1} ms after data, frame {:.1} ms", label, ms(t.elapsed()), frame);
                    if tracing() {
                        eprintln!("{}", line);
                    }
                    log_line(&line);
                }
            }
            _ => {}
        });
        if let Err(e) = res {
            log_line(&format!("rendering notifier unavailable: {:?}", e));
        }
    }

    // 5. Initial load: companies (the menu loads in view::init).
    load_companies(false);

    if args.iter().any(|a| a == "--minimized") {
        let w = ui.as_weak();
        Timer::single_shot(Duration::from_millis(50), move || {
            if let Some(ui) = w.upgrade() {
                ui.window().set_minimized(true);
            }
        });
    }
    // --size 1280x800: the window's logical size (layout checks).
    let size = arg_value(&args, "--size").and_then(|v| v.split_once('x').and_then(|(w, h)| Some((w.parse::<f32>().ok()?, h.parse::<f32>().ok()?))));
    if let Some((w, h)) = size {
        ui.window().set_size(slint::LogicalSize::new(w, h));
    }
    if args.iter().any(|a| a == "--bench") {
        bench::bench(&ui);
    }
    if let Some(dir) = arg_value(&args, "--shots") {
        bench::shots(&ui, dir);
    }

    ui.run()
}

// ---------- tables: selection, copy, resize, auto-fit and hover of the described pages (view.rs) ----------

fn wire_tables(ui: &AppWindow) {
    let t = ui.global::<Tables>();
    t.on_select(|id, i, ctrl, shift| {
        if view::manages(&id) {
            view::select(&id, i.max(0) as usize, ctrl, shift);
        }
    });
    t.on_select_all(|id| {
        if view::manages(&id) {
            view::select_all(&id);
        }
    });
    // Ctrl+C: selected rows as tab-separated text with a header line (pastes into Excel / ONLYOFFICE).
    t.on_copy_text(|id| {
        if !view::manages(&id) {
            return SharedString::new();
        }
        let out = view::copy_text(&id);
        if !out.is_empty() {
            status(format!("已复制 {} 行", out.lines().count().saturating_sub(1)), false);
        }
        out.into()
    });
    t.on_resize(|id, j, w| {
        if view::manages(&id) {
            view::resize(&id, j as usize, w);
        }
    });
    t.on_autofit(|id, j| {
        if view::manages(&id) {
            view::autofit(&id, j as usize);
        }
    });
    t.on_layout(|id, w| {
        if view::manages(&id) {
            view::layout(&id, w);
        }
    });
    t.on_hover(|id, i, x, ax, ay| {
        if view::manages(&id) {
            view::hover(&id, i, x, ax, ay);
        }
    });
    t.on_unhover(|_| view::unhover());
}
