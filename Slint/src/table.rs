// Table data behind DataTable: a lazily paged server model and an in-memory sortable model.

use std::cell::{Cell, RefCell};
use std::collections::{BTreeSet, HashMap, HashSet};
use std::rc::{Rc, Weak};
use std::time::Duration;

use slint::{Model, ModelNotify, ModelRc, ModelTracker, SharedString, Timer, VecModel};

use crate::TableRow;

/// One row as the table shows it.
#[derive(Clone, Default)]
pub struct Row {
    pub cells: Vec<SharedString>,
    pub bold: bool,
    pub muted: bool,
    pub indent: i32,
    /// Per cell: may it be a link (empty = every cell of a link column).
    pub links: Vec<bool>,
    /// The row as the API sent it (for link targets built from row fields).
    pub raw: std::sync::Arc<serde_json::Value>,
}

pub fn to_table_row(r: &Row, selected: bool) -> TableRow {
    TableRow {
        cells: ModelRc::new(VecModel::from(r.cells.clone())),
        loaded: true,
        bold: r.bold,
        muted: r.muted,
        indent: r.indent,
        selected,
        toggle: 0,
        links: if r.links.is_empty() { ModelRc::default() } else { ModelRc::new(VecModel::from(r.links.clone())) },
    }
}

fn placeholder(selected: bool) -> TableRow {
    TableRow { cells: ModelRc::default(), loaded: false, bold: false, muted: true, indent: 0, selected, toggle: 0, links: ModelRc::default() }
}

// ---------- selection (row indexes in the current view) ----------

#[derive(Default)]
pub struct Selection {
    pub set: BTreeSet<usize>,
    pub anchor: usize,
}

impl Selection {
    /// Click on row `i` (Ctrl toggles, Shift extends from the anchor). Returns the rows whose state changed.
    pub fn click(&mut self, i: usize, ctrl: bool, shift: bool) -> Vec<usize> {
        let old = self.set.clone();
        if shift {
            let (a, b) = (self.anchor.min(i), self.anchor.max(i));
            if !ctrl {
                self.set.clear();
            }
            self.set.extend(a..=b);
        } else if ctrl {
            if !self.set.remove(&i) {
                self.set.insert(i);
            }
            self.anchor = i;
        } else {
            self.set.clear();
            self.set.insert(i);
            self.anchor = i;
        }
        old.symmetric_difference(&self.set).copied().collect()
    }

    pub fn all(&mut self, n: usize) -> Vec<usize> {
        let old = std::mem::take(&mut self.set);
        self.set = (0..n).collect();
        self.set.difference(&old).copied().collect()
    }
}

// ---------- server-paged ----------

/// Asks for one page in the background; the page comes back through `PagedModel::arrived`.
pub type Fetch = Box<dyn Fn(u64, usize)>;

/// Row count comes from the server's total; pages are fetched when rows become visible.
pub struct PagedModel {
    pub page_size: usize,
    total: Cell<usize>,
    gen: Cell<u64>,
    pages: RefCell<HashMap<usize, Vec<Row>>>,
    pending: RefCell<HashSet<usize>>,
    wanted: RefCell<Vec<usize>>,
    timer_set: Cell<bool>,
    fetch: RefCell<Option<Fetch>>,
    me: RefCell<Weak<PagedModel>>,
    pub sel: RefCell<Selection>,
    notify: ModelNotify,
}

const MAX_PAGES: usize = 40;
const PER_TICK: usize = 3;

impl PagedModel {
    pub fn new(page_size: usize) -> Rc<Self> {
        let m = Rc::new(PagedModel {
            page_size,
            total: Cell::new(0),
            gen: Cell::new(0),
            pages: RefCell::new(HashMap::new()),
            pending: RefCell::new(HashSet::new()),
            wanted: RefCell::new(Vec::new()),
            timer_set: Cell::new(false),
            fetch: RefCell::new(None),
            me: RefCell::new(Weak::new()),
            sel: RefCell::new(Selection::default()),
            notify: ModelNotify::default(),
        });
        *m.me.borrow_mut() = Rc::downgrade(&m);
        m
    }

    pub fn set_fetch(&self, f: Fetch) {
        *self.fetch.borrow_mut() = Some(f);
    }

    /// Drop everything and fetch the first page under a new generation (filters or sort changed).
    pub fn reload(&self) -> u64 {
        let g = self.gen.get() + 1;
        self.gen.set(g);
        self.pages.borrow_mut().clear();
        self.pending.borrow_mut().clear();
        self.wanted.borrow_mut().clear();
        *self.sel.borrow_mut() = Selection::default();
        self.total.set(0);
        self.notify.reset();
        self.pending.borrow_mut().insert(0);
        if let Some(f) = self.fetch.borrow().as_ref() {
            f(g, 0);
        }
        g
    }

