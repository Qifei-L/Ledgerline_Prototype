// Page descriptions from the server (GET /api/ui/pages/{id}): what a page shows, never how a page type draws it.
// Cached in memory and on disk by version; the menu (GET /api/ui/nav) carries the current version of every page,
// so an unchanged page opens without asking the server for its description again.

use std::collections::{BTreeMap, HashMap};
use std::path::PathBuf;
use std::rc::Rc;

use serde::Deserialize;
use serde_json::Value;

#[derive(Deserialize, Default, Clone)]
#[serde(default, rename_all = "camelCase")]
pub struct Page {
    pub id: String,
    pub version: String,
    #[serde(rename = "type")]
    pub kind: String,
    pub path: String,
    pub module: String,
    pub parent: String,
    pub title: String,
    pub bc_name: String,
    pub description: String,
    pub source: Source,
    pub filters: Vec<Filter>,
    pub columns: Vec<Col>,
    pub row_style: RowStyle,
    pub open: Option<Link>,
    pub header: Header,
    pub tabs: Vec<Tab>,
    pub lines: Option<Lines>,
    pub factboxes: Vec<FactBox>,
    pub actions: Vec<Action>,
    pub empty: String,
    pub totals_label: Option<TotalsLabel>,
    /// A page laid out like BC but not fed yet: no data request, empty values, 「示例页，暂无数据」.
    pub skeleton: bool,
    /// Journal: read-only totals under the lines (e.g. 余额, 总余额).
    pub footer: Vec<Col>,
    /// Report: a BC processing job (request page only): filters, no table, it posts when run.
    pub processing: bool,
    /// Matrix: rows × periods; the period columns follow the `from` and `periodType` filters.
    pub matrix: Option<Matrix>,
    /// Report: how the rows are laid out; absent = one table.
    pub layout: Option<Layout>,
    /// Report: layouts the user can switch between (「排版 ▾」); one without `layout` is the plain table.
    pub layouts: Vec<LayoutChoice>,
    /// Key of the layout shown until the user picks one (else the first).
    pub default_layout: String,
    /// A page the desktop writes to (docs/ui-skeleton.md §7): columns / fields with `edit` become editable.
    pub editable: bool,
    /// Where edits go: POST /api/ui/write/{name} with the row's (or record's) key fields and the params.
    pub write: Option<Write>,
    /// Cues (BC role center): groups of number tiles.
    pub groups: Vec<CueGroup>,
    /// Tabs of tables (docs/ui-skeleton.md §1.8): one table per tab, each from its own data source; the page's own
    /// source only gives the record (e.g. the header line). The table shows the chosen tab.
    pub tab_tables: Option<TabTables>,
    /// "simple": the rows are entered in the simple grid (every cell an input box, a row saved when it is left).
    pub entry: String,
}

#[derive(Deserialize, Default, Clone)]
#[serde(default, rename_all = "camelCase")]
pub struct TabTables {
    /// Leave out the tabs whose source answers no rows.
    pub hide_empty: bool,
    /// Key of the tab shown first (else the first one shown).
    pub default: String,
    pub tabs: Vec<TabTable>,
}

/// One tab: its source (params are templates filled from the filters and page parameters), columns and row link.
#[derive(Deserialize, Default, Clone)]
#[serde(default, rename_all = "camelCase")]
pub struct TabTable {
    pub key: String,
    pub title: String,
    pub source: Source,
    pub columns: Vec<Col>,
    pub open: Option<Link>,
    pub empty: String,
}

#[derive(Deserialize, Default, Clone)]
#[serde(default, rename_all = "camelCase")]
pub struct CueGroup {
    pub title: String,
    pub tiles: Vec<Cue>,
}

/// One tile: a number read from `source` (params are templates, e.g. `{@user}`), its title below, a click opens `open`.
#[derive(Deserialize, Default, Clone)]
#[serde(default, rename_all = "camelCase")]
pub struct Cue {
    pub title: String,
    pub source: Source,
    /// "total" (default): how many rows the source answers; else the sum of that row field.
    pub count: String,
    pub open: Option<Link>,
    pub hint: String,
    /// On the home role center: this tile's number also shows beside the 「角色中心」 entry (when it is not 0).
    pub badge: bool,
}

/// A write data source: `key` fields identify the row / record; `params` are templates (filters, record, page parameters).
#[derive(Deserialize, Default, Clone)]
#[serde(default, rename_all = "camelCase")]
pub struct Write {
    pub name: String,
    pub key: Vec<String>,
    pub params: BTreeMap<String, String>,
}

#[derive(Deserialize, Default, Clone)]
#[serde(default, rename_all = "camelCase")]
pub struct LayoutChoice {
    pub key: String,
    pub title: String,
    pub layout: Option<Layout>,
}

