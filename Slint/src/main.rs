// Standalone Slint demo: BC-style item list and item card over 10,000 synthetic items.
#![windows_subsystem = "windows"]

use std::cell::RefCell;
use std::cmp::Ordering;
use std::fs::OpenOptions;
use std::io::Write;
use std::rc::Rc;
use std::time::{Duration, Instant, SystemTime, UNIX_EPOCH};

use slint::{
    ComponentHandle, Model, ModelNotify, ModelRc, ModelTracker, RenderingState, SharedString,
    Timer, TimerMode, VecModel,
};

slint::include_modules!();

const ITEM_COUNT: usize = 10_000;

// ---------- data ----------

#[derive(Clone, Copy, PartialEq)]
enum Kind {
    Inventory,
    Service,
    NonInventory,
}

impl Kind {
    fn label(self) -> &'static str {
        match self {
            Kind::Inventory => "库存",
            Kind::Service => "服务",
            Kind::NonInventory => "非库存",
        }
    }
    fn filter_index(self) -> i32 {
        match self {
            Kind::Inventory => 1,
            Kind::Service => 2,
            Kind::NonInventory => 3,
        }
    }
}

struct Item {
    no: SharedString,
    name: SharedString,
    category: SharedString,
    kind: Kind,
    unit: SharedString,
    unit_cost: i64,
    unit_price: i64,
    qty: i64,
    value: i64,
    costing: SharedString,
    blocked: bool,
    cost_s: SharedString,
    price_s: SharedString,
    qty_s: SharedString,
    value_s: SharedString,
    search_key: String,
    seed: u64,
}

struct Rng(u64);

impl Rng {
    fn next(&mut self) -> u64 {
        self.0 ^= self.0 >> 12;
        self.0 ^= self.0 << 25;
        self.0 ^= self.0 >> 27;
        self.0.wrapping_mul(0x2545_F491_4F6C_DD1D)
    }
    fn below(&mut self, n: u64) -> u64 {
        self.next() % n
    }
    fn pick<'a>(&mut self, list: &[&'a str]) -> &'a str {
        list[self.below(list.len() as u64) as usize]
    }
}

struct Category {
    name: &'static str,
    nouns: &'static [&'static str],
    units: &'static [&'static str],
    cost_cents: (u64, u64),
}

const CATEGORIES: &[Category] = &[
    Category { name: "五金", nouns: &["螺丝", "螺母", "垫片", "合页", "膨胀螺栓", "拉手", "角码", "铆钉"], units: &["个", "盒", "包"], cost_cents: (20, 6_000) },
    Category { name: "电子元件", nouns: &["电阻", "电容", "继电器", "连接器", "电源模块", "传感器", "开关"], units: &["个", "盘"], cost_cents: (10, 30_000) },
    Category { name: "办公用品", nouns: &["打印纸", "签字笔", "文件夹", "订书机", "便签纸", "计算器", "档案盒"], units: &["包", "支", "个", "箱"], cost_cents: (150, 20_000) },
    Category { name: "电脑设备", nouns: &["显示器", "键盘", "鼠标", "笔记本电脑", "路由器", "移动硬盘", "扩展坞"], units: &["台", "个"], cost_cents: (3_000, 900_000) },
    Category { name: "家具", nouns: &["办公椅", "办公桌", "文件柜", "书架", "会议桌", "屏风"], units: &["张", "把", "组"], cost_cents: (20_000, 500_000) },
    Category { name: "包装材料", nouns: &["纸箱", "气泡膜", "封箱胶带", "托盘", "缠绕膜", "珍珠棉"], units: &["卷", "个", "箱"], cost_cents: (50, 15_000) },
    Category { name: "原材料", nouns: &["冷轧钢板", "铝型材", "ABS 颗粒", "铜线", "PVC 管", "实木板"], units: &["千克", "米", "张"], cost_cents: (500, 50_000) },
    Category { name: "服务", nouns: &["安装服务", "维修服务", "运输服务", "咨询服务", "培训服务", "年度维护"], units: &["小时", "次"], cost_cents: (5_000, 80_000) },
];

const QUALIFIERS: &[&str] = &["不锈钢", "镀锌", "黑色", "白色", "加厚", "标准型", "经济型", "高强度", "工业级", "防水", "轻型", "重型"];
const SERIES: &[&str] = &["A", "B", "C", "D", "E", "S", "X", "K", "M"];
const COSTING: &[&str] = &["先进先出", "移动平均", "标准成本", "个别计价"];

