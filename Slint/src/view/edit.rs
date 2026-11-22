// Writing from the desktop (docs/ui-skeleton.md §7), for any described page that says `"editable": true`:
// - cells of columns with `edit` (journal lines, document lines) edit in place: a click, Enter or F2 opens the editor over the cell,
//   Enter / Tab / leaving the cell writes the value (POST /api/ui/write/{name}, op update), Esc cancels; the rows come back in the
//   answer. Insert / 「新建行」 inserts, Delete / 「删除行」 deletes (after asking). Card / document header fields edit the same way.
// - actions: run (ask first when it says `confirm`), post (preview → dialog with one tab per ledger → 「确认过账」 → post), and
//   preview with an `action` (the same dialog, no posting). Their params are templates filled from the record or the selected row.
// Nothing here knows what a journal or a purchase document is: the page description and the server's answers say everything.

use super::*;
use crate::{EditOption, Editing};
use serde_json::{json, Map};

/// The cell (or card field) being edited.
#[derive(Clone)]
pub(super) struct EditSess {
    table: String,
    row: usize,
    src: usize,
    /// The value as it was (normalised the way a commit is), so an unchanged cell writes nothing.
    orig: String,
    serial: i32,
    /// choice / lookup: every option as (value, label).
    options: Rc<Vec<(String, String)>>,
    /// Its value is being written: a second commit (Enter, then the editor losing focus) sends nothing.
    committing: bool,
}

/// Where the editor goes once a value is written (or nothing changed).
#[derive(Clone)]
enum After {
    /// 0 close, 1 / -1 next / previous editable cell, 2 / -2 same column a row down / up, 3 stay on this cell.
    Move(i32),
    /// Open this cell (table, row, src): a click on another cell while one was being edited.
    Open(String, usize, usize),
}

/// The dropdown lists at most this many options (it scrolls; typing narrows it).
const MAX_OPTIONS: usize = 200;

thread_local! {
    /// Continuations waiting for a worker thread: they hold UI-thread state (Rc), so only an id travels.
    static WAITING: RefCell<HashMap<u64, Box<dyn FnOnce(Box<dyn std::any::Any>)>>> = RefCell::new(HashMap::new());
    static NEXT: std::cell::Cell<u64> = const { std::cell::Cell::new(0) };
    /// The line just added (table, key) while nothing has been written to it: Esc on it takes it away again (BC: a new line
    /// left blank is not kept).
    static FRESH: RefCell<Option<(String, Value)>> = const { RefCell::new(None) };
    /// The cell edited last (table, row, src): Tab on the rows goes on from there.
    static LAST: RefCell<Option<(String, usize, usize)>> = const { RefCell::new(None) };
    /// A click on another cell while a write was on its way: that cell opens when the write is done.
    static NEXT_OPEN: RefCell<Option<(String, usize, usize)>> = const { RefCell::new(None) };
}

/// crate::run_bg for a `done` that is not Send (it runs on the UI thread, as run_bg's always does).
pub(super) fn bg<T: Send + 'static>(job: impl FnOnce() -> T + Send + 'static, done: impl FnOnce(T) + 'static) {
    let id = NEXT.with(|n| {
        n.set(n.get() + 1);
        n.get()
    });
    WAITING.with(|w| w.borrow_mut().insert(id, Box::new(move |b: Box<dyn std::any::Any>| {
        if let Ok(t) = b.downcast::<T>() {
            done(*t)
        }
    })));
    crate::run_bg(job, move |r| {
        if let Some(f) = WAITING.with(|w| w.borrow_mut().remove(&id)) {
            f(Box::new(r));
        }
    });
}

fn ed(ui: &AppWindow) -> Editing<'_> {
    ui.global::<Editing>()
}

// ---------- which table, which columns, where it writes ----------

/// The write behind a table: the page's own (list pages, card fields) or the document lines'.
pub(super) fn write_of(p: &Page, table: &str) -> Option<desc::Write> {
    if !p.editable || p.skeleton {
        return None;
    }
    match table {
        "lines" => p.lines.as_ref().and_then(|l| l.write.clone()),
        _ => p.write.clone(),
    }
}

/// Whether the page table / the document lines edit in place.
pub(super) fn table_editable(p: &Page, table: &str) -> bool {
    let cols = match table {
        "lines" => p.lines.as_ref().map(|l| &l.columns),
        _ if is_list(&p.kind) => Some(&p.columns),
        _ => None,
    };
    write_of(p, table).is_some() && cols.map(|c| c.iter().any(|c| !c.edit.is_empty())).unwrap_or(false)
}

/// The row's (or record's) key fields as the server sent them.
pub(super) fn key_of(w: &desc::Write, raw: &Value) -> Value {
    let mut m = Map::new();
    for k in &w.key {
        m.insert(k.clone(), raw.get(k).cloned().unwrap_or(Value::Null));
    }
    Value::Object(m)
}

/// The params of a write or run: the templates filled from the row, plus `user` (the current user) unless the page sets it.
pub(super) fn params_of(v: &View, tpl: &BTreeMap<String, String>, row: &Value) -> Value {
    let mut m: Map<String, Value> = tpl.iter().map(|(k, t)| (k.clone(), Value::String(v.fill(t, row)))).collect();
    let user = crate::user::current();
    if !user.is_empty() && !m.contains_key("user") {
        m.insert("user".into(), Value::String(user));
    }
    Value::Object(m)
}

/// The text an editor starts with: the value as stored (numbers without grouping), a choice's label.
pub(super) fn edit_text(c: &Col, raw: &Value) -> String {
    let t = raw.get(&c.key).map(text_of).unwrap_or_default();
    if c.edit == "choice" {
        if let Some(o) = c.options.iter().find(|o| o.value == t) {
            return o.label.clone();
        }
    }
    t
}

