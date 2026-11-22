// Every described page: the menu, history (back / forward with list state), and the page types
// (List / Report / Worksheet / Journal / Matrix, Card, Document, Navigate) drawn from a page description plus /api/ui/data/{source}.
// A skeleton page ("skeleton": true) is drawn from its description alone: no data request, empty values.
// The rules from the UI audit live here once, so every page gets them:
// - columns get the width their content needs (codes, dates, amounts are never cut); only free text shrinks with "…" and
//   shows in full on hover; minor columns drop out before a promoted one would;
// - numbers right-aligned in company decimals, one minus sign, rates with fixed decimals, a currency code beside own-currency amounts,
//   own-currency totals only when all rows share one currency;
// - one period picker, one-line descriptions, the same empty states; links only where the target page exists.

mod edit;
mod simple;

use std::cell::RefCell;
use std::collections::{BTreeMap, HashMap};
use std::path::PathBuf;
use std::rc::Rc;
use std::sync::Arc;
use std::time::{Duration, Instant};

use serde_json::Value;
use slint::{ComponentHandle, Model, ModelRc, SharedString, Timer, VecModel};

use crate::desc::{self, Col, Page};
use crate::table::{Key, LocalRow, LocalTable, PagedModel, Row};
use crate::{dates, http, num};
use crate::{AppWindow, ActionMenu, ColumnDef, NavEntry, NavGroup, NavModule, PAction, PActionItem, PChoice, PCue, PCueGroup, PFactBox, PField, PFilter, POption, PTab, PTabItem, PTotal, PageState, Shell, Tip, HomeState};

// ---------- state ----------

#[derive(Clone, Default)]
struct FVal {
    value: String,
    from: String,
    to: String,
    preset: i32,
    on: bool,
}

/// What a list looked like when we left it (restored on back / forward).
#[derive(Clone, Default)]
struct Snap {
    filters: Vec<FVal>,
    sort: Option<(usize, bool)>,
    scroll: f32,
    selected: i32,
    /// Tabs of tables: the tab shown (its key).
    tab: String,
}

#[derive(Clone)]
struct Entry {
    page: String,
    params: BTreeMap<String, String>,
    snap: Option<Snap>,
    title: String,
}

/// The columns of one table: all of them, which are chosen, which the width forced out, what their content needs, and their laid-out widths.
struct Spec {
    cols: Vec<Col>,
    visible: Vec<bool>,
    auto_hidden: Vec<bool>,
    shown: Vec<(usize, f32)>,
    width: f32,
    user_w: HashMap<usize, f32>,
    /// Per column: the width its title and longest value need (Spec::measure).
    need: Vec<f32>,
    /// `need` counts rows (else only the titles: the columns keep their width class until data comes).
    measured: bool,
    model: Rc<VecModel<ColumnDef>>,
    server_sort: bool,
}

pub struct View {
    nav: desc::Nav,
    cache: desc::Cache,
    history: Vec<Entry>,
    idx: usize,
    page: Option<Rc<Page>>,
    params: BTreeMap<String, String>,
    filters: Vec<FVal>,
    record: Rc<Value>,
    gen: u64,
    specs: HashMap<String, Spec>,
    local: LocalTable,
    lines: LocalTable,
    preview: LocalTable,
    paged: Rc<PagedModel>,
    paged_on: bool,
    query: Rc<RefCell<String>>,
    sort: Option<(usize, bool)>,
    restore: Option<Snap>,
    prefs: HashMap<String, Vec<bool>>,
    /// When the current data request was sent: the status bar and metrics.log time each request, not the visit.
    asked: Instant,
    list_total: usize,
    server_totals: Value,
    /// Lookup filter options per data source as (value, label); fetched when a page opens, kept while it is open.
    lookups: HashMap<String, Rc<Vec<(String, String)>>>,
    /// The lookup whose popup is open and what was typed, so options arriving late fill it.
    lookup_query: Option<(usize, String)>,
    /// The page's side-by-side layout while it shows (None = the one table).
    layout: Option<desc::Layout>,
    /// The layout the user picked per page (layout key), kept on disk across runs.
    layout_prefs: HashMap<String, String>,
    /// Side-by-side: the left and right tables (padded, pinned row last) and the full-width rows below.
    left: LocalTable,
    right: LocalTable,
    below: LocalTable,
    /// The cell being edited (editable pages), the serial of the last editor opened, editor lookups by request path.
    edit: Option<edit::EditSess>,
    edit_serial: i32,
    /// The rows about to be shown answer an edit: the columns keep their widths and visibility (BC does not re-fit
    /// columns while you type); a reload or a new page measures them again.
    keep_layout: bool,
    edit_lookups: HashMap<String, Rc<Vec<(String, String)>>>,
    /// Card fields the server refused, with its message (shown on the field until a value goes through).
    field_errors: HashMap<String, String>,
    /// The open yes / no dialog's continuation.
    confirm: Option<Box<dyn FnOnce(bool)>>,
    /// A run's preview: one (title, columns, rows) per table; and the action 「确认过账」 runs (action, params, title).
    preview_tables: Vec<(String, Vec<Col>, Vec<Value>)>,
    pending_post: Option<(String, Value, String)>,
    /// The home page's role center: bumped each time it reloads, so late numbers of an older load are dropped.
    home_gen: u64,
    /// Tabs of tables (`tabTables`): the page as described (v.page is it with the shown tab's columns and row link),
    /// what each tab's source answered, the tab shown, the tab to show (default, or the one shown before), when they were asked.
    tab_base: Option<Rc<Page>>,
    tabs: Vec<TabData>,
    tab_cur: Option<usize>,
    tab_want: String,
    tab_asked: Instant,
    /// The title row's actions as the page has them, and the room they have (the ones that do not fit go under 「更多」).
    actions_all: Vec<PAction>,
    actions_room: f32,
}

/// One tab of a tabs-of-tables page: None until its source answers.
#[derive(Default, Clone)]
struct TabData {
    total: Option<usize>,
    rows: Vec<Value>,
}

thread_local! {
    static VIEW: RefCell<Option<View>> = const { RefCell::new(None) };
}

/// Run `f` on the view state; None when it is busy (a callback arrived while we were updating the UI).
fn with<R>(f: impl FnOnce(&mut View) -> R) -> Option<R> {
    VIEW.with(|v| v.try_borrow_mut().ok().and_then(|mut b| b.as_mut().map(f)))
}

fn ui() -> Option<AppWindow> {
    crate::win()
}

fn ps(ui: &AppWindow) -> PageState<'_> {
    ui.global::<PageState>()
}

fn vm<T: Clone + 'static>(v: Vec<T>) -> ModelRc<T> {
    ModelRc::new(VecModel::from(v))
}

// ---------- values ----------

fn text_of(v: &Value) -> String {
    match v {
        Value::String(s) => s.clone(),
        Value::Number(n) => n.to_string(),
        Value::Bool(b) => if *b { "是".into() } else { "否".into() },
        _ => String::new(),
    }
}

fn truthy(v: Option<&Value>) -> bool {
    match v {
        None | Some(Value::Null) => false,
        Some(Value::Bool(b)) => *b,
        Some(Value::String(s)) => !s.is_empty(),
        Some(Value::Number(n)) => n.to_string().trim_start_matches(['-', '0', '.']).chars().any(|c| c != '0' && c != '.'),
        Some(_) => true,
    }
}

fn is_numeric(kind: &str) -> bool {
    matches!(kind, "money" | "amount" | "qty" | "unit" | "rate" | "int")
}

struct Ctx {
    dec: u32,
    lcy: String,
}

fn ctx() -> Ctx {
    Ctx { dec: crate::dec(), lcy: crate::lcy() }
}

fn signed(c: &Col, v: &Value) -> i128 {
    let n = num::of(v);
    if c.sign == "negate" { -n } else { n }
}

/// One value as the page shows it (cell, field or FactBox row).
fn show(c: &Col, row: &Value, cx: &Ctx) -> String {
    let v = row.get(&c.key).unwrap_or(&Value::Null);
    let blank = |s: String| if s.is_empty() { c.blank_text.clone() } else { s };
    if v.is_null() || (v.as_str() == Some("") && is_numeric(&c.kind)) {
        return c.blank_text.clone();
    }
    match c.kind.as_str() {
        "money" | "amount" => {
            let n = signed(c, v);
            if n == 0 && c.blank_zero {
                return c.blank_text.clone();
            }
            let s = num::fmt(n, cx.dec);
            if c.kind == "amount" {
                let cur = row.get(&c.currency).map(text_of).filter(|x| !x.is_empty()).unwrap_or_else(|| cx.lcy.clone());
                format!("{} {}", s, cur)
            } else {
                s
            }
        }
        "qty" => num::fmt_flex(signed(c, v), 0),
        "unit" => num::fmt_flex(signed(c, v), cx.dec),
        "rate" => num::fmt(signed(c, v), c.decimals.unwrap_or(2)),
        "int" => {
            let n = signed(c, v);
            if n == 0 && c.blank_zero { c.blank_text.clone() } else { num::fmt(n, 0).replace(',', "") }
        }
        _ => blank(text_of(v)),
    }
}

fn title_of(c: &Col, rec: &Value) -> String {
    if !c.title_from.is_empty() {
        if let Some(t) = rec.get(&c.title_from).map(text_of).filter(|t| !t.is_empty()) {
            return t;
        }
    }
    c.title.clone()
}

// ---------- links ----------

/// "page?k=v&k=v" — the one way a link travels from a model to `go`.
fn encode(page: &str, params: &BTreeMap<String, String>) -> String {
    let q: Vec<String> = params.iter().filter(|(_, v)| !v.is_empty()).map(|(k, v)| format!("{}={}", http::enc(k), http::enc(v))).collect();
    if q.is_empty() { page.to_string() } else { format!("{}?{}", page, q.join("&")) }
}

fn pct_decode(s: &str) -> String {
    let b = s.as_bytes();
    let mut out = Vec::with_capacity(b.len());
    let mut i = 0;
    while i < b.len() {
        if b[i] == b'%' && i + 3 <= b.len() {
            if let Some(x) = std::str::from_utf8(&b[i + 1..i + 3]).ok().and_then(|h| u8::from_str_radix(h, 16).ok()) {
                out.push(x);
                i += 3;
                continue;
            }
        }
        out.push(b[i]);
        i += 1;
    }
    String::from_utf8_lossy(&out).into_owned()
}

fn decode(target: &str) -> (String, BTreeMap<String, String>) {
    let (page, q) = target.split_once('?').unwrap_or((target, ""));
    let params = q.split('&').filter(|kv| !kv.is_empty()).map(|kv| {
        let (k, v) = kv.split_once('=').unwrap_or((kv, ""));
        (pct_decode(k), pct_decode(v))
    });
    (page.to_string(), params.collect())
}

impl View {
    /// A template value: `@user` is the current user; else the row (or record) first, then the page's filters (period gives from / to), then its parameters.
    fn lookup(&self, key: &str, row: &Value) -> String {
        // `{@user}`: the current user chosen in the top bar (no login in the prototype).
        if key == "@user" {
            return crate::user::current();
        }
        if let Some(v) = row.get(key).filter(|v| !v.is_null()) {
            return text_of(v);
        }
        if let Some(p) = &self.page {
            for (f, val) in p.filters.iter().zip(&self.filters) {
                match (f.kind.as_str(), key) {
                    ("period", "from") => return val.from.clone(),
                    ("period", "to") => return val.to.clone(),
                    _ if f.key == key => return if f.kind == "toggle" { if val.on { "true".into() } else { String::new() } } else { val.value.clone() },
                    _ => {}
                }
            }
        }
        self.params.get(key).cloned().unwrap_or_default()
    }

    fn fill(&self, tpl: &str, row: &Value) -> String {
        let mut out = String::new();
        let mut rest = tpl;
        while let Some(a) = rest.find('{') {
            out.push_str(&rest[..a]);
            let Some(b) = rest[a..].find('}') else { break };
            out.push_str(&self.lookup(&rest[a + 1..a + b], row));
            rest = &rest[a + b + 1..];
        }
        out.push_str(rest);
        out
    }

    fn page_exists(&self, id: &str) -> bool {
        self.nav.pages.contains_key(id) || id == "home.chat"
    }

    /// The encoded target of a link for this row, or "" when the condition fails or the page does not exist yet.
    fn target(&self, link: &desc::Link, cond: &str, row: &Value) -> String {
        if (!cond.is_empty() && !truthy(row.get(cond))) || (!link.cond.is_empty() && !truthy(row.get(&link.cond))) {
            return String::new();
        }
        let page = self.fill(&link.page, row);
        if page.is_empty() || !self.page_exists(&page) {
            return String::new();
        }
        let params: BTreeMap<String, String> = if !link.params_from.is_empty() {
            row.get(&link.params_from).and_then(|o| o.as_object()).map(|o| o.iter().map(|(k, v)| (k.clone(), text_of(v))).collect()).unwrap_or_default()
        } else {
            link.params.iter().map(|(k, t)| (k.clone(), self.fill(t, row))).collect()
        };
        encode(&page, &params)
    }
}

// ---------- column layout (the 1280px rule) ----------

fn class_w(c: &Col) -> f32 {
    match c.width.as_str() {
        "xs" => 64.0,
        "s" => 96.0,
        "m" => 132.0,
        "l" => 180.0,
        "xl" => 260.0,
        _ => if is_numeric(&c.kind) { 132.0 } else { 120.0 },
    }
}

/// Width of `s` in the table's 13px font (Microsoft YaHei UI; CJK characters full width). On the generous side, so a
/// code or a date measured to fit is never cut by a pixel.
fn text_w(s: &str) -> f32 {
    s.chars()
        .map(|c| match c {
            'A'..='Z' => if matches!(c, 'I' | 'J') { 4.6 } else if matches!(c, 'M' | 'W') { 11.6 } else { 8.8 },
            '0'..='9' => 7.6,
            'i' | 'j' | 'l' | 'f' | 't' | 'r' => 4.6,
            'm' | 'w' => 10.6,
            'a'..='z' => 7.3,
            ' ' => 3.8,
            '.' | ',' | ':' | ';' | '\'' | '|' | '!' => 3.6,
            '-' | '(' | ')' | '[' | ']' | '/' => 4.8,
            c if c.is_ascii() => 7.6,
            _ => 13.4,
        })
        .sum()
}

impl Spec {
    fn new(cols: Vec<Col>, visible: Vec<bool>, server_sort: bool) -> Spec {
        let n = cols.len();
        let mut spec = Spec { cols, visible, auto_hidden: vec![false; n], shown: Vec::new(), width: 0.0, user_w: HashMap::new(), need: Vec::new(), measured: false, model: Rc::new(VecModel::default()), server_sort };
        spec.measure(&[], &[]);
        spec
    }

    /// What each column needs for its title (12px bold, sort arrow) and its longest value in `rows` and `totals` (bold).
    fn measure(&mut self, rows: &[&Row], totals: &[SharedString]) {
        self.need = self.cols.iter().map(|c| text_w(&c.title) * 12.0 / 13.0 + 26.0).collect();
        self.measured = !rows.is_empty();
        let mut fit = |i: usize, s: &str, k: f32| {
            if let Some(n) = self.need.get_mut(i) {
                *n = n.max(text_w(s) * k + 16.0);
            }
        };
        for r in rows {
            for (i, c) in r.cells.iter().enumerate() {
                fit(i, c, 1.0);
            }
        }
        for (i, t) in totals.iter().enumerate() {
            fit(i, t, 1.05);
        }
    }

    /// The content width, up to a cap (longer text is cut with "…" and shows in full on hover).
    fn fit(&self, i: usize) -> f32 {
        self.need[i].min(if self.cols[i].kind == "text" { 320.0 } else { 480.0 })
    }

    /// The width a column asks for: its content (title and longest value) once rows are measured, else its width class.
    fn pref(&self, i: usize) -> f32 {
        self.user_w.get(&i).copied().unwrap_or_else(|| if self.measured { self.fit(i) } else { class_w(&self.cols[i]).max(self.fit(i)) })
    }

    /// The narrowest a column gets before it is hidden: its content (codes, dates, numbers are never cut); free text
    /// down to its width class.
    fn min_w(&self, i: usize) -> f32 {
        match self.user_w.get(&i) {
            Some(w) => *w,
            None if self.cols[i].kind == "text" => self.fit(i).min(class_w(&self.cols[i])),
            None => self.fit(i),
        }
    }