/// A report laid out in two tables side by side (BC / IAS 1 "account form": assets left, equity and liabilities right).
#[derive(Deserialize, Default, Clone)]
#[serde(default, rename_all = "camelCase")]
pub struct Layout {
    /// "sideBySide" (the only kind so far).
    pub kind: String,
    /// The row field the other settings name rows by (e.g. rowNo).
    pub key: String,
    /// Rows before the first row whose key is this go left; from it on, right.
    pub split_at: String,
    pub left_title: String,
    pub right_title: String,
    /// [left row, right row]: taken out of their sides and shown on one line under both, so the grand totals line up.
    pub pin_bottom: Vec<String>,
    /// Rows taken out of the sides and shown full width under them (e.g. a check row).
    pub below: Vec<String>,
}

#[derive(Deserialize, Default, Clone)]
#[serde(default, rename_all = "camelCase")]
pub struct Matrix {
    /// How many period columns.
    pub periods: usize,
    /// Kind of every period column (e.g. money).
    pub kind: String,
    pub hint: String,
}

#[derive(Deserialize, Default, Clone)]
#[serde(default, rename_all = "camelCase")]
pub struct Source {
    pub name: String,
    pub params: BTreeMap<String, String>,
    /// "server": the server filters, sorts and pages; "client": all rows come at once.
    pub paging: String,
    pub page_size: usize,
}

#[derive(Deserialize, Default, Clone)]
#[serde(default, rename_all = "camelCase")]
pub struct Filter {
    pub key: String,
    /// period (from/to) | date | text | search | toggle | choice (fixed options) | lookup (one record of a data source)
    pub kind: String,
    pub title: String,
    pub default: String,
    pub placeholder: String,
    pub width: f32,
    pub options: Vec<FilterOption>,
    pub lookup: Option<LookupSource>,
}

#[derive(Deserialize, Default, Clone)]
#[serde(default, rename_all = "camelCase")]
pub struct FilterOption {
    pub value: String,
    pub label: String,
}

/// Where a lookup filter's options come from: rows of /api/ui/data/{source}, value and label read from two fields.
#[derive(Deserialize, Default, Clone)]
#[serde(default, rename_all = "camelCase")]
pub struct LookupSource {
    pub source: String,
    pub value: String,
    pub label: String,
    /// Templates filled from the row being edited (e.g. {"type": "{accountType}"}); filters ignore them.
    pub params: BTreeMap<String, String>,
    /// Simple grid: a pick also shows the option's label in this column of the row (e.g. the account name).
    pub label_to: String,
}

#[derive(Deserialize, Default, Clone)]
#[serde(default, rename_all = "camelCase")]
pub struct Col {
    pub key: String,
    pub title: String,
    pub title_from: String,
    /// text | code | status | money | amount (own currency) | qty | unit | rate | int | date
    pub kind: String,
    /// xs | s | m | l | xl
    pub width: String,
    /// promoted | standard | additional (hidden until chosen)
    pub importance: String,
    pub sum: bool,
    /// "negate": show the opposite sign (e.g. a vendor balance positive = we owe them).
    pub sign: String,
    /// Row field holding the currency code of an `amount` column (blank = local currency).
    pub currency: String,
    pub decimals: Option<u32>,
    pub hint: String,
    pub link: Option<Link>,
    pub link_if: String,
    pub blank_zero: bool,
    pub blank_text: String,
    /// true (client sort by this key) or the server's sort key; absent = not sortable.
    pub sort: Value,
    /// Hidden by default when no row has a value.
    pub hide_if_empty: bool,
    pub strong: bool,
    /// Editable on an editable page: text | code | number | date | choice (with `options`) | lookup (with `lookup`).
    pub edit: String,
    pub options: Vec<FilterOption>,
    pub lookup: Option<LookupSource>,
    /// Simple grid: must be filled before the row is saved (marked * and red when missing).
    pub required: bool,
    /// Simple grid: a new row starts with the row above's value, else `default`.
    pub carry: bool,
    pub default: String,
}

#[derive(Deserialize, Default, Clone)]
#[serde(default, rename_all = "camelCase")]
pub struct Link {
    /// Page id; may be a template like "{docPage}".
    pub page: String,
    pub params: BTreeMap<String, String>,
    /// A row field that already holds the parameters as an object.
    pub params_from: String,
    #[serde(rename = "if")]
    pub cond: String,
}

#[derive(Deserialize, Default, Clone)]
#[serde(default, rename_all = "camelCase")]
pub struct RowStyle {
    pub bold: String,
    pub indent: String,
    pub indent_column: String,
    pub muted: String,
    /// Bold rows with deeper-indented rows below them fold and unfold (▸/▾ before the text in the indent column).
    pub tree: bool,
}

#[derive(Deserialize, Default, Clone)]
#[serde(default, rename_all = "camelCase")]
pub struct Header {
    pub no: String,
    pub name: String,
    pub badge: String,
    pub caption: String,
    pub bc_name: String,
    pub text: String,
    pub link: Option<Link>,
    pub link_if: String,
}

