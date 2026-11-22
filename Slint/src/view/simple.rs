// The simple entry grid (a list page with "entry": "simple"; ui/simplegrid.slint): every cell is an input box, always editable.
// Tab / Shift+Tab right / left, Enter / Shift+Enter down / up; Enter on a typed-in last row adds a row. Lookup columns list
// their options under the cell. A row is written (insert or update through the page's write) when the keyboard leaves it and
// its required cells are filled; a refused row keeps its text, the refused cell turns red and the message shows under the grid.

use super::*;
use crate::{SCell, SCol, SPick, SimpleState};
use serde_json::{json, Map};

const MAX_PICKS: usize = 200;

#[derive(Clone, Default)]
struct GRow {
    /// The row as the server sent it; Null until it is written.
    raw: Value,
    /// One text per page column: what the cell shows, as it was last read or written, and as it was sent.
    vals: Vec<String>,
    saved: Vec<String>,
    sent: Vec<String>,
    saving: bool,
    /// The column the server refused.
    bad: Option<usize>,
}

type Pick = (usize, Rc<Vec<(String, String)>>, Vec<usize>);

#[derive(Default)]
struct Grid {
    cols: Vec<Col>,
    shown: Vec<usize>,
    rows: Vec<GRow>,
    model: Rc<VecModel<SCell>>,
    gen: u64,
    /// The row with the keyboard, the cell with the keyboard.
    cur: Option<usize>,
    focused: Option<usize>,
    /// A cell getting the keyboard back after a pick: its list stays closed.
    suppress: Option<usize>,
    /// The open lookup list: cell, all options, the ones shown, the highlighted one.
    pick: Option<Pick>,
    hi: usize,
    /// A write's answer is being shown: (row, key) merges that row instead of rebuilding the grid.
    merge: Option<(usize, Value)>,
}

thread_local! {
    static G: RefCell<Grid> = RefCell::new(Grid::default());
}

fn g<R>(f: impl FnOnce(&mut Grid) -> R) -> R {
    G.with(|x| f(&mut x.borrow_mut()))
}

fn st(ui: &AppWindow) -> SimpleState<'_> {
    ui.global::<SimpleState>()
}

pub(super) fn init(ui: &AppWindow) {
    let s = st(ui);
    s.on_edited(|i, t| edited(i as usize, t.to_string()));
    s.on_focused(|i, on| focused(i as usize, on));
    s.on_key(|i, k, shift| key(i as usize, &k, shift));
    s.on_pick(|k| choose(k as usize));
}

fn negate(t: &str) -> String {
    t.strip_prefix('-').map(str::to_string).unwrap_or_else(|| format!("-{}", t))
}

/// What a cell shows for the server's row: numbers grouped (blank for 0), `sign: negate` shown the other way round.
fn cell_text(c: &Col, raw: &Value) -> String {
    let t = edit::edit_text(c, raw);
    if !is_numeric(&c.kind) || t.is_empty() {
        return t;
    }
    let n = num::parse(&t);
    if n == 0 { String::new() } else { num::fmt(if c.sign == "negate" { -n } else { n }, crate::dec()) }
}

