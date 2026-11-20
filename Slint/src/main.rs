// Ledgerline desktop (Slint) over the C# prototype's local REST API.
// The UI thread never waits on HTTP: calls run on worker threads and come back through the event loop.
#![windows_subsystem = "windows"]

mod ai;
mod chat;
mod dates;
mod http;
mod num;
mod snap;
mod table;

use std::cell::{Cell, RefCell};
use std::collections::HashSet;
use std::fs::OpenOptions;
use std::io::Write;
use std::rc::Rc;
use std::time::{Duration, Instant, SystemTime, UNIX_EPOCH};

use serde_json::Value;
use slint::{ComponentHandle, Model, ModelRc, RenderingState, SharedString, Timer, VecModel};

use table::{Key, LocalRow, LocalTable, PagedModel, Row};

slint::include_modules!();

// ---------- app state (UI thread only) ----------

struct App {
    ui: slint::Weak<AppWindow>,
    api: Rc<RefCell<String>>,
    dec: Rc<Cell<u32>>,
    items_query: Rc<RefCell<String>>,
    gl_query: Rc<RefCell<String>>,
    items: Rc<PagedModel>,
    gl: Rc<PagedModel>,
    chart: LocalTable,
    tb: LocalTable,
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

fn win() -> Option<AppWindow> {
    app(|a| a.ui.upgrade()).flatten()
}

fn api() -> String {
    app(|a| a.api.borrow().clone()).unwrap_or_default()
}

fn dec() -> u32 {
    app(|a| a.dec.get()).unwrap_or(2)
}

// ---------- background calls ----------

/// Run `job` on a worker thread; `done` runs back on the UI thread.
fn run_bg<T: Send + 'static>(job: impl FnOnce() -> T + Send + 'static, done: impl FnOnce(T) + Send + 'static) {
    std::thread::spawn(move || {
        let r = job();
        let _ = slint::invoke_from_event_loop(move || done(r));
    });
}

fn busy(delta: i32) {
    let n = app(|a| {
        a.busy = (a.busy as i32 + delta).max(0) as u32;
        a.busy
    })
    .unwrap_or(0);
    if let Some(ui) = win() {
        ui.global::<Shell>().set_busy(n > 0);
    }
}

fn status(text: String, error: bool) {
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
fn mark_render(label: String) {
    RENDER_MARK.with(|m| *m.borrow_mut() = Some((Instant::now(), label)));
}

fn log_line(s: &str) {
    let path = std::env::current_exe()
        .ok()
        .and_then(|p| p.parent().map(|d| d.join("metrics.log")))
        .unwrap_or_else(|| "metrics.log".into());
    if let Ok(mut f) = OpenOptions::new().create(true).append(true).open(path) {
        let now = SystemTime::now().duration_since(UNIX_EPOCH).map(|d| d.as_millis()).unwrap_or(0);
        let _ = writeln!(f, "[{}] {}", now, s);
    }
}

fn ms(d: Duration) -> f64 {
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

/// Split "1001 库存现金" into ("1001", "库存现金").
fn split_label(label: &str) -> (String, String) {
    match label.split_once(' ') {
        Some((c, n)) => (c.to_string(), n.to_string()),
        None => (label.to_string(), String::new()),
    }
}

// ---------- paged pages: items and G/L entries ----------

#[derive(Clone, Copy)]
enum Paged {
    Items,
    Gl,
}

fn paged_model(p: Paged) -> Option<Rc<PagedModel>> {
    app(|a| match p {
        Paged::Items => a.items.clone(),
        Paged::Gl => a.gl.clone(),
    })
}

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
    }
}

fn gl_row(v: &Value, d: u32) -> Row {
    let (_, name) = split_label(&s(v, "account"));
    let reversed = v.get("reversed").and_then(|b| b.as_bool()).unwrap_or(false);
    Row {
        cells: vec![
            s(v, "no").into(),
            s(v, "date").into(),
            s(v, "doc").into(),
            s(v, "accountCode").into(),
            name.into(),
            s(v, "memo").into(),
            num::fmt_nz(amt(v, "debit"), d).into(),
            num::fmt_nz(amt(v, "credit"), d).into(),
            s(v, "contact").into(),
            s(v, "dept").into(),
            s(v, "project").into(),
            s(v, "transaction").into(),
        ],
        key: s(v, "doc"),
        aux: s(v, "date"),
        muted: reversed,
        bold: false,
        indent: 0,
    }
}