/// What a typed text means for the column; Err = a message for the person (nothing is sent).
pub(super) fn normalize(c: &Col, text: &str, options: &[(String, String)]) -> Result<String, String> {
    let t = text.trim();
    match c.edit.as_str() {
        "date" => {
            let d = dates::parse(t, dates::work_date());
            if d == "?" { Err(format!("日期看不懂：{}", t)) } else { Ok(d) }
        }
        "number" => Ok(t.replace([',', ' '], "")),
        "choice" => c
            .options
            .iter()
            .find(|o| o.value == t || o.label == t)
            .map(|o| o.value.clone())
            .or_else(|| t.is_empty().then(String::new))
            .ok_or_else(|| format!("请从列表里选：{}", c.options.iter().map(|o| if o.label.is_empty() { "（空）" } else { o.label.as_str() }).collect::<Vec<_>>().join(" / "))),
        "lookup" => {
            if t.is_empty() {
                return Ok(String::new());
            }
            let low = t.to_lowercase();
            if let Some((v, _)) = options.iter().find(|(v, l)| v.to_lowercase() == low || l.to_lowercase() == low) {
                return Ok(v.clone());
            }
            // Typed part of a number or name: the first option it matches (as the lookup filter does); else the server decides.
            Ok(options.iter().find(|(v, l)| v.to_lowercase().contains(&low) || l.to_lowercase().contains(&low)).map(|(v, _)| v.clone()).unwrap_or_else(|| t.to_string()))
        }
        _ => Ok(t.to_string()),
    }
}

fn narrowed(all: &[(String, String)], text: &str) -> Vec<EditOption> {
    let q = text.trim().to_lowercase();
    all.iter()
        .filter(|(x, l)| q.is_empty() || x.to_lowercase().contains(&q) || l.to_lowercase().contains(&q))
        .take(MAX_OPTIONS)
        .map(|(x, l)| EditOption { value: x.clone().into(), label: l.clone().into() })
        .collect()
}

/// How many options the typed text lets through (the dropdown says so when it lists fewer).
fn matches(all: &[(String, String)], text: &str) -> i32 {
    let q = text.trim().to_lowercase();
    all.iter().filter(|(x, l)| q.is_empty() || x.to_lowercase().contains(&q) || l.to_lowercase().contains(&q)).count() as i32
}

// ---------- lookups (options from a data source, params filled from the row) ----------

pub(super) fn lookup_path(v: &View, l: &desc::LookupSource, row: &Value) -> String {
    let q: Vec<String> = l.params.iter().map(|(k, t)| (k, v.fill(t, row))).filter(|(_, x)| !x.is_empty()).map(|(k, x)| format!("{}={}", k, http::enc(&x))).collect();
    format!("/api/ui/data/{}?{}", http::enc(&l.source), q.join("&"))
}

/// The options of a lookup: from the cache, else fetched; `then` gets them on the UI thread.
pub(super) fn with_lookup(path: String, l: desc::LookupSource, then: impl FnOnce(Rc<Vec<(String, String)>>) + 'static) {
    if let Some(o) = with(|v| v.edit_lookups.get(&path).cloned()).flatten() {
        return then(o);
    }
    let base = crate::api();
    let p2 = path.clone();
    bg(move || http::get(&base, &p2), move |res| match res {
        Err(e) => crate::status(format!("读不到 {} 的选项：{}", l.source, e), true),
        Ok(r) => {
            let opts: Vec<(String, String)> = match r.json.get("rows") {
                Some(Value::Array(a)) => a.iter().map(|row| (row.get(&l.value).map(text_of).unwrap_or_default(), row.get(&l.label).map(text_of).unwrap_or_default())).filter(|(x, _)| !x.is_empty()).collect(),
                _ => Vec::new(),
            };
            let o = Rc::new(opts);
            with(|v| v.edit_lookups.insert(path, o.clone()));
            then(o);
        }
    });
}

// ---------- the cell editor ----------

/// Rows of a table (page / lines) as the server sent them.
fn rows_of(v: &View, table: &str) -> usize {
    match table {
        "lines" => v.lines.view.len(),
        _ => v.local.view.len(),
    }
}

/// A click on row `i` at `x`: edit that cell when its column is editable.
pub(super) fn click(table: &str, i: i32, x: f32) {
    let t0 = Instant::now();
    let row = i.max(0) as usize;
    let src = with(|v| {
        let p = v.page.clone()?;
        if !table_editable(&p, table) {
            return None;
        }
        let spec = v.specs.get(table)?;
        let mut x0 = 6.0;
        let (src, _) = spec.shown.iter().find(|(_, w)| {
            let hit = x >= x0 && x < x0 + *w;
            if !hit {
                x0 += *w;
            }
            hit
        })?;
        (!spec.cols[*src].edit.is_empty()).then_some(*src)
    })
    .flatten();
    // A cell is being edited: a click on it again leaves it open; a click elsewhere writes what was typed there first
    // (as leaving a cell does in BC), then opens the clicked cell (or just closes the editor).
    let open = with(|v| v.edit.as_ref().map(|s| (s.table.clone(), s.row, s.src, s.committing))).flatten();
    if let Some((t, r, s, committing)) = open {
        if t == table && r == row && Some(s) == src {
            return;
        }
        let target = src.map(|s| (table.to_string(), row, s));
        if committing {
            NEXT_OPEN.with(|n| *n.borrow_mut() = target);
            return;
        }
        let typed = ui().map(|ui| ed(&ui).get_typed().to_string()).unwrap_or_default();
        let after = match target {
            Some((t, r, s)) => After::Open(t, r, s),
            None => After::Move(0),
        };
        finish(&typed, after);
        crate::trace("click (other cell) -> editor set", t0);
        crate::trace_render("click (other cell) -> editor drawn", t0);
        return;
    }
    if let Some(src) = src {
        start_src(table, row, src);
        crate::trace("click -> editor set", t0);
        crate::trace_render("click -> editor drawn", t0);
    }
}

