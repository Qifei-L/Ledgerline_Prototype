// Table data behind DataTable: a lazily paged server model and an in-memory sortable model.

use std::cell::{Cell, RefCell};
use std::collections::{HashMap, HashSet};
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
}

pub fn to_table_row(r: &Row) -> TableRow {
    TableRow {
        cells: ModelRc::new(VecModel::from(r.cells.clone())),
        loaded: true,
        bold: r.bold,
        muted: r.muted,
        indent: r.indent,
    }
}

fn placeholder() -> TableRow {
    TableRow { cells: ModelRc::default(), loaded: false, bold: false, muted: true, indent: 0 }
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
        if let Some(r) = self.pages.borrow().get(&p).and_then(|v| v.get(row % self.page_size)) {
            return Some(to_table_row(r));
        }
        if !self.pending.borrow().contains(&p) {
            self.want(p);
        }
        Some(placeholder())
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
    pub query: String,
}

impl LocalTable {
    pub fn new() -> Self {
        LocalTable { all: Vec::new(), view: Vec::new(), model: Rc::new(VecModel::default()), sort_col: -1, asc: true, query: String::new() }
    }

    pub fn apply(&mut self) {
        let q = self.query.trim().to_lowercase();
        let mut view: Vec<usize> = (0..self.all.len()).filter(|i| q.is_empty() || self.all[*i].search.contains(&q)).collect();
        if self.sort_col >= 0 {
            let c = self.sort_col as usize;
            let all = &self.all;
            view.sort_by(|a, b| {
                let o = match (all[*a].keys.get(c), all[*b].keys.get(c)) {
                    (Some(Key::Num(x)), Some(Key::Num(y))) => x.cmp(y),
                    (Some(Key::Text(x)), Some(Key::Text(y))) => x.cmp(y),
                    _ => std::cmp::Ordering::Equal,
                };
                if self.asc { o } else { o.reverse() }
            });
        }
        self.model.set_vec(view.iter().map(|i| to_table_row(&self.all[*i].row)).collect::<Vec<_>>());
        self.view = view;
    }

    pub fn row(&self, i: usize) -> Option<&Row> {
        self.view.get(i).and_then(|k| self.all.get(*k)).map(|r| &r.row)
    }

    /// Header click: same column flips direction, a new column sorts ascending.
    pub fn toggle_sort(&mut self, col: i32) {
        if self.sort_col == col {
            self.asc = !self.asc;
        } else {
            self.sort_col = col;
            self.asc = true;
        }
        self.apply();
    }
}
