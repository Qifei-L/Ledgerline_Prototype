// Table data behind DataTable: a lazily paged server model and an in-memory sortable model.

use std::cell::{Cell, RefCell};
use std::collections::{BTreeSet, HashMap, HashSet};
use std::rc::{Rc, Weak};
use std::time::Duration;

use slint::{Model, ModelNotify, ModelRc, ModelTracker, SharedString, Timer, VecModel};

use crate::TableRow;

/// One row as the table shows it, plus a key the page needs to act on it (item no., doc no., account code).
#[derive(Clone, Default)]
pub struct Row {
    pub cells: Vec<SharedString>,
    pub key: String,
    pub aux: String,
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
        links: if r.links.is_empty() { ModelRc::default() } else { ModelRc::new(VecModel::from(r.links.clone())) },
    }
}

fn placeholder(selected: bool) -> TableRow {
    TableRow { cells: ModelRc::default(), loaded: false, bold: false, muted: true, indent: 0, selected, links: ModelRc::default() }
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
    pub model: Rc<VecModel<TableRow>>,
    pub sort_col: i32,
    pub asc: bool,
    pub sort2: Option<(i32, bool)>,
    pub query: String,
    pub sel: Selection,
}

impl LocalTable {
    pub fn new() -> Self {
        LocalTable { all: Vec::new(), view: Vec::new(), model: Rc::new(VecModel::default()), sort_col: -1, asc: true, sort2: None, query: String::new(), sel: Selection::default() }
    }

    pub fn apply(&mut self) {
        let q = self.query.trim().to_lowercase();
        let mut view: Vec<usize> = (0..self.all.len()).filter(|i| q.is_empty() || self.all[*i].search.contains(&q)).collect();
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
        self.model.set_vec(view.iter().map(|i| to_table_row(&self.all[*i].row, false)).collect::<Vec<_>>());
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
                self.model.set_row_data(r, to_table_row(&self.all[*k].row, self.sel.set.contains(&r)));
            }
        }
    }
}