fn generate(count: usize) -> Vec<Item> {
    let mut rng = Rng(0x9E37_79B9_7F4A_7C15);
    let mut items = Vec::with_capacity(count);
    for i in 0..count {
        // 1. Pick category, kind and a readable name.
        let cat = &CATEGORIES[rng.below(CATEGORIES.len() as u64) as usize];
        let kind = if cat.name == "服务" {
            Kind::Service
        } else if rng.below(100) < 15 {
            Kind::NonInventory
        } else {
            Kind::Inventory
        };
        let name = if kind == Kind::Service {
            format!("{} {}{}", rng.pick(cat.nouns), rng.pick(SERIES), 1 + rng.below(9))
        } else {
            format!("{}{} {}{}", rng.pick(QUALIFIERS), rng.pick(cat.nouns), rng.pick(SERIES), 10 + rng.below(990))
        };
        // 2. Prices and stock.
        let (lo, hi) = cat.cost_cents;
        let unit_cost = (lo + rng.below(hi - lo)) as i64;
        let markup = 115 + rng.below(66) as i64;
        let unit_price = unit_cost * markup / 100;
        let qty = if kind == Kind::Inventory {
            if rng.below(10) == 0 { 0 } else { rng.below(5_000) as i64 }
        } else {
            0
        };
        let value = qty * unit_cost;
        let costing = if kind == Kind::Service { "—" } else { rng.pick(COSTING) };
        let no = format!("SP{:05}", i + 1);
        let search_key = format!("{} {}", no, name).to_lowercase();
        let has_stock = kind == Kind::Inventory;
        items.push(Item {
            no: no.into(),
            name: name.into(),
            category: cat.name.into(),
            kind,
            unit: rng.pick(cat.units).into(),
            unit_cost,
            unit_price,
            qty,
            value,
            costing: costing.into(),
            blocked: rng.below(100) < 3,
            cost_s: money(unit_cost).into(),
            price_s: money(unit_price).into(),
            qty_s: if has_stock { group(qty as u64) } else { "—".into() }.into(),
            value_s: if has_stock { money(value) } else { "—".into() }.into(),
            search_key,
            seed: rng.next(),
        });
    }
    items
}

fn group(n: u64) -> String {
    let s = n.to_string();
    let mut out = String::with_capacity(s.len() + s.len() / 3);
    for (i, ch) in s.chars().enumerate() {
        if i > 0 && (s.len() - i) % 3 == 0 {
            out.push(',');
        }
        out.push(ch);
    }
    out
}

fn money(cents: i64) -> String {
    let sign = if cents < 0 { "-" } else { "" };
    let a = cents.unsigned_abs();
    format!("{}{}.{:02}", sign, group(a / 100), a % 100)
}

fn percent(num: i64, den: i64) -> String {
    if den == 0 {
        return "—".into();
    }
    let bp = num * 10_000 / den;
    let sign = if bp < 0 { "-" } else { "" };
    let a = bp.unsigned_abs();
    format!("{}{}.{:02}%", sign, a / 100, a % 100)
}

// ---------- list model: only visible rows are materialised ----------

struct ItemsModel {
    items: Rc<Vec<Item>>,
    view: RefCell<Vec<u32>>,
    notify: ModelNotify,
}

impl Model for ItemsModel {
    type Data = ItemRow;

    fn row_count(&self) -> usize {
        self.view.borrow().len()
    }

    fn row_data(&self, row: usize) -> Option<ItemRow> {
        let idx = *self.view.borrow().get(row)? as usize;
        let it = self.items.get(idx)?;
        Some(ItemRow {
            no: it.no.clone(),
            name: it.name.clone(),
            category: it.category.clone(),
            kind: it.kind.label().into(),
            unit: it.unit.clone(),
            unit_cost: it.cost_s.clone(),
            unit_price: it.price_s.clone(),
            qty: it.qty_s.clone(),
            value: it.value_s.clone(),
            costing: it.costing.clone(),
            blocked: it.blocked,
            src_index: idx as i32,
        })
    }

    fn model_tracker(&self) -> &dyn ModelTracker {
        &self.notify
    }
}

