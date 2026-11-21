// Ledgerline desktop (Slint) over the C# prototype's local REST API.
// The UI thread never waits on HTTP: calls run on worker threads and come back through the event loop.
#![windows_subsystem = "windows"]

mod ai;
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
use std::collections::{BTreeMap, HashSet};
use std::fs::OpenOptions;
use std::io::Write;
use std::rc::Rc;
use std::time::{Duration, Instant, SystemTime, UNIX_EPOCH};

use serde_json::Value;
use slint::{ComponentHandle, Model, ModelRc, RenderingState, SharedString, Timer, VecModel};

use table::{PagedModel, Row};

slint::include_modules!();

// ---------- app state (UI thread only) ----------

struct App {
    ui: slint::Weak<AppWindow>,
    api: Rc<RefCell<String>>,
    dec: Rc<Cell<u32>>,
    lcy: String,
    items_query: Rc<RefCell<String>>,
    items: Rc<PagedModel>,
    category_codes: Vec<String>,
    columns: Vec<(&'static str, Rc<VecModel<ColumnDef>>)>,
    last_open: (Instant, String),
    loaded: HashSet<String>,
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

fn amt(v: &Value, k: &str) -> i128 {
    v.get(k).map(num::of).unwrap_or(0)
}

fn q(params: &[(&str, String)]) -> String {
    params
        .iter()
        .filter(|(_, v)| !v.is_empty())
        .map(|(k, v)| format!("{}={}", k, http::enc(v)))
        .collect::<Vec<_>>()
        .join("&")
}

// ---------- the native items page (server-paged) ----------

fn item_row(v: &Value, d: u32) -> Row {
    let blocked = s(v, "blocked");
    Row {
        cells: vec![
            s(v, "no").into(),
            s(v, "item").into(),
            s(v, "type").into(),
            s(v, "category").into(),
            s(v, "baseUnit").into(),
            s(v, "costingMethod").into(),
            num::fmt_flex(amt(v, "unitPrice"), d).into(),
            num::fmt_flex(amt(v, "inventory"), 0).into(),
            num::fmt(amt(v, "value"), d).into(),
            if blocked == "否" { SharedString::new() } else { blocked.into() },
        ],
        key: s(v, "no"),
        aux: s(v, "item"),
        muted: false,
        bold: false,
        indent: 0,
        links: Vec::new(),
        raw: Default::default(),
    }
}

/// The items list asks for page `p` (0-based) of generation `gen`.
fn make_fetch(api: Rc<RefCell<String>>, query: Rc<RefCell<String>>, dec: Rc<Cell<u32>>, page_size: usize) -> table::Fetch {
    Box::new(move |gen, p| {
        let base = api.borrow().clone();
        let path = format!("{}&page={}&pageSize={}", query.borrow(), p + 1, page_size);
        let d = dec.get();
        busy(1);
        run_bg(
            move || {
                let r = http::get(&base, &path)?;
                let t = Instant::now();
                let rows: Vec<Row> = r.json.get("items").and_then(|x| x.as_array()).map(|a| a.iter().map(|v| item_row(v, d)).collect()).unwrap_or_default();
                Ok::<_, String>((r, rows, ms(t.elapsed())))
            },
            move |res| {
                busy(-1);
                page_done(gen, p, res);
            },
        );
    })
}

fn items_model() -> Option<Rc<PagedModel>> {
    app(|a| a.items.clone())
}

fn page_done(gen: u64, p: usize, res: Result<(http::Reply, Vec<Row>, f64), String>) {
    let Some(model) = items_model() else { return };
    let Some(ui) = win() else { return };
    let st = ui.global::<ItemsState>();
    match res {
        Err(e) => {
            model.failed(gen, p);
            st.set_loading(false);
            status(format!("商品：{}", e), true);
        }
        Ok((r, rows, convert_ms)) => {
            let total = r.json.get("total").and_then(|x| x.as_u64()).unwrap_or(0) as usize;
            let n = rows.len();
            if !model.arrived(gen, p, total, rows) {
                return;
            }
            st.set_loading(false);
            log_line(&format!("商品 第 {} 页 {} 行：{:.0} ms（服务器 {} ms，{} KB，转换 {:.1} ms）", p + 1, n, r.ms, s(&r.json, "ms"), r.bytes / 1024, convert_ms));
            mark_render(format!("items page {}", p + 1));
            status(format!("商品：{} 行 · {:.0} ms", total, r.ms), false);
            st.set_count_text(format!("共 {} 条", total).into());
        }
    }
}

fn reload_items() {
    let Some(ui) = win() else { return };
    let st = ui.global::<ItemsState>();
    let type_f = match st.get_type_index() {
        1 => "库存",
        2 => "服务",
        3 => "非库存",
        _ => "",
    };
    let blocked = match st.get_blocked_index() {
        1 => "none",
        2 => "any",
        3 => "blocked",
        4 => "sales",
        5 => "purchase",
        _ => "",
    };
    let cat = app(|a| {
        let i = st.get_category_index();
        if i > 0 { a.category_codes.get(i as usize - 1).cloned().unwrap_or_default() } else { String::new() }
    })
    .unwrap_or_default();
    let sort = match st.get_sort_col() {
        1 => "name",
        3 => "category",
        6 => "price",
        7 => "inventory",
        8 => "value",
        _ => "no",
    };
    let query = format!(
        "/api/items?{}",
        q(&[
            ("search", st.get_search().trim().to_string()),
            ("type", type_f.into()),
            ("blocked", blocked.into()),
            ("category", cat),
            ("sort", sort.into()),
            ("desc", if st.get_sort_asc() { String::new() } else { "true".into() }),
        ])
    );
    st.set_loading(true);
    st.set_selected(-1);
    st.set_scroll_y(0.0);
    let model = app(|a| {
        *a.items_query.borrow_mut() = query;
        a.items.clone()
    });
    if let Some(m) = model {
        m.reload();
    }
}

// ---------- item card ----------

fn field(label: &str, value: String, numeric: bool, more: bool) -> Field {
    Field { label: label.into(), value: value.into(), numeric, more }
}

fn fields(v: Vec<Field>) -> ModelRc<Field> {
    ModelRc::new(VecModel::from(v))
}

fn fact(label: &str, a: String, b: String) -> FactRow {
    FactRow { label: label.into(), a: a.into(), b: b.into() }
}

fn factbox(title: &str, head_a: &str, head_b: &str, rows: Vec<FactRow>) -> FactBoxData {
    FactBoxData { title: title.into(), head_a: head_a.into(), head_b: head_b.into(), rows: ModelRc::new(VecModel::from(rows)) }
}

fn build_item_card(no: &str, it: &Value, led: &Value, d: u32) -> CardData {
    let yes = |k: &str| it.get(k).and_then(|b| b.as_bool()).unwrap_or(false);
    let yn = |b: bool| if b { "是".to_string() } else { "否".to_string() };
    let unit = s(it, "baseUnit");
    let qty = amt(it, "inventory");
    let general = TabData {
        title: "常规".into(),
        summary: format!("{} · {} · {}", s(it, "type"), unit, s(it, "category")).into(),
        left: fields(vec![
            field("编号", no.into(), false, false),
            field("名称", s(it, "item"), false, false),
            field("类型", s(it, "type"), false, false),
            field("基本计量单位", unit.clone(), false, false),
            field("追踪代码", s(it, "trackingCode"), false, true),
        ]),
        right: fields(vec![
            field("商品分类", s(it, "category"), false, false),
            field("已冻结", yn(yes("blocked")), false, false),
            field("销售冻结", yn(yes("salesBlocked")), false, true),
            field("采购冻结", yn(yes("purchaseBlocked")), false, true),
        ]),
        has_more: true,
    };
    let inventory = TabData {
        title: "库存".into(),
        summary: format!("库存 {} {}", num::fmt_flex(qty, 0), unit).into(),
        left: fields(vec![
            field("库存数量", num::fmt_flex(qty, 0), true, false),
            field("库存价值", num::fmt(amt(it, "value"), d), true, false),
        ]),
        right: fields(vec![field("批次/序列号行数", it.get("tracking").and_then(|t| t.as_array()).map(|a| a.len()).unwrap_or(0).to_string(), true, false)]),
        has_more: false,
    };
    let costing = TabData {
        title: "成本与过账".into(),
        summary: format!("{} · 单位成本 {}", s(it, "costingMethod"), num::fmt_flex(amt(it, "unitCost"), d)).into(),
        left: fields(vec![
            field("计价方法", s(it, "costingMethod"), false, false),
            field("单位成本", num::fmt_flex(amt(it, "unitCost"), d), true, false),
            field("上次直接成本", num::fmt_flex(amt(it, "lastDirectCost"), d), true, false),
            field("标准成本", num::fmt_flex(amt(it, "standardCost"), d), true, true),
            field("间接成本率 %", num::fmt_flex(amt(it, "indirectCostPercent"), 0), true, true),
            field("成本已调整", yn(yes("costIsAdjusted")), false, true),
        ]),
        right: fields(vec![
            field("一般产品过账组", s(it, "genProdPostingGroup"), false, false),
            field("库存过账组", s(it, "inventoryPostingGroup"), false, false),
            field("增值税产品过账组", s(it, "vatProdPostingGroup"), false, false),
            field("预扣税产品过账组", s(it, "whtProdPostingGroup"), false, true),
        ]),
        has_more: true,
    };
    let pricing = TabData {
        title: "价格与销售".into(),
        summary: format!("单价 {}", num::fmt_flex(amt(it, "unitPrice"), d)).into(),
        left: fields(vec![
            field("单价", num::fmt_flex(amt(it, "unitPrice"), d), true, false),
            field("销售价", num::fmt_flex(amt(it, "priceForSales"), d), true, false),
            field("利润率 %", num::fmt_flex(amt(it, "profitPercent"), 0), true, false),
        ]),
        right: fields(vec![field("价格/利润计算", s(it, "priceProfitCalc"), false, true)]),
        has_more: true,
    };

    // FactBoxes from the item ledger: in/out this year vs all time, value by account, lots on hand.
    let year = dates::work_date().format("%Y").to_string();
    let (mut in_y, mut out_y, mut in_all, mut out_all, mut n_y, mut n_all) = (0i128, 0i128, 0i128, 0i128, 0, 0);
    let (mut cost_y, mut cost_all) = (0i128, 0i128);
    let mut last = String::new();
    if let Some(es) = led.get("entries").and_then(|x| x.as_array()) {
        for e in es {
            let q = amt(e, "qty");
            let date = s(e, "date");
            let this_year = date.starts_with(&year);
            let value: i128 = e.get("values").and_then(|x| x.as_array()).map(|vs| vs.iter().map(|v| amt(v, "amount")).sum()).unwrap_or(0);
            n_all += 1;
            if q >= 0 { in_all += q } else { out_all -= q; cost_all -= value }
            if this_year {
                n_y += 1;
                if q >= 0 { in_y += q } else { out_y -= q; cost_y -= value }
            }
            if date > last {
                last = date;
            }
        }
    }
    let stats = factbox(
        "统计",
        &year,
        "全部",
        vec![
            fact("入库数量", num::fmt_flex(in_y, 0), num::fmt_flex(in_all, 0)),
            fact("出库数量", num::fmt_flex(out_y, 0), num::fmt_flex(out_all, 0)),
            fact("出库成本", num::fmt(cost_y, d), num::fmt(cost_all, d)),
            fact("商品分类账分录", n_y.to_string(), n_all.to_string()),
        ],
    );
    let details = factbox(
        "商品明细 — 库存",
        "",
        "",
        vec![
            fact("库存数量", num::fmt_flex(amt(led, "qty"), 0), String::new()),
            fact("库存价值", num::fmt(amt(led, "value"), d), String::new()),
            fact("单位成本", num::fmt_flex(amt(it, "unitCost"), d), String::new()),
            fact("最后过账日期", if last.is_empty() { "—".into() } else { last }, String::new()),
        ],
    );
    let by_acc: Vec<FactRow> = led
        .get("valueByAccount")
        .and_then(|x| x.as_object())
        .map(|o| o.iter().map(|(k, v)| fact(k, num::fmt(num::of(v), d), String::new())).collect())
        .unwrap_or_default();
    let mut boxes = vec![details, stats];
    if !by_acc.is_empty() {
        boxes.push(factbox("按科目的库存价值", "", "", by_acc));
    }
    if let Some(tr) = it.get("tracking").and_then(|t| t.as_array()).filter(|a| !a.is_empty()) {
        let rows = tr
            .iter()
            .take(30)
            .map(|x| {
                let lot = [s(x, "lot"), s(x, "serial")].into_iter().filter(|z| !z.is_empty()).collect::<Vec<_>>().join(" / ");
                fact(&format!("{} @ {}", lot, s(x, "location")), num::fmt_flex(amt(x, "qty"), 0), String::new())
            })
            .collect();
        boxes.push(factbox("现有批次/序列号", "", "", rows));
    }

    let badge = if yes("blocked") { "已冻结" } else if yes("salesBlocked") || yes("purchaseBlocked") { "部分冻结" } else { "" };
    CardData {
        caption: "商品卡片".into(),
        caption_en: "Item Card".into(),
        no: no.into(),
        name: s(it, "item").into(),
        badge: badge.into(),
        tabs: ModelRc::new(VecModel::from(vec![general, inventory, costing, pricing])),
        factboxes: ModelRc::new(VecModel::from(boxes)),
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

fn open_item(i: i32) {
    let Some(model) = items_model() else { return };
    let Some(row) = model.row(i.max(0) as usize) else { return };
    if !first_open(&format!("item:{}", row.key)) {
        return;
    }
    // The described Item Card (BC: Item Card) when the server has it; else the built-in card below.
    if view::has_page("inv.item.card") {
        view::open("inv.item.card", BTreeMap::from([("no".to_string(), row.key.clone())]));
        return;
    }
    let Some(ui) = win() else { return };
    let st = ui.global::<ItemsState>();
    st.set_card(CardData { caption: "商品卡片".into(), caption_en: "Item Card".into(), no: row.key.clone().into(), name: row.aux.clone().into(), ..Default::default() });
    st.set_card_loading(true);
    st.set_card_open(true);
    let (base, no, d) = (api(), row.key.clone(), dec());
    let t0 = Instant::now();
    busy(1);
    run_bg(
        move || {
            let a = http::get(&base, &format!("/api/items/{}", http::enc(&no)))?;
            let b = http::get(&base, &format!("/api/item-ledger?item={}", http::enc(&no)))?;
            let t = Instant::now();
            let card = (a.ms, b.ms, no.clone());
            Ok::<_, String>((a.json, b.json, card, t))
        },
        move |res| {
            busy(-1);
            let Some(ui) = win() else { return };
            let st = ui.global::<ItemsState>();
            st.set_card_loading(false);
            match res {
                Err(e) => status(format!("商品卡片：{}", e), true),
                Ok((it, led, (ma, mb, no), _)) => {
                    let t = Instant::now();
                    st.set_card(build_item_card(&no, &it, &led, d));
                    let build = ms(t.elapsed());
                    let line = format!("商品卡片 {}：商品 {:.0} ms + 分类账 {:.0} ms，组装 {:.1} ms，共 {:.0} ms", no, ma, mb, build, ms(t0.elapsed()));
                    log_line(&line);
                    mark_render(format!("item card {}", no));
                    status(line, false);
                }
            }
        },
    );
}

// ---------- companies ----------

fn load_companies(then_reload: bool) {
    let base = api();
    busy(1);
    run_bg(
        move || http::get(&base, "/api/companies"),
        move |res| {
            busy(-1);
            let Some(ui) = win() else { return };
            match res {
                Err(e) => status(format!("公司列表：{}", e), true),
                Ok(r) => {
                    let list = r.json.as_array().cloned().unwrap_or_default();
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
                        app(|a| a.loaded.clear());
                        load_categories();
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
        move || http::post(&base, &format!("/api/companies/{}/open", http::enc(&code))),
        move |res| {
            busy(-1);
            match res {
                Err(e) => status(format!("打开公司：{}", e), true),
                Ok(r) => {
                    status(format!("已打开 {}（{:.0} ms）", s(&r.json, "name"), r.ms), false);
                    if let Some(ui) = win() {
                        ui.global::<ItemsState>().set_card_open(false);
                        ui.global::<ItemsState>().set_category_index(0);
                    }
                    load_companies(true);
                }
            }
        },
    );
}

fn load_categories() {
    let base = api();
    run_bg(
        move || http::get(&base, "/api/item-categories"),
        move |res| {
            let Some(ui) = win() else { return };
            if let Ok(r) = res {
                let list = r.json.as_array().cloned().unwrap_or_default();
                let mut names: Vec<SharedString> = vec!["全部分类".into()];
                let mut codes = Vec::new();
                for c in &list {
                    let level = c.get("level").and_then(|x| x.as_u64()).unwrap_or(0) as usize;
                    let desc = s(c, "description");
                    names.push(format!("{}{}", "　".repeat(level), if desc.is_empty() { s(c, "code") } else { desc }).into());
                    codes.push(s(c, "code"));
                }
                app(|a| a.category_codes = codes);
                ui.global::<ItemsState>().set_categories(ModelRc::new(VecModel::from(names)));
            }
        },
    );
}

/// A native page became visible: the first visit (per company) loads its data.
pub(crate) fn page_shown(id: &str) {
    let first = app(|a| a.loaded.insert(id.to_string())).unwrap_or(false);
    if first && id == "inv.items" {
        reload_items();
    }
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
    let items_query = Rc::new(RefCell::new(String::new()));
    let items = PagedModel::new(200);
    items.set_fetch(make_fetch(api.clone(), items_query.clone(), dec.clone(), 200));
    let columns = column_specs();
    for (id, m) in &columns {
        if *id == "items" {
            ui.global::<ItemsState>().set_columns(ModelRc::from(m.clone()));
        }
    }
    ui.global::<ItemsState>().set_rows(ModelRc::from(items.clone()));
    APP.with(|a| {
        *a.borrow_mut() = Some(App {
            ui: ui.as_weak(),
            api,
            dec,
            lcy: String::new(),
            items_query,
            items,
            category_codes: Vec::new(),
            columns: columns.clone(),
            last_open: (Instant::now() - Duration::from_secs(5), String::new()),
            loaded: HashSet::new(),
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

    // 3. Callbacks: tables, menu and described pages, company switch, the native items page.
    wire_tables(&ui);
    view::init(&ui);
    ui.global::<Shell>().on_page_shown(|id| page_shown(&id));
    ui.global::<Shell>().on_open_company(|code| open_company(code.to_string()));
    ui.global::<Shell>().on_pick_user(|id| user::pick(id.to_string()));

    let st = ui.global::<ItemsState>();
    st.on_reload(reload_items);
    st.on_open(open_item);
    {
        let w = ui.as_weak();
        st.on_sort_clicked(move |c, _add| {
            let Some(ui) = w.upgrade() else { return };
            let st = ui.global::<ItemsState>();
            if st.get_sort_col() == c {
                st.set_sort_asc(!st.get_sort_asc());
            } else {
                st.set_sort_col(c);
                st.set_sort_asc(true);
            }
            reload_items();
        });
    }

    // 4. Frame timing: first frame, and the first frame after each data load.
    {
        let first = Rc::new(Cell::new(false));
        let frame_start = Rc::new(Cell::new(None::<Instant>));
        let res = ui.window().set_rendering_notifier(move |state, _| match state {
            RenderingState::BeforeRendering => frame_start.set(Some(Instant::now())),
            RenderingState::AfterRendering => {
                let frame = frame_start.take().map(|s| ms(s.elapsed())).unwrap_or(0.0);
                if !first.get() {
                    first.set(true);
                    log_line(&format!("first frame after {:.1} ms (from main), frame {:.1} ms", ms(t0.elapsed()), frame));
                }
                if let Some((t, label)) = RENDER_MARK.with(|m| m.borrow_mut().take()) {
                    log_line(&format!("render {}: {:.1} ms after data, frame {:.1} ms", label, ms(t.elapsed()), frame));
                }
            }
            _ => {}
        });
        if let Err(e) = res {
            log_line(&format!("rendering notifier unavailable: {:?}", e));
        }
    }

    // 5. Initial load: companies and categories (the menu loads in view::init).
    load_companies(false);
    load_categories();

    if args.iter().any(|a| a == "--minimized") {
        let w = ui.as_weak();
        Timer::single_shot(Duration::from_millis(50), move || {
            if let Some(ui) = w.upgrade() {
                ui.window().set_minimized(true);
            }
        });
    }
    if args.iter().any(|a| a == "--bench") {
        bench(&ui);
    }
    // --size 1280x800: the window's logical size (layout checks).
    let size = arg_value(&args, "--size").and_then(|v| v.split_once('x').and_then(|(w, h)| Some((w.parse::<f32>().ok()?, h.parse::<f32>().ok()?))));
    if let Some((w, h)) = size {
        ui.window().set_size(slint::LogicalSize::new(w, h));
    }
    if let Some(dir) = arg_value(&args, "--shots") {
        if size.map(|(w, _)| w < 1400.0).unwrap_or(false) {
            shots_narrow(&ui, dir);
        } else {
            shots(&ui, dir);
        }
    }

    ui.run()
}

// ---------- scripted runs: --bench (timings to metrics.log) and --shots <dir> (PNGs), both quit at the end ----------

type Step = (u64, Box<dyn Fn(&AppWindow)>);

fn run_steps(ui: &AppWindow, steps: Vec<Step>) {
    fn run(w: slint::Weak<AppWindow>, steps: Rc<Vec<Step>>, i: usize) {
        let Some((delay, _)) = steps.get(i) else { return };
        Timer::single_shot(Duration::from_millis(*delay), move || {
            if let Some(ui) = w.upgrade() {
                (steps[i].1)(&ui);
            }
            run(w, steps, i + 1);
        });
    }
    run(ui.as_weak(), Rc::new(steps), 0);
}

fn p(pairs: &[(&str, &str)]) -> BTreeMap<String, String> {
    pairs.iter().map(|(k, v)| (k.to_string(), v.to_string())).collect()
}

fn bench(ui: &AppWindow) {
    let mut steps: Vec<Step> = Vec::new();
    let mut add = |delay: u64, f: Box<dyn Fn(&AppWindow)>| steps.push((delay, f));
    add(1500, Box::new(|_| view::open("gl.chart", p(&[]))));
    add(1500, Box::new(|_| view::open("gl.entries", p(&[]))));
    add(1500, Box::new(|ui| {
        let n = ui.global::<PageState>().get_rows().row_count();
        log_line(&format!("bench: gl entries rows={}", n));
        ui.global::<PageState>().set_scroll_y(-(n as f32 * 26.0 / 2.0));
    }));
    // Back restores the list: same rows, same scroll position.
    add(800, Box::new(|ui| {
        log_line(&format!("bench: gl entries scroll before card = {:.0}", ui.global::<PageState>().get_scroll_y()));
        view::open("doc.trade", p(&[("no", "SI-001")]));
    }));
    add(1500, Box::new(|_| view::back()));
    add(1500, Box::new(|ui| log_line(&format!("bench: gl entries scroll after back = {:.0}", ui.global::<PageState>().get_scroll_y()))));
    // Cut-off text shows in full on hover.
    add(100, Box::new(|_| view::open("ar.entries", p(&[]))));
    add(1500, Box::new(|ui| {
        for x in [300.0, 520.0, 600.0, 700.0] {
            view::hover("page", 6, x, 0.0, 0.0);
            let t = ui.global::<Tip>();
            log_line(&format!("bench: hover x={} shown={} text={}", x, t.get_shown(), t.get_text()));
        }
        view::unhover();
    }));
    add(1500, Box::new(|_| view::open("ar.customers", p(&[]))));
    add(1500, Box::new(|_| view::open("customer.card", p(&[("no", "C00010")]))));
    add(1500, Box::new(|_| view::open("doc.trade", p(&[("no", "SI-001")]))));
    add(1500, Box::new(|_| view::open("doc.journal", p(&[("no", "JV-001")]))));
    add(1500, Box::new(|_| view::open("gl.navigate", p(&[("doc", "SI-001")]))));
    add(1500, Box::new(|_| view::open("ar.aging", p(&[]))));
    add(1500, Box::new(|_| view::open("gl.chart", p(&[]))));
    add(1500, Box::new(|_| view::back()));
    add(1500, Box::new(|_| view::back()));
    add(1500, Box::new(|_| log_line("bench: done")));
    add(500, Box::new(|_| {
        let _ = slint::quit_event_loop();
    }));
    run_steps(ui, steps);
}

fn shot(ui: &AppWindow, dir: &str, name: &str) {
    let path = format!("{}/{}.png", dir, name);
    if let Err(e) = snap::save(ui, &path) {
        log_line(&format!("shot {} failed: {}", name, e));
    }
}

/// Screenshots of the described pages (run with --size 1440x900 and SLINT_SCALE_FACTOR=1 for 1:1 pixels).
fn shots(ui: &AppWindow, dir: String) {
    let d = Rc::new(dir);
    let mut steps: Vec<Step> = Vec::new();
    let mut add = |delay: u64, f: Box<dyn Fn(&AppWindow)>| steps.push((delay, f));
    let pages: Vec<(&str, &str, Vec<(&str, &str)>)> = vec![
        ("1-chart-of-accounts", "gl.chart", vec![]),
        ("2-gl-entries", "gl.entries", vec![]),
        ("3-customers", "ar.customers", vec![]),
        ("4-customer-card", "customer.card", vec![("no", "C00010")]),
        ("5-sales-invoice", "doc.trade", vec![("no", "SI-001")]),
        ("6-journal", "doc.journal", vec![("no", "CR00002")]),
        ("7-find-entries", "gl.navigate", vec![("doc", "SI-001")]),
        ("8-aged-receivables", "ar.aging", vec![]),
        ("9-trial-balance", "gl.tb", vec![]),
        ("10-customer-entries", "ar.entries", vec![("customer", "C00010")]),
    ];
    add(2500, Box::new(|_| {}));
    let x = d.clone();
    add(100, Box::new(move |ui| shot(ui, &x, "0-ai-home")));
    for (name, page, params) in pages {
        let params = p(&params);
        add(100, Box::new(move |_| view::open(page, params.clone())));
        let x = d.clone();
        add(1800, Box::new(move |ui| shot(ui, &x, name)));
    }
    add(100, Box::new(|_| {
        let _ = slint::quit_event_loop();
    }));
    run_steps(ui, steps);
}

/// The 1280px rule: in a narrower window the amounts stay on screen (run with --size 1280x800).
fn shots_narrow(ui: &AppWindow, dir: String) {
    let d = Rc::new(dir);
    let mut steps: Vec<Step> = Vec::new();
    let mut add = |delay: u64, f: Box<dyn Fn(&AppWindow)>| steps.push((delay, f));
    add(2500, Box::new(|_| {}));
    for (name, page, params) in [("11-gl-entries-1280", "gl.entries", vec![]), ("12-customer-entries-1280", "ar.entries", vec![]), ("13-customers-1280", "ar.customers", vec![]), ("14-sales-invoice-1280", "doc.trade", vec![("no", "SI-001")])] {
        let params = p(&params);
        add(100, Box::new(move |_| view::open(page, params.clone())));
        let x = d.clone();
        add(1800, Box::new(move |ui| shot(ui, &x, name)));
    }
    add(100, Box::new(|_| {
        let _ = slint::quit_event_loop();
    }));
    run_steps(ui, steps);
}

// ---------- shared table behaviour: selection, copy, resize, hover (described pages are handled in view.rs) ----------

fn col(title: &str, width: f32, numeric: bool, sortable: bool, link: bool, stretch: bool, src: i32) -> ColumnDef {
    ColumnDef { title: title.into(), width, numeric, sortable, link, stretch, src, hint: SharedString::new() }
}

fn column_specs() -> Vec<(&'static str, Rc<VecModel<ColumnDef>>)> {
    let m = |v: Vec<ColumnDef>| Rc::new(VecModel::from(v));
    vec![("items", m(vec![
        col("编号", 86.0, false, true, true, false, 0),
        col("名称", 200.0, false, true, false, true, 1),
        col("类型", 64.0, false, false, false, false, 2),
        col("商品分类", 110.0, false, true, false, false, 3),
        col("单位", 52.0, false, false, false, false, 4),
        col("计价方法", 128.0, false, false, false, false, 5),
        col("单价", 104.0, true, true, false, false, 6),
        col("库存", 96.0, true, true, false, false, 7),
        col("库存价值", 124.0, true, true, false, false, 8),
        col("冻结", 92.0, false, false, false, false, 9),
    ]))]
}

fn columns_of(id: &str) -> Option<Rc<VecModel<ColumnDef>>> {
    app(|a| a.columns.iter().find(|(k, _)| *k == id).map(|(_, m)| m.clone())).flatten()
}

/// The selected item rows (only rows already loaded), plus how many were not loaded.
fn selected_items() -> (Vec<Row>, usize) {
    let Some(m) = items_model() else { return (Vec::new(), 0) };
    let sel: Vec<usize> = m.sel.borrow().set.iter().copied().collect();
    let rows: Vec<Row> = sel.iter().filter_map(|i| m.row(*i)).collect();
    let missing = sel.len() - rows.len();
    (rows, missing)
}

/// Status bar: how many item rows are selected and the totals of their amount columns.
fn selection_status() {
    let Some(cols) = columns_of("items") else { return };
    let (rows, missing) = selected_items();
    if rows.len() < 2 && missing == 0 {
        return;
    }
    let d = dec();
    let mut parts = vec![format!("已选 {} 行", rows.len() + missing)];
    for (j, c) in cols.iter().enumerate() {
        if !c.numeric {
            continue;
        }
        let sum: i128 = rows.iter().filter_map(|r| r.cells.get(j)).map(|v| num::parse(&v.replace(',', ""))).sum();
        parts.push(format!("{} 合计 {}", c.title, num::fmt(sum, d)));
    }
    if missing > 0 {
        parts.push(format!("（{} 行尚未加载，未计入）", missing));
    }
    status(parts.join(" · "), false);
}

fn wire_tables(ui: &AppWindow) {
    let t = ui.global::<Tables>();
    t.on_select(|id, i, ctrl, shift| {
        let i = i.max(0) as usize;
        if view::manages(&id) {
            view::select(&id, i, ctrl, shift);
        } else if id == "items" {
            if let Some(m) = items_model() {
                m.select(i, ctrl, shift);
            }
            selection_status();
        }
    });
    t.on_select_all(|id| {
        if view::manages(&id) {
            view::select_all(&id);
        } else if id == "items" {
            if let Some(m) = items_model() {
                m.select_all();
            }
            selection_status();
        }
    });
    // Ctrl+C: selected rows as tab-separated text with a header line (pastes into Excel / ONLYOFFICE).
    t.on_copy_text(|id| {
        if view::manages(&id) {
            let out = view::copy_text(&id);
            if !out.is_empty() {
                status(format!("已复制 {} 行", out.lines().count().saturating_sub(1)), false);
            }
            return out.into();
        }
        let Some(cols) = columns_of(&id) else { return SharedString::new() };
        let (rows, missing) = selected_items();
        if rows.is_empty() {
            return SharedString::new();
        }
        let mut out = cols.iter().map(|c| c.title.to_string()).collect::<Vec<_>>().join("\t");
        for r in &rows {
            out.push_str("\r\n");
            out.push_str(&r.cells.iter().map(|c| c.replace(['\t', '\n'], " ")).collect::<Vec<_>>().join("\t"));
        }
        let note = if missing > 0 { format!("（{} 行尚未加载，未复制）", missing) } else { String::new() };
        status(format!("已复制 {} 行{}", rows.len(), note), false);
        out.into()
    });
    t.on_resize(|id, j, w| {
        if view::manages(&id) {
            return view::resize(&id, j as usize, w);
        }
        if let Some(cols) = columns_of(&id) {
            if let Some(mut c) = cols.row_data(j as usize) {
                c.width = w;
                cols.set_row_data(j as usize, c);
            }
        }
    });
    // Double-click on a header edge: fit the item column to its title and the rows loaded so far.
    t.on_autofit(|id, j| {
        let Some(cols) = columns_of(&id) else { return };
        let j = j as usize;
        let Some(mut c) = cols.row_data(j) else { return };
        let rows: Vec<Row> = items_model().map(|m| m.loaded_rows()).unwrap_or_default();
        let w = |s: &str| s.chars().map(|ch| if ch.is_ascii() { 7.4 } else { 13.4 }).sum::<f32>() + 20.0;
        let mut best = w(&c.title) + 12.0;
        for r in &rows {
            if let Some(v) = r.cells.get(j) {
                best = best.max(w(v));
            }
        }
        c.width = best.clamp(40.0, 600.0);
        cols.set_row_data(j, c);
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