#[derive(Deserialize, Default, Clone)]
#[serde(default, rename_all = "camelCase")]
pub struct Tab {
    pub key: String,
    pub title: String,
    pub collapsed: bool,
    pub fields: Vec<Col>,
}

#[derive(Deserialize, Default, Clone)]
#[serde(default, rename_all = "camelCase")]
pub struct Lines {
    pub title: String,
    pub columns: Vec<Col>,
    pub totals: Vec<Col>,
    /// Editable document lines: where line edits go (their key fields are row fields).
    pub write: Option<Write>,
}

#[derive(Deserialize, Default, Clone)]
#[serde(default, rename_all = "camelCase")]
pub struct FactBox {
    pub key: String,
    pub title: String,
    pub kind: String,
    pub hint: String,
    pub rows: Vec<Col>,
    pub note: String,
    pub links: Vec<TitledLink>,
}

#[derive(Deserialize, Default, Clone)]
#[serde(default, rename_all = "camelCase")]
pub struct TitledLink {
    pub title: String,
    pub link: Link,
}

#[derive(Deserialize, Default, Clone)]
#[serde(default, rename_all = "camelCase")]
pub struct Action {
    pub key: String,
    pub title: String,
    pub title_from: String,
    /// preview (what a correction would post) | open (opens `link`) | expandAll / collapseAll (a tree list);
    /// other kinds are not shown unless `placeholder`.
    pub kind: String,
    /// A field that must be truthy (on the selected row when `row`, else on the record).
    #[serde(rename = "if")]
    pub cond: String,
    pub source: Source,
    pub columns: Vec<Col>,
    /// Needs a selected row: templates fill from it and the button is disabled without one.
    pub row: bool,
    pub link: Option<Link>,
    pub bc_name: String,
    /// A BC action the prototype does not have yet: shown, always disabled, tooltip names the BC action.
    pub placeholder: bool,
    /// Actions with the same group share one dropdown button.
    pub group: String,
    /// run / post (and preview without `source`): the action's name, POST /api/ui/run/{action}.
    pub action: String,
    /// Templates for the run's params: the selected row when `row`, else the record; then filters and page parameters.
    pub params: BTreeMap<String, String>,
    /// run: asked (OK / Cancel) before it runs.
    pub confirm: String,
    /// With `row`: works on every selected row (Ctrl / Shift-click). The params are filled from the first selected row,
    /// and `rows` carries them once per selected row.
    pub multi: bool,
}

#[derive(Deserialize, Default, Clone)]
#[serde(default, rename_all = "camelCase")]
pub struct TotalsLabel {
    pub column: String,
    pub text: String,
}

// ---------- the menu ----------

#[derive(Deserialize, Default, Clone)]
#[serde(default, rename_all = "camelCase")]
pub struct Nav {
    pub modules: Vec<NavModule>,
    pub pages: BTreeMap<String, String>,
}

#[derive(Deserialize, Default, Clone)]
#[serde(default, rename_all = "camelCase")]
pub struct NavModule {
    pub key: String,
    pub title: String,
    pub groups: Vec<NavGroup>,
}

#[derive(Deserialize, Default, Clone)]
#[serde(default, rename_all = "camelCase")]
pub struct NavGroup {
    pub title: String,
    pub items: Vec<NavItem>,
}

#[derive(Deserialize, Default, Clone)]
#[serde(default, rename_all = "camelCase")]
pub struct NavItem {
    pub page: String,
    pub title: String,
    pub bc_name: String,
    pub ready: bool,
}

// ---------- cache ----------

#[derive(Default)]
pub struct Cache {
    pub pages: HashMap<String, Rc<Page>>,
}

fn dir() -> Option<PathBuf> {
    std::env::var_os("LOCALAPPDATA").map(|d| PathBuf::from(d).join("Ledgerline").join("ui-cache"))
}

impl Cache {
    /// The cached description if it is the version the menu announced (memory first, then disk).
    pub fn get(&mut self, id: &str, version: Option<&str>) -> Option<Rc<Page>> {
        if let Some(p) = self.pages.get(id) {
            if version.map(|v| v == p.version).unwrap_or(true) {
                return Some(p.clone());
            }
        }
        let v = version?;
        let file = dir()?.join(format!("{}.{}.json", id, v));
        let text = std::fs::read_to_string(file).ok()?;
        let page: Page = serde_json::from_str(&text).ok()?;
        let page = Rc::new(page);
        self.pages.insert(id.to_string(), page.clone());
        Some(page)
    }

    pub fn put(&mut self, raw: &Value) -> Result<Rc<Page>, String> {
        let page: Page = serde_json::from_value(raw.clone()).map_err(|e| format!("页面描述读不懂：{}", e))?;
        if let Some(d) = dir() {
            let _ = std::fs::create_dir_all(&d);
            let _ = std::fs::write(d.join(format!("{}.{}.json", page.id, page.version)), raw.to_string());
        }
        let page = Rc::new(page);
        self.pages.insert(page.id.clone(), page.clone());
        Ok(page)
    }
}