struct ViewState {
    query: String,
    kind_filter: i32,
    sort_col: i32,
    asc: bool,
}

fn compare(a: &Item, b: &Item, col: i32) -> Ordering {
    let primary = match col {
        1 => a.name.as_str().cmp(b.name.as_str()),
        2 => a.category.as_str().cmp(b.category.as_str()),
        3 => a.kind.filter_index().cmp(&b.kind.filter_index()),
        4 => a.unit.as_str().cmp(b.unit.as_str()),
        5 => a.unit_cost.cmp(&b.unit_cost),
        6 => a.unit_price.cmp(&b.unit_price),
        7 => a.qty.cmp(&b.qty),
        8 => a.value.cmp(&b.value),
        9 => a.costing.as_str().cmp(b.costing.as_str()),
        10 => a.blocked.cmp(&b.blocked),
        _ => Ordering::Equal,
    };
    primary.then_with(|| a.no.as_str().cmp(b.no.as_str()))
}

/// Returns the filtered + sorted index view and the time spent filtering and sorting.
fn build_view(items: &[Item], st: &ViewState) -> (Vec<u32>, Duration, Duration) {
    let t = Instant::now();
    let q = st.query.trim().to_lowercase();
    let mut view: Vec<u32> = items
        .iter()
        .enumerate()
        .filter(|(_, it)| st.kind_filter == 0 || it.kind.filter_index() == st.kind_filter)
        .filter(|(_, it)| q.is_empty() || it.search_key.contains(&q))
        .map(|(i, _)| i as u32)
        .collect();
    let filter_time = t.elapsed();
    let t = Instant::now();
    view.sort_by(|x, y| {
        let o = compare(&items[*x as usize], &items[*y as usize], st.sort_col);
        if st.asc { o } else { o.reverse() }
    });
    (view, filter_time, t.elapsed())
}

fn ms(d: Duration) -> f64 {
    d.as_secs_f64() * 1000.0
}

fn refresh(ui: &AppWindow, model: &ItemsModel, st: &ViewState) -> (f64, f64) {
    let (view, f, s) = build_view(&model.items, st);
    let shown = view.len();
    *model.view.borrow_mut() = view;
    model.notify.reset();
    ui.set_selected(-1);
    ui.set_list_scroll_y(0.0);
    ui.set_count_text(format!("显示 {} / 共 {} 条", group(shown as u64), group(model.items.len() as u64)).into());
    ui.set_status_text(format!("筛选 {:.2} ms · 排序 {:.2} ms（{} 条，内存中）", ms(f), ms(s), group(model.items.len() as u64)).into());
    (ms(f), ms(s))
}

// ---------- item card ----------

fn field(label: &str, value: String, numeric: bool, more: bool) -> Field {
    Field { label: label.into(), value: value.into(), numeric, more }
}

fn fields(v: Vec<Field>) -> ModelRc<Field> {
    ModelRc::new(VecModel::from(v))
}

fn yes_no(b: bool) -> String {
    if b { "是".into() } else { "否".into() }
}