/// The editor lost the keyboard (a click outside the table, another window): keep what was typed, as BC does. `serial`
/// is the editor's own: a blur that arrives after another cell was opened is ignored.
pub(super) fn blur(text: &str, serial: i32) {
    let live = with(|v| v.edit.as_ref().is_some_and(|s| s.serial == serial && !s.committing)).unwrap_or(false);
    if live {
        finish(text, After::Move(0));
    }
}

/// Enter / F2 on a row: column `j` (visible index), or the first editable one.
/// j = -2 / -3 (Tab / Shift+Tab on the rows): the editable cell after / before the one edited last on this row.
pub(super) fn start(table: &str, i: i32, j: i32) {
    let last = LAST.with(|l| l.borrow().clone()).filter(|(t, r, _)| t == table && *r as i32 == i).map(|(_, _, s)| s);
    let src = with(|v| {
        let spec = v.specs.get(table)?;
        let editable: Vec<usize> = spec.shown.iter().map(|(s, _)| *s).filter(|s| !spec.cols[*s].edit.is_empty()).collect();
        let at = last.and_then(|s| editable.iter().position(|x| *x == s));
        match j {
            j if j >= 0 => spec.shown.get(j as usize).map(|(s, _)| *s).filter(|s| !spec.cols[*s].edit.is_empty()),
            -2 => at.and_then(|p| editable.get(p + 1)).or(editable.first()).copied(),
            -3 => at.and_then(|p| p.checked_sub(1)).and_then(|p| editable.get(p)).or(editable.last()).copied(),
            _ => editable.first().copied(),
        }
    })
    .flatten();
    if let Some(src) = src {
        start_src(table, i.max(0) as usize, src);
    }
}

/// Where column `src` is drawn: (x from the table's left edge, width); None when it is not shown.
fn cell_box(spec: &Spec, src: usize) -> Option<(f32, f32)> {
    let mut x0 = 6.0;
    for (s, w) in &spec.shown {
        if *s == src {
            return Some((x0, *w));
        }
        x0 += *w;
    }
    None
}

fn start_src(table: &str, row: usize, src: usize) {
    open_cell(table, row, src, true);
}

/// Open the editor on a cell; `list`: show a choice / lookup's options at once (false: only once something is typed,
/// e.g. on the cell a value was just picked for).
fn open_cell(table: &str, row: usize, src: usize, list: bool) {
    let Some(ui) = ui() else { return };
    let Some((sess, col, x, w, text, lookup)) = with(|v| {
        let p = v.page.clone()?;
        if !table_editable(&p, table) || row >= rows_of(v, table) {
            return None;
        }
        let spec = v.specs.get(table)?;
        let col = spec.cols.get(src)?.clone();
        let (x, w) = cell_box(spec, src)?;
        let raw = row_raw(v, table, row)?;
        let text = edit_text(&col, &raw);
        v.edit_serial += 1;
        let options: Vec<(String, String)> = if col.edit == "choice" { col.options.iter().map(|o| (o.label.clone(), o.value.clone())).map(|(l, x)| (x, l)).collect() } else { Vec::new() };
        let orig = normalize(&col, &text, &[]).unwrap_or_else(|_| text.clone());
        let sess = EditSess { table: table.to_string(), row, src, orig, serial: v.edit_serial, options: Rc::new(options), committing: false };
        v.edit = Some(sess.clone());
        let lp = col.lookup.as_ref().filter(|_| col.edit == "lookup").map(|l| (lookup_path(v, l, &raw), l.clone()));
        Some((sess, col, x, w, text, lp))
    })
    .flatten() else { return };
    LAST.with(|l| *l.borrow_mut() = Some((table.to_string(), row, src)));
    NEXT_OPEN.with(|n| *n.borrow_mut() = None);
    let e = ed(&ui);
    e.set_error(SharedString::new());
    e.set_busy(false);
    e.set_kind(col.edit.clone().into());
    e.set_numeric(is_numeric(&col.kind) || col.edit == "number");
    e.set_typed(text.clone().into());
    e.set_text(text.into());
    e.set_x(x);
    e.set_w(w);
    e.set_options(vm(if col.edit == "choice" && list { narrowed(&sess.options, "") } else { Vec::new() }));
    e.set_matches(if col.edit == "choice" && list { sess.options.len() as i32 } else { 0 });
    e.set_row(row as i32);
    e.set_table(table.into());
    e.set_serial(sess.serial);
    if let Some((path, l)) = lookup {
        let serial = sess.serial;
        with_lookup(path, l, move |opts| {
            let same = with(|v| match v.edit.as_mut() {
                Some(s) if s.serial == serial => {
                    s.options = opts.clone();
                    true
                }
                _ => false,
            });
            if same == Some(true) && list {
                if let Some(ui) = crate::win() {
                    ed(&ui).set_options(vm(narrowed(&opts, "")));
                    ed(&ui).set_matches(opts.len() as i32);
                }
            }
        });
    }
}

/// The table was laid out again: keep the editor over its cell.
pub(super) fn relayout(table: &str) {
    let Some(ui) = ui() else { return };
    let b = with(|v| {
        let s = v.edit.as_ref().filter(|s| s.table == table)?;
        cell_box(v.specs.get(table)?, s.src)
    })
    .flatten();
    if let Some((x, w)) = b {
        ed(&ui).set_x(x);
        ed(&ui).set_w(w);
    }
}

pub(super) fn query(text: &str) {
    let Some(ui) = ui() else { return };
    let Some(opts) = with(|v| v.edit.as_ref().map(|s| s.options.clone())).flatten() else { return };
    ed(&ui).set_options(vm(narrowed(&opts, text)));
    ed(&ui).set_matches(matches(&opts, text));
}