impl Grid {
    fn n(&self) -> usize {
        self.shown.len().max(1)
    }
    fn editable(&self, j: usize) -> bool {
        !self.cols[j].edit.is_empty()
    }
    /// A row someone typed in (or one the server has).
    fn used(&self, r: usize) -> bool {
        let row = &self.rows[r];
        !row.raw.is_null() || row.vals != row.saved
    }
    fn red(&self, r: usize, j: usize) -> bool {
        let row = &self.rows[r];
        row.bad == Some(j) || (self.cols[j].required && row.vals[j].trim().is_empty() && self.used(r) && self.cur != Some(r))
    }
    fn cell(&self, r: usize, j: usize) -> SCell {
        SCell { text: self.rows[r].vals[j].clone().into(), red: self.red(r, j) }
    }
    /// A new row: `carry` columns from the row above (else their default; a date the work date), the rest blank.
    fn new_row(&self) -> GRow {
        let above = self.rows.last();
        let vals: Vec<String> = self
            .cols
            .iter()
            .enumerate()
            .map(|(j, c)| {
                if !c.carry {
                    return String::new();
                }
                match above.map(|a| a.vals[j].clone()).filter(|x| !x.is_empty()) {
                    Some(x) => x,
                    None if c.default.is_empty() && c.edit == "date" => dates::work_date().format("%Y-%m-%d").to_string(),
                    None => c.default.clone(),
                }
            })
            .collect();
        GRow { saved: vals.clone(), vals, ..Default::default() }
    }
    /// Keep one blank row at the end.
    fn ensure_blank(&mut self) {
        if self.rows.last().is_none_or(|r| !r.raw.is_null() || r.vals != r.saved) {
            let r = self.new_row();
            self.rows.push(r);
        }
    }
    fn fill_model(&self) {
        let cells: Vec<SCell> = (0..self.rows.len()).flat_map(|r| self.shown.iter().map(move |&j| self.cell(r, j))).collect();
        self.model.set_vec(cells);
    }
    /// Refresh the red marks (only the cells that change).
    fn mark(&self) {
        for r in 0..self.rows.len() {
            for (k, &j) in self.shown.iter().enumerate() {
                let i = r * self.n() + k;
                let red = self.red(r, j);
                if let Some(c) = self.model.row_data(i).filter(|c| c.red != red) {
                    self.model.set_row_data(i, SCell { red, ..c });
                }
            }
        }
    }
    fn total(&self) -> (String, f32) {
        let Some(&j) = self.shown.iter().find(|&&j| is_numeric(&self.cols[j].kind) && self.editable(j)) else { return (String::new(), 0.0) };
        let sum: i128 = self.rows.iter().map(|r| num::parse(&r.vals[j].replace(',', ""))).sum();
        let x: f32 = self.shown.iter().take_while(|&&s| s != j).map(|&s| class_w(&self.cols[s])).sum::<f32>() + class_w(&self.cols[j]) - 208.0;
        (num::fmt(sum, crate::dec()), x)
    }
}

fn show_total() {
    let Some(ui) = ui() else { return };
    let (t, x) = g(|g| g.total());
    st(&ui).set_total(t.into());
    st(&ui).set_total_x(x);
}

fn focus(i: usize) {
    let Some(ui) = ui() else { return };
    let s = st(&ui);
    s.set_focus_cell(i as i32);
    s.set_focus_tick(s.get_focus_tick() + 1);
}

fn close_pick() {
    g(|g| g.pick = None);
    if let Some(ui) = ui() {
        st(&ui).set_pick_cell(-1);
    }
}

/// Before a page shows: the row being typed in is written (the old page is still current), then the grid is emptied.
pub(super) fn reset(on: bool) {
    if let Some(r) = g(|g| g.cur.take()) {
        leave(r);
    }
    g(|g| {
        g.gen += 1;
        g.rows.clear();
        g.focused = None;
        g.pick = None;
    });
    if let Some(ui) = ui() {
        let s = st(&ui);
        s.set_on(on);
        s.set_message(SharedString::new());
        s.set_pick_cell(-1);
    }
}

/// The page's rows arrived (list_arrived): rebuild the grid, keeping rows typed but not written yet; or, answering a row's
/// write, take that row's values from the server where nobody typed since.
pub(super) fn loaded() {
    let Some((p, raws, visible)) = with(|v| {
        let p = v.page.clone().filter(|p| p.entry == "simple")?;
        let raws: Vec<Value> = v.local.all.iter().map(|r| (*r.row.raw).clone()).collect();
        Some((p, raws, v.specs.get("page").map(|s| s.visible.clone())))
    })
    .flatten() else { return };
    let again = g(|g| {
        if let Some((r, key)) = g.merge.take() {
            let lno = key.get("lineNo").map(text_of);
            let raw = raws.iter().find(|x| x.get("lineNo").map(text_of) == lno).cloned().unwrap_or(Value::Null);
            let new: Vec<String> = g.cols.iter().map(|c| cell_text(c, &raw)).collect();
            let row = &mut g.rows[r];
            row.raw = raw;
            row.saving = false;
            for (j, x) in new.into_iter().enumerate() {
                if row.vals[j] == row.sent[j] {
                    row.vals[j] = x.clone();
                }
                row.saved[j] = x;
            }
            for (k, &j) in g.shown.iter().enumerate() {
                g.model.set_row_data(r * g.n() + k, g.cell(r, j));
            }
            // Typed again while it was being written: write again once it is left.
            return Some((g.rows[r].vals != g.rows[r].saved && g.cur != Some(r)).then_some(r));
        }
        let keep: Vec<GRow> = g.rows.drain(..).filter(|r| r.raw.is_null() && r.vals != r.saved).collect();
        g.cols = p.columns.clone();
        g.rows = raws
            .into_iter()
            .map(|raw| {
                let vals: Vec<String> = p.columns.iter().map(|c| cell_text(c, &raw)).collect();
                GRow { saved: vals.clone(), vals, raw, ..Default::default() }
            })
            .collect();
        g.rows.extend(keep);
        g.gen += 1;
        g.cur = None;
        g.focused = None;
        g.pick = None;
        None
    });
    match again {
        Some(Some(r)) => save(r),
        Some(None) => {}
        None => columns(visible),
    }
}