    /// Columns get their content width; when that does not fit, standard columns drop out from the right (text
    /// first, then numbers) so promoted columns stay on screen; spare room widens the text columns.
    fn layout(&mut self, width: f32, rec: &Value) {
        self.width = width;
        let avail = (width - 30.0).max(200.0);
        let mut vis: Vec<usize> = (0..self.cols.len()).filter(|i| self.visible[*i]).collect();
        self.auto_hidden = vec![false; self.cols.len()];
        loop {
            let need: f32 = vis.iter().map(|i| self.min_w(*i)).sum();
            if need <= avail || vis.len() <= 2 {
                break;
            }
            let pick = |f: &dyn Fn(&Col) -> bool| vis.iter().rposition(|i| f(&self.cols[*i]));
            let victim = pick(&|c: &Col| c.importance != "promoted" && !is_numeric(&c.kind))
                .or_else(|| pick(&|c: &Col| c.importance != "promoted"))
                .or_else(|| vis.iter().enumerate().skip(2).rev().find(|(_, i)| !is_numeric(&self.cols[**i].kind)).map(|(p, _)| p))
                // Still too wide with only promoted amounts left: they go too, from the right (they can be chosen back).
                .or_else(|| Some(vis.len() - 1));
            let Some(p) = victim else { break };
            self.auto_hidden[vis[p]] = true;
            vis.remove(p);
        }
        let pref_sum: f32 = vis.iter().map(|i| self.pref(*i)).sum();
        let min_sum: f32 = vis.iter().map(|i| self.min_w(*i)).sum();
        let mut w: HashMap<usize, f32> = HashMap::new();
        if avail >= pref_sum {
            // Spare room goes to the text columns, each up to 1.8 × its width.
            let growable: Vec<usize> = vis.iter().copied().filter(|i| self.cols[*i].kind == "text" && !self.user_w.contains_key(i)).collect();
            let g_sum: f32 = growable.iter().map(|i| self.pref(*i)).sum();
            let extra = avail - pref_sum;
            for i in &vis {
                let p = self.pref(*i);
                let add = if growable.contains(i) && g_sum > 0.0 { (extra * p / g_sum).min(p * 0.8) } else { 0.0 };
                w.insert(*i, p + add);
            }
        } else {
            let scale = if pref_sum > min_sum { ((avail - min_sum) / (pref_sum - min_sum)).clamp(0.0, 1.0) } else { 0.0 };
            for i in &vis {
                let m = self.min_w(*i);
                w.insert(*i, m + (self.pref(*i) - m) * scale);
            }
        }
        self.shown = vis.iter().map(|i| (*i, w.get(i).copied().unwrap_or_else(|| self.pref(*i)).floor())).collect();
        let defs: Vec<ColumnDef> = self
            .shown
            .iter()
            .map(|(i, w)| {
                let c = &self.cols[*i];
                let sortable = match &c.sort {
                    Value::Bool(b) => *b,
                    Value::String(s) => !s.is_empty(),
                    _ => false,
                };
                ColumnDef {
                    title: title_of(c, rec).into(),
                    width: *w,
                    numeric: is_numeric(&c.kind),
                    sortable: sortable && (!self.server_sort || c.sort.is_string()),
                    link: c.link.is_some(),
                    stretch: false,
                    src: *i as i32,
                    hint: c.hint.clone().into(),
                }
            })
            .collect();
        // Unchanged columns: leave the model alone (a new one makes every row build its cells again).
        if defs.len() != self.model.row_count() || defs.iter().enumerate().any(|(k, d)| self.model.row_data(k).as_ref() != Some(d)) {
            self.model.set_vec(defs);
        }
    }

    fn choices(&self) -> Vec<PChoice> {
        self.cols
            .iter()
            .enumerate()
            .map(|(i, c)| PChoice {
                title: c.title.clone().into(),
                visible: self.visible[i],
                note: if self.auto_hidden[i] { "窗口太窄，暂时隐藏".into() } else { SharedString::new() },
            })
            .collect()
    }

    fn visible_index(&self, src: usize) -> i32 {
        self.shown.iter().position(|(i, _)| *i == src).map(|p| p as i32).unwrap_or(-1)
    }
}

// ---------- rows ----------

fn build_row(mut v: Value, cols: &[Col], style: &desc::RowStyle, view: &View, cx: &Ctx) -> Row {
    // A matrix row's period values come as one array; its period columns read them as "values.0", "values.1", ...
    if cols.iter().any(|c| c.key.starts_with(PERIOD_KEY)) {
        if let Some(Value::Array(a)) = v.get("values").cloned() {
            if let Some(o) = v.as_object_mut() {
                for (i, x) in a.into_iter().enumerate() {
                    o.insert(format!("{}{}", PERIOD_KEY, i), x);
                }
            }
        }
    }
    let cells: Vec<SharedString> = cols.iter().map(|c| show(c, &v, cx).into()).collect();
    let links: Vec<bool> = if cols.iter().any(|c| c.link.is_some()) {
        cols.iter().map(|c| c.link.as_ref().map(|l| !view.target(l, &c.link_if, &v).is_empty()).unwrap_or(false)).collect()
    } else {
        Vec::new()
    };
    let flag = |k: &str| !k.is_empty() && truthy(v.get(k));
    Row {
        cells,
        bold: flag(&style.bold),
        muted: flag(&style.muted),
        indent: if style.indent.is_empty() { 0 } else { v.get(&style.indent).and_then(|x| x.as_i64()).unwrap_or(0) as i32 },
        links,
        raw: Arc::new(v),
    }
}

fn local_row(r: Row, cols: &[Col]) -> LocalRow {
    let keys = cols
        .iter()
        .enumerate()
        .map(|(i, c)| {
            if is_numeric(&c.kind) {
                Key::Num(r.raw.get(&c.key).map(|v| signed(c, v)).unwrap_or(i128::MIN))
            } else {
                Key::Text(r.cells[i].to_string())
            }
        })
        .collect();
    let search = cols.iter().enumerate().filter(|(_, c)| !is_numeric(&c.kind)).map(|(i, _)| r.cells[i].as_str()).collect::<Vec<_>>().join(" ").to_lowercase();
    LocalRow { row: r, keys, search }
}

/// Totals over the given rows (by column): amounts in their own currency only when every row has the same one.
fn totals(cols: &[Col], rows: &[&Row], cx: &Ctx, label: &str) -> Vec<SharedString> {
    let mut out: Vec<SharedString> = vec![SharedString::new(); cols.len()];
    let mut any = false;
    for (i, c) in cols.iter().enumerate() {
        if !c.sum {
            continue;
        }
        any = true;
        let sum: i128 = rows.iter().filter_map(|r| r.raw.get(&c.key)).map(|v| signed(c, v)).sum();
        out[i] = match c.kind.as_str() {
            "amount" => {
                let curs: std::collections::BTreeSet<String> = rows
                    .iter()
                    .filter(|r| r.raw.get(&c.key).map(|v| !v.is_null()).unwrap_or(false))
                    .map(|r| r.raw.get(&c.currency).map(text_of).filter(|x| !x.is_empty()).unwrap_or_else(|| cx.lcy.clone()))
                    .collect();
                match curs.len() {
                    0 => SharedString::new(),
                    1 => format!("{} {}", num::fmt(sum, cx.dec), curs.iter().next().cloned().unwrap_or_default()).into(),
                    _ => "多币种".into(),
                }
            }
            "int" => num::fmt(sum, 0).into(),
            "qty" => num::fmt_flex(sum, 0).into(),
            _ => num::fmt(sum, cx.dec).into(),
        };
    }
    if any {
        if let Some(i) = cols.iter().position(|c| !is_numeric(&c.kind) && c.kind != "date") {
            out[i] = label.into();
        }
    }
    if any { out } else { Vec::new() }
}

// ---------- matrix ----------

const PERIOD_KEY: &str = "values.";

/// A filter's current value by key (a period filter gives its start for "from").
fn filter_value(p: &Page, vals: &[FVal], key: &str) -> String {
    p.filters.iter().zip(vals).find(|(f, _)| f.key == key || (f.kind == "period" && key == "from")).map(|(f, x)| if f.kind == "period" { x.from.clone() } else { x.value.clone() }).unwrap_or_default()
}

/// Titles of `n` periods from a date: day 2026-01-05, week 2026-W02, month 2026-01, quarter 2026 Q1, year 2026.
fn period_titles(from: &str, kind: &str, n: usize) -> Vec<String> {
    use chrono::{Datelike, Days, NaiveDate};
    let d = NaiveDate::parse_from_str(from.trim(), "%Y-%m-%d").unwrap_or_else(|_| dates::work_date());
    (0..n as i32)
        .map(|i| match kind {
            "day" => d.checked_add_days(Days::new(i as u64)).map(|x| x.format("%Y-%m-%d").to_string()).unwrap_or_default(),
            "week" => d.checked_add_days(Days::new(7 * i as u64)).map(|x| x.format("%G-W%V").to_string()).unwrap_or_default(),
            "quarter" => {
                let q = d.year() * 4 + d.month0() as i32 / 3 + i;
                format!("{} Q{}", q.div_euclid(4), q.rem_euclid(4) + 1)
            }
            "year" => (d.year() + i).to_string(),
            // month, and anything unknown
            _ => {
                let m = d.year() * 12 + d.month0() as i32 + i;
                format!("{}-{:02}", m.div_euclid(12), m.rem_euclid(12) + 1)
            }
        })
        .collect()
}

/// The page with its period columns for the current filters (the description's own columns first). Re-run on a
/// filter change: the period columns it added last time are replaced.
fn with_periods(p: &Page, vals: &[FVal]) -> Page {
    let Some(m) = &p.matrix else { return p.clone() };
    let mut out = p.clone();
    out.columns.retain(|c| !c.key.starts_with(PERIOD_KEY));
    let titles = period_titles(&filter_value(p, vals, "from"), &filter_value(p, vals, "periodType"), m.periods);
    out.columns.extend(titles.into_iter().enumerate().map(|(i, t)| Col {
        key: format!("{}{}", PERIOD_KEY, i),
        title: t,
        kind: if m.kind.is_empty() { "money".into() } else { m.kind.clone() },
        width: "m".into(),
        // Not promoted: when the window is narrow the last periods drop out (and can be chosen back), the row titles stay.
        importance: "standard".into(),
        hint: m.hint.clone(),
        ..Default::default()
    }));
    out
}

// ---------- init ----------

pub fn init(ui: &AppWindow) {
    let api = crate::api_rc();
    let query = Rc::new(RefCell::new(String::new()));
    let paged = PagedModel::new(200);
    {
        let (api, query) = (api.clone(), query.clone());
        paged.set_fetch(Box::new(move |gen, p| {
            let path = format!("{}&page={}&pageSize=200", query.borrow(), p + 1);
            let base = api.borrow().clone();
            crate::busy(1);
            crate::run_bg(move || http::get(&base, &path), move |res| {
                crate::busy(-1);
                page_arrived(gen, p, res);
            });
        }));
    }
    VIEW.with(|v| {
        *v.borrow_mut() = Some(View {
            nav: desc::Nav::default(),
            cache: desc::Cache::default(),
            history: vec![Entry { page: "home.chat".into(), params: BTreeMap::new(), snap: None, title: "AI 助手".into() }],
            idx: 0,
            page: None,
            params: BTreeMap::new(),
            filters: Vec::new(),
            record: Rc::new(Value::Null),
            gen: 0,
            specs: HashMap::new(),
            local: LocalTable::new(),
            lines: LocalTable::new(),
            preview: LocalTable::new(),
            paged,
            paged_on: false,
            query,
            sort: None,
            restore: None,
            prefs: HashMap::new(),
            asked: Instant::now(),
            list_total: 0,
            server_totals: Value::Null,
            lookups: HashMap::new(),
            lookup_query: None,
            layout: None,
            layout_prefs: load_layout_prefs(),
            left: LocalTable::new(),
            right: LocalTable::new(),
            below: LocalTable::new(),
            edit: None,
            edit_serial: 0,
            keep_layout: false,
            edit_lookups: HashMap::new(),
            field_errors: HashMap::new(),
            confirm: None,
            preview_tables: Vec::new(),
            pending_post: None,
            home_gen: 0,
            tab_base: None,
            tabs: Vec::new(),
            tab_cur: None,
            tab_want: String::new(),
            tab_asked: Instant::now(),
            actions_all: Vec::new(),
            actions_room: f32::MAX,
        })
    });
    let s = ps(ui);
    s.on_go(|t| go(&t));
    s.on_back(back);
    s.on_filter_text(|i, v| filter_changed(i as usize, |f| f.value = v.to_string()));
    s.on_filter_period(|i, p, a, b| {
        filter_changed(i as usize, |f| {
            f.preset = p;
            f.from = a.to_string();
            f.to = b.to_string();
        })
    });
    s.on_filter_toggle(|i, on| filter_changed(i as usize, |f| f.on = on));
    s.on_filter_choice(|i, k| {
        let val = with(|v| Some(v.page.as_ref()?.filters.get(i as usize)?.options.get(k as usize)?.value.clone())).flatten();
        if let Some(val) = val {
            filter_changed(i as usize, |f| f.value = val);
        }
    });
    s.on_lookup_query(|i, t| lookup_query(i as usize, t.to_string()));
    s.on_sort_clicked(|t, j, add| sort_clicked(&t, j, add));
    s.on_open_row(|t, i| open_row(&t, i));
    s.on_cell_link(|t, i, j| cell_link(&t, i, j as usize));
    s.on_tree_toggle(|i| tree_toggle(i.max(0) as usize));
    s.on_column_toggled(|j, on| column_toggled(j as usize, on));
    s.on_action(action);
    s.on_action_enabled(|k, sel, _rev| k <= LAYOUT_KEY0 || action_enabled(k.max(0) as usize, sel));
    s.on_preview_tab_chosen(|k| edit::preview_tab(k.max(0) as usize));
    s.on_table_tab_chosen(table_tab_chosen);
    s.on_actions_room(|w| actions_room(w));
    s.on_preview_confirmed(edit::preview_confirmed);
    s.on_confirm_answer(edit::confirm_answer);
    s.on_field_commit(|k, t| edit::field_commit(&k, &t));
    s.on_field_query(|k, t| edit::field_query(&k, &t));
    simple::init(ui);
    let e = ui.global::<crate::Editing>();
    e.on_click(|t, i, x| edit::click(&t, i, x));
    e.on_start(|t, i, j| edit::start(&t, i, j));
    e.on_commit(|t, mv| edit::commit(&t, mv));
    e.on_blur(|t, serial| edit::blur(&t, serial));
    e.on_cancel(edit::escape);
    e.on_query(|t| edit::query(&t));
    e.on_delete_row(|t, i| edit::delete_row(&t, i));
    e.on_insert_row(|t, i| edit::insert_row(&t, i));
    let sh = ui.global::<Shell>();
    sh.on_nav_go(|id| open(&id, BTreeMap::new()));
    sh.on_back(back);
    sh.on_forward(forward);
    load_nav();
}

/// The menu: modules, groups and items, plus the current version of every page description.
pub fn load_nav() {
    let base = crate::api();
    let t0 = Instant::now();
    crate::run_bg(move || http::get(&base, "/api/ui/nav"), move |res| {
        let Some(ui) = ui() else { return };
        match res {
            Err(e) => crate::status(format!("菜单：{}（服务器需要更新到含页面描述的版本）", e), true),
            Ok(r) => {
                let nav: desc::Nav = match serde_json::from_value(r.json) {
                    Ok(n) => n,
                    Err(e) => return crate::status(format!("菜单读不懂：{}", e), true),
                };
                let modules: Vec<NavModule> = nav
                    .modules
                    .iter()
                    .map(|m| NavModule {
                        title: m.title.clone().into(),
                        groups: vm(m
                            .groups
                            .iter()
                            .map(|g| NavGroup {
                                title: g.title.clone().into(),
                                items: vm(g.items.iter().map(|n| NavEntry { id: n.page.clone().into(), title: n.title.clone().into(), en: n.bc_name.clone().into(), ready: n.ready }).collect()),
                            })
                            .collect()),
                    })
                    .collect();
                ui.global::<Shell>().set_modules(vm(modules));
                let n = nav.pages.len();
                let home = with(|v| {
                    v.nav = nav;
                    v.history[v.idx].page == "home.chat"
                });
                if home == Some(true) {
                    home_cues();
                }
                crate::log_line(&format!("nav: {:.0} ms, {} page descriptions", crate::ms(t0.elapsed()), n));
            }
        }
    });
}