pub(super) fn cancel() {
    with(|v| v.edit = None);
    if let Some(ui) = ui() {
        let e = ed(&ui);
        e.set_table(SharedString::new());
        e.set_row(-1);
        e.set_error(SharedString::new());
        e.set_busy(false);
        e.set_options(ModelRc::default());
        e.set_matches(0);
    }
}

/// Esc in the cell editor: nothing is written; on a line just added and still blank, the line goes away again.
pub(super) fn escape() {
    let blank = with(|v| {
        let sess = v.edit.clone()?;
        let p = v.page.clone()?;
        let w = write_of(&p, &sess.table)?;
        let key = key_of(&w, &*row_raw(v, &sess.table, sess.row)?);
        let fresh = FRESH.with(|f| f.borrow().as_ref().is_some_and(|(t, k)| *t == sess.table && *k == key));
        let rec = v.record.clone();
        fresh.then(|| (w.name.clone(), json!({ "op": "delete", "key": key, "values": {}, "params": params_of(v, &w.params, &rec) }), sess.table.clone()))
    })
    .flatten();
    cancel();
    if let Some((name, body, table)) = blank {
        FRESH.with(|f| *f.borrow_mut() = None);
        send_write(name, body, table, |res| {
            if res.is_ok() {
                crate::status("空行没有保留".into(), false);
            }
        });
    }
}

/// After an edit: close (0), open the next / previous editable cell (1 / -1), the same column a row down / up (2 / -2),
/// the same cell again (3: a value picked from the dropdown stays in its cell, Tab goes on), or the cell clicked meanwhile.
/// Tab past the last cell of the last row adds a line, as BC does.
fn step(table: &str, row: usize, src: usize, after: After) {
    // A click on another cell while the write was on its way wins.
    let after = match NEXT_OPEN.with(|n| n.borrow_mut().take()) {
        Some((t, r, s)) => After::Open(t, r, s),
        None => after,
    };
    let mv = match after {
        After::Open(t, r, s) => {
            if !with(|v| r < rows_of(v, &t)).unwrap_or(false) {
                return cancel();
            }
            focus_row(&t, r);
            return start_src(&t, r, s);
        }
        After::Move(m) => m,
    };
    if mv == 0 {
        return cancel();
    }
    if mv == 3 {
        return if with(|v| row < rows_of(v, table)).unwrap_or(false) { open_cell(table, row, src, false) } else { cancel() };
    }
    let Some((editable, n)) = with(|v| {
        let spec = v.specs.get(table)?;
        let ed: Vec<usize> = spec.shown.iter().map(|(s, _)| *s).filter(|s| !spec.cols[*s].edit.is_empty()).collect();
        Some((ed, rows_of(v, table)))
    })
    .flatten() else { return cancel() };
    let pos = editable.iter().position(|s| *s == src);
    let target = match mv {
        1 => match pos.map(|p| p + 1).filter(|p| *p < editable.len()) {
            Some(p) => Some((row, editable[p])),
            None if row + 1 < n => editable.first().map(|s| (row + 1, *s)),
            None => {
                cancel();
                return insert_row(table, -1);
            }
        },
        -1 => match pos.filter(|p| *p > 0) {
            Some(p) => Some((row, editable[p - 1])),
            None if row > 0 => editable.last().map(|s| (row - 1, *s)),
            None => None,
        },
        2 => (row + 1 < n).then_some((row + 1, src)),
        _ => (row > 0).then_some((row - 1, src)),
    };
    match target {
        Some((r, s)) => {
            focus_row(table, r);
            start_src(table, r, s)
        }
        None => cancel(),
    }
}

/// Make row `r` the current row: highlighted, and the row the page's row actions (删除行, 删除匹配, …) act on. Both the page table
/// and the document lines report their current row as PageState.selected.
fn focus_row(table: &str, r: usize) {
    if let Some(ui) = ui() {
        ps(&ui).set_selected(r as i32);
    }
    with(|v| match table {
        "lines" => v.lines.select(r, false, false),
        _ => v.local.select(r, false, false),
    });
    if let Some(ui) = ui() {
        rows_changed(&ps(&ui));
    }
}

/// Enter / Tab / a pick from the dropdown: write the value when it changed, then move on.
pub(super) fn commit(text: &str, mv: i32) {
    finish(text, After::Move(mv));
}