fn build_card(it: &Item) -> CardData {
    let mut r = Rng(it.seed | 1);
    let stock = it.kind == Kind::Inventory;
    let na = || "不适用".to_string();
    let unit = it.unit.to_string();
    let committed = if stock { (r.below(30) as i64 * it.qty / 100).max(0) } else { 0 };
    let on_order = if stock { r.below(800) as i64 } else { 0 };
    let sold_2026 = r.below(1_500) as i64;
    let sold_all = sold_2026 + r.below(6_000) as i64;
    let price_2026 = it.unit_price;
    let sales_2026 = sold_2026 * price_2026;
    let cost_2026 = sold_2026 * it.unit_cost;
    let sales_all = sold_all * it.unit_price * 97 / 100;
    let cost_all = sold_all * it.unit_cost * 98 / 100;
    let markup = percent(it.unit_price - it.unit_cost, it.unit_price);

    let general = TabData {
        title: "常规".into(),
        summary: format!("{} · {}", it.kind.label(), unit).into(),
        left: fields(vec![
            field("编号", it.no.to_string(), false, false),
            field("名称", it.name.to_string(), false, false),
            field("类型", it.kind.label().into(), false, false),
            field("基本计量单位", unit.clone(), false, false),
            field("搜索名称", it.name.to_uppercase(), false, true),
        ]),
        right: fields(vec![
            field("商品分类", it.category.to_string(), false, false),
            field("已冻结", yes_no(it.blocked), false, false),
            field("销售冻结", "否".into(), false, true),
            field("采购冻结", "否".into(), false, true),
            field("上次修改日期", format!("2026-{:02}-{:02}", 1 + r.below(11), 1 + r.below(28)), false, true),
        ]),
        has_more: true,
    };
    let inventory = TabData {
        title: "库存".into(),
        summary: if stock { format!("库存 {} {}", it.qty_s, unit) } else { "无库存".into() }.into(),
        left: fields(vec![
            field("库存数量", if stock { it.qty_s.to_string() } else { na() }, true, false),
            field("货架号", if stock { format!("{}-{:02}-{:02}", ["A", "B", "C"][r.below(3) as usize], 1 + r.below(20), 1 + r.below(8)) } else { na() }, false, false),
            field("毛重", format!("{}.{:02}", r.below(50), r.below(100)), true, false),
            field("净重", format!("{}.{:02}", r.below(40), r.below(100)), true, true),
        ]),
        right: fields(vec![
            field("安全库存", if stock { group(r.below(300)) } else { na() }, true, false),
            field("再订货点", if stock { group(r.below(600)) } else { na() }, true, true),
            field("最大库存", if stock { group(1_000 + r.below(9_000)) } else { na() }, true, true),
            field("单位体积", format!("0.{:03}", r.below(1000)), true, true),
        ]),
        has_more: true,
    };
    let costing = TabData {
        title: "成本与过账".into(),
        summary: format!("{} · 单位成本 {}", it.costing, it.cost_s).into(),
        left: fields(vec![
            field("计价方法", it.costing.to_string(), false, false),
            field("单位成本", it.cost_s.to_string(), true, false),
            field("上次直接成本", money(it.unit_cost * (95 + r.below(10) as i64) / 100), true, false),
            field("标准成本", money(it.unit_cost), true, true),
            field("间接成本率 %", format!("{}.00", r.below(8)), true, true),
        ]),
        right: fields(vec![
            field("一般产品过账组", ["零售", "批发", "原料", "服务"][r.below(4) as usize].into(), false, false),
            field("库存过账组", if stock { "库存商品".into() } else { na() }, false, false),
            field("税务分组", "标准税率".into(), false, false),
            field("库存价值", it.value_s.to_string(), true, true),
        ]),
        has_more: true,
    };
    let pricing = TabData {
        title: "价格与销售".into(),
        summary: format!("单价 {}", it.price_s).into(),
        left: fields(vec![
            field("单价", it.price_s.to_string(), true, false),
            field("价格含税", "否".into(), false, false),
            field("利润率 %", markup.clone(), true, false),
            field("允许发票折扣", "是".into(), false, true),
        ]),
        right: fields(vec![
            field("销售计量单位", unit.clone(), false, false),
            field("最低销售数量", group(1 + r.below(10)), true, false),
            field("默认折扣 %", format!("{}.00", r.below(5)), true, true),
        ]),
        has_more: true,
    };

    let avail_s = |v: i64| if stock { group(v.max(0) as u64) } else { "—".into() };
    let avail = vec![
        field("库存数量", avail_s(it.qty), true, false),
        field("已承诺销售订单", avail_s(committed), true, false),
        field("采购订单在途", avail_s(on_order), true, false),
        field("可用量", avail_s(it.qty - committed + on_order), true, false),
    ];
    let stats = vec![
        StatRow { label: "销售数量".into(), a: group(sold_2026 as u64).into(), b: group(sold_all as u64).into() },
        StatRow { label: "销售额".into(), a: money(sales_2026).into(), b: money(sales_all).into() },
        StatRow { label: "销售成本".into(), a: money(cost_2026).into(), b: money(cost_all).into() },
        StatRow { label: "毛利".into(), a: money(sales_2026 - cost_2026).into(), b: money(sales_all - cost_all).into() },
        StatRow { label: "毛利率".into(), a: percent(sales_2026 - cost_2026, sales_2026).into(), b: percent(sales_all - cost_all, sales_all).into() },
    ];

    CardData {
        no: it.no.clone(),
        name: it.name.clone(),
        blocked: it.blocked,
        tabs: ModelRc::new(VecModel::from(vec![general, inventory, costing, pricing])),
        avail: fields(avail),
        stats: ModelRc::new(VecModel::from(stats)),
    }
}