/// Lay the grid out with the columns chosen (「列…」): the page's own choice, else all but `additional` ones.
pub(super) fn columns(visible: Option<Vec<bool>>) {
    let Some(ui) = ui() else { return };
    let (cols, width, model) = g(|g| {
        g.shown = (0..g.cols.len()).filter(|&j| visible.as_ref().and_then(|v| v.get(j).copied()).unwrap_or(g.cols[j].importance != "additional")).collect();
        g.ensure_blank();
        let mut x = 0.0;
        let cols: Vec<SCol> = g
            .shown
            .iter()
            .map(|&j| {
                let c = &g.cols[j];
                let w = class_w(c);
                x += w;
                SCol { title: c.title.clone().into(), x: x - w, w, required: c.required, readonly: c.edit.is_empty(), numeric: is_numeric(&c.kind) }
            })
            .collect();
        g.fill_model();
        (cols, x, g.model.clone())
    });
    let s = st(&ui);
    s.set_cols(vm(cols));
    s.set_width(width);
    s.set_focus_cell(-1);
    s.set_cells(ModelRc::from(model));
    s.set_pick_cell(-1);
    show_total();
}

fn edited(i: usize, text: String) {
    let lookup = g(|g| {
        let n = g.n();
        let (r, j) = (i / n, *g.shown.get(i % n)?);
        let row = g.rows.get_mut(r)?;
        row.vals[j] = text.clone();
        if row.bad == Some(j) {
            row.bad = None;
        }
        g.suppress = None;
        g.mark();
        Some(g.cols[j].edit == "lookup")
    });
    if let Some(ui) = ui() {
        st(&ui).set_message(SharedString::new());
    }
    show_total();
    match (lookup, g(|g| g.pick.as_ref().map(|p| p.0))) {
        (Some(true), Some(c)) if c == i => filter(),
        (Some(true), _) => open_pick(i),
        _ => {}
    }
}

fn focused(i: usize, on: bool) {
    if !on {
        g(|g| {
            if g.focused == Some(i) {
                g.focused = None;
            }
        });
        // The keyboard left the grid (not for another cell): the row is left.
        Timer::single_shot(Duration::from_millis(150), || {
            if let Some(r) = g(|g| if g.focused.is_none() { g.cur.take() } else { None }) {
                close_pick();
                leave(r);
                g(|g| g.mark());
            }
        });
        return;
    }
    let (old, open, row) = g(|g| {
        let r = i / g.n();
        let old = g.cur.filter(|c| *c != r);
        g.cur = Some(r);
        g.focused = Some(i);
        let back = g.suppress.take() == Some(i);
        g.mark();
        let j = g.shown.get(i % g.n()).copied();
        let open = !back && j.is_some_and(|j| g.cols[j].edit == "lookup");
        (old, open, g.rows.get(r).map(|x| x.raw.clone()).unwrap_or_default())
    });
    if g(|g| g.pick.as_ref().is_some_and(|p| p.0 != i)) {
        close_pick();
    }
    if let Some(r) = old {
        leave(r);
    }
    if open {
        open_pick(i);
    }
    // The row actions (删除行, 核销分录, …) act on this row when the server has it.
    let lno = row.get("lineNo").map(text_of);
    let sel = with(|v| (0..v.local.view.len()).find(|k| lno.is_some() && v.local.row(*k).and_then(|x| x.raw.get("lineNo").map(text_of)) == lno)).flatten();
    if let Some(ui) = ui() {
        let s = ps(&ui);
        s.set_selected(sel.map(|k| k as i32).unwrap_or(-1));
        rows_changed(&s);
    }
}