fn finish(text: &str, after: After) {
    let Some(ui) = ui() else { return };
    let Some((sess, col, w, key, params, value)) = with(|v| {
        let sess = v.edit.clone().filter(|s| !s.committing)?;
        let p = v.page.clone()?;
        let w = write_of(&p, &sess.table)?;
        let col = v.specs.get(&sess.table)?.cols.get(sess.src)?.clone();
        let raw = row_raw(v, &sess.table, sess.row)?;
        let rec = v.record.clone();
        Some((sess.clone(), col.clone(), w.clone(), key_of(&w, &raw), params_of(v, &w.params, &rec), normalize(&col, text, &sess.options)))
    })
    .flatten() else {
        // Nothing open, or its value is already on its way (Enter, then the editor losing focus): nothing more to send.
        if !with(|v| v.edit.as_ref().is_some_and(|s| s.committing)).unwrap_or(false) {
            cancel();
        }
        return;
    };
    let value = match value {
        Ok(x) => x,
        Err(e) => {
            ed(&ui).set_error(e.clone().into());
            return crate::status(e, true);
        }
    };
    if value == sess.orig {
        return step(&sess.table, sess.row, sess.src, after);
    }
    with(|v| {
        if let Some(s) = v.edit.as_mut().filter(|s| s.serial == sess.serial) {
            s.committing = true;
        }
    });
    FRESH.with(|f| {
        let mut f = f.borrow_mut();
        if f.as_ref().is_some_and(|(t, k)| *t == sess.table && *k == key) {
            *f = None;
        }
    });
    let body = json!({ "op": "update", "key": key, "values": { col.key.clone(): value }, "params": params });
    let t0 = Instant::now();
    ed(&ui).set_busy(true);
    ed(&ui).set_error(SharedString::new());
    send_write(w.name.clone(), body, sess.table.clone(), move |res| {
        let Some(ui) = crate::win() else { return };
        let still = with(|v| match v.edit.as_mut() {
            Some(s) if s.serial == sess.serial => {
                s.committing = false;
                true
            }
            _ => false,
        })
        .unwrap_or(false);
        if still {
            ed(&ui).set_busy(false);
        }
        match res {
            Ok(()) => {
                crate::status(format!("已保存：{}", col.title), false);
                if still {
                    step(&sess.table, sess.row, sess.src, after);
                }
                crate::trace("commit -> rows shown", t0);
                crate::trace_render("commit -> redrawn", t0);
            }
            Err(r) => {
                let msg = if r.field.is_empty() || r.field == col.key { r.error.clone() } else { format!("{}（{}）", r.error, r.field) };
                crate::status(msg.clone(), true);
                // The refused cell stays open with its message; a cell clicked meanwhile is not opened.
                NEXT_OPEN.with(|n| *n.borrow_mut() = None);
                if still {
                    ed(&ui).set_error(msg.into());
                } else {
                    tell("没有保存", &r.error, true);
                }
            }
        }
    });
}

/// POST a write, show the rows / record it answers with; `done` gets Ok, or the refusal.
fn send_write(name: String, body: Value, table: String, done: impl FnOnce(Result<(), http::Refusal>) + 'static) {
    let base = crate::api();
    let path = format!("/api/ui/write/{}", http::enc(&name));
    crate::busy(1);
    let t0 = Instant::now();
    bg(move || http::post_json(&base, &path, &body), move |res| {
        crate::busy(-1);
        crate::trace("write answered", t0);
        match res {
            Ok(r) => {
                let t1 = Instant::now();
                show_written(&table, r);
                crate::trace("show_written", t1);
                done(Ok(()));
            }
            Err(e) => done(Err(e)),
        }
    });
}

/// The rows (list pages) or the record and lines (cards, documents) a write answered with; else the page reloads.
pub(super) fn show_written(table: &str, r: http::Reply) {
    let Some(ui) = ui() else { return };
    let s = ps(&ui);
    let Some((p, gen)) = with(|v| {
        v.asked = Instant::now();
        // What the write answers is shown in the columns as they are.
        v.keep_layout = true;
        v.page.clone().map(|p| (p, v.gen))
    })
    .flatten() else { return };
    if is_list(&p.kind) && table == "page" {
        // Lookup filters may count lines (e.g. a batch's 「n 行未过账」).
        load_lookups(&p);
        if r.json.get("rows").is_some() {
            let sel = s.get_selected();
            list_arrived(gen, Ok(r));
            with(|v| v.keep_layout = false);
            if sel >= 0 {
                with(|v| v.local.select(sel as usize, false, false));
            }
        } else {
            with(|v| {
                v.gen += 1;
                v.keep_layout = false;
            });
            load_list();
        }
        return;
    }
    let mut json = r.json;
    match json.get_mut("record").map(Value::take) {
        Some(rec) if !rec.is_null() && (json.get("lines").is_some() || p.lines.is_none()) => {
            let lines = match json.get_mut("lines").map(Value::take) {
                Some(Value::Array(a)) => a,
                _ => Vec::new(),
            };
            show_record(&p, rec, lines);
            with(|v| v.keep_layout = false);
        }
        _ => {
            with(|v| {
                v.gen += 1;
                v.keep_layout = false;
            });
            load_record();
        }
    }
}

/// Insert a line: before row `at` (Insert key) or at the end (-1, 「新建行」); then edit its first editable cell.
pub(super) fn insert_row(table: &str, at: i32) {
    let Some((w, key, params)) = with(|v| {
        let p = v.page.clone()?;
        if !table_editable(&p, table) {
            return None;
        }
        let w = write_of(&p, table)?;
        let key = usize::try_from(at).ok().and_then(|i| row_raw(v, table, i)).map(|raw| key_of(&w, &raw)).unwrap_or(Value::Null);
        let rec = v.record.clone();
        Some((w.clone(), key, params_of(v, &w.params, &rec)))
    })
    .flatten() else { return };
    cancel();
    let body = json!({ "op": "insert", "key": key, "values": {}, "params": params });
    let base = crate::api();
    let path = format!("/api/ui/write/{}", http::enc(&w.name));
    let table = table.to_string();
    crate::busy(1);
    bg(move || http::post_json(&base, &path, &body), move |res| {
        crate::busy(-1);
        match res {
            Err(e) => tell("不能新建行", &e.error, true),
            Ok(r) => {
                let new_key = r.json.get("key").cloned().unwrap_or(Value::Null);
                show_written(&table, r);
                // The new line: the row whose key fields are the answer's key.
                let found = with(|v| {
                    let n = rows_of(v, &table);
                    (0..n).find(|i| row_raw(v, &table, *i).map(|raw| w.key.iter().all(|k| new_key.get(k).is_some() && raw.get(k).map(text_of) == new_key.get(k).map(text_of))).unwrap_or(false))
                })
                .flatten();
                if let Some(i) = found {
                    FRESH.with(|f| *f.borrow_mut() = Some((table.clone(), new_key.clone())));
                    focus_row(&table, i);
                    start(&table, i as i32, -1);
                }
                crate::status("已新建一行".into(), false);
            }
        }
    });
}