/// The fetch function a paged model calls for page `p` (0-based) of generation `gen`.
fn make_fetch(kind: Paged, api: Rc<RefCell<String>>, query: Rc<RefCell<String>>, dec: Rc<Cell<u32>>, page_size: usize) -> table::Fetch {
    Box::new(move |gen, p| {
        let base = api.borrow().clone();
        let path = format!("{}&page={}&pageSize={}", query.borrow(), p + 1, page_size);
        let d = dec.get();
        busy(1);
        run_bg(
            move || {
                let r = http::get(&base, &path)?;
                let t = Instant::now();
                let rows: Vec<Row> = r.json.get("items").and_then(|x| x.as_array()).map(|a| a.iter().map(|v| match kind {
                    Paged::Items => item_row(v, d),
                    Paged::Gl => gl_row(v, d),
                }).collect()).unwrap_or_default();
                Ok::<_, String>((r, rows, ms(t.elapsed())))
            },
            move |res| {
                busy(-1);
                page_done(kind, gen, p, res);
            },
        );
    })
}

fn page_done(kind: Paged, gen: u64, p: usize, res: Result<(http::Reply, Vec<Row>, f64), String>) {
    let Some(model) = paged_model(kind) else { return };
    let Some(ui) = win() else { return };
    let what = match kind {
        Paged::Items => "商品",
        Paged::Gl => "总账分录",
    };
    match res {
        Err(e) => {
            model.failed(gen, p);
            set_loading(&ui, kind, false);
            let hint = if e.contains("HTTP 404") { "（这个 API 还没有此接口：请把原型更新到最新 main 并重启）" } else { "" };
            status(format!("{}：{}{}", what, e, hint), true);
        }
        Ok((r, rows, convert_ms)) => {
            let total = r.json.get("total").and_then(|x| x.as_u64()).unwrap_or(0) as usize;
            let n = rows.len();
            let t = Instant::now();
            if !model.arrived(gen, p, total, rows) {
                return;
            }
            let notify_ms = ms(t.elapsed());
            set_loading(&ui, kind, false);
            let server_ms = s(&r.json, "ms");
            let line = format!(
                "{} 第 {} 页 {} 行：{:.0} ms（服务器 {} ms，{} {} KB，转换 {:.1} ms）",
                what,
                p + 1,
                n,
                r.ms,
                server_ms,
                if r.msgpack { "MessagePack" } else { "JSON" },
                r.bytes / 1024,
                convert_ms
            );
            log_line(&format!("{} [notify {:.2} ms]", line, notify_ms));
            mark_render(format!("{} page {}", what, p + 1));
            status(line, false);
            let count = format!("共 {} 条", total);
            match kind {
                Paged::Items => ui.global::<ItemsState>().set_count_text(count.into()),
                Paged::Gl => {
                    let g = ui.global::<GlState>();
                    g.set_count_text(count.into());
                    let d = dec();
                    let mut totals: Vec<SharedString> = vec![SharedString::new(); 12];
                    totals[5] = "合计".into();
                    totals[6] = num::fmt(amt(&r.json, "totalDebit"), d).into();
                    totals[7] = num::fmt(amt(&r.json, "totalCredit"), d).into();
                    g.set_totals(ModelRc::new(VecModel::from(totals)));
                }
            }
        }
    }
}