fn key(i: usize, k: &str, shift: bool) -> bool {
    // The open list first: arrows move, Esc closes, Enter / Tab pick (Tab then goes on).
    let listing = g(|g| g.pick.as_ref().filter(|p| p.0 == i && !p.2.is_empty()).map(|p| p.2.len()));
    if let Some(len) = listing {
        match k {
            "down" | "up" => {
                let hi = g(|g| {
                    g.hi = if k == "down" { (g.hi + 1) % len } else { (g.hi + len - 1) % len };
                    g.hi
                });
                if let Some(ui) = ui() {
                    st(&ui).set_pick_hi(hi as i32);
                }
                return true;
            }
            "esc" => {
                close_pick();
                return true;
            }
            "enter" | "tab" => {
                let typed = g(|g| g.model.row_data(i).is_some_and(|c| !c.text.trim().is_empty()));
                if typed {
                    let hi = g(|g| g.hi);
                    choose(hi);
                    if k == "enter" {
                        return true;
                    }
                }
            }
            _ => {}
        }
    }
    let target = g(|g| {
        let (n, rows) = (g.n(), g.rows.len());
        let (r, c) = (i / n, i % n);
        let ok = |x: usize| !g.cols[g.shown[x % n]].edit.is_empty();
        match k {
            "tab" if shift => (0..i).rev().find(|&x| ok(x)).map(|x| (x, false)),
            "tab" => (i + 1..rows * n).find(|&x| ok(x)).map(|x| (x, false)),
            "enter" if shift => r.checked_sub(1).map(|r| (r * n + c, false)),
            "enter" if r + 1 < rows => Some(((r + 1) * n + c, false)),
            // Enter on the last row: a new row when something was typed in this one.
            "enter" if g.used(r) => (0..n).find(|&x| ok(x)).map(|x| (rows * n + x, true)),
            _ => None,
        }
    });
    match target {
        Some((x, add)) => {
            if add {
                g(|g| {
                    let row = g.new_row();
                    g.rows.push(row);
                    let r = g.rows.len() - 1;
                    for &j in &g.shown {
                        g.model.push(g.cell(r, j));
                    }
                });
            }
            if add {
                // The new row's cells exist once the grid has been laid out again.
                Timer::single_shot(Duration::from_millis(30), move || focus(x));
            } else {
                focus(x);
            }
            true
        }
        None => matches!(k, "tab" | "enter"),
    }
}

// ---------- the lookup list ----------

fn open_pick(i: usize) {
    let Some((path, l)) = with(|v| {
        g(|g| {
            let (r, j) = (i / g.n(), *g.shown.get(i % g.n())?);
            let l = g.cols[j].lookup.clone()?;
            // The row as the lookup's params read it: the server's values, then what is typed (choices as their values).
            let mut row = g.rows[r].raw.as_object().cloned().unwrap_or_default();
            for (c, t) in g.cols.iter().zip(&g.rows[r].vals) {
                let val = c.options.iter().find(|o| o.label == *t).map(|o| o.value.clone()).unwrap_or_else(|| t.clone());
                row.insert(c.key.clone(), Value::String(val));
            }
            Some((edit::lookup_path(v, &l, &Value::Object(row)), l))
        })
    })
    .flatten() else { return };
    edit::with_lookup(path, l, move |opts| {
        if g(|g| g.focused == Some(i)) {
            g(|g| g.pick = Some((i, opts, Vec::new())));
            filter();
        }
    });
}

/// Narrow the open list to what the cell holds: the code or any part of the name, case-insensitive.
fn filter() {
    let Some(ui) = ui() else { return };
    let Some((i, picks, n, q)) = g(|g| {
        let (i, opts) = g.pick.as_ref().map(|p| (p.0, p.1.clone()))?;
        let q = g.model.row_data(i).map(|c| c.text.trim().to_lowercase()).unwrap_or_default();
        let idx: Vec<usize> = (0..opts.len()).filter(|&k| q.is_empty() || opts[k].0.to_lowercase().contains(&q) || opts[k].1.to_lowercase().contains(&q)).collect();
        let picks: Vec<SPick> = idx.iter().take(MAX_PICKS).map(|&k| SPick { value: opts[k].0.clone().into(), label: opts[k].1.clone().into() }).collect();
        let n = idx.len();
        g.pick = Some((i, opts, idx.into_iter().take(MAX_PICKS).collect()));
        g.hi = 0;
        Some((i, picks, n, q))
    }) else { return };
    let s = st(&ui);
    s.set_picks(vm(picks));
    s.set_pick_hi(0);
    s.set_pick_count(format!("{} 项{}", n, if q.is_empty() { "" } else { "匹配" }).into());
    s.set_pick_cell(i as i32);
}