    /// A page came back. Returns false when it belongs to an older generation.
    pub fn arrived(&self, gen: u64, page: usize, total: usize, rows: Vec<Row>) -> bool {
        if gen != self.gen.get() {
            return false;
        }
        self.pending.borrow_mut().remove(&page);
        let n = rows.len();
        {
            let mut pages = self.pages.borrow_mut();
            if pages.len() >= MAX_PAGES {
                // Keep the pages nearest to the one just loaded.
                let far = pages.keys().copied().max_by_key(|p| p.abs_diff(page));
                if let Some(far) = far {
                    pages.remove(&far);
                }
            }
            pages.insert(page, rows);
        }
        if self.total.get() != total {
            self.total.set(total);
            self.notify.reset();
        } else {
            let start = page * self.page_size;
            for r in start..(start + n).min(total) {
                self.notify.row_changed(r);
            }
        }
        true
    }

    pub fn failed(&self, gen: u64, page: usize) {
        if gen == self.gen.get() {
            self.pending.borrow_mut().remove(&page);
        }
    }

    pub fn select(&self, i: usize, ctrl: bool, shift: bool) {
        let changed = self.sel.borrow_mut().click(i, ctrl, shift);
        for r in changed {
            self.notify.row_changed(r);
        }
    }

    pub fn select_all(&self) {
        let changed = self.sel.borrow_mut().all(self.total.get());
        for r in changed {
            self.notify.row_changed(r);
        }
    }

    /// Rows already loaded (for auto-fit).
    pub fn loaded_rows(&self) -> Vec<Row> {
        self.pages.borrow().values().flat_map(|v| v.iter().cloned()).collect()
    }

    pub fn row(&self, i: usize) -> Option<Row> {
        let p = i / self.page_size;
        self.pages.borrow().get(&p).and_then(|v| v.get(i % self.page_size).cloned())
    }

    fn want(&self, page: usize) {
        {
            let mut w = self.wanted.borrow_mut();
            if w.last() != Some(&page) {
                w.retain(|p| *p != page);
                w.push(page);
            }
        }
        if self.timer_set.get() {
            return;
        }
        self.timer_set.set(true);
        let me = self.me.borrow().clone();
        // Batch the requests of one scroll burst; fetch only the most recent pages.
        Timer::single_shot(Duration::from_millis(30), move || {
            if let Some(m) = me.upgrade() {
                m.flush();
            }
        });
    }

    fn flush(&self) {
        self.timer_set.set(false);
        let wanted: Vec<usize> = std::mem::take(&mut *self.wanted.borrow_mut());
        let keep = wanted.len().saturating_sub(PER_TICK);
        let (dropped, fetch_now) = wanted.split_at(keep);
        let g = self.gen.get();
        for &p in fetch_now {
            if self.pages.borrow().contains_key(&p) || !self.pending.borrow_mut().insert(p) {
                continue;
            }
            if let Some(f) = self.fetch.borrow().as_ref() {
                f(g, p);
            }
        }
        // Pages skipped during a fast scroll: re-announce their rows so visible ones ask again.
        let total = self.total.get();
        for &p in dropped {
            let start = p * self.page_size;
            for r in start..(start + self.page_size).min(total) {
                self.notify.row_changed(r);
            }
        }
    }
}

impl Model for PagedModel {
    type Data = TableRow;

    fn row_count(&self) -> usize {
        self.total.get()
    }

    fn row_data(&self, row: usize) -> Option<TableRow> {
        if row >= self.total.get() {
            return None;
        }
        let p = row / self.page_size;
        let selected = self.sel.borrow().set.contains(&row);
        if let Some(r) = self.pages.borrow().get(&p).and_then(|v| v.get(row % self.page_size)) {
            return Some(to_table_row(r, selected));
        }
        if !self.pending.borrow().contains(&p) {
            self.want(p);
        }
        Some(placeholder(selected))
    }

    fn model_tracker(&self) -> &dyn ModelTracker {
        &self.notify
    }
}

// ---------- in-memory ----------

#[derive(Clone)]
pub enum Key {
    Text(String),
    Num(i128),
}

pub struct LocalRow {
    pub row: Row,
    pub keys: Vec<Key>,
    pub search: String,
}

/// Small lists (chart of accounts, trial balance): filter and sort on the client.
pub struct LocalTable {
    pub all: Vec<LocalRow>,
    pub view: Vec<usize>,
    /// The rows the search lets through (before folding): what the count and totals are about.
    pub matched: Vec<usize>,
    /// A tree list: headings fold their deeper-indented rows, while the list is neither searched nor sorted.
    pub tree: bool,
    /// Folded headings (indexes into `all`).
    pub collapsed: HashSet<usize>,
    pub model: Rc<VecModel<TableRow>>,
    pub sort_col: i32,
    pub asc: bool,
    pub sort2: Option<(i32, bool)>,
    pub query: String,
    pub sel: Selection,
}

impl LocalTable {
    pub fn new() -> Self {
        LocalTable { all: Vec::new(), view: Vec::new(), matched: Vec::new(), tree: false, collapsed: HashSet::new(), model: Rc::new(VecModel::default()), sort_col: -1, asc: true, sort2: None, query: String::new(), sel: Selection::default() }
    }

    /// Whether the tree shows now: a searched or sorted list is flat (a row's parent may be filtered or sorted away).
    pub fn tree_on(&self) -> bool {
        self.tree && self.sort_col < 0 && self.query.trim().is_empty()
    }