/// Delete key / 「删除行」: ask, then delete the row.
pub(super) fn delete_row(table: &str, i: i32) {
    let Some((w, key, params, what)) = with(|v| {
        let p = v.page.clone()?;
        if !table_editable(&p, table) {
            return None;
        }
        let w = write_of(&p, table)?;
        let raw = row_raw(v, table, usize::try_from(i).ok()?)?;
        let spec = v.specs.get(table)?;
        // How the row reads: its first few shown values.
        let what = spec.shown.iter().take(4).filter_map(|(s, _)| spec.cols.get(*s).map(|c| show(c, &raw, &ctx()))).filter(|x| !x.is_empty()).collect::<Vec<_>>().join(" · ");
        let rec = v.record.clone();
        Some((w.clone(), key_of(&w, &raw), params_of(v, &w.params, &rec), what))
    })
    .flatten() else { return };
    cancel();
    let table = table.to_string();
    ask("删除行", &format!("删除这一行？\n{}", what), move || {
        let body = json!({ "op": "delete", "key": key, "values": {}, "params": params });
        send_delete(w.name.clone(), body, table);
    });
}

/// Send a delete; when the server asks first (the row is in use, BC's warning), ask with its text and send it again confirmed.
fn send_delete(name: String, body: Value, table: String) {
    let (again, t2) = (name.clone(), table.clone());
    let mut confirmed = body.clone();
    confirmed["values"] = json!({ "confirmed": true });
    send_write(name, body, table, move |res| match res {
        Ok(()) => crate::status("已删除一行".into(), false),
        Err(e) if e.confirm => ask("删除行", &e.error, move || {
            send_write(again, confirmed, t2, |res| match res {
                Ok(()) => crate::status("已删除一行".into(), false),
                Err(e) => tell("不能删除", &e.error, true),
            })
        }),
        Err(e) => tell("不能删除", &e.error, true),
    });
}

// ---------- card / document fields ----------

fn field_col(p: &Page, key: &str) -> Option<Col> {
    p.tabs.iter().flat_map(|t| t.fields.iter()).find(|c| c.key == key).cloned()
}

/// The PField of an editable field (kind, options, the last refusal); a read-only one is left as it is.
pub(super) fn editable_field(v: &View, p: &Page, c: &Col, rec: &Value, f: PField) -> PField {
    if c.edit.is_empty() || write_of(p, "page").is_none() {
        return f;
    }
    let raw = edit_text(c, rec);
    PField {
        key: c.key.clone().into(),
        edit: c.edit.clone().into(),
        // An editable field shows the value as typed (no grouping), so what is shown is what is edited.
        value: if c.edit == "choice" { f.value.clone() } else { raw.clone().into() },
        labels: vm(c.options.iter().map(|o| SharedString::from(o.label.as_str())).collect()),
        index: c.options.iter().position(|o| o.value == rec.get(&c.key).map(text_of).unwrap_or_default()).map(|x| x as i32).unwrap_or(-1),
        error: v.field_errors.get(&c.key).cloned().unwrap_or_default().into(),
        target: SharedString::new(),
        ..f
    }
}

pub(super) fn field_query(key: &str, text: &str) {
    let Some((path, l)) = with(|v| {
        let p = v.page.clone()?;
        let c = field_col(&p, key)?;
        let l = c.lookup.clone()?;
        Some((lookup_path(v, &l, &v.record), l))
    })
    .flatten() else { return };
    let text = text.to_string();
    with_lookup(path, l, move |opts| {
        if let Some(ui) = crate::win() {
            ps(&ui).set_field_options(vm(narrowed(&opts, &text).into_iter().map(|o| POption { value: o.value, label: o.label }).collect()));
        }
    });
}

pub(super) fn field_commit(key: &str, text: &str) {
    let Some((p, c, w, keyv, params, orig, path)) = with(|v| {
        let p = v.page.clone()?;
        let c = field_col(&p, key)?;
        let w = write_of(&p, "page")?;
        let rec = v.record.clone();
        let orig = edit_text(&c, &rec);
        let path = c.lookup.as_ref().map(|l| lookup_path(v, l, &rec));
        Some((p, c, w.clone(), key_of(&w, &rec), params_of(v, &w.params, &rec), orig, path))
    })
    .flatten() else { return };
    let opts = path.and_then(|pa| with(|v| v.edit_lookups.get(&pa).cloned()).flatten()).unwrap_or_default();
    let value = match normalize(&c, text, &opts) {
        Ok(x) => x,
        Err(e) => return field_refused(&p, &c.key, e),
    };
    if value == normalize(&c, &orig, &opts).unwrap_or(orig) {
        return;
    }
    let body = json!({ "op": "update", "key": keyv, "values": { c.key.clone(): value }, "params": params });
    let (title, k) = (c.title.clone(), c.key.clone());
    send_write(w.name.clone(), body, "page".into(), move |res| match res {
        Ok(()) => {
            with(|v| v.field_errors.remove(&k));
            crate::status(format!("已保存：{}", title), false);
        }
        Err(r) => {
            let Some(p) = with(|v| v.page.clone()).flatten() else { return };
            let field = if r.field.is_empty() { k } else { r.field };
            field_refused(&p, &field, r.error);
        }
    });
}

/// Show a refusal on its field (red border) and in the status bar; the record is drawn again so the field shows what is stored.
fn field_refused(p: &Page, key: &str, msg: String) {
    crate::status(msg.clone(), true);
    let Some((rec, lines)) = with(|v| {
        v.field_errors.insert(key.to_string(), msg.clone());
        v.keep_layout = true;
        Some(((*v.record).clone(), v.lines.all.iter().map(|r| (*r.row.raw).clone()).collect::<Vec<_>>()))
    })
    .flatten() else { return };
    show_record(p, rec, lines);
    with(|v| v.keep_layout = false);
}