fn open_card(ui: &AppWindow, items: &[Item], idx: usize) {
    let Some(it) = items.get(idx) else { return };
    let t = Instant::now();
    ui.set_card(build_card(it));
    ui.set_card_open(true);
    log_line(&format!("card {} built in {:.3} ms", it.no, ms(t.elapsed())));
}

// ---------- metrics ----------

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

fn arg_value(args: &[String], name: &str) -> Option<String> {
    args.iter().position(|a| a == name).and_then(|i| args.get(i + 1).cloned())
}

#[derive(Default)]
struct FrameStats {
    first_logged: bool,
    frame_start: Option<Instant>,
    recording: bool,
    times: Vec<Duration>,
}

fn summarize(times: &[Duration]) -> String {
    if times.is_empty() {
        return "no frames".into();
    }
    let mut v: Vec<f64> = times.iter().map(|d| ms(*d)).collect();
    v.sort_by(|a, b| a.partial_cmp(b).unwrap_or(Ordering::Equal));
    let avg = v.iter().sum::<f64>() / v.len() as f64;
    let p95 = v[(v.len() * 95 / 100).min(v.len() - 1)];
    format!("frames={} avg={:.2}ms p95={:.2}ms max={:.2}ms", v.len(), avg, p95, v[v.len() - 1])
}