    /// A heading that has rows to fold: bold, and the next row is indented deeper.
    fn has_children(&self, k: usize) -> bool {
        let r = &self.all[k].row;
        r.bold && self.all.get(k + 1).map(|n| n.row.indent > r.indent).unwrap_or(false)
    }

    /// 1 = tree leaf (keeps the toggle's room so siblings line up), 2 = unfolded heading, 3 = folded; 0 = flat list.
    fn toggle_of(&self, k: usize) -> i32 {
        if !self.tree_on() {
            0
        } else if !self.has_children(k) {
            1
        } else if self.collapsed.contains(&k) {
            3
        } else {
            2
        }
    }

    fn table_row(&self, k: usize, selected: bool) -> TableRow {
        TableRow { toggle: self.toggle_of(k), ..to_table_row(&self.all[k].row, selected) }
    }

    /// Fold or unfold the heading at view row `i`.
    pub fn toggle(&mut self, i: usize) {
        let Some(&k) = self.view.get(i) else { return };
        if self.tree_on() && self.has_children(k) {
            if !self.collapsed.remove(&k) {
                self.collapsed.insert(k);
            }
            self.apply();
        }
    }

    /// Fold every heading (or none); also back to the tree order when the list was sorted.
    pub fn fold_all(&mut self, fold: bool) {
        self.sort_col = -1;
        self.sort2 = None;
        self.collapsed = if fold { (0..self.all.len()).filter(|k| self.has_children(*k)).collect() } else { HashSet::new() };
        self.apply();
    }

    pub fn apply(&mut self) {
        let q = self.query.trim().to_lowercase();
        let mut view: Vec<usize> = (0..self.all.len()).filter(|i| q.is_empty() || self.all[*i].search.contains(&q)).collect();
        self.matched = view.clone();
        if self.tree_on() && !self.collapsed.is_empty() {
            // Skip the rows under a folded heading: everything after it until a row indented no deeper than it.
            let mut fold: Option<i32> = None;
            view.retain(|k| {
                let indent = self.all[*k].row.indent;
                match fold {
                    Some(d) if indent > d => return false,
                    _ => fold = None,
                }
                if self.collapsed.contains(k) && self.has_children(*k) {
                    fold = Some(indent);
                }
                true
            });
        }
        if self.sort_col >= 0 {
            let all = &self.all;
            let cmp = |a: usize, b: usize, c: i32| match (all[a].keys.get(c as usize), all[b].keys.get(c as usize)) {
                (Some(Key::Num(x)), Some(Key::Num(y))) => x.cmp(y),
                (Some(Key::Text(x)), Some(Key::Text(y))) => x.cmp(y),
                _ => std::cmp::Ordering::Equal,
            };
            let (c1, a1, second) = (self.sort_col, self.asc, self.sort2);
            view.sort_by(|a, b| {
                let o = cmp(*a, *b, c1);
                let o = if a1 { o } else { o.reverse() };
                o.then_with(|| match second {
                    Some((c2, a2)) => {
                        let o2 = cmp(*a, *b, c2);
                        if a2 { o2 } else { o2.reverse() }
                    }
                    None => std::cmp::Ordering::Equal,
                })
            });
        }
        self.sel = Selection::default();
        let rows: Vec<TableRow> = view.iter().map(|i| self.table_row(*i, false)).collect();
        if rows.len() == self.model.row_count() {
            // Same number of rows (an edit, a re-sort): update them in place, so the table keeps its row items instead
            // of building every row and cell again.
            for (i, r) in rows.into_iter().enumerate() {
                self.model.set_row_data(i, r);
            }
        } else {
            self.model.set_vec(rows);
        }
        self.view = view;
    }

    pub fn row(&self, i: usize) -> Option<&Row> {
        self.view.get(i).and_then(|k| self.all.get(*k)).map(|r| &r.row)
    }

    /// Header click: same column flips direction, a new column sorts ascending; Shift adds a secondary sort.
    pub fn toggle_sort(&mut self, col: i32, add: bool) {
        if add && self.sort_col >= 0 && col != self.sort_col {
            self.sort2 = match self.sort2 {
                Some((c, a)) if c == col => Some((c, !a)),
                _ => Some((col, true)),
            };
        } else if self.sort_col == col {
            self.asc = !self.asc;
        } else {
            self.sort_col = col;
            self.asc = true;
            self.sort2 = None;
        }
        self.apply();
    }

    pub fn select(&mut self, i: usize, ctrl: bool, shift: bool) {
        let changed = self.sel.click(i, ctrl, shift);
        self.refresh_rows(changed);
    }

    pub fn select_all(&mut self) {
        let changed = self.sel.all(self.view.len());
        self.refresh_rows(changed);
    }

    fn refresh_rows(&self, rows: Vec<usize>) {
        for r in rows {
            if let Some(k) = self.view.get(r) {
                self.model.set_row_data(r, self.table_row(*k, self.sel.set.contains(&r)));
            }
        }
    }
}