// ---------- navigation ----------

pub fn go(target: &str) {
    let (page, params) = decode(target);
    open(&page, params);
}

/// Whether the menu lists a description for this page (or it is the home page).
pub fn has_page(id: &str) -> bool {
    with(|v| v.page_exists(id)).unwrap_or(false)
}

/// Open a page (pushes history).
pub fn open(page: &str, params: BTreeMap<String, String>) {
    let ok = with(|v| {
        v.snapshot();
        v.history.truncate(v.idx + 1);
        v.history.push(Entry { page: page.to_string(), params, snap: None, title: String::new() });
        v.idx = v.history.len() - 1;
    });
    if ok.is_some() {
        show_current();
    }
}

pub fn back() {
    let moved = with(|v| {
        if v.idx == 0 {
            return false;
        }
        v.snapshot();
        v.idx -= 1;
        true
    });
    if moved == Some(true) {
        show_current();
    }
}

pub fn forward() {
    let moved = with(|v| {
        if v.idx + 1 >= v.history.len() {
            return false;
        }
        v.snapshot();
        v.idx += 1;
        true
    });
    if moved == Some(true) {
        show_current();
    }
}

/// Re-show the current page with fresh data (after a company switch).
pub fn refresh() {
    with(|v| v.snapshot());
    show_current();
}

impl View {
    fn snapshot(&mut self) {
        let Some(ui) = ui() else { return };
        let s = ps(&ui);
        if let Some(e) = self.history.get_mut(self.idx) {
            if self.page.as_ref().map(|p| p.id == e.page).unwrap_or(false) {
                e.snap = Some(Snap { filters: self.filters.clone(), sort: self.sort, scroll: s.get_scroll_y(), selected: s.get_selected(), tab: self.tab_want.clone() });
            }
        }
    }

    /// Module index and menu title of a page, if the menu has it.
    fn module_of(&self, page: &str) -> Option<(usize, String)> {
        self.module_of_from(page, usize::MAX)
    }

    /// The same, the module `cur` first: a page placed in several modules (the journals also under 银行) stays in the one shown.
    fn module_of_from(&self, page: &str, cur: usize) -> Option<(usize, String)> {
        if let Some(m) = self.nav.modules.get(cur) {
            for g in &m.groups {
                if let Some(n) = g.items.iter().find(|n| n.page == page) {
                    return Some((cur, n.title.clone()));
                }
            }
        }
        for (mi, m) in self.nav.modules.iter().enumerate() {
            for g in &m.groups {
                if let Some(n) = g.items.iter().find(|n| n.page == page) {
                    return Some((mi, n.title.clone()));
                }
            }
        }
        None
    }
}

fn show_current() {
    let Some(ui) = ui() else { return };
    let Some((entry, can_back, can_fwd)) = with(|v| (v.history[v.idx].clone(), v.idx > 0, v.idx + 1 < v.history.len())) else { return };
    let sh = ui.global::<Shell>();
    sh.set_can_back(can_back);
    sh.set_can_forward(can_fwd);
    sh.set_badge(SharedString::new());
    ui.global::<Tip>().set_shown(false);
    ui.global::<ActionMenu>().set_open(false);
    // The status bar speaks for the page shown: the new one sets its own.
    crate::status(String::new(), false);
    let id = entry.page.clone();
    // 1. The home page (AI 助手), drawn by the desktop itself.
    if id == "home.chat" {
        let (mi, title) = with(|v| v.module_of(&id)).flatten().unwrap_or((0, "AI 助手".into()));
        sh.set_module(mi as i32);
        sh.set_page(id.clone().into());
        sh.set_nav_id(id.clone().into());
        sh.set_page_title(title.into());
        sh.set_page_en("Copilot".into());
        with(|v| {
            v.page = None;
            v.params.clear();
            // Answers still on their way for the page left behind are dropped (they would set the status bar).
            v.gen += 1;
        });
        home_cues();
        return;
    }
    // 2. Menu items not described yet.
    if let Some(path) = id.strip_prefix("todo:") {
        let (mi, title) = with(|v| v.module_of(&id)).flatten().unwrap_or((0, path.to_string()));
        sh.set_module(mi as i32);
        sh.set_page("view".into());
        sh.set_nav_id(id.clone().into());
        sh.set_page_title(title.into());
        sh.set_page_en(SharedString::new());
        with(|v| {
            v.page = None;
            v.gen += 1;
        });
        let s = ps(&ui);
        reset(&s);
        s.set_kind("Todo".into());
        s.set_message("这一页还在准备中。".into());
        return;
    }
    // 3. A described page: from the cache when the menu says it is current, else from the server.
    let cached = with(|v| {
        let ver = v.nav.pages.get(&id).cloned();
        v.cache.get(&id, ver.as_deref())
    })
    .flatten();
    match cached {
        Some(p) => {
            crate::log_line(&format!("open {}: description from cache", id));
            render(p, entry);
        }
        None => {
            let base = crate::api();
            let path = format!("/api/ui/pages/{}", http::enc(&id));
            ps(&ui).set_loading(true);
            sh.set_page("view".into());
            crate::busy(1);
            crate::run_bg(move || http::get(&base, &path), move |res| {
                crate::busy(-1);
                match res.and_then(|r| with(|v| v.cache.put(&r.json)).unwrap_or_else(|| Err("忙".into())).map(|p| (p, r.ms))) {
                    Err(e) => {
                        if let Some(ui) = crate::win() {
                            let s = ps(&ui);
                            reset(&s);
                            s.set_kind("Error".into());
                            s.set_message(format!("打不开这一页：{}", e).into());
                        }
                        crate::status(format!("打不开这一页：{}", e), true);
                    }
                    Ok((p, ms)) => {
                        crate::log_line(&format!("open {}: description {:.0} ms", p.id, ms));
                        // Still the page the user wants?
                        if with(|v| v.history[v.idx].page == p.id) == Some(true) {
                            render(p, entry);
                        }
                    }
                }
            });
        }
    }
}

fn reset(s: &PageState) {
    s.set_kind(SharedString::new());
    s.set_description(SharedString::new());
    s.set_message(SharedString::new());
    s.set_filters(ModelRc::default());
    s.set_rows(ModelRc::default());
    s.set_totals(ModelRc::default());
    s.set_choices(ModelRc::default());
    s.set_count_text(SharedString::new());
    s.set_header_text(SharedString::new());
    s.set_header_target(SharedString::new());
    s.set_tabs(ModelRc::default());
    s.set_factboxes(ModelRc::default());
    s.set_actions(ModelRc::default());
    s.set_line_rows(ModelRc::default());
    s.set_line_totals(ModelRc::default());
    s.set_doc_totals(ModelRc::default());
    s.set_lines_empty("没有行".into());
    s.set_sample_target(SharedString::new());
    s.set_footer(ModelRc::default());
    s.set_cue_groups(ModelRc::default());
    s.set_preview_open(false);
    s.set_preview_tabs(ModelRc::default());
    s.set_preview_confirm(SharedString::new());
    s.set_confirm_open(false);
    s.set_editable(false);
    s.set_lines_editable(false);
    s.set_field_options(ModelRc::default());
    edit::cancel();
    s.set_selected(-1);
    s.set_scroll_y(0.0);
    s.set_sort_col(-1);
    s.set_indent_col(-1);
    s.set_layout(SharedString::new());
    s.set_left_rows(ModelRc::default());
    s.set_right_rows(ModelRc::default());
    s.set_below_rows(ModelRc::default());
    s.set_table_tabs(ModelRc::default());
    s.set_table_tab(-1);
}

fn initial_filters(p: &Page, params: &BTreeMap<String, String>) -> Vec<FVal> {
    let work = dates::work_date();
    p.filters
        .iter()
        .map(|f| {
            let mut v = FVal::default();
            match f.kind.as_str() {
                "period" => {
                    let names = ["本月", "上月", "本季", "本年", "上年", "全部"];
                    v.preset = names.iter().position(|n| *n == f.default).unwrap_or(3) as i32;
                    let (a, b) = dates::preset(v.preset, work);
                    v.from = a;
                    v.to = b;
                    if params.contains_key("from") || params.contains_key("to") {
                        v.from = params.get("from").cloned().unwrap_or_default();
                        v.to = params.get("to").cloned().unwrap_or_default();
                        v.preset = if v.from.is_empty() && v.to.is_empty() { 5 } else { 6 };
                    }
                }
                "toggle" => v.on = params.get(&f.key).map(|x| x == "true").unwrap_or(f.default == "true"),
                _ => {
                    v.value = params.get(&f.key).cloned().unwrap_or_else(|| if f.default == "workdate" { work.format("%Y-%m-%d").to_string() } else { f.default.clone() });
                    // A choice always shows one of its options (e.g. a journal's batch with no default: the first).
                    if f.kind == "choice" && !f.options.is_empty() && !f.options.iter().any(|o| o.value == v.value) {
                        v.value = f.options[0].value.clone();
                    }
                }
            }
            v
        })
        .collect()
}

fn filter_model(f: &desc::Filter, v: &FVal, lookups: &HashMap<String, Rc<Vec<(String, String)>>>) -> PFilter {
    // A lookup shows its value alone until the options (and so the label) arrive.
    let label = match (f.kind.as_str(), &f.lookup) {
        ("lookup", Some(l)) if !v.value.is_empty() => match lookups.get(&l.source).and_then(|o| o.iter().find(|(x, _)| *x == v.value)) {
            Some((x, name)) => format!("{} {}", x, name),
            None => v.value.clone(),
        },
        _ => String::new(),
    };
    PFilter {
        kind: f.kind.clone().into(),
        title: f.title.clone().into(),
        value: v.value.clone().into(),
        from: v.from.clone().into(),
        to: v.to.clone().into(),
        preset: v.preset,
        on: v.on,
        placeholder: f.placeholder.clone().into(),
        width: if f.width > 0.0 { f.width } else if f.kind == "search" { 180.0 } else { 120.0 },
        labels: vm(f.options.iter().map(|o| SharedString::from(o.label.as_str())).collect()),
        index: f.options.iter().position(|o| o.value == v.value).map(|x| x as i32).unwrap_or(-1),
        label: label.into(),
    }
}

fn filter_models(p: &Page, vals: &[FVal], lookups: &HashMap<String, Rc<Vec<(String, String)>>>) -> Vec<PFilter> {
    p.filters.iter().zip(vals).map(|(f, v)| filter_model(f, v, lookups)).collect()
}

/// Redraw the lookup filters (their labels) after a value or the options changed.
fn sync_lookup_rows() {
    let Some(ui) = ui() else { return };
    let Some(rows) = with(|v| {
        let p = v.page.clone()?;
        Some(p.filters.iter().zip(&v.filters).enumerate().filter(|(_, (f, _))| f.kind == "lookup").map(|(i, (f, x))| (i, filter_model(f, x, &v.lookups))).collect::<Vec<_>>())
    })
    .flatten() else { return };
    let m = ps(&ui).get_filters();
    for (i, row) in rows {
        if i < m.row_count() {
            m.set_row_data(i, row);
        }
    }
}

/// Fetch the options of every lookup filter on the page (one request per data source).
fn load_lookups(p: &Page) {
    let mut sources: Vec<desc::LookupSource> = Vec::new();
    for l in p.filters.iter().filter(|f| f.kind == "lookup").filter_map(|f| f.lookup.clone()) {
        if !l.source.is_empty() && !sources.iter().any(|x| x.source == l.source) {
            sources.push(l);
        }
    }
    for l in sources {
        let base = crate::api();
        let path = format!("/api/ui/data/{}", http::enc(&l.source));
        crate::run_bg(move || http::get(&base, &path), move |res| {
            let r = match res {
                Ok(r) => r,
                Err(e) => return crate::status(format!("读不到 {} 的选项：{}", l.source, e), true),
            };
            let opts: Vec<(String, String)> = match r.json.get("rows") {
                Some(Value::Array(a)) => a.iter().map(|row| (row.get(&l.value).map(text_of).unwrap_or_default(), row.get(&l.label).map(text_of).unwrap_or_default())).filter(|(x, _)| !x.is_empty()).collect(),
                _ => Vec::new(),
            };
            // Only while a page that uses this source is still open.
            let open = with(|v| {
                let uses = v.page.as_ref().map(|p| p.filters.iter().any(|f| f.lookup.as_ref().map(|x| x.source == l.source).unwrap_or(false))).unwrap_or(false);
                if uses {
                    v.lookups.insert(l.source.clone(), Rc::new(opts));
                }
                uses.then(|| v.lookup_query.clone()).flatten()
            })
            .flatten();
            sync_lookup_rows();
            if let Some((i, t)) = open {
                lookup_query(i, t);
            }
        });
    }
}

/// Fill the open lookup popup: options whose value or label contains the typed text (case-insensitive).
fn lookup_query(i: usize, text: String) {
    let Some(ui) = ui() else { return };
    let Some(opts) = with(|v| {
        let src = v.page.as_ref()?.filters.get(i)?.lookup.as_ref()?.source.clone();
        let q = text.trim().to_lowercase();
        let all = v.lookups.get(&src).cloned().unwrap_or_default();
        v.lookup_query = Some((i, text));
        Some(
            all.iter()
                .filter(|(x, l)| q.is_empty() || x.to_lowercase().contains(&q) || l.to_lowercase().contains(&q))
                .map(|(x, l)| POption { value: x.clone().into(), label: l.clone().into() })
                .collect::<Vec<_>>(),
        )
    })
    .flatten() else { return };
    ps(&ui).set_lookup_options(vm(opts));
}

fn is_list(kind: &str) -> bool {
    matches!(kind, "List" | "Report" | "Worksheet" | "Journal" | "Navigate" | "Matrix")
}

const PROCESSING_TEXT: &str = "这是处理作业：运行后直接生成分录，不出报表";

const SKELETON_EMPTY: &str = "示例页，暂无数据";

/// A journal's footer: each total as label and value (empty until the page has data).
fn footer_models(p: &Page, rec: &Value, cx: &Ctx) -> Vec<PTotal> {
    p.footer.iter().map(|c| PTotal { label: title_of(c, rec).into(), value: if p.skeleton { SharedString::new() } else { show(c, rec, cx).into() }, strong: c.strong }).collect()
}