fn main() -> Result<(), slint::PlatformError> {
    let t0 = Instant::now();
    let args: Vec<String> = std::env::args().collect();

    // 1. Pick the renderer (GPU femtovg by default; "software" for comparison).
    let renderer = arg_value(&args, "--renderer").unwrap_or_else(|| "femtovg".into());
    let sel = slint::BackendSelector::new().backend_name("winit".into()).renderer_name(renderer.clone()).select();
    log_line(&format!("---- start pid={} renderer={} select={:?}", std::process::id(), renderer, sel.is_ok()));

    // 2. Generate the synthetic items.
    let items = Rc::new(generate(ITEM_COUNT));
    log_line(&format!("generated {} items in {:.1} ms", items.len(), ms(t0.elapsed())));

    // 3. Build the window and the virtual list model.
    let ui = AppWindow::new()?;
    let model = Rc::new(ItemsModel { items: items.clone(), view: RefCell::new(Vec::new()), notify: ModelNotify::default() });
    ui.set_rows(ModelRc::from(model.clone()));
    let state = Rc::new(RefCell::new(ViewState { query: String::new(), kind_filter: 0, sort_col: 0, asc: true }));
    refresh(&ui, &model, &state.borrow());

    // 4. Wire up search, filter, sort and card.
    {
        let (w, m, s) = (ui.as_weak(), model.clone(), state.clone());
        ui.on_search_changed(move |t| {
            if let Some(ui) = w.upgrade() {
                s.borrow_mut().query = t.to_string();
                refresh(&ui, &m, &s.borrow());
            }
        });
    }
    {
        let (w, m, s) = (ui.as_weak(), model.clone(), state.clone());
        ui.on_type_changed(move |k| {
            if let Some(ui) = w.upgrade() {
                s.borrow_mut().kind_filter = k;
                refresh(&ui, &m, &s.borrow());
            }
        });
    }
    {
        let (w, m, s) = (ui.as_weak(), model.clone(), state.clone());
        ui.on_sort_clicked(move |c| {
            if let Some(ui) = w.upgrade() {
                {
                    let mut st = s.borrow_mut();
                    if st.sort_col == c { st.asc = !st.asc } else { st.sort_col = c; st.asc = true }
                    ui.set_sort_col(st.sort_col);
                    ui.set_sort_asc(st.asc);
                }
                refresh(&ui, &m, &s.borrow());
            }
        });
    }
    {
        let (w, its) = (ui.as_weak(), items.clone());
        ui.on_open_card(move |idx| {
            if let Some(ui) = w.upgrade() {
                open_card(&ui, &its, idx.max(0) as usize);
            }
        });
    }

    // 5. Frame timing: first frame and per-frame render time during the scroll bench.
    let stats = Rc::new(RefCell::new(FrameStats::default()));
    {
        let stats = stats.clone();
        let w = ui.as_weak();
        let r = renderer.clone();
        let res = ui.window().set_rendering_notifier(move |state, _api| match state {
            RenderingState::BeforeRendering => stats.borrow_mut().frame_start = Some(Instant::now()),
            RenderingState::AfterRendering => {
                let mut f = stats.borrow_mut();
                if let Some(s) = f.frame_start.take() {
                    if f.recording {
                        f.times.push(s.elapsed());
                    }
                }
                if !f.first_logged {
                    f.first_logged = true;
                    let first = ms(t0.elapsed());
                    log_line(&format!("first frame after {:.1} ms (from main)", first));
                    let (w, r) = (w.clone(), r.clone());
                    Timer::single_shot(Duration::ZERO, move || {
                        if let Some(ui) = w.upgrade() {
                            let s = ui.get_status_text();
                            ui.set_status_text(format!("{} · 首帧 {:.0} ms · 渲染器 {}", s, first, r).into());
                        }
                    });
                }
            }
            _ => {}
        });
        if let Err(e) = res {
            log_line(&format!("rendering notifier unavailable: {:?}", e));
        }
    }

    // 6. Optional measurement scaffolding (--bench, --open-card-after <secs>).
    let bench_timer = Rc::new(Timer::default());
    if args.iter().any(|a| a == "--bench") {
        let (w, m, s, stats, bt) = (ui.as_weak(), model.clone(), state.clone(), stats.clone(), bench_timer.clone());
        Timer::single_shot(Duration::from_millis(1500), move || {
            let Some(ui) = w.upgrade() else { return };
            run_sort_bench(&ui, &m, &s);
            stats.borrow_mut().recording = true;
            let tick = Rc::new(RefCell::new(0u32));
            let started = Instant::now();
            let (w2, m2, stats2) = (w.clone(), m.clone(), stats.clone());
            bt.start(TimerMode::Repeated, Duration::from_millis(8), move || {
                let Some(ui) = w2.upgrade() else { return };
                let mut t = tick.borrow_mut();
                *t += 1;
                let rows = m2.row_count() as f32;
                let max = (rows * 28.0 - 600.0).max(0.0);
                if *t <= 400 {
                    // Jump ~1.5 screens per tick: every frame shows entirely new rows.
                    let y = (*t as f32 * 41.0 * 28.0) % max;
                    ui.set_list_scroll_y(-y);
                } else if *t == 401 {
                    let mut f = stats2.borrow_mut();
                    f.recording = false;
                    log_line(&format!("scroll bench over {:.0} ms: {}", ms(started.elapsed()), summarize(&f.times)));
                    ui.set_list_scroll_y(0.0);
                }
            });
        });
    }
    if let Some(secs) = arg_value(&args, "--open-card-after").and_then(|v| v.parse::<u64>().ok()) {
        let (w, its) = (ui.as_weak(), items.clone());
        Timer::single_shot(Duration::from_secs(secs), move || {
            if let Some(ui) = w.upgrade() {
                open_card(&ui, &its, 41);
            }
        });
    }

    ui.run()
}

fn run_sort_bench(ui: &AppWindow, model: &ItemsModel, state: &RefCell<ViewState>) {
    let mut lines = Vec::new();
    for col in 0..11 {
        for asc in [true, false] {
            {
                let mut st = state.borrow_mut();
                st.sort_col = col;
                st.asc = asc;
            }
            let (_, s) = refresh(ui, model, &state.borrow());
            lines.push(format!("c{}{}={:.2}", col, if asc { "a" } else { "d" }, s));
        }
    }
    log_line(&format!("sort ms (10k): {}", lines.join(" ")));
    for q in ["螺丝", "sp0", "SP09999", "不存在的商品"] {
        state.borrow_mut().query = q.into();
        let (f, s) = refresh(ui, model, &state.borrow());
        log_line(&format!("search '{}' -> {} rows, filter {:.2} ms, sort {:.2} ms", q, model.row_count(), f, s));
    }
    {
        let mut st = state.borrow_mut();
        st.query.clear();
        st.sort_col = 0;
        st.asc = true;
        st.kind_filter = 2;
    }
    let (f, s) = refresh(ui, model, &state.borrow());
    log_line(&format!("type filter 服务 -> {} rows, filter {:.2} ms, sort {:.2} ms", model.row_count(), f, s));
    state.borrow_mut().kind_filter = 0;
    refresh(ui, model, &state.borrow());
}