// ---------- dialogs ----------

/// Ask a yes / no question; `yes` runs on 是.
pub(super) fn ask(title: &str, text: &str, yes: impl FnOnce() + 'static) {
    dialog(title, text, false, false, Box::new(move |ok| if ok { yes() }));
}

/// A message to acknowledge (what an action did, or why it could not).
pub(super) fn tell(title: &str, text: &str, error: bool) {
    dialog(title, text, true, error, Box::new(|_| {}));
}

fn dialog(title: &str, text: &str, ok_only: bool, error: bool, then: Box<dyn FnOnce(bool)>) {
    let Some(ui) = ui() else { return };
    with(|v| v.confirm = Some(then));
    let s = ps(&ui);
    s.set_confirm_title(title.into());
    s.set_confirm_text(text.into());
    s.set_confirm_ok_only(ok_only);
    s.set_confirm_error(error);
    s.set_confirm_open(true);
}

pub(super) fn confirm_answer(ok: bool) {
    if let Some(ui) = ui() {
        ps(&ui).set_confirm_open(false);
    }
    if let Some(Some(f)) = with(|v| v.confirm.take()) {
        f(ok);
    }
}

// ---------- actions: run, post, preview ----------

/// The kinds this module runs.
pub(super) fn is_write_kind(a: &desc::Action) -> bool {
    matches!(a.kind.as_str(), "run" | "post" | "newLine" | "deleteLine") || (a.kind == "preview" && !a.action.is_empty())
}

/// What the action's `if` and params read: the selected row when it needs one, else the record.
fn action_row(v: &View, a: &desc::Action, sel: i32) -> Option<Value> {
    if a.row || a.kind == "deleteLine" {
        let table = if v.page.as_ref().map(|p| is_list(&p.kind)).unwrap_or(true) { "page" } else { "lines" };
        usize::try_from(sel).ok().and_then(|i| row_raw(v, table, i)).map(|r| (*r).clone())
    } else {
        Some((*v.record).clone())
    }
}

pub(super) fn enabled(v: &View, a: &desc::Action, sel: i32) -> bool {
    let Some(p) = &v.page else { return false };
    let table = if is_list(&p.kind) { "page" } else { "lines" };
    match a.kind.as_str() {
        "newLine" => table_editable(p, table),
        "deleteLine" => table_editable(p, table) && action_row(v, a, sel).is_some(),
        // Every selected row must allow it.
        _ if a.multi && a.row => {
            let rows = selected_raws(v, table, sel);
            !rows.is_empty() && (a.cond.is_empty() || rows.iter().all(|r| truthy(r.get(&a.cond))))
        }
        _ => match action_row(v, a, sel) {
            Some(row) => a.cond.is_empty() || truthy(row.get(&a.cond)),
            None => false,
        },
    }
}

pub(super) fn run(k: usize) {
    let Some(ui) = ui() else { return };
    let sel = ps(&ui).get_selected();
    let Some((a, params, title, table)) = with(|v| {
        let p = v.page.clone()?;
        let a = p.actions.get(k)?.clone();
        let row = action_row(v, &a, sel).unwrap_or(Value::Null);
        let title = Some(v.record.get(&a.title_from).map(text_of).unwrap_or_default()).filter(|x| !x.is_empty()).unwrap_or_else(|| a.title.clone());
        let table = if is_list(&p.kind) { "page" } else { "lines" };
        let mut params = params_of(v, &a.params, &row);
        // A multi action: the first selected row's params, and every selected row's in `rows`.
        if a.multi && a.row {
            let rows: Vec<Value> = selected_raws(v, table, sel).iter().map(|r| params_of(v, &a.params, r)).collect();
            if let (Some(first), Some(m)) = (rows.first().cloned(), params.as_object_mut()) {
                if let Some(f) = first.as_object() {
                    m.extend(f.clone());
                }
                m.insert("rows".into(), Value::Array(rows));
            }
        }
        Some((a.clone(), params, title, table))
    })
    .flatten() else { return };
    match a.kind.as_str() {
        "newLine" => insert_row(table, -1),
        "deleteLine" => delete_row(table, sel),
        "run" if !a.confirm.is_empty() => {
            let name = a.action.clone();
            let t = title.clone();
            ask(&title, &a.confirm, move || execute(name, params, t));
        }
        "run" => execute(a.action.clone(), params, title),
        _ => preview(a.action.clone(), params, title, a.kind == "post"),
    }
}

fn run_path(action: &str) -> String {
    format!("/api/ui/run/{}", http::enc(action))
}

/// Run for real; tell what it did, then open what it says or show the page again.
fn execute(action: String, params: Value, title: String) {
    let base = crate::api();
    let body = json!({ "params": params, "preview": false });
    crate::busy(1);
    bg(move || http::post_json(&base, &run_path(&action), &body), move |res| {
        crate::busy(-1);
        if let Some(ui) = crate::win() {
            ps(&ui).set_preview_busy(false);
            ps(&ui).set_preview_open(false);
        }
        match res {
            Err(e) => {
                crate::status(e.error.clone(), true);
                tell(&format!("{}：没有完成", title), &e.error, true);
                refresh_page();
            }
            Ok(r) => {
                let res = r.json.get("result").cloned().unwrap_or(Value::Null);
                let msg = res.get("message").map(text_of).filter(|m| !m.is_empty()).unwrap_or_else(|| "已完成".into());
                crate::status(msg.clone(), false);
                tell(&title, &msg, false);
                let open = res.get("open").filter(|o| o.is_object()).map(|o| {
                    let page = o.get("page").map(text_of).unwrap_or_default();
                    let params: BTreeMap<String, String> = o.get("params").and_then(|x| x.as_object()).map(|m| m.iter().map(|(k, x)| (k.clone(), text_of(x))).collect()).unwrap_or_default();
                    (page, params)
                });
                match open {
                    Some((page, params)) if !page.is_empty() && has_page(&page) => open_page(&page, params),
                    _ => refresh_page(),
                }
            }
        }
    });
}