/// Draw the page skeleton from its description, then load its data.
fn render(p: Rc<Page>, entry: Entry) {
    let Some(ui) = ui() else { return };
    simple::reset(p.entry == "simple");
    let sh = ui.global::<Shell>();
    let s = ps(&ui);
    reset(&s);
    let filters = match &entry.snap {
        Some(sn) if sn.filters.len() == p.filters.len() => sn.filters.clone(),
        _ => initial_filters(&p, &entry.params),
    };
    // A matrix's period columns follow its filters.
    let p = if p.matrix.is_some() { Rc::new(with_periods(&p, &filters)) } else { p };
    // 1. Where we are: module tab and menu item.
    let cur = usize::try_from(sh.get_module()).unwrap_or(usize::MAX);
    let (mi, nav_id) = with(|v| {
        let own = v.module_of_from(&p.id, cur);
        let parent = if p.parent.is_empty() { None } else { v.module_of(&p.parent) };
        let by_title = v.nav.modules.iter().position(|m| m.title == p.module);
        // A card opened from a list keeps that list (and its module) selected.
        let prev = if v.idx > 0 { v.history.get(v.idx - 1).filter(|e| !e.title.is_empty() && e.page != p.id) } else { None };
        let from = if own.is_none() { prev.and_then(|e| v.module_of(&e.page)) } else { None };
        let mi = own.as_ref().or(from.as_ref()).or(parent.as_ref()).map(|(i, _)| *i).or(by_title).unwrap_or(0);
        let nav_id = if own.is_some() { p.id.clone() } else { prev.map(|e| e.page.clone()).unwrap_or_else(|| p.parent.clone()) };
        (mi, nav_id)
    })
    .unwrap_or_default();
    sh.set_module(mi as i32);
    sh.set_nav_id(nav_id.into());
    sh.set_page("view".into());
    sh.set_page_title(p.title.clone().into());
    sh.set_page_en(p.bc_name.clone().into());
    // 2. Page state.
    s.set_kind(if p.processing { "Processing".into() } else { p.kind.clone().into() });
    s.set_description(p.description.clone().into());
    s.set_empty_text(if p.skeleton { SKELETON_EMPTY.into() } else if p.empty.is_empty() { "没有数据".into() } else { p.empty.clone().into() });
    with(|v| {
        v.lookups.clear();
        v.lookup_query = None;
        v.edit_lookups.clear();
        v.field_errors.clear();
    });
    s.set_editable(edit::table_editable(&p, "page"));
    s.set_lines_editable(edit::table_editable(&p, "lines"));
    s.set_filters(vm(filter_models(&p, &filters, &HashMap::new())));
    s.set_lookup_options(ModelRc::default());
    // A skeleton's filters work but ask the server for nothing, lookup options included.
    if !p.skeleton {
        load_lookups(&p);
    }
    s.set_open_text(if p.open.is_some() { "打开".into() } else { "选择".into() });
    let title = if is_list(&p.kind) { p.title.clone() } else { String::new() };
    let (chosen, lay) = with(|v| chosen_layout(&p, &v.layout_prefs)).unwrap_or((None, None));
    let side = side_by_side(&p, &lay);
    // A record's actions wait for the record (their conditions read it); a skeleton has no record to wait for.
    if is_list(&p.kind) || p.skeleton {
        set_actions(&s, page_actions(&p, chosen));
    } else {
        set_actions(&s, Vec::new());
    }
    s.set_footer(vm(footer_models(&p, &Value::Null, &ctx())));
    let snap = entry.snap.clone();
    with(|v| {
        v.page = Some(p.clone());
        v.params = entry.params.clone();
        v.filters = filters;
        v.gen += 1;
        v.record = Rc::new(Value::Null);
        v.restore = snap.clone();
        v.sort = snap.as_ref().and_then(|s| s.sort);
        v.local.tree = p.row_style.tree && p.source.paging != "server";
        v.local.collapsed.clear();
        v.layout = side.clone();
        v.tab_base = p.tab_tables.is_some().then(|| p.clone());
        v.tabs.clear();
        v.tab_cur = None;
        v.tab_want = snap.as_ref().map(|s| s.tab.clone()).filter(|t| !t.is_empty()).or_else(|| p.tab_tables.as_ref().map(|t| t.default.clone())).unwrap_or_default();
        if let Some(e) = v.history.get_mut(v.idx) {
            e.title = title;
        }
    });
    // 3. Columns and data. A processing job has neither: its filters are the request page, it fetches nothing.
    if p.processing {
        s.set_message(PROCESSING_TEXT.into());
        s.set_loading(false);
        crate::status(format!("{}：处理作业，不出报表", p.title), false);
    } else if is_list(&p.kind) {
        let server = p.source.paging == "server" && !p.skeleton;
        let visible = with(|v| v.prefs.get(&p.id).cloned()).flatten().filter(|x| x.len() == p.columns.len()).unwrap_or_else(|| p.columns.iter().map(|c| c.importance != "additional").collect());
        let mut spec = Spec::new(p.columns.clone(), visible, server);
        let width = with(|v| v.specs.get("page").map(|s| s.width).unwrap_or(0.0)).unwrap_or(0.0);
        if width > 0.0 {
            spec.layout(width, &Value::Null);
        }
        s.set_columns(ModelRc::from(spec.model.clone()));
        s.set_choices(vm(spec.choices()));
        if let Some(rs) = p.row_style.indent_column.as_str().chars().next().map(|_| p.row_style.indent_column.clone()) {
            s.set_indent_col(p.columns.iter().position(|c| c.key == rs).map(|x| x as i32).unwrap_or(-1));
        }
        with(|v| {
            v.specs.insert("page".into(), spec);
        });
        if side.is_some() {
            show_layout(&s);
        }
        if p.skeleton {
            let sample = with(|v| p.open.as_ref().map(|l| v.fill(&l.page, &Value::Null)).filter(|pg| !pg.is_empty() && v.page_exists(pg))).flatten();
            s.set_sample_target(sample.map(|pg| encode(&pg, &BTreeMap::new())).unwrap_or_default().into());
            show_skeleton_list(&s);
        } else {
            load_list();
        }
    } else if p.kind == "Cues" {
        show_cues(&s, &p);
    } else if p.skeleton {
        show_record(&p, Value::Object(Default::default()), Vec::new());
        crate::status(format!("{}：示例页，不取数据", p.title), false);
    } else {
        s.set_loading(true);
        load_record();
    }
}

/// Cues (BC role center): every tile asks its source for its number (each time the page shows, so after a change of
/// user or a return from a list it is current). A tile whose source needs the current user shows "—" while none is chosen.
fn show_cues(s: &PageState, p: &Page) {
    let Some((gen, groups, jobs)) = with(|v| {
        let (groups, jobs) = v.cue_models(p);
        (v.gen, groups, jobs)
    }) else { return };
    s.set_cue_groups(vm(groups));
    s.set_loading(false);
    load_cue_counts(CueSink::Page(gen), jobs);
}

/// Where cue numbers go: the described Cues page (its `gen`), or the home page's role center (`home_gen`).
#[derive(Clone, Copy)]
enum CueSink {
    Page(u64),
    Home(u64),
}

/// One tile's count request: (group, tile, request path, `count`).
type CueJob = (usize, usize, String, String);

impl View {
    /// The tiles of a Cues page ("…" until their numbers arrive) and the requests for the numbers.
    fn cue_models(&self, p: &Page) -> (Vec<PCueGroup>, Vec<CueJob>) {
        let no_user = crate::user::current().is_empty();
        let mut jobs: Vec<CueJob> = Vec::new();
        let groups: Vec<PCueGroup> = p
            .groups
            .iter()
            .enumerate()
            .map(|(gi, g)| {
                let tiles = g.tiles.iter().enumerate().map(|(ti, c)| {
                    let target = c.open.as_ref().map(|l| self.target(l, "", &Value::Null)).unwrap_or_default();
                    let (value, note) = if no_user && c.source.params.values().any(|t| t.contains("{@user}")) {
                        ("—", "选择用户后显示")
                    } else {
                        let qs: Vec<String> = c.source.params.iter().map(|(k, t)| (k, self.fill(t, &Value::Null))).filter(|(_, x)| !x.is_empty()).map(|(k, x)| format!("{}={}", k, http::enc(&x))).collect();
                        jobs.push((gi, ti, format!("/api/ui/data/{}?{}", http::enc(&c.source.name), qs.join("&")), c.count.clone()));
                        ("…", "")
                    };
                    PCue { title: c.title.clone().into(), value: value.into(), note: note.into(), hint: c.hint.clone().into(), target: target.into(), badge: c.badge }
                });
                PCueGroup { title: g.title.clone().into(), tiles: vm(tiles.collect()) }
            })
            .collect();
        (groups, jobs)
    }
}

/// Ask every tile's source for its number and put it on the tile (unless the page has moved on).
fn load_cue_counts(sink: CueSink, jobs: Vec<CueJob>) {
    for (gi, ti, path, count) in jobs {
        let base = crate::api();
        crate::busy(1);
        crate::run_bg(move || http::get(&base, &path), move |res| {
            crate::busy(-1);
            let Some(ui) = ui() else { return };
            let groups = match sink {
                CueSink::Page(gen) if with(|v| v.gen) == Some(gen) => ps(&ui).get_cue_groups(),
                CueSink::Home(gen) if with(|v| v.home_gen) == Some(gen) => ui.global::<HomeState>().get_cue_groups(),
                _ => return,
            };
            let (value, note) = match res {
                Err(e) => ("!".to_string(), e),
                Ok(r) => {
                    let rows = r.json.get("rows").and_then(|x| x.as_array());
                    if count.is_empty() || count == "total" {
                        let n = r.json.get("total").and_then(|x| x.as_u64()).unwrap_or_else(|| rows.map(|x| x.len() as u64).unwrap_or(0));
                        (n.to_string(), String::new())
                    } else {
                        let sum: i128 = rows.map(|x| x.iter().map(|row| num::of(row.get(&count).unwrap_or(&Value::Null))).sum()).unwrap_or(0);
                        (num::fmt(sum, crate::dec()), String::new())
                    }
                }
            };
            let Some(g) = groups.row_data(gi) else { return };
            let Some(mut t) = g.tiles.row_data(ti) else { return };
            if matches!(sink, CueSink::Home(_)) && t.badge {
                // The role center entry's badge: the number unless it is 0 (or not a number).
                let shown = value.chars().any(|ch| ch.is_ascii_digit() && ch != '0');
                ui.global::<HomeState>().set_badge(if shown { value.clone().into() } else { SharedString::new() });
            }
            t.value = value.into();
            t.note = note.into();
            g.tiles.set_row_data(ti, t);
        });
    }
}

/// The Cues page the home page shows when its 「角色中心」 entry is selected (BC's role center). Its description is an
/// ordinary Cues page (UiPages/pages/home.role-center.json); the home page draws its tiles with the same CuesView.
const HOME_CUES: &str = "home.role-center";

/// The home page's role center: (re)read its description (cache first) and every tile's number. Called when the home
/// page shows (so after a change of user or company too) and when the menu arrives.
pub(crate) fn home_cues() {
    let Some(ui) = ui() else { return };
    let Some((gen, ver, nav_known, cached)) = with(|v| {
        v.home_gen += 1;
        let ver = v.nav.pages.get(HOME_CUES).cloned();
        let cached = ver.as_ref().and_then(|x| v.cache.get(HOME_CUES, Some(x)));
        (v.home_gen, ver, !v.nav.pages.is_empty(), cached)
    }) else { return };
    let hs = ui.global::<HomeState>();
    if ver.is_none() {
        // No menu yet (it calls again when it arrives), or the server has no role center: no tiles.
        if nav_known {
            hs.set_cue_groups(ModelRc::default());
            hs.set_cue_title(SharedString::new());
            hs.set_cue_en(SharedString::new());
            hs.set_badge(SharedString::new());
        }
        return;
    }
    if let Some(p) = cached {
        return show_home_cues(&p, gen);
    }
    let base = crate::api();
    let path = format!("/api/ui/pages/{}", http::enc(HOME_CUES));
    crate::run_bg(move || http::get(&base, &path), move |res| {
        if with(|v| v.home_gen) != Some(gen) {
            return;
        }
        match res.and_then(|r| with(|v| v.cache.put(&r.json)).unwrap_or_else(|| Err("忙".into()))) {
            Ok(p) => show_home_cues(&p, gen),
            Err(e) => crate::status(format!("角色中心：{}", e), true),
        }
    });
}

fn show_home_cues(p: &Page, gen: u64) {
    let Some(ui) = ui() else { return };
    if p.kind != "Cues" {
        return;
    }
    let Some((groups, jobs)) = with(|v| v.cue_models(p)) else { return };
    let hs = ui.global::<HomeState>();
    hs.set_cue_title(p.title.clone().into());
    hs.set_cue_en(p.bc_name.clone().into());
    hs.set_cue_groups(vm(groups));
    hs.set_badge(SharedString::new());
    load_cue_counts(CueSink::Home(gen), jobs);
}

/// A skeleton list: header and filters only, the table empty.
fn show_skeleton_list(s: &PageState) {
    let Some(model) = with(|v| {
        v.paged_on = false;
        v.local.all.clear();
        v.local.query.clear();
        v.local.sort_col = -1;
        v.local.apply();
        v.local.model.clone()
    }) else { return };
    s.set_rows(ModelRc::from(model));
    s.set_loading(false);
    rows_changed(s);
    crate::status(format!("{}：示例页，不取数据", with(|v| v.page.as_ref().map(|p| p.title.clone())).flatten().unwrap_or_default()), false);
}

// ---------- lists ----------

fn query_of(v: &View) -> String {
    let Some(p) = &v.page else { return String::new() };
    let mut q: BTreeMap<String, String> = p.source.params.iter().map(|(k, t)| (k.clone(), v.fill(t, &Value::Null))).collect();
    let client = p.source.paging != "server";
    for (f, val) in p.filters.iter().zip(&v.filters) {
        match f.kind.as_str() {
            "period" => {
                q.insert("from".into(), val.from.clone());
                q.insert("to".into(), val.to.clone());
            }
            "toggle" => {
                q.insert(f.key.clone(), if val.on { "true".into() } else { String::new() });
            }
            "search" if client => {}
            _ => {
                q.insert(f.key.clone(), val.value.trim().to_string());
            }
        }
    }
    // Parameters the page was opened with that no filter shows (e.g. a card's number).
    for (k, val) in &v.params {
        if !p.filters.iter().any(|f| f.key == *k || (f.kind == "period" && (k == "from" || k == "to"))) {
            q.entry(k.clone()).or_insert_with(|| val.clone());
        }
    }
    if !client {
        if let (Some((src, asc)), Some(spec)) = (v.sort, v.specs.get("page")) {
            if let Some(Value::String(key)) = spec.cols.get(src).map(|c| &c.sort) {
                q.insert("sort".into(), key.clone());
                if !asc {
                    q.insert("desc".into(), "true".into());
                }
            }
        }
    }
    let qs: Vec<String> = q.iter().filter(|(_, x)| !x.is_empty()).map(|(k, x)| format!("{}={}", k, http::enc(x))).collect();
    format!("/api/ui/data/{}?{}", http::enc(&p.source.name), qs.join("&"))
}

fn load_list() {
    let Some(ui) = ui() else { return };
    let Some((path, server, gen, paged)) = with(|v| {
        v.asked = Instant::now();
        (query_of(v), v.page.as_ref().map(|p| p.source.paging == "server").unwrap_or(false), v.gen, v.paged.clone())
    }) else { return };
    let s = ps(&ui);
    s.set_loading(true);
    s.set_totals(ModelRc::default());
    if server {
        with(|v| {
            *v.query.borrow_mut() = path;
            v.paged_on = true;
            v.server_totals = Value::Null;
        });
        s.set_rows(ModelRc::from(paged.clone()));
        paged.reload();
        return;
    }
    with(|v| v.paged_on = false);
    let local_model = with(|v| v.local.model.clone());
    if let Some(m) = local_model {
        s.set_rows(ModelRc::from(m));
    }
    let base = crate::api();
    crate::busy(1);
    crate::run_bg(move || http::get(&base, &path), move |res| {
        crate::busy(-1);
        list_arrived(gen, res);
    });
}