fn set_loading(ui: &AppWindow, kind: Paged, on: bool) {
    match kind {
        Paged::Items => ui.global::<ItemsState>().set_loading(on),
        Paged::Gl => ui.global::<GlState>().set_loading(on),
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

fn reload_gl() {
    let Some(ui) = win() else { return };
    let g = ui.global::<GlState>();
    let sort = match g.get_sort_col() {
        1 => "date",
        2 => "doc",
        3 => "account",
        6 => "debit",
        7 => "credit",
        _ => "no",
    };
    let query = format!(
        "/api/ui/gl-entries?{}",
        q(&[
            ("from", g.get_from().to_string()),
            ("to", g.get_to().to_string()),
            ("account", g.get_account().trim().to_string()),
            ("doc", g.get_doc().trim().to_string()),
            ("search", g.get_search().trim().to_string()),
            ("sort", sort.into()),
            ("desc", if g.get_sort_asc() { String::new() } else { "true".into() }),
        ])
    );
    g.set_loading(true);
    g.set_selected(-1);
    g.set_scroll_y(0.0);
    g.set_totals(ModelRc::default());
    let model = app(|a| {
        *a.gl_query.borrow_mut() = query;
        a.gl.clone()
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
fn first_open(key: &str) -> bool {
    app(|a| {
        let again = a.last_open.1 == key && a.last_open.0.elapsed() < Duration::from_millis(600);
        a.last_open = (Instant::now(), key.to_string());
        !again
    })
    .unwrap_or(true)
}

fn open_item(i: i32) {
    let Some(model) = paged_model(Paged::Items) else { return };
    let Some(row) = model.row(i.max(0) as usize) else { return };
    if !first_open(&format!("item:{}", row.key)) {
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

// ---------- chart of accounts ----------

fn reload_chart() {
    let Some(ui) = win() else { return };
    let c = ui.global::<ChartState>();
    let path = format!("/api/chart?{}", q(&[("from", c.get_from().to_string()), ("to", c.get_to().to_string())]));
    c.set_loading(true);
    let (base, d) = (api(), dec());
    busy(1);
    run_bg(
        move || http::get(&base, &path),
        move |res| {
            busy(-1);
            let Some(ui) = win() else { return };
            let c = ui.global::<ChartState>();
            c.set_loading(false);
            match res {
                Err(e) => status(format!("科目表：{}", e), true),
                Ok(r) => {
                    let t = Instant::now();
                    let rows: Vec<LocalRow> = r.json.as_array().map(|a| a.iter().map(|v| chart_row(v, d)).collect()).unwrap_or_default();
                    let n = rows.len();
                    app(|a| {
                        a.chart.all = rows;
                        a.chart.query = c.get_search().to_string();
                        a.chart.apply();
                    });
                    c.set_count_text(format!("{} 个科目", n).into());
                    let line = format!("科目表 {} 行：{:.0} ms（{} KB），组装 {:.1} ms", n, r.ms, r.bytes / 1024, ms(t.elapsed()));
                    log_line(&line);
                    mark_render("chart".into());
                    status(line, false);
                }
            }
        },
    );
}

fn chart_row(v: &Value, d: u32) -> LocalRow {
    let (code, name, typ, tot) = (s(v, "code"), s(v, "name"), s(v, "type"), s(v, "totaling"));
    let (net, bal) = (amt(v, "netChange"), amt(v, "balance"));
    let posting = typ == "过账";
    LocalRow {
        search: format!("{} {}", code, name).to_lowercase(),
        keys: vec![Key::Text(code.clone()), Key::Text(name.clone()), Key::Text(typ.clone()), Key::Text(tot.clone()), Key::Num(net), Key::Num(bal)],
        row: Row {
            cells: vec![code.clone().into(), name.into(), typ.into(), tot.clone().into(), num::fmt_nz(net, d).into(), num::fmt_nz(bal, d).into()],
            key: code,
            aux: tot,
            bold: !posting,
            muted: false,
            indent: v.get("indent").and_then(|x| x.as_i64()).unwrap_or(0) as i32,
        },
    }
}

// ---------- trial balance ----------

fn reload_tb() {
    let Some(ui) = win() else { return };
    let t = ui.global::<TbState>();
    let path = format!("/api/trial-balance?{}", q(&[("asOf", t.get_as_of().to_string())]));
    t.set_loading(true);
    let (base, d) = (api(), dec());
    busy(1);
    run_bg(
        move || http::get(&base, &path),
        move |res| {
            busy(-1);
            let Some(ui) = win() else { return };
            let t = ui.global::<TbState>();
            t.set_loading(false);
            match res {
                Err(e) => status(format!("试算平衡：{}", e), true),
                Ok(r) => {
                    let t0 = Instant::now();
                    let rows: Vec<LocalRow> = r
                        .json
                        .get("accounts")
                        .and_then(|x| x.as_array())
                        .map(|a| {
                            a.iter()
                                .map(|v| {
                                    let (code, name) = split_label(&s(v, "account"));
                                    let (dr, cr) = (amt(v, "debit"), amt(v, "credit"));
                                    LocalRow {
                                        search: format!("{} {}", code, name).to_lowercase(),
                                        keys: vec![Key::Text(code.clone()), Key::Text(name.clone()), Key::Num(dr), Key::Num(cr)],
                                        row: Row {
                                            cells: vec![code.clone().into(), name.into(), num::fmt_nz(dr, d).into(), num::fmt_nz(cr, d).into()],
                                            key: code,
                                            ..Default::default()
                                        },
                                    }
                                })
                                .collect()
                        })
                        .unwrap_or_default();
                    let n = rows.len();
                    app(|a| {
                        a.tb.all = rows;
                        a.tb.query = t.get_search().to_string();
                        a.tb.apply();
                    });
                    let (td, tc) = (amt(&r.json, "totalDebit"), amt(&r.json, "totalCredit"));
                    let totals: Vec<SharedString> = vec!["".into(), if td == tc { "合计（借贷平衡）".into() } else { "合计（借贷不平）".into() }, num::fmt(td, d).into(), num::fmt(tc, d).into()];
                    t.set_totals(ModelRc::new(VecModel::from(totals)));
                    t.set_count_text(format!("{} 个有余额的科目", n).into());
                    let line = format!("试算平衡 {} 行：{:.0} ms（{} KB），组装 {:.1} ms", n, r.ms, r.bytes / 1024, ms(t0.elapsed()));
                    log_line(&line);
                    mark_render("trial balance".into());
                    status(line, false);
                }
            }
        },
    );
}

// ---------- navigation between pages ----------

fn show_page(ui: &AppWindow, module: i32, id: &str, title: &str, en: &str) {
    let sh = ui.global::<Shell>();
    sh.set_module(module);
    sh.set_page(id.into());
    sh.set_page_title(title.into());
    sh.set_page_en(en.into());
    app(|a| a.loaded.insert(id.to_string()));
}

/// Open G/L entries for an account (code or range) over a period.
fn gl_for_account(account: String, preset: i32, from: String, to: String) {
    let Some(ui) = win() else { return };
    let g = ui.global::<GlState>();
    g.set_account(account.into());
    g.set_doc("".into());
    g.set_search("".into());
    g.set_preset(preset);
    g.set_from(from.into());
    g.set_to(to.into());
    g.set_nav_open(false);
    show_page(&ui, 1, "gl.entries", "总账分录", "General Ledger Entries");
    reload_gl();
}

fn navigate_doc(i: i32) {
    let Some(model) = paged_model(Paged::Gl) else { return };
    let Some(row) = model.row(i.max(0) as usize) else { return };
    if !first_open(&format!("nav:{}:{}", row.key, i)) {
        return;
    }
    let Some(ui) = win() else { return };
    let g = ui.global::<GlState>();
    g.set_nav_open(true);
    g.set_nav_loading(true);
    g.set_nav_doc(row.key.clone().into());
    g.set_nav_date(row.aux.clone().into());
    g.set_nav_rows(ModelRc::default());
    let base = api();
    let path = format!("/api/navigate?{}", q(&[("doc", row.key.clone()), ("date", row.aux.clone())]));
    busy(1);
    run_bg(
        move || http::get(&base, &path),
        move |res| {
            busy(-1);
            let Some(ui) = win() else { return };
            let g = ui.global::<GlState>();
            g.set_nav_loading(false);
            match res {
                Err(e) => status(format!("查找分录：{}", e), true),
                Ok(r) => {
                    let rows = vec![
                        fact("总账分录", s(&r.json, "glEntries"), String::new()),
                        fact("商品分类账分录", s(&r.json, "itemLedgerEntries"), String::new()),
                        fact("价值分录", s(&r.json, "valueEntries"), String::new()),
                        fact("往来分录", s(&r.json, "contactEntries"), String::new()),
                        fact("增值税分录", s(&r.json, "vatEntries"), String::new()),
                    ];
                    g.set_nav_rows(ModelRc::new(VecModel::from(rows)));
                    status(format!("查找分录 {}：{:.0} ms", s(&r.json, "doc"), r.ms), false);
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
                        app(|a| a.dec.set(d));
                        sh.set_company_code(s(open, "code").into());
                        sh.set_company_name(s(open, "name").into());
                        sh.set_right_text(format!("{} · {} · {} 位小数 · {}", s(open, "code"), s(open, "currency"), d, api()).into());
                    }
                    log_line(&format!("companies: {:.0} ms", r.ms));
                    if then_reload {
                        app(|a| a.loaded.clear());
                        load_categories();
                        let page = sh.get_page().to_string();
                        page_shown(&page);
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
                        ui.global::<GlState>().set_nav_open(false);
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

/// First visit of a page (per company) loads its data.
fn page_shown(id: &str) {
    let first = app(|a| a.loaded.insert(id.to_string())).unwrap_or(false);
    if !first {
        return;
    }
    match id {
        "inv.items" => reload_items(),
        "gl.chart" => reload_chart(),
        "gl.entries" => reload_gl(),
        "gl.tb" => reload_tb(),
        _ => {}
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
    let gl_query = Rc::new(RefCell::new(String::new()));
    let items = PagedModel::new(200);
    items.set_fetch(make_fetch(Paged::Items, api.clone(), items_query.clone(), dec.clone(), 200));
    let gl = PagedModel::new(200);
    gl.set_fetch(make_fetch(Paged::Gl, api.clone(), gl_query.clone(), dec.clone(), 200));
    let chart = LocalTable::new();
    let tb = LocalTable::new();
    let columns = column_specs();
    for (id, m) in &columns {
        let rc = ModelRc::from(m.clone());
        match *id {
            "items" => ui.global::<ItemsState>().set_columns(rc),
            "gl" => ui.global::<GlState>().set_columns(rc),
            "chart" => ui.global::<ChartState>().set_columns(rc),
            _ => ui.global::<TbState>().set_columns(rc),
        }
    }
    ui.global::<ItemsState>().set_rows(ModelRc::from(items.clone()));
    ui.global::<GlState>().set_rows(ModelRc::from(gl.clone()));
    ui.global::<ChartState>().set_rows(ModelRc::from(chart.model.clone()));
    ui.global::<TbState>().set_rows(ModelRc::from(tb.model.clone()));
    APP.with(|a| {
        *a.borrow_mut() = Some(App {
            ui: ui.as_weak(),
            api,
            dec,
            items_query,
            gl_query,
            items,
            gl,
            chart,
            tb,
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
    let (yf, yt) = dates::preset(3, work);
    ui.global::<ChartState>().set_from(yf.clone().into());
    ui.global::<ChartState>().set_to(yt.clone().into());
    ui.global::<GlState>().set_from(yf.into());
    ui.global::<GlState>().set_to(yt.into());

    // 3. Callbacks.
    wire_tables(&ui);
    ui.global::<Shell>().on_page_shown(|id| page_shown(&id));
    ui.global::<Shell>().on_open_company(|code| open_company(code.to_string()));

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

    let g = ui.global::<GlState>();
    g.on_reload(reload_gl);
    g.on_open(navigate_doc);
    {
        let w = ui.as_weak();
        g.on_sort_clicked(move |c, _add| {
            let Some(ui) = w.upgrade() else { return };
            let g = ui.global::<GlState>();
            if g.get_sort_col() == c {
                g.set_sort_asc(!g.get_sort_asc());
            } else {
                g.set_sort_col(c);
                g.set_sort_asc(true);
            }
            reload_gl();
        });
        let w = ui.as_weak();
        g.on_show_doc_only(move || {
            let Some(ui) = w.upgrade() else { return };
            let g = ui.global::<GlState>();
            g.set_doc(g.get_nav_doc());
            g.set_account("".into());
            g.set_search("".into());
            g.set_preset(5);
            g.set_from("".into());
            g.set_to("".into());
            reload_gl();
        });
    }

    let c = ui.global::<ChartState>();
    c.on_reload(reload_chart);
    {
        let w = ui.as_weak();
        c.on_refilter(move || {
            let Some(ui) = w.upgrade() else { return };
            let q = ui.global::<ChartState>().get_search().to_string();
            app(|a| {
                a.chart.query = q;
                a.chart.apply();
            });
        });
        let w = ui.as_weak();
        c.on_sort_clicked(move |col, add| {
            let Some(ui) = w.upgrade() else { return };
            let (sc, asc) = app(|a| {
                a.chart.toggle_sort(col, add);
                (a.chart.sort_col, a.chart.asc)
            })
            .unwrap_or((-1, true));
            let c = ui.global::<ChartState>();
            c.set_sort_col(sc);
            c.set_sort_asc(asc);
        });
        let w = ui.as_weak();
        c.on_open(move |i| {
            let Some(ui) = w.upgrade() else { return };
            let Some((code, tot)) = app(|a| a.chart.row(i.max(0) as usize).map(|r| (r.key.clone(), r.aux.clone()))).flatten() else { return };
            let c = ui.global::<ChartState>();
            let account = if tot.is_empty() { code } else { tot };
            gl_for_account(account, c.get_preset(), c.get_from().to_string(), c.get_to().to_string());
        });
    }

    let t = ui.global::<TbState>();
    t.on_reload(reload_tb);
    {
        let w = ui.as_weak();
        t.on_refilter(move || {
            let Some(ui) = w.upgrade() else { return };
            let q = ui.global::<TbState>().get_search().to_string();
            app(|a| {
                a.tb.query = q;
                a.tb.apply();
            });
        });
        let w = ui.as_weak();
        t.on_sort_clicked(move |col, add| {
            let Some(ui) = w.upgrade() else { return };
            let (sc, asc) = app(|a| {
                a.tb.toggle_sort(col, add);
                (a.tb.sort_col, a.tb.asc)
            })
            .unwrap_or((-1, true));
            let t = ui.global::<TbState>();
            t.set_sort_col(sc);
            t.set_sort_asc(asc);
        });
        let w = ui.as_weak();
        t.on_open(move |i| {
            let Some(ui) = w.upgrade() else { return };
            let Some(code) = app(|a| a.tb.row(i.max(0) as usize).map(|r| r.key.clone())).flatten() else { return };
            let as_of = ui.global::<TbState>().get_as_of().to_string();
            gl_for_account(code, 6, String::new(), as_of);
        });
    }
    app(|a| {
        a.tb.sort_col = 0;
        a.tb.asc = true;
    });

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

    // 5. Initial load: companies, categories, then the start page.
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
    if let Some(dir) = arg_value(&args, "--shots") {
        shots(&ui, dir);
    }

    ui.run()
}

// ---------- measurement run (--bench): walks the pages on a timer, logs to metrics.log ----------

fn bench(ui: &AppWindow) {
    let steps: Vec<(u64, Box<dyn Fn(&AppWindow)>)> = vec![
        (300, Box::new(|ui: &AppWindow| {
            show_page(ui, 2, "inv.items", "商品", "Items");
            reload_items();
        })),
        (2500, Box::new(|ui: &AppWindow| {
            // Jump to the end of the 10k list: forces the last pages to load.
            let n = ui.global::<ItemsState>().get_rows().row_count();
            log_line(&format!("bench: items rows={}", n));
            ui.global::<ItemsState>().set_scroll_y(-(n as f32 * 26.0 - 400.0).max(0.0));
        })),
        (1500, Box::new(|ui: &AppWindow| {
            ui.global::<ItemsState>().set_scroll_y(-(5000.0 * 26.0));
        })),
        (1500, Box::new(|ui: &AppWindow| {
            ui.global::<ItemsState>().set_sort_col(8);
            ui.global::<ItemsState>().set_sort_asc(false);
            reload_items();
        })),
        (1500, Box::new(|_ui: &AppWindow| open_item(0))),
        (1500, Box::new(|ui: &AppWindow| {
            ui.global::<ItemsState>().set_card_open(false);
            gl_for_account(String::new(), 5, String::new(), String::new());
        })),
        (2000, Box::new(|ui: &AppWindow| {
            let n = ui.global::<GlState>().get_rows().row_count();
            log_line(&format!("bench: gl rows={}", n));
            ui.global::<GlState>().set_scroll_y(-(n as f32 * 26.0 / 2.0));
        })),
        (1500, Box::new(|ui: &AppWindow| {
            ui.global::<GlState>().set_sort_col(6);
            ui.global::<GlState>().set_sort_asc(false);
            reload_gl();
        })),
        (1500, Box::new(|_ui: &AppWindow| navigate_doc(0))),
        (1500, Box::new(|ui: &AppWindow| {
            show_page(ui, 1, "gl.chart", "科目表", "Chart of Accounts");
            reload_chart();
        })),
        (1500, Box::new(|ui: &AppWindow| {
            show_page(ui, 1, "gl.tb", "试算平衡", "Trial Balance");
            reload_tb();
        })),
        (1500, Box::new(|_ui: &AppWindow| log_line("bench: done"))),
    ];
    let w = ui.as_weak();
    let steps = Rc::new(steps);
    fn run(w: slint::Weak<AppWindow>, steps: Rc<Vec<(u64, Box<dyn Fn(&AppWindow)>)>>, i: usize) {
        let Some((delay, _)) = steps.get(i) else { return };
        let delay = *delay;
        Timer::single_shot(Duration::from_millis(delay), move || {
            if let Some(ui) = w.upgrade() {
                (steps[i].1)(&ui);
            }
            run(w, steps, i + 1);
        });
    }
    run(w, steps, 0);
}

// ---------- screenshots (--shots <dir>): visit the pages, save PNGs, quit ----------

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

fn shot(ui: &AppWindow, dir: &str, name: &str) {
    let path = format!("{}/{}.png", dir, name);
    if let Err(e) = snap::save(ui, &path) {
        log_line(&format!("shot {} failed: {}", name, e));
    }
}

fn shots(ui: &AppWindow, dir: String) {
    let d = Rc::new(dir);
    let mut steps: Vec<Step> = Vec::new();
    let mut add = |delay: u64, f: Box<dyn Fn(&AppWindow)>| steps.push((delay, f));
    add(800, Box::new(|ui| ui.global::<ChatState>().invoke_send("本年试算平衡是否平衡？列出余额最大的科目。".into())));
    let x = d.clone();
    add(4000, Box::new(move |ui| shot(ui, &x, "0-chat")));
    add(100, Box::new(|ui| {
        show_page(ui, 2, "inv.items", "商品", "Items");
        reload_items();
    }));
    let x = d.clone();
    add(2000, Box::new(move |ui| shot(ui, &x, "1-items")));
    add(100, Box::new(|ui| {
        let t = ui.global::<Tables>();
        t.invoke_select("items".into(), 8, false, false);
        t.invoke_select("items".into(), 10, true, false);
        t.invoke_select("items".into(), 14, true, true);
        let txt = t.invoke_copy_text("items".into());
        log_line(&format!("copy-text items: {} lines, first: {}", txt.lines().count(), txt.lines().nth(1).unwrap_or("")));
    }));
    let x = d.clone();
    add(400, Box::new(move |ui| shot(ui, &x, "1b-items-selected")));
    add(100, Box::new(|_| open_item(0)));
    let x = d.clone();
    add(1500, Box::new(move |ui| shot(ui, &x, "2-item-card")));
    add(100, Box::new(|ui| {
        ui.global::<ItemsState>().set_card_open(false);
        gl_for_account(String::new(), 5, String::new(), String::new());
    }));
    add(1500, Box::new(|_| navigate_doc(2)));
    let x = d.clone();
    add(1500, Box::new(move |ui| shot(ui, &x, "3-gl-entries")));
    add(100, Box::new(|ui| {
        show_page(ui, 1, "gl.chart", "科目表", "Chart of Accounts");
        reload_chart();
    }));
    let x = d.clone();
    add(1500, Box::new(move |ui| shot(ui, &x, "4-chart")));
    add(100, Box::new(|ui| {
        show_page(ui, 1, "gl.tb", "试算平衡", "Trial Balance");
        reload_tb();
    }));
    let x = d.clone();
    add(1500, Box::new(move |ui| shot(ui, &x, "5-trial-balance")));
    add(100, Box::new(|_| {
        let _ = slint::quit_event_loop();
    }));
    run_steps(ui, steps);
}

// ---------- shared table behaviour: columns, selection, copy, resize ----------

fn col(title: &str, width: f32, numeric: bool, sortable: bool, link: bool, stretch: bool) -> ColumnDef {
    ColumnDef { title: title.into(), width, numeric, sortable, link, stretch }
}

fn column_specs() -> Vec<(&'static str, Rc<VecModel<ColumnDef>>)> {
    let m = |v: Vec<ColumnDef>| Rc::new(VecModel::from(v));
    vec![
        ("items", m(vec![
            col("编号", 86.0, false, true, true, false),
            col("名称", 200.0, false, true, false, true),
            col("类型", 64.0, false, false, false, false),
            col("商品分类", 110.0, false, true, false, false),
            col("单位", 52.0, false, false, false, false),
            col("计价方法", 128.0, false, false, false, false),
            col("单价", 104.0, true, true, false, false),
            col("库存", 96.0, true, true, false, false),
            col("库存价值", 124.0, true, true, false, false),
            col("冻结", 92.0, false, false, false, false),
        ])),
        ("gl", m(vec![
            col("分录号", 70.0, true, true, false, false),
            col("过账日期", 88.0, false, true, false, false),
            col("单据号", 86.0, false, true, true, false),
            col("科目编号", 76.0, false, true, false, false),
            col("科目名称", 130.0, false, false, false, true),
            col("说明", 150.0, false, false, false, true),
            col("借方金额", 128.0, true, true, false, false),
            col("贷方金额", 128.0, true, true, false, false),
            col("往来方", 96.0, false, false, false, false),
            col("部门", 64.0, false, false, false, false),
            col("项目", 64.0, false, false, false, false),
            col("交易号", 60.0, true, false, false, false),
        ])),
        ("chart", m(vec![
            col("编号", 90.0, false, true, false, false),
            col("名称", 240.0, false, true, false, true),
            col("科目类型", 80.0, false, true, false, false),
            col("合计范围", 150.0, false, true, false, false),
            col("本期净变动", 150.0, true, true, false, false),
            col("余额", 150.0, true, true, false, false),
        ])),
        ("tb", m(vec![
            col("科目编号", 100.0, false, true, false, false),
            col("科目名称", 260.0, false, true, false, true),
            col("借方余额", 170.0, true, true, false, false),
            col("贷方余额", 170.0, true, true, false, false),
        ])),
    ]
}

fn columns_of(id: &str) -> Option<Rc<VecModel<ColumnDef>>> {
    app(|a| a.columns.iter().find(|(k, _)| *k == id).map(|(_, m)| m.clone())).flatten()
}

/// The selected rows of a table (only rows already loaded for server-paged lists), plus how many were not loaded.
fn selected_rows(id: &str) -> (Vec<Row>, usize) {
    let paged = match id {
        "items" => paged_model(Paged::Items),
        "gl" => paged_model(Paged::Gl),
        _ => None,
    };
    if let Some(m) = paged {
        let sel: Vec<usize> = m.sel.borrow().set.iter().copied().collect();
        let rows: Vec<Row> = sel.iter().filter_map(|i| m.row(*i)).collect();
        let missing = sel.len() - rows.len();
        return (rows, missing);
    }
    let rows = app(|a| {
        let t = if id == "chart" { &a.chart } else { &a.tb };
        t.sel.set.iter().filter_map(|i| t.row(*i).cloned()).collect::<Vec<_>>()
    })
    .unwrap_or_default();
    (rows, 0)
}

/// Status bar: how many rows are selected and the totals of their numeric columns.
fn selection_status(id: &str) {
    let Some(cols) = columns_of(id) else { return };
    let (rows, missing) = selected_rows(id);
    if rows.len() < 2 && missing == 0 {
        return;
    }
    let d = dec();
    let mut parts = vec![format!("已选 {} 行", rows.len() + missing)];
    for (j, c) in cols.iter().enumerate() {
        if !c.numeric || c.title.contains("号") {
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
        match id.as_str() {
            "items" => {
                if let Some(m) = paged_model(Paged::Items) {
                    m.select(i, ctrl, shift)
                }
            }
            "gl" => {
                if let Some(m) = paged_model(Paged::Gl) {
                    m.select(i, ctrl, shift)
                }
            }
            "chart" => {
                app(|a| a.chart.select(i, ctrl, shift));
            }
            "tb" => {
                app(|a| a.tb.select(i, ctrl, shift));
            }
            _ => return,
        }
        selection_status(&id);
    });
    t.on_select_all(|id| {
        match id.as_str() {
            "items" => {
                if let Some(m) = paged_model(Paged::Items) {
                    m.select_all()
                }
            }
            "gl" => {
                if let Some(m) = paged_model(Paged::Gl) {
                    m.select_all()
                }
            }
            "chart" => {
                app(|a| a.chart.select_all());
            }
            "tb" => {
                app(|a| a.tb.select_all());
            }
            _ => return,
        }
        selection_status(&id);
    });
    // Ctrl+C: selected rows as tab-separated text with a header line (pastes into Excel / ONLYOFFICE).
    t.on_copy_text(|id| {
        let Some(cols) = columns_of(&id) else { return SharedString::new() };
        let (rows, missing) = selected_rows(&id);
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
        if let Some(cols) = columns_of(&id) {
            if let Some(mut c) = cols.row_data(j as usize) {
                c.width = w;
                cols.set_row_data(j as usize, c);
            }
        }
    });
    // Double-click on a header edge: fit the column to its title and the rows loaded so far.
    t.on_autofit(|id, j| {
        let Some(cols) = columns_of(&id) else { return };
        let j = j as usize;
        let Some(mut c) = cols.row_data(j) else { return };
        let rows: Vec<Row> = match id.as_str() {
            "items" => paged_model(Paged::Items).map(|m| m.loaded_rows()).unwrap_or_default(),
            "gl" => paged_model(Paged::Gl).map(|m| m.loaded_rows()).unwrap_or_default(),
            "chart" => app(|a| a.chart.all.iter().map(|r| r.row.clone()).collect()).unwrap_or_default(),
            _ => app(|a| a.tb.all.iter().map(|r| r.row.clone()).collect()).unwrap_or_default(),
        };
        let w = |s: &str| s.chars().map(|ch| if ch.is_ascii() { 7.4 } else { 13.4 }).sum::<f32>() + 20.0;
        let mut best = w(&c.title) + 12.0;
        for r in &rows {
            if let Some(v) = r.cells.get(j) {
                best = best.max(w(v) + if j == 1 { r.indent as f32 * 16.0 } else { 0.0 });
            }
        }
        c.width = best.clamp(40.0, 600.0);
        cols.set_row_data(j, c);
    });
}