/// A pick (Enter / Tab / a click): the option's value in the cell, its label where the lookup says (`labelTo`).
fn choose(k: usize) {
    let Some(i) = g(|g| {
        let (i, opts, idx) = g.pick.take()?;
        let (value, label) = opts.get(*idx.get(k)?)?.clone();
        let n = g.n();
        let r = i / n;
        let j = g.shown[i % n];
        let to = g.cols[j].lookup.as_ref().map(|l| l.label_to.clone()).unwrap_or_default();
        let row = &mut g.rows[r];
        row.vals[j] = value;
        row.bad = None;
        if let Some(t) = g.cols.iter().position(|c| !to.is_empty() && c.key == to) {
            g.rows[r].vals[t] = label;
        }
        for (x, &s) in g.shown.iter().enumerate() {
            g.model.set_row_data(r * n + x, g.cell(r, s));
        }
        g.suppress = Some(i);
        Some(i)
    }) else { return };
    if let Some(ui) = ui() {
        st(&ui).set_pick_cell(-1);
    }
    focus(i);
}

// ---------- writing a row ----------

/// The row was left: write it when something changed and its required cells are filled.
fn leave(r: usize) {
    let go = g(|g| {
        let Some(row) = g.rows.get(r) else { return false };
        !row.saving && g.used(r) && row.vals != row.saved && g.cols.iter().zip(&row.vals).all(|(c, t)| !c.required || !t.trim().is_empty())
    });
    if go {
        save(r);
    }
}

fn save(r: usize) {
    // Insert: every typed value; update: the changed ones. A value that cannot be read stays red with its message.
    let job = with(|v| {
        let p = v.page.clone()?;
        let w = edit::write_of(&p, "page")?;
        let params = edit::params_of(v, &w.params, &v.record);
        g(|g| {
            let row = g.rows.get(r)?.clone();
            let insert = row.raw.is_null();
            let mut values = Map::new();
            for (j, c) in g.cols.iter().enumerate() {
                let t = &row.vals[j];
                if c.edit.is_empty() || (insert && t.trim().is_empty()) || (!insert && *t == row.saved[j]) {
                    continue;
                }
                // A lookup sends what the cell holds (a picked code, or free text the server reads as a code or a name).
                match edit::normalize(c, t, &[]) {
                    Ok(x) => {
                        let x = if c.sign == "negate" && !x.is_empty() { negate(&x) } else { x };
                        values.insert(c.key.clone(), Value::String(x));
                    }
                    Err(e) => return Some(Err((j, e))),
                }
            }
            let body = json!({ "op": if insert { "insert" } else { "update" }, "key": if insert { Value::Null } else { edit::key_of(&w, &row.raw) }, "values": values, "params": params });
            let row = &mut g.rows[r];
            row.saving = true;
            row.sent = row.vals.clone();
            Some(Ok((w.name.clone(), body, g.gen)))
        })
    })
    .flatten();
    let (name, body, gen) = match job {
        None => return,
        Some(Err((j, e))) => return refused(r, j, &e),
        Some(Ok(x)) => x,
    };
    let base = crate::api();
    let path = format!("/api/ui/write/{}", http::enc(&name));
    crate::busy(1);
    edit::bg(move || http::post_json(&base, &path, &body), move |res| {
        crate::busy(-1);
        let same = g(|g| g.gen == gen);
        match res {
            Ok(reply) => {
                if same {
                    g(|g| g.merge = Some((r, reply.json.get("key").cloned().unwrap_or(Value::Null))));
                }
                edit::show_written("page", reply);
                g(|g| g.merge = None);
                crate::status(format!("已保存第 {} 行", r + 1), false);
            }
            Err(e) if same => {
                let j = g(|g| {
                    g.rows[r].saving = false;
                    g.cols.iter().position(|c| c.key == e.field).filter(|j| g.shown.contains(j)).or(g.shown.iter().copied().find(|&j| g.editable(j))).unwrap_or(0)
                });
                refused(r, j, &e.error);
            }
            Err(e) => crate::status(e.error, true),
        }
    });
}

fn refused(r: usize, j: usize, msg: &str) {
    let text = format!("第 {} 行没有保存：{}", r + 1, msg);
    g(|g| {
        g.rows[r].bad = Some(j);
        g.mark();
    });
    if let Some(ui) = ui() {
        st(&ui).set_message(text.clone().into());
    }
    crate::status(text, true);
}