fn list_arrived(gen: u64, res: Result<http::Reply, String>) {
    let Some(ui) = ui() else { return };
    if with(|v| v.gen) != Some(gen) {
        return;
    }
    let s = ps(&ui);
    s.set_loading(false);
    let r = match res {
        Ok(r) => r,
        Err(e) => {
            s.set_empty_text(format!("读不到数据：{}", e).into());
            return crate::status(e, true);
        }
    };
    let t = Instant::now();
    let cx = ctx();
    let mut json = r.json;
    let rows_v = match json.get_mut("rows").map(Value::take) {
        Some(Value::Array(a)) => a,
        _ => Vec::new(),
    };
    let mut record = json.get("record").cloned().unwrap_or(Value::Null);
    // Column titles from data (titleFrom): the response's record, else the first row (e.g. a report's dates on every row).
    let titled = with(|v| v.page.as_ref().map(|p| p.columns.iter().any(|c| !c.title_from.is_empty())).unwrap_or(false)).unwrap_or(false);
    if titled && record.is_null() {
        record = rows_v.first().cloned().unwrap_or(Value::Null);
    }
    // Tabs of tables: the page's own source gives the record (the header line); the tabs' sources give the rows.
    if let Some(p) = with(|v| v.page.clone()).flatten().filter(|p| p.tab_tables.is_some()) {
        with(|v| {
            v.record = Rc::new(record.clone());
            v.keep_layout = false;
        });
        nav_header(&s, &p, &record);
        let asked = with(|v| v.asked).unwrap_or_else(Instant::now);
        crate::log_line(&format!("open {}: record {:.0} ms (server {} ms), total {:.0} ms", p.title, r.ms, json.get("ms").map(text_of).unwrap_or_default(), crate::ms(asked.elapsed())));
        load_tabs(gen);
        return;
    }
    let restore = with(|v| {
        let Some(p) = v.page.clone() else { return None };
        let rows: Vec<LocalRow> = rows_v.into_iter().map(|x| local_row(build_row(x, &p.columns, &p.row_style, v, &cx), &p.columns)).collect();
        v.local.all = rows;
        v.local.query = p.filters.iter().zip(&v.filters).find(|(f, _)| f.kind == "search").map(|(_, x)| x.value.clone()).unwrap_or_default();
        v.local.sort_col = -1;
        v.local.sort2 = None;
        if let Some((src, asc)) = v.sort {
            v.local.sort_col = src as i32;
            v.local.asc = asc;
        }
        v.local.apply();
        v.record = Rc::new(record.clone());
        let keep = std::mem::take(&mut v.keep_layout);
        let refs: Vec<&Row> = v.local.all.iter().map(|r| &r.row).collect();
        let tot = totals(&p.columns, &refs, &cx, "合计");
        if let Some(spec) = v.specs.get_mut("page") {
            // After an edit the widths come from what was measured before (titles from data may still change).
            if !keep {
                spec.measure(&refs, &tot);
            }
            if spec.width > 0.0 {
                spec.layout(spec.width, &record);
            }
        }
        Some((v.restore.take(), keep))
    })
    .flatten();
    let (restore, keep) = restore.unwrap_or((None, false));
    // hideIfEmpty columns start hidden when no row has a value (until the user picks the page's columns).
    let choices = with(|v| {
        let p = v.page.clone()?;
        if keep || v.prefs.contains_key(&p.id) || !p.columns.iter().any(|c| c.hide_if_empty) {
            return None;
        }
        let want: Vec<Option<bool>> = p
            .columns
            .iter()
            .map(|c| c.hide_if_empty.then(|| c.importance != "additional" && !v.local.all.iter().all(|r| empty_value(c, &r.row.raw))))
            .collect();
        let rec = v.record.clone();
        let spec = v.specs.get_mut("page")?;
        let mut changed = false;
        for (i, w) in want.iter().enumerate() {
            if let (Some(w), Some(cur)) = (w, spec.visible.get_mut(i)) {
                changed |= *cur != *w;
                *cur = *w;
            }
        }
        if !changed {
            return None;
        }
        let width = spec.width;
        spec.layout(width, &rec);
        Some(spec.choices())
    })
    .flatten();
    if let Some(ch) = choices.or_else(|| with(|v| v.specs.get("page").map(|sp| sp.choices())).flatten()) {
        s.set_choices(vm(ch));
    }
    if let Some(p) = with(|v| v.page.clone()).flatten() {
        nav_header(&s, &p, &record);
    }
    if let Some(p) = with(|v| v.page.clone()).flatten() {
        if !p.footer.is_empty() {
            s.set_footer(vm(footer_models(&p, &record, &cx)));
        }
    }
    refresh_local_totals();
    if with(|v| v.layout.is_some()) == Some(true) {
        show_layout(&s);
    }
    if let Some(sn) = restore {
        apply_restore(&s, &sn);
    }
    let build = crate::ms(t.elapsed());
    crate::trace("list_arrived (rows, columns, totals)", t);
    let (title, n, asked) = with(|v| (v.page.as_ref().map(|p| p.title.clone()).unwrap_or_default(), v.local.all.len(), v.asked)).unwrap_or_else(|| (String::new(), 0, Instant::now()));
    crate::log_line(&format!("open {}: data {:.0} ms ({} KB {}, server {} ms), build {:.1} ms, total {:.0} ms", title, r.ms, r.bytes / 1024, if r.msgpack { "msgpack" } else { "json" }, json.get("ms").map(text_of).unwrap_or_default(), build, crate::ms(asked.elapsed())));
    crate::mark_render(format!("{} rows", title));
    crate::status(format!("{}：{} 行 · {:.0} ms", title, n, crate::ms(asked.elapsed())), false);
    simple::loaded();
}

/// Navigate: one line about the document.
fn nav_header(s: &PageState, p: &Page, record: &Value) {
    if p.kind != "Navigate" {
        return;
    }
    let text = if p.header.text.is_empty() { String::new() } else { record.get(&p.header.text).map(text_of).unwrap_or_default() };
    s.set_header_text(text.into());
    let target = with(|v| p.header.link.as_ref().map(|l| v.target(l, &p.header.link_if, record)).unwrap_or_default()).unwrap_or_default();
    s.set_header_target(target.into());
}

// ---------- tabs of tables ----------

/// Ask every tab's source for its rows (all of them), after the page's record arrived or its filters changed.
fn load_tabs(gen: u64) {
    let Some(jobs) = with(|v| {
        let base = v.tab_base.clone()?;
        let tt = base.tab_tables.as_ref()?;
        v.tabs = vec![TabData::default(); tt.tabs.len()];
        v.tab_asked = Instant::now();
        // The tab shown stays the one to show again (unless the new answer has no rows for it).
        if let Some(k) = v.tab_cur.take().and_then(|i| tt.tabs.get(i)) {
            v.tab_want = k.key.clone();
        }
        Some(
            tt.tabs
                .iter()
                .enumerate()
                .map(|(i, t)| {
                    let qs: Vec<String> = t.source.params.iter().map(|(k, x)| (k, v.fill(x, &Value::Null))).filter(|(_, x)| !x.is_empty()).map(|(k, x)| format!("{}={}", k, http::enc(&x))).collect();
                    (i, format!("/api/ui/data/{}?{}", http::enc(&t.source.name), qs.join("&")))
                })
                .collect::<Vec<_>>(),
        )
    })
    .flatten() else { return };
    if let Some(ui) = ui() {
        ps(&ui).set_loading(true);
    }
    for (i, path) in jobs {
        let base = crate::api();
        crate::busy(1);
        crate::run_bg(move || http::get(&base, &path), move |res| {
            crate::busy(-1);
            tab_arrived(gen, i, res);
        });
    }
}

fn tab_arrived(gen: u64, i: usize, res: Result<http::Reply, String>) {
    let Some(ui) = ui() else { return };
    if with(|v| v.gen) != Some(gen) {
        return;
    }
    let (total, rows) = match res {
        Ok(mut r) => {
            let rows = match r.json.get_mut("rows").map(Value::take) {
                Some(Value::Array(a)) => a,
                _ => Vec::new(),
            };
            crate::log_line(&format!("tab {}: {} rows, data {:.0} ms ({} KB, server {} ms)", i, rows.len(), r.ms, r.bytes / 1024, r.json.get("ms").map(text_of).unwrap_or_default()));
            (r.json.get("total").and_then(|x| x.as_u64()).map(|x| x as usize).unwrap_or(rows.len()), rows)
        }
        Err(e) => {
            crate::status(e, true);
            (0, Vec::new())
        }
    };
    // Which tab to show: the one wanted once it answered with rows; when every tab answered, else the first shown.
    let Some(show) = with(|v| {
        let tt = v.tab_base.clone()?.tab_tables.clone()?;
        let d = v.tabs.get_mut(i)?;
        d.total = Some(total);
        d.rows = rows;
        let shown = |v: &View, k: usize| v.tabs[k].total.map(|n| n > 0 || !tt.hide_empty).unwrap_or(false);
        let all = v.tabs.iter().all(|t| t.total.is_some());
        if v.tab_cur.is_some() {
            // A tab shows already: the others only join the strip.
            return Some(None);
        }
        let want = tt.tabs.iter().position(|t| t.key == v.tab_want);
        let pick = match want {
            Some(w) if shown(v, w) => Some(w),
            Some(w) if v.tabs[w].total.is_none() && !all => None,
            _ if all => (0..tt.tabs.len()).find(|k| shown(v, *k)),
            _ => None,
        };
        Some(pick)
    })
    .flatten() else { return };
    match show {
        Some(k) => show_tab(k),
        None => {
            let all = with(|v| v.tabs.iter().all(|t| t.total.is_some()) && v.tab_cur.is_none()).unwrap_or(false);
            if all {
                // No tab has rows: an empty table under the page's empty text.
                let s = ps(&ui);
                s.set_loading(false);
                s.set_columns(ModelRc::default());
                s.set_rows(ModelRc::default());
                s.set_totals(ModelRc::default());
                s.set_count_text(SharedString::new());
                s.set_empty_text(with(|v| v.tab_base.as_ref().map(|p| p.empty.clone())).flatten().filter(|e| !e.is_empty()).unwrap_or_else(|| "没有数据".into()).into());
                let title = with(|v| v.page.as_ref().map(|p| p.title.clone())).flatten().unwrap_or_default();
                crate::status(format!("{}：没有分录", title), false);
            }
        }
    }
    tab_strip();
}

/// The tab strip: the tabs whose source answered (without the empty ones when `hideEmpty`), each with its row count.
fn tab_strip() {
    let Some(ui) = ui() else { return };
    let Some((items, cur)) = with(|v| {
        let tt = v.tab_base.clone()?.tab_tables.clone()?;
        let items: Vec<PTabItem> = tt
            .tabs
            .iter()
            .zip(&v.tabs)
            .enumerate()
            .filter_map(|(k, (t, d))| d.total.filter(|n| *n > 0 || !tt.hide_empty).map(|n| PTabItem { label: t.title.clone().into(), count: n.to_string().into(), key: k as i32 }))
            .collect();
        Some((items, v.tab_cur.map(|c| c as i32).unwrap_or(-1)))
    })
    .flatten() else { return };
    let s = ps(&ui);
    s.set_table_tabs(vm(items));
    s.set_table_tab(cur);
}

/// The key the column choices of the page table are kept under (per tab on a tabs-of-tables page).
fn prefs_key(v: &View) -> Option<String> {
    let id = v.page.as_ref()?.id.clone();
    match (v.tab_cur, v.tab_base.as_ref().and_then(|b| b.tab_tables.as_ref())) {
        (Some(i), Some(tt)) => Some(format!("{}#{}", id, tt.tabs.get(i).map(|t| t.key.as_str()).unwrap_or(""))),
        _ => Some(id),
    }
}

/// Show tab `i`: the page table takes its columns, rows and row link (v.page becomes the page with them).
fn show_tab(i: usize) {
    let Some(ui) = ui() else { return };
    let s = ps(&ui);
    let cx = ctx();
    let Some((cols, choices, rows, restore, title, n, asked)) = with(|v| {
        let base = v.tab_base.clone()?;
        let tab = base.tab_tables.as_ref()?.tabs.get(i)?.clone();
        let eff = Rc::new(Page {
            columns: tab.columns.clone(),
            open: tab.open.clone(),
            empty: if tab.empty.is_empty() { base.empty.clone() } else { tab.empty.clone() },
            ..(*base).clone()
        });
        let switched = v.tab_cur != Some(i);
        if switched && v.restore.is_none() {
            v.sort = None;
        }
        v.tab_cur = Some(i);
        v.tab_want = tab.key.clone();
        v.page = Some(eff.clone());
        let rows_v = v.tabs.get(i)?.rows.clone();
        let rows: Vec<LocalRow> = rows_v.into_iter().map(|x| local_row(build_row(x, &eff.columns, &eff.row_style, v, &cx), &eff.columns)).collect();
        v.local.all = rows;
        v.local.tree = false;
        v.local.query = eff.filters.iter().zip(&v.filters).find(|(f, _)| f.kind == "search").map(|(_, x)| x.value.clone()).unwrap_or_default();
        v.local.sort_col = -1;
        v.local.sort2 = None;
        if let Some((src, asc)) = v.sort.filter(|(src, _)| *src < eff.columns.len()) {
            v.local.sort_col = src as i32;
            v.local.asc = asc;
        }
        v.local.apply();
        let key = prefs_key(v).unwrap_or_default();
        // hideIfEmpty columns start hidden when no row has a value (until the user picks the tab's columns).
        let visible = v.prefs.get(&key).cloned().filter(|x| x.len() == eff.columns.len()).unwrap_or_else(|| {
            eff.columns.iter().map(|c| c.importance != "additional" && !(c.hide_if_empty && v.local.all.iter().all(|r| empty_value(c, &r.row.raw)))).collect()
        });
        let width = v.specs.get("page").map(|sp| sp.width).unwrap_or(0.0);
        let mut spec = Spec::new(eff.columns.clone(), visible, false);
        let refs: Vec<&Row> = v.local.all.iter().map(|r| &r.row).collect();
        let tot = totals(&eff.columns, &refs, &cx, "合计");
        spec.measure(&refs, &tot);
        if width > 0.0 {
            let rec = v.record.clone();
            spec.layout(width, &rec);
        }
        let out = (spec.model.clone(), spec.choices(), v.local.model.clone(), v.restore.take(), format!("{} · {}", base.title, tab.title), v.local.all.len(), v.tab_asked);
        v.specs.insert("page".into(), spec);
        Some(out)
    })
    .flatten() else { return };
    s.set_loading(false);
    s.set_columns(ModelRc::from(cols));
    s.set_choices(vm(choices));
    s.set_rows(ModelRc::from(rows));
    s.set_sort_col(-1);
    s.set_selected(-1);
    s.set_scroll_y(0.0);
    s.set_empty_text(with(|v| v.page.as_ref().map(|p| p.empty.clone())).flatten().unwrap_or_default().into());
    refresh_local_totals();
    if let Some(sn) = restore {
        apply_restore(&s, &sn);
    }
    tab_strip();
    crate::mark_render(format!("{} rows", title));
    crate::status(format!("{}：{} 行 · {:.0} ms", title, n, crate::ms(asked.elapsed())), false);
}

/// A tab of the strip was clicked.
fn table_tab_chosen(k: i32) {
    if with(|v| v.tab_cur == Some(k.max(0) as usize)) == Some(true) {
        return;
    }
    with(|v| v.tab_asked = Instant::now());
    show_tab(k.max(0) as usize);
}

fn apply_restore(s: &PageState, sn: &Snap) {
    let (scroll, sel) = (sn.scroll, sn.selected);
    let w = ui().map(|u| u.as_weak());
    // After the rows are laid out.
    Timer::single_shot(Duration::from_millis(30), move || {
        if let Some(ui) = w.and_then(|w| w.upgrade()) {
            let s = ps(&ui);
            s.set_scroll_y(scroll);
            s.set_selected(sel);
        }
    });
    let _ = s;
}

/// The page table's rows were rebuilt or filled in: the row under the cursor may be another one now.
fn rows_changed(s: &PageState) {
    s.set_rows_rev(s.get_rows_rev().wrapping_add(1));
}

/// Count and totals of what the client list shows now (after search).
fn refresh_local_totals() {
    let Some(ui) = ui() else { return };
    let s = ps(&ui);
    rows_changed(&s);
    let cx = ctx();
    let Some((tot, count, sort_vis, label_text)) = with(|v| {
        if v.paged_on {
            return None;
        }
        let p = v.page.clone()?;
        // Folded rows still count: what the search lets through, not what is unfolded.
        let rows: Vec<&Row> = v.local.matched.iter().filter_map(|i| v.local.all.get(*i)).map(|r| &r.row).collect();
        let label = p.totals_label.as_ref().map(|l| v.fill(&l.text, &Value::Null)).unwrap_or_else(|| "合计".into());
        let tot = totals(&p.columns, &rows, &cx, &label);
        let all = v.local.all.len();
        let count = if p.skeleton { String::new() } else if rows.len() == all { format!("共 {} 行", all) } else { format!("{} / {} 行", rows.len(), all) };
        let sort_vis = v.sort.and_then(|(src, asc)| v.specs.get("page").map(|sp| (sp.visible_index(src), asc)));
        Some((tot, count, sort_vis, p.totals_label.clone()))
    })
    .flatten() else { return };
    let _ = label_text;
    s.set_totals(vm(tot));
    s.set_count_text(count.into());
    if let Some((j, asc)) = sort_vis {
        s.set_sort_col(j);
        s.set_sort_asc(asc);
    }
}