fn open_page(page: &str, params: BTreeMap<String, String>) {
    open(page, params);
}

/// Show the current page's data again (after a run): a list reloads its rows, a card its record.
fn refresh_page() {
    let Some(p) = with(|v| v.page.clone()).flatten() else { return };
    with(|v| v.gen += 1);
    if is_list(&p.kind) {
        load_lookups(&p);
        load_list();
    } else {
        load_record();
    }
}

/// Preview (POST run with preview:true): the dialog lists what would be written, one tab per table. With `post`, its
/// 「确认过账」 runs the same action for real.
fn preview(action: String, params: Value, title: String, post: bool) {
    let Some(ui) = ui() else { return };
    let s = ps(&ui);
    s.set_preview_title(if post { format!("{}：预览过账", title) } else { format!("{}（只预览，不过账）", title) }.into());
    s.set_preview_message("正在计算…".into());
    s.set_preview_tabs(ModelRc::default());
    s.set_preview_rows(ModelRc::default());
    s.set_preview_totals(ModelRc::default());
    s.set_preview_confirm(SharedString::new());
    s.set_preview_busy(true);
    s.set_preview_open(true);
    with(|v| {
        v.preview_tables.clear();
        v.pending_post = None;
    });
    let base = crate::api();
    let body = json!({ "params": params.clone(), "preview": true });
    let a2 = action.clone();
    crate::busy(1);
    bg(move || http::post_json(&base, &run_path(&a2), &body), move |res| {
        crate::busy(-1);
        let Some(ui) = crate::win() else { return };
        let s = ps(&ui);
        s.set_preview_busy(false);
        let r = match res {
            Ok(r) => r,
            Err(e) => {
                s.set_preview_message(format!("不能过账：{}", e.error).into());
                return;
            }
        };
        let pv = r.json.get("preview").cloned().unwrap_or(Value::Null);
        let err = pv.get("error").map(text_of).unwrap_or_default();
        let tables: Vec<(String, Vec<Col>, Vec<Value>)> = pv
            .get("tables")
            .and_then(|t| t.as_array())
            .map(|a| {
                a.iter()
                    .map(|t| {
                        let cols: Vec<Col> = t
                            .get("columns")
                            .and_then(|c| c.as_array())
                            .map(|cs| cs.iter().filter_map(|c| serde_json::from_value::<Col>(c.clone()).ok()).map(|c| Col { sum: c.sum || c.kind == "money", ..c }).collect())
                            .unwrap_or_default();
                        let rows = t.get("rows").and_then(|r| r.as_array()).cloned().unwrap_or_default();
                        (t.get("title").map(text_of).unwrap_or_default(), cols, rows)
                    })
                    .collect()
            })
            .unwrap_or_default();
        let summary = tables.iter().map(|(t, _, r)| format!("{} {} 条", t, r.len())).collect::<Vec<_>>().join("，");
        s.set_preview_tabs(vm(tables.iter().map(|(t, _, _)| SharedString::from(t.as_str())).collect()));
        let can_post = post && err.is_empty() && !tables.is_empty();
        s.set_preview_message(
            if !err.is_empty() {
                format!("不能过账：{}", err)
            } else if tables.is_empty() {
                "不会写任何分录。".into()
            } else if post {
                format!("过账会写：{}。确认无误后点「确认过账」。", summary)
            } else {
                format!("会写：{}。", summary)
            }
            .into(),
        );
        s.set_preview_confirm(if can_post { "确认过账".into() } else { SharedString::new() });
        with(|v| {
            v.preview_tables = tables;
            v.pending_post = can_post.then(|| (action, params, title));
        });
        preview_tab(0);
    });
}

/// Show table `k` of the preview.
pub(super) fn preview_tab(k: usize) {
    let Some(ui) = ui() else { return };
    let cx = ctx();
    let made = with(|v| {
        let (_, cols, rows_v) = v.preview_tables.get(k).cloned()?;
        let rows: Vec<Row> = rows_v.into_iter().map(|x| build_row(x, &cols, &desc::RowStyle::default(), v, &cx)).collect();
        v.preview.all = rows.into_iter().map(|r| local_row(r, &cols)).collect();
        v.preview.query.clear();
        v.preview.sort_col = -1;
        v.preview.apply();
        let refs: Vec<&Row> = v.preview.all.iter().map(|r| &r.row).collect();
        let tot = totals(&cols, &refs, &cx, "合计");
        let w = v.specs.get("preview").map(|s| s.width).unwrap_or(0.0);
        let mut spec = Spec::new(cols.clone(), vec![true; cols.len()], false);
        spec.measure(&refs, &tot);
        if w > 0.0 {
            spec.layout(w, &Value::Null);
        }
        let m = spec.model.clone();
        v.specs.insert("preview".into(), spec);
        Some((tot, m, v.preview.model.clone()))
    })
    .flatten();
    let s = ps(&ui);
    s.set_preview_tab(k as i32);
    if let Some((tot, cols, rows)) = made {
        s.set_preview_columns(ModelRc::from(cols));
        s.set_preview_rows(ModelRc::from(rows));
        s.set_preview_totals(vm(tot));
    }
}

/// 「确认过账」.
pub(super) fn preview_confirmed() {
    let Some(ui) = ui() else { return };
    let Some(Some((action, params, title))) = with(|v| v.pending_post.take()) else { return };
    ps(&ui).set_preview_busy(true);
    ps(&ui).set_preview_message("正在过账…".into());
    execute(action, params, title);
}