/// A page of a server-paged list arrived.
fn page_arrived(gen: u64, p: usize, res: Result<http::Reply, String>) {
    let Some(ui) = ui() else { return };
    let s = ps(&ui);
    let Some(model) = with(|v| v.paged.clone()) else { return };
    let r = match res {
        Ok(r) => r,
        Err(e) => {
            model.failed(gen, p);
            s.set_loading(false);
            return crate::status(e, true);
        }
    };
    let cx = ctx();
    let mut json = r.json;
    let total = json.get("total").and_then(|x| x.as_u64()).unwrap_or(0) as usize;
    let rows_v = match json.get_mut("rows").map(Value::take) {
        Some(Value::Array(a)) => a,
        _ => Vec::new(),
    };
    let Some((rows, first)) = with(|v| {
        let pg = v.page.clone()?;
        let rows: Vec<Row> = rows_v.into_iter().map(|x| build_row(x, &pg.columns, &pg.row_style, v, &cx)).collect();
        let first = v.server_totals.is_null();
        if first {
            v.server_totals = json.get("totals").cloned().unwrap_or(Value::Object(Default::default()));
            v.list_total = total;
        }
        Some((rows, first))
    })
    .flatten() else { return };
    if !model.arrived(gen, p, total, rows) {
        return;
    }
    s.set_loading(false);
    rows_changed(&s);
    if first {
        let Some((tot, sort_vis, title, asked, restore)) = with(|v| {
            let pg = v.page.clone()?;
            let tv = v.server_totals.clone();
            let mut out: Vec<SharedString> = vec![SharedString::new(); pg.columns.len()];
            let mut any = false;
            for (i, c) in pg.columns.iter().enumerate() {
                if c.sum {
                    if let Some(x) = tv.get(&c.key) {
                        out[i] = show(&Col { blank_zero: false, ..c.clone() }, &tv, &cx).into();
                        let _ = x;
                        any = true;
                    }
                }
            }
            if any {
                if let Some(i) = pg.columns.iter().position(|c| !is_numeric(&c.kind) && c.kind != "date" && c.kind != "code") {
                    out[i] = "合计（全部筛选结果）".into();
                }
            }
            let loaded = v.paged.loaded_rows();
            let rec = v.record.clone();
            if let Some(spec) = v.specs.get_mut("page") {
                spec.measure(&loaded.iter().collect::<Vec<_>>(), &out);
                if spec.width > 0.0 {
                    spec.layout(spec.width, &rec);
                }
            }
            let sort_vis = v.sort.and_then(|(src, asc)| v.specs.get("page").map(|sp| (sp.visible_index(src), asc)));
            Some((if any { out } else { Vec::new() }, sort_vis, pg.title.clone(), v.asked, v.restore.take()))
        })
        .flatten() else { return };
        s.set_totals(vm(tot));
        s.set_count_text(format!("共 {} 行", total).into());
        if let Some((j, asc)) = sort_vis {
            s.set_sort_col(j);
            s.set_sort_asc(asc);
        }
        if let Some(sn) = restore {
            apply_restore(&s, &sn);
        }
        crate::log_line(&format!("open {}: first page {:.0} ms ({} KB, server {} ms), total {:.0} ms", title, r.ms, r.bytes / 1024, json.get("ms").map(text_of).unwrap_or_default(), crate::ms(asked.elapsed())));
        crate::mark_render(format!("{} first page", title));
        crate::status(format!("{}：{} 行 · {:.0} ms", title, total, crate::ms(asked.elapsed())), false);
    }
}

fn filter_changed(i: usize, f: impl FnOnce(&mut FVal)) {
    let Some((kind, client, skeleton)) = with(|v| {
        let p = v.page.clone()?;
        let fl = p.filters.get(i)?;
        let val = v.filters.get_mut(i)?;
        f(val);
        if p.matrix.is_some() {
            retitle_periods(v, &p);
        }
        Some((fl.kind.clone(), p.source.paging != "server", p.skeleton || p.processing))
    })
    .flatten() else { return };
    if skeleton {
        // The value is kept (and shown); there is nothing to fetch.
        if kind == "lookup" {
            sync_lookup_rows();
        }
        return;
    }
    if kind == "search" && client {
        with(|v| {
            v.local.query = v.filters[i].value.clone();
            v.local.apply();
        });
        refresh_local_totals();
        return;
    }
    if kind == "lookup" {
        sync_lookup_rows();
    }
    with(|v| v.gen += 1);
    load_list();
}

/// New period columns for the matrix's current filters; the table's column model updates in place.
fn retitle_periods(v: &mut View, p: &Page) {
    let np = Rc::new(with_periods(p, &v.filters));
    let rec = v.record.clone();
    if let Some(spec) = v.specs.get_mut("page") {
        if spec.cols.len() == np.columns.len() {
            spec.cols = np.columns.clone();
            let w = spec.width;
            if w > 0.0 {
                spec.layout(w, &rec);
            }
        }
    }
    v.page = Some(np);
}

/// A tree heading's toggle: fold or unfold it, and select it (the click did not reach the row).
fn tree_toggle(i: usize) {
    let Some(ui) = ui() else { return };
    let done = with(|v| {
        if v.paged_on || !v.local.tree_on() {
            return false;
        }
        v.local.toggle(i);
        v.local.select(i, false, false);
        true
    });
    if done == Some(true) {
        ps(&ui).set_selected(i as i32);
        refresh_local_totals();
    }
}

fn sort_clicked(table: &str, j: i32, add: bool) {
    let Some(ui) = ui() else { return };
    let s = ps(&ui);
    let Some(res) = with(|v| {
        let spec = v.specs.get(table)?;
        let (src, _) = *spec.shown.get(j.max(0) as usize)?;
        let server = spec.server_sort;
        match table {
            "page" if server => {
                let asc = match v.sort {
                    Some((c, a)) if c == src => !a,
                    _ => true,
                };
                v.sort = Some((src, asc));
                Some((true, j, asc))
            }
            "page" => {
                v.local.toggle_sort(src as i32, add);
                v.sort = Some((v.local.sort_col as usize, v.local.asc));
                let j = spec.visible_index(v.local.sort_col as usize);
                Some((false, j, v.local.asc))
            }
            _ => {
                let t = if table == "lines" { &mut v.lines } else { &mut v.preview };
                t.toggle_sort(src as i32, add);
                Some((false, -1, t.asc))
            }
        }
    })
    .flatten() else { return };
    let (server, j, asc) = res;
    if table == "page" {
        s.set_sort_col(j);
        s.set_sort_asc(asc);
        if server {
            with(|v| v.gen += 1);
            load_list();
        } else {
            refresh_local_totals();
        }
    }
}

fn row_raw(v: &View, table: &str, i: usize) -> Option<Arc<Value>> {
    match table {
        "page" if v.paged_on => v.paged.row(i).map(|r| r.raw),
        "page" => v.local.row(i).map(|r| r.raw.clone()),
        "lines" => v.lines.row(i).map(|r| r.raw.clone()),
        t if is_side(t) => side(v, t).row(i).map(|r| r.raw.clone()),
        _ => v.preview.row(i).map(|r| r.raw.clone()),
    }
}

fn open_row(table: &str, i: i32) {
    if !crate::first_open(&format!("row:{}:{}", table, i)) {
        return;
    }
    let target = with(|v| {
        let raw = row_raw(v, table, i.max(0) as usize)?;
        if table == "page" || is_side(table) {
            let p = v.page.clone()?;
            let link = p.open.as_ref()?;
            Some(v.target(link, "", &raw))
        } else {
            // Lines: the first link of the row.
            let spec = v.specs.get(table)?;
            spec.cols.iter().find_map(|c| c.link.as_ref().map(|l| v.target(l, &c.link_if, &raw)).filter(|t| !t.is_empty()))
        }
    })
    .flatten()
    .unwrap_or_default();
    if !target.is_empty() {
        go(&target);
    }
}

fn cell_link(table: &str, i: i32, src: usize) {
    if !crate::first_open(&format!("cell:{}:{}:{}", table, i, src)) {
        return;
    }
    let target = with(|v| {
        let raw = row_raw(v, table, i.max(0) as usize)?;
        let c = v.specs.get(table)?.cols.get(src)?.clone();
        Some(c.link.as_ref().map(|l| v.target(l, &c.link_if, &raw)).unwrap_or_default())
    })
    .flatten()
    .unwrap_or_default();
    if !target.is_empty() {
        go(&target);
    }
}

fn column_toggled(j: usize, on: bool) {
    let Some(ui) = ui() else { return };
    let rec = with(|v| v.record.clone()).unwrap_or_default();
    let choices = with(|v| {
        let id = prefs_key(v)?;
        let spec = v.specs.get_mut("page")?;
        *spec.visible.get_mut(j)? = on;
        let w = spec.width;
        spec.layout(w, &rec);
        let vis = spec.visible.clone();
        let ch = spec.choices();
        v.prefs.insert(id, vis);
        Some(ch)
    })
    .flatten();
    if let Some(ch) = choices {
        let s = ps(&ui);
        s.set_choices(vm(ch));
        refresh_local_totals();
        if with(|v| v.page.as_ref().is_some_and(|p| p.entry == "simple")) == Some(true) {
            simple::columns(with(|v| v.specs.get("page").map(|s| s.visible.clone())).flatten());
        }
        // The chooser applies to both sides.
        if with(|v| v.layout.is_some()) == Some(true) {
            show_layout(&s);
        }
    }
}

// ---------- tables: layout and hover (called from main's Tables callbacks) ----------

pub fn manages(table: &str) -> bool {
    matches!(table, "page" | "lines" | "preview") || is_side(table)
}

pub fn layout(table: &str, width: f32) {
    if crate::tracing() {
        eprintln!("trace layout {}: width {:.0}", table, width);
    }
    let t = table.to_string();
    let done = with(|v| {
        let rec = v.record.clone();
        if let Some(spec) = v.specs.get_mut(&t) {
            if (spec.width - width).abs() >= 1.0 || spec.shown.is_empty() {
                spec.layout(width, &rec);
                return Some(spec.choices());
            }
            return None;
        }
        // Remember the width for the next page's table.
        let mut spec = Spec::new(Vec::new(), Vec::new(), false);
        spec.width = width;
        v.specs.insert(t.clone(), spec);
        None
    });
    match done {
        None => {
            // Busy: try again on the next turn of the event loop.
            let t = table.to_string();
            Timer::single_shot(Duration::from_millis(0), move || layout(&t, width));
        }
        // Side by side, the left table speaks for the chooser (the page table is not shown).
        Some(Some(ch)) if table == "page" || table == "left" => {
            if let Some(ui) = ui() {
                ps(&ui).set_choices(vm(ch));
                refresh_local_totals();
            }
            edit::relayout(table);
        }
        Some(Some(_)) => edit::relayout(table),
        _ => {}
    }
}

/// Cut-off cell text: shown in full in the tooltip while the pointer is over it.
pub fn hover(table: &str, i: i32, x: f32, ax: f32, ay: f32) {
    let Some(ui) = ui() else { return };
    let tip = with(|v| {
        let spec = v.specs.get(table)?;
        let mut x0 = 6.0;
        let (src, w) = spec.shown.iter().find(|(_, w)| {
            let hit = x >= x0 && x < x0 + *w;
            if !hit {
                x0 += *w;
            }
            hit
        })?;
        let row = match table {
            "page" if v.paged_on => v.paged.row(i.max(0) as usize),
            "page" => v.local.row(i.max(0) as usize).cloned(),
            "lines" => v.lines.row(i.max(0) as usize).cloned(),
            t if is_side(t) => side(v, t).row(i.max(0) as usize).cloned(),
            _ => v.preview.row(i.max(0) as usize).cloned(),
        }?;
        let text = row.cells.get(*src)?.to_string();
        if text_w(&text) + 12.0 <= *w - 1.0 {
            return None;
        }
        Some((text, x0))
    })
    .flatten();
    let t = ui.global::<Tip>();
    match tip {
        Some((text, x0)) => {
            t.set_text(text.into());
            t.set_x(ax + x0);
            t.set_y(ay + 28.0);
            t.set_shown(true);
        }
        None => t.set_shown(false),
    }
}

pub fn unhover() {
    if let Some(ui) = ui() {
        ui.global::<Tip>().set_shown(false);
    }
}

pub fn resize(table: &str, j: usize, w: f32) {
    let rec = with(|v| v.record.clone()).unwrap_or_default();
    with(|v| {
        if let Some(spec) = v.specs.get_mut(table) {
            if let Some((src, _)) = spec.shown.get(j).copied() {
                spec.user_w.insert(src, w.max(40.0));
                let width = spec.width;
                spec.layout(width, &rec);
            }
        }
    });
}

/// Double-click on a header edge: the column takes the width its title and longest value need.
pub fn autofit(table: &str, j: usize) {
    let rec = with(|v| v.record.clone()).unwrap_or_default();
    with(|v| {
        if let Some(spec) = v.specs.get_mut(table) {
            if let Some((src, _)) = spec.shown.get(j).copied() {
                spec.user_w.insert(src, spec.need[src].clamp(40.0, 600.0));
                let width = spec.width;
                spec.layout(width, &rec);
            }
        }
    });
}

/// Selection, select-all and copy for the managed tables.
pub fn select(table: &str, i: usize, ctrl: bool, shift: bool) {
    let t0 = Instant::now();
    select_rows(table, i, ctrl, shift);
    // Actions on the selected rows ("multi") are asked again: a Ctrl-click may change the set but not the current row.
    if matches!(table, "page" | "lines") {
        if let Some(ui) = ui() {
            rows_changed(&ps(&ui));
        }
    }
    crate::trace("select row", t0);
}

/// The rows of a table that are selected (in view order); none selected: the current row `sel`, if any.
fn selected_raws(v: &View, table: &str, sel: i32) -> Vec<Arc<Value>> {
    let set: Vec<usize> = match table {
        "page" if v.paged_on => v.paged.sel.borrow().set.iter().copied().collect(),
        "page" => v.local.sel.set.iter().copied().collect(),
        "lines" => v.lines.sel.set.iter().copied().collect(),
        _ => Vec::new(),
    };
    let set = if set.is_empty() { usize::try_from(sel).ok().into_iter().collect() } else { set };
    set.into_iter().filter_map(|i| row_raw(v, table, i)).collect()
}

fn select_rows(table: &str, i: usize, ctrl: bool, shift: bool) {
    with(|v| match table {
        "page" if v.paged_on => v.paged.select(i, ctrl, shift),
        "page" => v.local.select(i, ctrl, shift),
        "lines" => v.lines.select(i, ctrl, shift),
        t if is_side(t) => {
            // One selection across the side tables.
            for o in SIDES.iter().filter(|o| **o != t) {
                let ot = side_mut(v, o);
                if !ot.sel.set.is_empty() {
                    ot.apply();
                }
            }
            side_mut(v, t).select(i, ctrl, shift)
        }
        _ => v.preview.select(i, ctrl, shift),
    });
}

pub fn select_all(table: &str) {
    with(|v| match table {
        "page" if v.paged_on => v.paged.select_all(),
        "page" => v.local.select_all(),
        "lines" => v.lines.select_all(),
        t if is_side(t) => side_mut(v, t).select_all(),
        _ => v.preview.select_all(),
    });    if matches!(table, "page" | "lines") {
        if let Some(ui) = ui() {
            rows_changed(&ps(&ui));
        }
    }
}

/// Selected rows as tab-separated text (visible columns, header first).
pub fn copy_text(table: &str) -> String {
    with(|v| {
        let spec = v.specs.get(table)?;
        let rows: Vec<Row> = match table {
            "page" if v.paged_on => v.paged.sel.borrow().set.iter().filter_map(|i| v.paged.row(*i)).collect(),
            "page" => v.local.sel.set.iter().filter_map(|i| v.local.row(*i).cloned()).collect(),
            "lines" => v.lines.sel.set.iter().filter_map(|i| v.lines.row(*i).cloned()).collect(),
            t if is_side(t) => side(v, t).sel.set.iter().filter_map(|i| side(v, t).row(*i).cloned()).collect(),
            _ => v.preview.sel.set.iter().filter_map(|i| v.preview.row(*i).cloned()).collect(),
        };
        if rows.is_empty() {
            return None;
        }
        let mut out = spec.shown.iter().map(|(i, _)| spec.cols[*i].title.clone()).collect::<Vec<_>>().join("\t");
        for r in &rows {
            out.push_str("\r\n");
            out.push_str(&spec.shown.iter().map(|(i, _)| r.cells.get(*i).map(|c| c.replace(['\t', '\n'], " ")).unwrap_or_default()).collect::<Vec<_>>().join("\t"));
        }
        Some(out)
    })
    .flatten()
    .unwrap_or_default()
}

// ---------- cards and documents ----------

fn load_record() {
    let Some((path, gen)) = with(|v| {
        v.asked = Instant::now();
        let p = v.page.clone()?;
        let q: Vec<String> = p.source.params.iter().map(|(k, t)| (k, v.fill(t, &Value::Null))).filter(|(_, x)| !x.is_empty()).map(|(k, x)| format!("{}={}", k, http::enc(&x))).collect();
        Some((format!("/api/ui/data/{}?{}", http::enc(&p.source.name), q.join("&")), v.gen))
    })
    .flatten() else { return };
    let base = crate::api();
    crate::busy(1);
    crate::run_bg(move || http::get(&base, &path), move |res| {
        crate::busy(-1);
        record_arrived(gen, res);
    });
}

fn field(c: &Col, rec: &Value, v: &View, cx: &Ctx) -> PField {
    PField {
        label: title_of(c, rec).into(),
        value: show(c, rec, cx).into(),
        numeric: is_numeric(&c.kind),
        more: c.importance == "additional",
        target: c.link.as_ref().map(|l| v.target(l, &c.link_if, rec)).unwrap_or_default().into(),
        hint: c.hint.clone().into(),
        strong: c.strong,
        ..Default::default()
    }
}

fn empty_value(c: &Col, rec: &Value) -> bool {
    match rec.get(&c.key) {
        None | Some(Value::Null) => true,
        Some(Value::String(s)) => s.is_empty(),
        Some(x) => is_numeric(&c.kind) && num::of(x) == 0,
    }
}

fn record_arrived(gen: u64, res: Result<http::Reply, String>) {
    let Some(ui) = ui() else { return };
    if with(|v| v.gen) != Some(gen) {
        return;
    }
    let s = ps(&ui);
    s.set_loading(false);
    let r = match res {
        Ok(r) => r,
        Err(e) => {
            s.set_kind("Error".into());
            s.set_message(e.clone().into());
            return crate::status(e, true);
        }
    };
    let t = Instant::now();
    let mut json = r.json;
    let rec = json.get_mut("record").map(Value::take).unwrap_or(Value::Null);
    let lines_v = match json.get_mut("lines").map(Value::take) {
        Some(Value::Array(a)) => a,
        _ => Vec::new(),
    };
    let Some(p) = with(|v| v.page.clone()).flatten() else { return };
    let Some(title) = show_record(&p, rec, lines_v) else { return };
    let asked = with(|v| v.asked).unwrap_or_else(Instant::now);
    crate::log_line(&format!("open {} {}: data {:.0} ms ({} KB, server {} ms), build {:.1} ms, total {:.0} ms", p.title, title, r.ms, r.bytes / 1024, json.get("ms").map(text_of).unwrap_or_default(), crate::ms(t.elapsed()), crate::ms(asked.elapsed())));
    crate::mark_render(format!("{} {}", p.title, title));
    crate::status(format!("{}：{:.0} ms", title, crate::ms(asked.elapsed())), false);
}

/// Fill a card or document from its record. A skeleton passes an empty record: every field and FactBox row shows
/// with an empty value (hideIfEmpty ignored, no links), so the page's whole layout is visible. Returns the title shown.
fn show_record(p: &Page, rec: Value, lines_v: Vec<Value>) -> Option<String> {
    let ui = ui()?;
    let s = ps(&ui);
    let sh = ui.global::<Shell>();
    let cx = ctx();
    let skel = p.skeleton;
    // 1. Title "编号 · 名称", caption, badge.
    let get = |k: &str| if k.is_empty() { String::new() } else { rec.get(k).map(text_of).unwrap_or_default() };
    let (no, name) = (get(&p.header.no), get(&p.header.name));
    let title = [no.clone(), name.clone()].into_iter().filter(|x| !x.is_empty()).collect::<Vec<_>>().join(" · ");
    let caption = Some(get(&p.header.caption)).filter(|x| !x.is_empty()).unwrap_or_else(|| p.title.clone());
    let en = Some(get(&p.header.bc_name)).filter(|x| !x.is_empty()).unwrap_or_else(|| p.bc_name.clone());
    // A skeleton has no number or name: the title row keeps the page's title and BC name.
    let title = if skel { p.title.clone() } else { title };
    if !skel {
        sh.set_page_title(title.clone().into());
        sh.set_page_en(format!("{}  {}", caption, en).into());
        sh.set_badge(get(&p.header.badge).into());
    }
    let shown = |c: &&Col| skel || !(c.hide_if_empty && empty_value(c, &rec));
    let field_of = |c: &Col, v: &View| if skel { PField { value: SharedString::new(), target: SharedString::new(), ..field(c, &rec, v, &cx) } } else { edit::editable_field(v, p, c, &rec, field(c, &rec, v, &cx)) };
    // The selected line (PageState.selected) survives the lines being drawn again after a write; gone when it no longer exists.
    let keep = s.get_selected();
    // 2. FastTabs, FactBoxes, actions (all from the description).
    let built = with(|v| {
        v.record = Rc::new(rec.clone());
        let tabs: Vec<PTab> = p
            .tabs
            .iter()
            .map(|tab| {
                let fs: Vec<PField> = tab.fields.iter().filter(shown).map(|c| field_of(c, v)).collect();
                let summary = tab.fields.iter().filter(|c| c.importance == "promoted" && !empty_value(c, &rec)).map(|c| show(c, &rec, &cx)).filter(|x| !x.is_empty()).collect::<Vec<_>>().join(" · ");
                // Two columns, BC style: the always-shown fields split evenly, then the 显示更多 ones.
                let (std_f, more_f): (Vec<PField>, Vec<PField>) = fs.iter().cloned().partition(|f| !f.more);
                let (hs, hm) = (std_f.len().div_ceil(2), more_f.len().div_ceil(2));
                let left: Vec<PField> = std_f[..hs].iter().chain(more_f[..hm].iter()).cloned().collect();
                let right: Vec<PField> = std_f[hs..].iter().chain(more_f[hm..].iter()).cloned().collect();
                PTab {
                    title: tab.title.clone().into(),
                    summary: summary.into(),
                    has_more: fs.iter().any(|f| f.more),
                    left: vm(left),
                    right: vm(right),
                    collapsed: tab.collapsed,
                }
            })
            .collect();
        let boxes: Vec<PFactBox> = p
            .factboxes
            .iter()
            .map(|b| PFactBox {
                title: b.title.clone().into(),
                hint: b.hint.clone().into(),
                rows: vm(b.rows.iter().filter(shown).map(|c| field_of(c, v)).collect()),
                note: b.note.clone().into(),
                links: vm(b
                    .links
                    .iter()
                    .map(|l| PField { value: l.title.clone().into(), target: v.target(&l.link, "", &rec).into(), ..Default::default() })
                    .filter(|f| !skel && !f.target.is_empty())
                    .collect()),
            })
            .collect();
        // A preview the record does not allow stays hidden; an "open" action shows disabled instead.
        let actions = action_models(&p, |a| {
            (a.kind == "open" || edit::is_write_kind(a) || a.cond.is_empty() || truthy(rec.get(&a.cond))).then(|| Some(get(&a.title_from)).filter(|x| !x.is_empty()).unwrap_or_else(|| a.title.clone()))
        });
        // 3. Lines (documents): core columns, columns nobody filled stay hidden, totals.
        let mut line_rows = 0;
        let mut doc_totals: Vec<PTotal> = Vec::new();
        if let Some(lines) = &p.lines {
            let rows: Vec<Row> = lines_v.iter().cloned().map(|x| build_row(x, &lines.columns, &desc::RowStyle::default(), v, &cx)).collect();
            let visible: Vec<bool> = lines
                .columns
                .iter()
                .map(|c| c.importance != "additional" && (skel || !(c.hide_if_empty && lines_v.iter().all(|x| empty_value(c, x)))))
                .collect();
            v.lines.all = rows.into_iter().map(|r| local_row(r, &lines.columns)).collect();
            v.lines.query.clear();
            v.lines.sort_col = -1;
            v.lines.apply();
            line_rows = v.lines.all.len();
            if let Some(k) = usize::try_from(keep).ok().filter(|k| *k < v.lines.view.len()) {
                v.lines.select(k, false, false);
            }
            let refs: Vec<&Row> = v.lines.all.iter().map(|r| &r.row).collect();
            let tot = totals(&lines.columns, &refs, &cx, "合计");
            // After an edit the lines keep their columns as they are (widths, which are shown); else they are measured.
            let keep_cols = std::mem::take(&mut v.keep_layout) && v.specs.get("lines").is_some_and(|sp| !sp.shown.is_empty() && sp.cols.iter().map(|c| &c.key).eq(lines.columns.iter().map(|c| &c.key)));
            if !keep_cols {
                let mut spec = Spec::new(lines.columns.clone(), visible, false);
                spec.measure(&refs, &tot);
                let w = v.specs.get("lines").map(|s| s.width).unwrap_or(0.0);
                if w > 0.0 {
                    spec.layout(w, &rec);
                }
                v.specs.insert("lines".into(), spec);
            }
            doc_totals = lines
                .totals
                .iter()
                .filter(|c| skel || !empty_value(c, &rec) || rec.get(&c.key).map(|x| !x.is_null()).unwrap_or(false))
                .map(|c| PTotal { label: c.title.clone().into(), value: if skel { SharedString::new() } else { show(c, &rec, &cx).into() }, strong: c.strong })
                .collect();
            return Some((tabs, boxes, actions, Some((lines.title.clone(), tot)), line_rows, doc_totals, v.lines.model.clone()));
        }
        Some((tabs, boxes, actions, None, line_rows, doc_totals, v.lines.model.clone()))
    })
    .flatten();
    let (tabs, boxes, actions, lines, n_lines, doc_totals, lines_model) = built?;
    if rec.is_null() {
        s.set_kind("Error".into());
        s.set_message(p.empty.clone().into());
    }
    s.set_tabs(vm(tabs));
    s.set_factboxes(vm(boxes));
    set_actions(&s, actions);
    if let Some((title, tot)) = lines {
        if keep >= n_lines as i32 {
            s.set_selected(-1);
        }
        s.set_lines_title(title.into());
        if let Some(m) = with(|v| v.specs.get("lines").map(|sp| sp.model.clone())).flatten() {
            s.set_line_columns(ModelRc::from(m));
        }
        s.set_line_rows(ModelRc::from(lines_model));
        // Row actions read the selected line's values, which the write may have changed.
        rows_changed(&s);
        let has_tot = !tot.is_empty();
        s.set_line_totals(vm(tot));
        // No lines: room for the empty text under the header.
        let shown = if n_lines == 0 { 3.0 } else { n_lines.min(14) as f32 };
        s.set_lines_height(32.0 + 2.0 + shown * 26.0 + if has_tot { 30.0 } else { 0.0 } + 4.0);
        s.set_doc_totals(vm(doc_totals));
        if skel {
            s.set_lines_empty(SKELETON_EMPTY.into());
        }
    }
    Some(title)
}

// ---------- actions ----------

/// The title row's buttons (key = index into the description's actions): the kinds this client can run, plus
/// placeholders of any kind. `title` gives the label, or None to leave the action out; a placeholder is always shown.
/// Actions with the same `group` become one dropdown, where the first of them stood.
fn action_models(p: &Page, title: impl Fn(&desc::Action) -> Option<String>) -> Vec<PAction> {
    let mut out: Vec<PAction> = Vec::new();
    let mut groups: HashMap<&str, (usize, Vec<PActionItem>)> = HashMap::new();
    for (k, a) in p.actions.iter().enumerate() {
        let label = if a.placeholder {
            a.title.clone()
        } else if matches!(a.kind.as_str(), "preview" | "open" | "expandAll" | "collapseAll") || edit::is_write_kind(a) {
            match title(a) {
                Some(t) => t,
                None => continue,
            }
        } else {
            continue;
        };
        let tip = if !a.placeholder {
            String::new()
        } else if a.bc_name.is_empty() {
            "原型还没实现".into()
        } else {
            format!("BC：{}，原型还没实现", a.bc_name)
        };
        let item = PActionItem { label: label.into(), key: k as i32, placeholder: a.placeholder, tip: tip.into() };
        if a.group.is_empty() {
            out.push(PAction { label: item.label, key: item.key, placeholder: item.placeholder, tip: item.tip, items: ModelRc::default() });
            continue;
        }
        let at = out.len();
        let g = groups.entry(a.group.as_str()).or_insert_with(|| (at, Vec::new()));
        if g.0 == at && g.1.is_empty() {
            out.push(PAction { label: a.group.clone().into(), key: -1, ..Default::default() });
        }
        g.1.push(item);
    }
    for (at, items) in groups.into_values() {
        out[at].items = vm(items);
    }
    out
}

/// The title row's actions: kept whole, shown as far as they fit (fit_actions).
fn set_actions(s: &PageState, actions: Vec<PAction>) {
    with(|v| v.actions_all = actions);
    fit_actions(s);
}

/// The room the title row leaves the actions changed (the window, or the title, changed width).
fn actions_room(w: f32) {
    let Some(ui) = ui() else { return };
    let changed = with(|v| {
        let c = (v.actions_room - w).abs() >= 1.0;
        v.actions_room = w;
        c
    });
    if changed == Some(true) {
        fit_actions(&ps(&ui));
    }
}

/// A button's width in the title row: its label in the button font, the button's padding, a dropdown's chevron.
fn button_w(a: &PAction) -> f32 {
    text_w(&a.label) * 14.0 / 13.0 + 30.0 + if a.items.row_count() > 0 { 28.0 } else { 0.0 }
}

const MORE: &str = "更多";

/// Actions that do not fit the title row go, whole groups at a time and from the right, under one 「更多 ▾」 dropdown
/// (a group's actions listed as 「组 · 动作」).
fn fit_actions(s: &PageState) {
    let Some((all, room)) = with(|v| (v.actions_all.clone(), v.actions_room)) else { return };
    let gap = 8.0;
    let total: f32 = all.iter().map(|a| button_w(a) + gap).sum();
    if total <= room || all.len() < 2 {
        s.set_actions(vm(all));
        return;
    }
    let more_w = text_w(MORE) * 14.0 / 13.0 + 30.0 + 28.0 + gap;
    let mut used = more_w;
    let mut keep = 0;
    for a in &all {
        let w = button_w(a) + gap;
        if used + w > room {
            break;
        }
        used += w;
        keep += 1;
    }
    let mut items: Vec<PActionItem> = Vec::new();
    for a in &all[keep..] {
        if a.items.row_count() > 0 {
            items.extend(a.items.iter().map(|it| PActionItem { label: format!("{} · {}", a.label, it.label.trim_start_matches(['√', '　', ' '])).into(), ..it }));
        } else {
            items.push(PActionItem { label: a.label.clone(), key: a.key, placeholder: a.placeholder, tip: a.tip.clone() });
        }
    }
    let mut shown: Vec<PAction> = all[..keep].to_vec();
    shown.push(PAction { label: MORE.into(), key: -1, items: vm(items), ..Default::default() });
    s.set_actions(vm(shown));
}

/// Where an "open" action goes now ("" = it cannot): templates from the selected row when it needs one,
/// else from the record, the filters and the parameters, as page links do.
fn open_target(v: &View, a: &desc::Action, sel: i32) -> String {
    let Some(link) = &a.link else { return String::new() };
    if !a.row {
        return v.target(link, &a.cond, &v.record);
    }
    match usize::try_from(sel).ok().and_then(|i| row_raw(v, "page", i)) {
        Some(raw) => v.target(link, &a.cond, &raw),
        None => String::new(),
    }
}

fn action_enabled(k: usize, sel: i32) -> bool {
    with(|v| {
        let p = v.page.clone()?;
        let a = p.actions.get(k)?;
        // Expand / collapse all: while the tree can show (not while searching; a sort they undo).
        if edit::is_write_kind(a) {
            return Some(!a.placeholder && edit::enabled(v, a, sel));
        }
        let fold_ok = !matches!(a.kind.as_str(), "expandAll" | "collapseAll") || (!v.paged_on && v.local.tree && v.local.query.trim().is_empty());
        Some(!a.placeholder && fold_ok && (a.kind != "open" || !open_target(v, a, sel).is_empty()))
    })
    .flatten()
    .unwrap_or(false)
}

fn action(k: i32) {
    if k <= LAYOUT_KEY0 {
        return choose_layout((LAYOUT_KEY0 - k) as usize);
    }
    let Some(ui) = ui() else { return };
    let Some((kind, placeholder, write)) = with(|v| v.page.as_ref().and_then(|p| p.actions.get(k.max(0) as usize)).map(|a| (a.kind.clone(), a.placeholder, edit::is_write_kind(a)))).flatten() else { return };
    // Disabled in the UI already; a placeholder has nothing to run.
    if placeholder {
        return;
    }
    if write {
        return edit::run(k.max(0) as usize);
    }
    if kind == "expandAll" || kind == "collapseAll" {
        let done = with(|v| {
            v.local.fold_all(kind == "collapseAll");
            v.sort = None;
        });
        if done.is_some() {
            let s = ps(&ui);
            s.set_sort_col(-1);
            s.set_selected(-1);
            s.set_scroll_y(0.0);
            refresh_local_totals();
        }
        return;
    }
    if kind == "open" {
        let sel = ps(&ui).get_selected();
        let target = with(|v| {
            let p = v.page.clone()?;
            Some(open_target(v, p.actions.get(k.max(0) as usize)?, sel))
        })
        .flatten()
        .unwrap_or_default();
        if !target.is_empty() {
            go(&target);
        }
        return;
    }
    let Some((a, path, title)) = with(|v| {
        let p = v.page.clone()?;
        let a = p.actions.get(k.max(0) as usize)?.clone();
        let rec = v.record.clone();
        let q: Vec<String> = a.source.params.iter().map(|(key, t)| (key, v.fill(t, &rec))).filter(|(_, x)| !x.is_empty()).map(|(key, x)| format!("{}={}", key, http::enc(&x))).collect();
        let title = Some(rec.get(&a.title_from).map(text_of).unwrap_or_default()).filter(|x| !x.is_empty()).unwrap_or_else(|| a.title.clone());
        let path = format!("/api/ui/data/{}?{}", http::enc(&a.source.name), q.join("&"));
        Some((a, path, title))
    })
    .flatten() else { return };
    let s = ps(&ui);
    s.set_preview_title(format!("{}（只预览，不过账）", title).into());
    s.set_preview_message("正在计算…".into());
    s.set_preview_rows(ModelRc::default());
    s.set_preview_totals(ModelRc::default());
    s.set_preview_open(true);
    let base = crate::api();
    crate::busy(1);
    crate::run_bg(move || http::get(&base, &path), move |res| {
        crate::busy(-1);
        let Some(ui) = crate::win() else { return };
        let s = ps(&ui);
        let r = match res {
            Ok(r) => r,
            Err(e) => {
                s.set_preview_message(e.into());
                return;
            }
        };
        let cx = ctx();
        let mut json = r.json;
        let rows_v = match json.get_mut("rows").map(Value::take) {
            Some(Value::Array(a)) => a,
            _ => Vec::new(),
        };
        let rec = json.get("record").cloned().unwrap_or(Value::Null);
        let err = rec.get("error").map(text_of).unwrap_or_default();
        let what = rec.get("what").map(text_of).unwrap_or_default();
        let made = with(|v| {
            let rows: Vec<Row> = rows_v.into_iter().map(|x| build_row(x, &a.columns, &desc::RowStyle::default(), v, &cx)).collect();
            v.preview.all = rows.into_iter().map(|r| local_row(r, &a.columns)).collect();
            v.preview.query.clear();
            v.preview.sort_col = -1;
            v.preview.apply();
            let refs: Vec<&Row> = v.preview.all.iter().map(|r| &r.row).collect();
            let tot = totals(&a.columns, &refs, &cx, "合计");
            let w = v.specs.get("preview").map(|s| s.width).unwrap_or(0.0);
            let mut spec = Spec::new(a.columns.clone(), vec![true; a.columns.len()], false);
            spec.measure(&refs, &tot);
            if w > 0.0 {
                spec.layout(w, &Value::Null);
            }
            let m = spec.model.clone();
            v.specs.insert("preview".into(), spec);
            (tot, m, v.preview.model.clone(), v.preview.all.len())
        });
        if let Some((tot, cols, rows, n)) = made {
            s.set_preview_columns(ModelRc::from(cols));
            s.set_preview_rows(ModelRc::from(rows));
            s.set_preview_totals(vm(tot));
            s.set_preview_message(if !err.is_empty() { format!("不能过账：{}", err) } else { format!("{}：会写 {} 条总账分录。", what, n) }.into());
        }
    });
}

// ---------- layouts: 「排版 ▾」 and side by side (account form) ----------

const SIDES: [&str; 3] = ["left", "right", "below"];

/// Action keys at or below this pick a layout (LAYOUT_KEY0 - index); -1 is a dropdown's own button.
const LAYOUT_KEY0: i32 = -2;

fn is_side(table: &str) -> bool {
    SIDES.contains(&table)
}

fn side<'a>(v: &'a View, table: &str) -> &'a LocalTable {
    match table {
        "left" => &v.left,
        "right" => &v.right,
        _ => &v.below,
    }
}

fn side_mut<'a>(v: &'a mut View, table: &str) -> &'a mut LocalTable {
    match table {
        "left" => &mut v.left,
        "right" => &mut v.right,
        _ => &mut v.below,
    }
}

/// Per-user UI choices that outlive the client: %LOCALAPPDATA%\Ledgerline (else ~/.config/ledgerline)\ui-prefs.json.
fn prefs_file() -> Option<PathBuf> {
    Some(config_dir()?.join("ui-prefs.json"))
}

/// The client's own folder: %LOCALAPPDATA%\Ledgerline, else ~/.config/ledgerline (ui-prefs.json, chats\).
pub(crate) fn config_dir() -> Option<PathBuf> {
    std::env::var_os("LOCALAPPDATA")
        .map(|d| PathBuf::from(d).join("Ledgerline"))
        .or_else(|| std::env::var_os("XDG_CONFIG_HOME").map(|d| PathBuf::from(d).join("ledgerline")))
        .or_else(|| std::env::var_os("HOME").map(|d| PathBuf::from(d).join(".config").join("ledgerline")))
}

fn load_layout_prefs() -> HashMap<String, String> {
    prefs_file()
        .and_then(|f| std::fs::read_to_string(f).ok())
        .and_then(|t| serde_json::from_str::<Value>(&t).ok())
        .and_then(|v| v.get("layouts").cloned())
        .and_then(|v| serde_json::from_value(v).ok())
        .unwrap_or_default()
}

fn save_layout_prefs(prefs: &HashMap<String, String>) {
    write_prefs(|root| root["layouts"] = serde_json::to_value(prefs).unwrap_or_default());
}

/// The whole prefs file (an empty object when there is none).
pub(crate) fn read_prefs() -> Value {
    prefs_file()
        .and_then(|f| std::fs::read_to_string(f).ok())
        .and_then(|t| serde_json::from_str::<Value>(&t).ok())
        .filter(|v| v.is_object())
        .unwrap_or_else(|| Value::Object(Default::default()))
}

/// Change some keys of the prefs file; other keys stay as they are.
pub(crate) fn write_prefs(change: impl FnOnce(&mut Value)) {
    let Some(f) = prefs_file() else { return };
    let mut root = read_prefs();
    change(&mut root);
    if let Some(d) = f.parent() {
        let _ = std::fs::create_dir_all(d);
    }
    if let Err(e) = std::fs::write(&f, root.to_string()) {
        crate::log_line(&format!("prefs not saved: {}", e));
    }
}

/// The layout in force: (index into `layouts`, its layout) — the user's pick, else `defaultLayout`, else the first.
/// A page without `layouts` uses its own `layout`.
fn chosen_layout(p: &Page, prefs: &HashMap<String, String>) -> (Option<usize>, Option<desc::Layout>) {
    if p.layouts.is_empty() {
        return (None, p.layout.clone());
    }
    let by = |k: &str| p.layouts.iter().position(|l| !k.is_empty() && l.key == k);
    let i = prefs.get(&p.id).and_then(|k| by(k)).or_else(|| by(&p.default_layout)).unwrap_or(0);
    (Some(i), p.layouts[i].layout.clone())
}

/// The layout if this client can draw it here: side by side, on a report whose rows all come at once.
fn side_by_side(p: &Page, l: &Option<desc::Layout>) -> Option<desc::Layout> {
    l.clone().filter(|l| l.kind == "sideBySide" && p.kind == "Report" && p.source.paging != "server" && !p.skeleton)
}

/// The title row: 「排版 ▾」 first when the page has layouts (the current one ticked), then the page's actions.
fn page_actions(p: &Page, chosen: Option<usize>) -> Vec<PAction> {
    let mut out = Vec::new();
    if let Some(c) = chosen {
        let items: Vec<PActionItem> = p
            .layouts
            .iter()
            .enumerate()
            .map(|(i, l)| PActionItem { label: format!("{}{}", if i == c { "√ " } else { "　 " }, l.title).into(), key: LAYOUT_KEY0 - i as i32, placeholder: false, tip: SharedString::new() })
            .collect();
        out.push(PAction { label: "排版".into(), key: -1, items: vm(items), ..Default::default() });
    }
    out.extend(action_models(p, |a| Some(a.title.clone())));
    out
}

/// Split the rows the list shows into the left and right tables and the rows below. The shorter side is padded with
/// blank rows so that the pinned rows (the two grand totals), last on each side, share one line.
fn split_rows(v: &mut View) {
    let Some(lay) = v.layout.clone() else { return };
    let key_of = |r: &Row| r.raw.get(&lay.key).map(text_of).unwrap_or_default();
    let pin = |i: usize| lay.pin_bottom.get(i).cloned().unwrap_or_default();
    let (mut left, mut right, mut below) = (Vec::new(), Vec::new(), Vec::new());
    let (mut pin_l, mut pin_r) = (None, None);
    let mut on_right = false;
    for &k in &v.local.view {
        let r = &v.local.all[k].row;
        let kv = key_of(r);
        if !on_right && !lay.split_at.is_empty() && kv == lay.split_at {
            on_right = true;
        }
        if kv.is_empty() {
            if on_right { right.push(r.clone()) } else { left.push(r.clone()) }
        } else if lay.below.contains(&kv) {
            below.push(r.clone());
        } else if kv == pin(0) {
            pin_l = Some(r.clone());
        } else if kv == pin(1) {
            pin_r = Some(r.clone());
        } else if on_right {
            right.push(r.clone());
        } else {
            left.push(r.clone());
        }
    }
    let n = left.len().max(right.len());
    let pinned = pin_l.is_some() || pin_r.is_some();
    let blank = Row { muted: true, ..Row::default() };
    let fill = |mut rows: Vec<Row>, last: Option<Row>| {
        rows.resize(n, blank.clone());
        if pinned {
            rows.push(last.unwrap_or_else(|| blank.clone()));
        }
        rows
    };
    set_side(&mut v.left, fill(left, pin_l));
    set_side(&mut v.right, fill(right, pin_r));
    set_side(&mut v.below, below);
}

fn set_side(t: &mut LocalTable, rows: Vec<Row>) {
    t.all = rows.into_iter().map(|row| LocalRow { row, keys: Vec::new(), search: String::new() }).collect();
    t.query.clear();
    t.sort_col = -1;
    t.sort2 = None;
    t.tree = false;
    t.apply();
}

/// Show the current layout from the rows already loaded: the side tables' titles, columns (the page's columns and
/// chosen visibility, no sorting) and rows; or, with no layout, the one table again.
fn show_layout(s: &PageState) {
    let made = with(|v| {
        let p = v.page.clone()?;
        let Some(lay) = v.layout.clone() else {
            return Some(Err(v.specs.get("page").filter(|sp| sp.cols.len() == p.columns.len()).map(|sp| sp.choices())));
        };
        let visible = v.specs.get("page").filter(|sp| sp.visible.len() == p.columns.len()).map(|sp| sp.visible.clone()).unwrap_or_else(|| p.columns.iter().map(|c| c.importance != "additional").collect());
        let cols: Vec<Col> = p.columns.iter().map(|c| Col { sort: Value::Null, ..c.clone() }).collect();
        let rec = v.record.clone();
        let mut models = Vec::new();
        split_rows(v);
        for id in SIDES {
            let w = v.specs.get(id).map(|sp| sp.width).unwrap_or(0.0);
            let mut spec = Spec::new(cols.clone(), visible.clone(), false);
            spec.measure(&side(v, id).all.iter().map(|r| &r.row).collect::<Vec<_>>(), &[]);
            if w > 0.0 {
                spec.layout(w, &rec);
            }
            models.push(spec.model.clone());
            v.specs.insert(id.into(), spec);
        }
        let choices = v.specs.get("left").filter(|sp| !sp.shown.is_empty()).map(|sp| sp.choices());
        Some(Ok((lay, models, [v.left.model.clone(), v.right.model.clone(), v.below.model.clone()], choices)))
    })
    .flatten();
    match made {
        None => {}
        Some(Err(choices)) => {
            s.set_layout(SharedString::new());
            s.set_left_rows(ModelRc::default());
            s.set_right_rows(ModelRc::default());
            s.set_below_rows(ModelRc::default());
            if let Some(ch) = choices {
                s.set_choices(vm(ch));
            }
        }
        Some(Ok((lay, models, [l, r, b], choices))) => {
            s.set_left_title(lay.left_title.into());
            s.set_right_title(lay.right_title.into());
            s.set_left_columns(ModelRc::from(models[0].clone()));
            s.set_right_columns(ModelRc::from(models[1].clone()));
            s.set_below_columns(ModelRc::from(models[2].clone()));
            s.set_left_rows(ModelRc::from(l));
            s.set_right_rows(ModelRc::from(r));
            s.set_below_rows(ModelRc::from(b));
            s.set_layout(lay.kind.into());
            if let Some(ch) = choices {
                s.set_choices(vm(ch));
            }
        }
    }
}

/// 「排版 ▾」: switch to layout `i` from the rows already loaded, and remember it for this page.
fn choose_layout(i: usize) {
    let Some(ui) = ui() else { return };
    let Some((prefs, actions)) = with(|v| {
        let p = v.page.clone()?;
        let choice = p.layouts.get(i)?;
        v.layout_prefs.insert(p.id.clone(), choice.key.clone());
        v.layout = side_by_side(&p, &choice.layout);
        Some((v.layout_prefs.clone(), page_actions(&p, Some(i))))
    })
    .flatten() else { return };
    save_layout_prefs(&prefs);
    let s = ps(&ui);
    set_actions(&s, actions);
    s.set_selected(-1);
    s.set_scroll_y(0.0);
    show_layout(&s);
}

// ---------- scripted screenshots (bench.rs --shots) ----------

/// Select these rows of the page table as Ctrl-clicks would (the first a plain click).
pub fn script_select(rows: &[usize]) {
    for (n, i) in rows.iter().enumerate() {
        if let Some(ui) = ui() {
            ps(&ui).set_selected(*i as i32);
        }
        select("page", *i, n > 0, false);
    }
}

/// Show the tab with this key (tabs of tables).
pub fn script_tab(key: &str) {
    if let Some(Some(i)) = with(|v| v.tab_base.as_ref().and_then(|b| b.tab_tables.as_ref()).and_then(|t| t.tabs.iter().position(|x| x.key == key))) {
        table_tab_chosen(i as i32);
    }
}

/// Open the last dropdown of the title row (「更多 ▾」 when the actions overflow), under the right end of the row.
pub fn script_more() {
    let Some(ui) = ui() else { return };
    let acts = ps(&ui).get_actions();
    let Some(a) = (0..acts.row_count()).rev().filter_map(|i| acts.row_data(i)).find(|a| a.items.row_count() > 0) else { return };
    let m = ui.global::<ActionMenu>();
    m.set_items(a.items.clone());
    m.set_min_width(120.0);
    let w = ui.window().size().to_logical(ui.window().scale_factor()).width;
    m.set_x(w - 300.0);
    m.set_y(44.0 + 46.0);
    m.set_open(true);
}

/// Run the page action with this key, as its button would.
pub fn script_action(key: &str) {
    if let Some(Some(k)) = with(|v| v.page.as_ref().and_then(|p| p.actions.iter().position(|a| a.key == key))) {
        action(k as i32);
    }
}
