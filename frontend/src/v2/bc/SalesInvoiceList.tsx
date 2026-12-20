import { useMemo, useState, type ReactElement } from "react";
import { useNavigate, useParams } from "react-router-dom";
import {
  Bar,
  Button,
  DateRangePicker,
  Dialog,
  DynamicPage,
  DynamicPageHeader,
  DynamicPageTitle,
  FilterBar,
  FilterGroupItem,
  FlexBox,
  GroupItem,
  IllustratedMessage,
  Input,
  Link,
  List,
  ListItemStandard,
  MultiComboBox,
  MultiComboBoxItem,
  ObjectStatus,
  Option,
  Panel,
  Select,
  SortItem,
  Tab,
  TabContainer,
  Table,
  TableCell,
  TableGroupRow,
  TableHeaderCell,
  TableHeaderRow,
  TableRow,
  TableRowAction,
  TableSelectionSingle,
  Text,
  Title,
  Toast,
  Toolbar,
  ToolbarButton,
  ToolbarSpacer,
  VariantItem,
  VariantManagement,
  ViewSettingsDialog,
} from "@ui5/webcomponents-react";
import "@ui5/webcomponents-fiori/dist/illustrations/NoFilterResults.js";
import "@ui5/webcomponents-icons/dist/add.js";
import "@ui5/webcomponents-icons/dist/edit.js";
import "@ui5/webcomponents-icons/dist/delete.js";
import "@ui5/webcomponents-icons/dist/accept.js";
import "@ui5/webcomponents-icons/dist/show.js";
import "@ui5/webcomponents-icons/dist/customer.js";
import "@ui5/webcomponents-icons/dist/history.js";
import "@ui5/webcomponents-icons/dist/sort.js";
import "@ui5/webcomponents-icons/dist/table-column.js";
import "@ui5/webcomponents-icons/dist/excel-attachment.js";
import "@ui5/webcomponents-icons/dist/share-2.js";
import "@ui5/webcomponents-icons/dist/ai.js";
import "@ui5/webcomponents-icons/dist/action.js";
import "@ui5/webcomponents-icons/dist/full-screen.js";
import "@ui5/webcomponents-icons/dist/attachment.js";
import { ActionTabs, Fact, Facts, type ActGroup } from "./parts";

type Status = "Open" | "Pending Approval" | "Released";
type Row = {
  no: string;
  customer: string;
  extDoc: string;
  currency: string;
  docDate: string;
  status: Status;
  posting: string;
  due: string;
  amount: string;
  amountVat: string;
};
type ColKey = keyof Row | "customerName";
type FilterKey = "customer" | "status" | "currency" | "posting" | "due";
type Filters = { search: string; customers: string[]; statuses: Status[]; currency: string; posting: string; due: string };
type ViewState = {
  filters: Filters;
  shownFilters: FilterKey[];
  columns: ColKey[];
  sort: { by: ColKey; desc: boolean } | null;
  group: ColKey | null;
};
type View = { name: string; state: ViewState; standard?: boolean };

const CUSTOMERS: Record<
  string,
  { name: string; phone: string; email: string; vat: string; balance: string; overdue: string; limit: string }
> = {
  "C-ONE": {
    name: "Customer One",
    phone: "+855 23 000 111",
    email: "ap@customer-one.example",
    vat: "K001-901234567",
    balance: "1,250.00",
    overdue: "300.00",
    limit: "10,000.00",
  },
  "C-TWO": {
    name: "Mekong Traders",
    phone: "+855 23 000 222",
    email: "finance@mekong-traders.example",
    vat: "K001-902345678",
    balance: "8,420.00",
    overdue: "0.00",
    limit: "20,000.00",
  },
  "C-THREE": {
    name: "Angkor Hotel Group",
    phone: "+855 63 000 333",
    email: "accounts@angkor-hotels.example",
    vat: "K002-903456789",
    balance: "15,980.00",
    overdue: "2,140.00",
    limit: "30,000.00",
  },
  "C-FOUR": {
    name: "Phnom Penh Logistics",
    phone: "+855 23 000 444",
    email: "billing@pp-logistics.example",
    vat: "K001-904567890",
    balance: "0.00",
    overdue: "0.00",
    limit: "5,000.00",
  },
};

const ROWS: Row[] = [
  {
    no: "1001",
    customer: "C-ONE",
    extDoc: "PO-7781",
    currency: "USD",
    docDate: "2026-12-01",
    status: "Released",
    posting: "2026-12-01",
    due: "2026-12-31",
    amount: "1,200.00",
    amountVat: "1,320.00",
  },
  {
    no: "1002",
    customer: "C-TWO",
    extDoc: "MT-0142",
    currency: "USD",
    docDate: "2026-12-02",
    status: "Open",
    posting: "2026-12-02",
    due: "2027-01-01",
    amount: "4,750.00",
    amountVat: "5,225.00",
  },
  {
    no: "1003",
    customer: "C-THREE",
    extDoc: "",
    currency: "KHR",
    docDate: "2026-12-03",
    status: "Pending Approval",
    posting: "2026-12-03",
    due: "2027-01-02",
    amount: "8,144,000.00",
    amountVat: "8,958,400.00",
  },
  {
    no: "1004",
    customer: "C-FOUR",
    extDoc: "PPL-55",
    currency: "USD",
    docDate: "2026-12-05",
    status: "Open",
    posting: "2026-12-05",
    due: "2026-12-20",
    amount: "320.00",
    amountVat: "352.00",
  },
  {
    no: "1005",
    customer: "C-ONE",
    extDoc: "",
    currency: "USD",
    docDate: "2026-12-08",
    status: "Open",
    posting: "2026-12-08",
    due: "2027-01-07",
    amount: "2,500.00",
    amountVat: "2,750.00",
  },
  {
    no: "1006",
    customer: "C-THREE",
    extDoc: "AHG-2210",
    currency: "USD",
    docDate: "2026-12-10",
    status: "Released",
    posting: "2026-12-10",
    due: "2027-01-09",
    amount: "9,800.00",
    amountVat: "10,780.00",
  },
  {
    no: "1007",
    customer: "C-ONE",
    extDoc: "",
    currency: "USD",
    docDate: "2026-12-16",
    status: "Open",
    posting: "2026-12-16",
    due: "2027-01-15",
    amount: "5,850.00",
    amountVat: "6,435.00",
  },
  {
    no: "1008",
    customer: "C-TWO",
    extDoc: "MT-0150",
    currency: "KHR",
    docDate: "2026-12-16",
    status: "Open",
    posting: "2026-12-16",
    due: "2027-01-15",
    amount: "2,036,000.00",
    amountVat: "2,239,600.00",
  },
  {
    no: "1009",
    customer: "C-FOUR",
    extDoc: "",
    currency: "USD",
    docDate: "2026-12-17",
    status: "Pending Approval",
    posting: "2026-12-17",
    due: "2027-01-16",
    amount: "1,050.00",
    amountVat: "1,155.00",
  },
  {
    no: "1010",
    customer: "C-THREE",
    extDoc: "AHG-2231",
    currency: "USD",
    docDate: "2026-12-18",
    status: "Open",
    posting: "2026-12-18",
    due: "2027-01-17",
    amount: "640.00",
    amountVat: "704.00",
  },
  {
    no: "1011",
    customer: "C-TWO",
    extDoc: "",
    currency: "USD",
    docDate: "2026-12-19",
    status: "Released",
    posting: "2026-12-19",
    due: "2027-01-18",
    amount: "12,300.00",
    amountVat: "13,530.00",
  },
  {
    no: "1012",
    customer: "C-ONE",
    extDoc: "PO-7802",
    currency: "USD",
    docDate: "2026-12-20",
    status: "Open",
    posting: "2026-12-20",
    due: "2027-01-19",
    amount: "780.00",
    amountVat: "858.00",
  },
];

const COLS: { key: ColKey; header: string; width?: string; minWidth?: string; end?: boolean }[] = [
  { key: "no", header: "No.", width: "5rem" },
  { key: "customer", header: "Sell-to Customer No.", width: "7rem" },
  { key: "customerName", header: "Sell-to Customer Name", minWidth: "9rem" },
  { key: "extDoc", header: "External Document No.", width: "7.5rem" },
  { key: "currency", header: "Currency Code", width: "5.5rem" },
  { key: "docDate", header: "Document Date", width: "6.5rem" },
  { key: "status", header: "Status", width: "8.5rem" },
  { key: "posting", header: "Posting Date", width: "6.5rem" },
  { key: "due", header: "Due Date", width: "6.5rem" },
  { key: "amount", header: "Amount", width: "8rem", end: true },
  { key: "amountVat", header: "Amount Including VAT", width: "8rem", end: true },
];
const SORTABLE: ColKey[] = ["no", "customerName", "status", "posting", "due", "amount", "amountVat"];
const GROUPABLE: ColKey[] = ["customerName", "status", "currency"];
const STATUSES: Status[] = ["Open", "Pending Approval", "Released"];
const STATUS_STATE = { Open: "Information", "Pending Approval": "Critical", Released: "Positive" } as const;
const FILTER_LABELS: Record<FilterKey, string> = {
  customer: "Customer",
  status: "Status",
  currency: "Currency Code",
  posting: "Posting Date",
  due: "Due Date",
};

const NO_FILTERS: Filters = { search: "", customers: [], statuses: [], currency: "", posting: "", due: "" };
const STANDARD_STATE: ViewState = {
  filters: NO_FILTERS,
  shownFilters: ["customer", "status", "posting"],
  columns: ["no", "customerName", "currency", "status", "posting", "due", "amount", "amountVat"],
  sort: null,
  group: null,
};
const STANDARD_VIEWS: View[] = [
  { name: "Sales Invoices", state: STANDARD_STATE, standard: true },
  { name: "Open Invoices", state: { ...STANDARD_STATE, filters: { ...NO_FILTERS, statuses: ["Open"] } }, standard: true },
  {
    name: "Awaiting Approval",
    state: { ...STANDARD_STATE, filters: { ...NO_FILTERS, statuses: ["Pending Approval"] }, sort: { by: "due", desc: false } },
    standard: true,
  },
];
const STORE = "v2.mock.salesInvoices.views";

const GROUPS: ActGroup[] = [
  {
    label: "Home",
    actions: [
      { text: "New", icon: "add" },
      { text: "Edit", icon: "edit" },
      { text: "Delete", icon: "delete" },
    ],
  },
  {
    label: "Posting",
    actions: [
      { text: "Post", icon: "accept" },
      { text: "Preview Posting", icon: "show" },
    ],
  },
  {
    label: "Invoice",
    actions: [
      { text: "Customer", icon: "customer" },
      { text: "Posted Sales Invoices", icon: "history" },
    ],
  },
];

function loadStored(): { views: View[]; defaultName: string } {
  try {
    const raw = localStorage.getItem(STORE);
    if (raw) return JSON.parse(raw) as { views: View[]; defaultName: string };
  } catch {
    return { views: [], defaultName: STANDARD_VIEWS[0].name };
  }
  return { views: [], defaultName: STANDARD_VIEWS[0].name };
}

function cents(v: string): number {
  return Number(v.replace(/[,.]/g, ""));
}

function cellText(r: Row, key: ColKey): string {
  return key === "customerName" ? CUSTOMERS[r.customer].name : r[key];
}

function inRange(date: string, range: string): boolean {
  if (!range) return true;
  const [from, to] = range.split(" - ");
  return (!from || date >= from) && (!to || date <= to);
}

function applyFilters(rows: Row[], f: Filters): Row[] {
  const q = f.search.trim().toLowerCase();
  return rows.filter(
    (r) =>
      (!q || [r.no, r.customer, CUSTOMERS[r.customer].name, r.extDoc].some((v) => v.toLowerCase().includes(q))) &&
      (f.customers.length === 0 || f.customers.includes(r.customer)) &&
      (f.statuses.length === 0 || f.statuses.includes(r.status)) &&
      (!f.currency || r.currency === f.currency) &&
      inRange(r.posting, f.posting) &&
      inRange(r.due, f.due),
  );
}

function sortRows(rows: Row[], s: ViewState): Row[] {
  const keys: { by: ColKey; desc: boolean }[] = [];
  if (s.group) keys.push({ by: s.group, desc: false });
  if (s.sort) keys.push(s.sort);
  if (keys.length === 0) return rows;
  return [...rows].sort((a, b) => {
    for (const k of keys) {
      const money = k.by === "amount" || k.by === "amountVat";
      const x = money ? cents(cellText(a, k.by)) : cellText(a, k.by);
      const y = money ? cents(cellText(b, k.by)) : cellText(b, k.by);
      if (x !== y) return (x < y ? -1 : 1) * (k.desc ? -1 : 1);
    }
    return 0;
  });
}

export default function SalesInvoiceList() {
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const stored = useMemo(loadStored, []);
  const [userViews, setUserViews] = useState<View[]>(stored.views);
  const [defaultName, setDefaultName] = useState(stored.defaultName);
  const views = [...STANDARD_VIEWS, ...userViews];
  const [viewName, setViewName] = useState(views.some((v) => v.name === stored.defaultName) ? stored.defaultName : STANDARD_VIEWS[0].name);
  const view = views.find((v) => v.name === viewName) ?? STANDARD_VIEWS[0];
  const [state, setState] = useState<ViewState>(view.state);
  const [selected, setSelected] = useState<string | null>("1007");
  const [factbox, setFactbox] = useState(true);
  const [settingsOpen, setSettingsOpen] = useState(false);
  const [columnsOpen, setColumnsOpen] = useState(false);
  const [draftColumns, setDraftColumns] = useState<ColKey[]>(state.columns);
  const [notice, setNotice] = useState<string | null>(null);
  const tell = (what: string) => setNotice(`${what}: page preview only, not connected yet.`);

  const persist = (nextViews: View[], nextDefault: string) => {
    setUserViews(nextViews);
    setDefaultName(nextDefault);
    localStorage.setItem(STORE, JSON.stringify({ views: nextViews, defaultName: nextDefault }));
  };
  const selectView = (name: string) => {
    const v = views.find((x) => x.name === name);
    if (!v) return;
    setViewName(v.name);
    setState(v.state);
  };
  const setFilters = (patch: Partial<Filters>) => setState((s) => ({ ...s, filters: { ...s.filters, ...patch } }));
  const dirty = JSON.stringify(state) !== JSON.stringify(view.state);

  const rows = useMemo(() => sortRows(applyFilters(ROWS, state.filters), state), [state]);
  const current = rows.find((r) => r.no === selected) ?? rows[0] ?? null;
  const cols = COLS.filter((c) => state.columns.includes(c.key));
  const f = state.filters;
  const activeCount = [f.customers.length > 0, f.statuses.length > 0, f.currency !== "", f.posting !== "", f.due !== ""].filter(
    Boolean,
  ).length;
  const openInvoice = () => navigate(`/v2/b/${book}/mock/sales-invoice`);
  const act = (text: string) => (text === "New" || text === "Edit" ? openInvoice() : tell(text));

  const cell = (r: Row, key: ColKey) => {
    if (key === "no")
      return (
        <Link
          onClick={(e) => {
            e.stopPropagation();
            openInvoice();
          }}
        >
          {r.no}
        </Link>
      );
    if (key === "status")
      return (
        <ObjectStatus inverted state={STATUS_STATE[r.status]}>
          {r.status}
        </ObjectStatus>
      );

    return <Text>{cellText(r, key)}</Text>;
  };

  const filterItem = (key: FilterKey, active: boolean, control: ReactElement) => (
    <FilterGroupItem
      key={key}
      filterKey={key}
      label={FILTER_LABELS[key]}
      active={active}
      hiddenInFilterBar={!state.shownFilters.includes(key)}
    >
      {control}
    </FilterGroupItem>
  );

  const body: ReactElement[] = [];
  let lastGroup: string | null = null;
  for (const r of rows) {
    if (state.group) {
      const g = cellText(r, state.group);
      if (g !== lastGroup) {
        body.push(<TableGroupRow key={`g-${g}`}>{`${COLS.find((c) => c.key === state.group)?.header}: ${g}`}</TableGroupRow>);
        lastGroup = g;
      }
    }
    body.push(
      <TableRow
        key={r.no}
        rowKey={r.no}
        actions={
          <>
            <TableRowAction icon="edit" text="Edit" />
            <TableRowAction icon="accept" text="Post" />
            <TableRowAction icon="delete" text="Delete" />
          </>
        }
      >
        {cols.map((c) => (
          <TableCell key={c.key} horizontalAlign={c.end ? "End" : undefined}>
            {cell(r, c.key)}
          </TableCell>
        ))}
      </TableRow>,
    );
  }

  const cust = current ? CUSTOMERS[current.customer] : null;

  return (
    <>
      <DynamicPage
        style={{ height: "100%" }}
        titleArea={
          <DynamicPageTitle
            heading={
              <VariantManagement
                dirtyState={dirty}
                onSelect={(e) => selectView(e.detail.selectedVariant.children)}
                onSave={() =>
                  persist(
                    userViews.map((v) => (v.name === view.name ? { ...v, state } : v)),
                    defaultName,
                  )
                }
                onSaveAs={(e) => {
                  const name = e.detail.children;
                  persist([...userViews.filter((v) => v.name !== name), { name, state }], e.detail.isDefault ? name : defaultName);
                  setViewName(name);
                }}
                onSaveManageViews={(e) => {
                  const deleted = new Set(e.detail.deletedVariants.map((v) => v.children));
                  const renames = new Map(e.detail.updatedVariants.map((v) => [v.prevVariant?.children ?? v.children, v.children]));
                  const next = userViews.filter((v) => !deleted.has(v.name)).map((v) => ({ ...v, name: renames.get(v.name) ?? v.name }));
                  const def = e.detail.variants.find((v) => v.isDefault === true)?.children ?? defaultName;
                  persist(next, deleted.has(def) ? STANDARD_VIEWS[0].name : def);
                  if (deleted.has(viewName)) selectView(STANDARD_VIEWS[0].name);
                  else if (renames.has(viewName)) setViewName(renames.get(viewName) ?? viewName);
                }}
              >
                {views.map((v) => (
                  <VariantItem
                    key={v.name}
                    selected={v.name === viewName}
                    isDefault={v.name === defaultName}
                    readOnly={v.standard}
                    labelReadOnly={v.standard}
                    hideDelete={v.standard}
                  >
                    {v.name}
                  </VariantItem>
                ))}
              </VariantManagement>
            }
            snappedHeading={<Title level="H3">{`${viewName}${dirty ? " *" : ""}`}</Title>}
            actionsBar={
              <Toolbar design="Transparent">
                {[
                  { icon: "share-2", text: "Share" },
                  { icon: "ai", text: "Copilot" },
                  { icon: "action", text: "Open in new window" },
                  { icon: "full-screen", text: "Collapse the page" },
                ].map((b) => (
                  <ToolbarButton
                    key={b.icon}
                    design="Transparent"
                    icon={b.icon}
                    tooltip={b.text}
                    accessibleName={b.text}
                    onClick={() => tell(b.text)}
                  />
                ))}
              </Toolbar>
            }
          />
        }
        headerArea={
          <DynamicPageHeader>
            <FilterBar
              search={<Input placeholder="Search" value={f.search} onInput={(e) => setFilters({ search: e.target.value })} />}
              showClearOnFB
              hideToolbar
              activeFiltersCount={activeCount}
              onClear={() => setFilters({ customers: [], statuses: [], currency: "", posting: "", due: "" })}
              onFiltersDialogSave={(e) =>
                setState((s) => ({ ...s, shownFilters: e.detail.selectedFilterKeys.filter((k): k is FilterKey => k in FILTER_LABELS) }))
              }
            >
              {filterItem(
                "customer",
                f.customers.length > 0,
                <MultiComboBox
                  accessibleName="Customer"
                  onSelectionChange={(e) => setFilters({ customers: e.detail.items.map((i) => i.dataset.key ?? "") })}
                >
                  {Object.entries(CUSTOMERS).map(([no, c]) => (
                    <MultiComboBoxItem key={no} data-key={no} text={c.name} additionalText={no} selected={f.customers.includes(no)} />
                  ))}
                </MultiComboBox>,
              )}
              {filterItem(
                "status",
                f.statuses.length > 0,
                <MultiComboBox
                  accessibleName="Status"
                  onSelectionChange={(e) => setFilters({ statuses: e.detail.items.map((i) => i.text as Status) })}
                >
                  {STATUSES.map((s) => (
                    <MultiComboBoxItem key={s} text={s} selected={f.statuses.includes(s)} />
                  ))}
                </MultiComboBox>,
              )}
              {filterItem(
                "currency",
                f.currency !== "",
                <Select
                  accessibleName="Currency Code"
                  onChange={(e) => setFilters({ currency: e.detail.selectedOption.dataset.value ?? "" })}
                >
                  {["", "USD", "KHR"].map((c) => (
                    <Option key={c || "all"} data-value={c} selected={f.currency === c}>
                      {c || "All"}
                    </Option>
                  ))}
                </Select>,
              )}
              {filterItem(
                "posting",
                f.posting !== "",
                <DateRangePicker
                  accessibleName="Posting Date"
                  formatPattern="yyyy-MM-dd"
                  value={f.posting}
                  onChange={(e) => setFilters({ posting: e.target.value })}
                />,
              )}
              {filterItem(
                "due",
                f.due !== "",
                <DateRangePicker
                  accessibleName="Due Date"
                  formatPattern="yyyy-MM-dd"
                  value={f.due}
                  onChange={(e) => setFilters({ due: e.target.value })}
                />,
              )}
            </FilterBar>
          </DynamicPageHeader>
        }
      >
        <FlexBox direction="Column" style={{ gap: "1rem" }}>
          <ActionTabs id="list" groups={GROUPS} factbox={factbox} onFactbox={setFactbox} onAction={act} />
          <FlexBox alignItems="Start" style={{ gap: "1rem" }}>
            <Panel
              fixed
              style={{ flex: "1 1 0", minWidth: 0 }}
              header={
                <Toolbar design="Transparent" style={{ borderBottom: "none" }}>
                  <Title level="H4">{`Sales Invoices (${rows.length})`}</Title>
                  <ToolbarSpacer />
                  <ToolbarButton
                    design="Transparent"
                    icon="sort"
                    tooltip="Sort and Group"
                    accessibleName="Sort and Group"
                    onClick={() => setSettingsOpen(true)}
                  />
                  <ToolbarButton
                    design="Transparent"
                    icon="table-column"
                    tooltip="Columns"
                    accessibleName="Columns"
                    onClick={() => {
                      setDraftColumns(state.columns);
                      setColumnsOpen(true);
                    }}
                  />
                  <ToolbarButton
                    design="Transparent"
                    icon="excel-attachment"
                    tooltip="Export to Excel"
                    accessibleName="Export to Excel"
                    onClick={() => tell("Export to Excel")}
                  />
                </Toolbar>
              }
            >
              <Table
                accessibleName="Sales Invoices"
                overflowMode="Scroll"
                rowActionCount={1}
                onRowActionClick={(e) => tell(`${e.detail.action.getAttribute("text")} ${e.detail.row.rowKey}`)}
                onRowClick={(e) => setSelected(e.detail.row.rowKey ?? null)}
                features={
                  <TableSelectionSingle
                    behavior="RowOnly"
                    selected={current?.no}
                    onChange={(e) => setSelected(e.target.selected ?? null)}
                  />
                }
                noData={
                  <IllustratedMessage name="NoFilterResults" titleText="No invoices match these filters">
                    <Button design="Transparent" onClick={() => setState((s) => ({ ...s, filters: NO_FILTERS }))}>
                      Clear filters
                    </Button>
                  </IllustratedMessage>
                }
                headerRow={
                  <TableHeaderRow sticky>
                    {cols.map((c) => (
                      <TableHeaderCell
                        key={c.key}
                        width={c.width}
                        minWidth={c.minWidth}
                        horizontalAlign={c.end ? "End" : undefined}
                        sortIndicator={state.sort?.by === c.key ? (state.sort.desc ? "Descending" : "Ascending") : "None"}
                      >
                        {c.header}
                      </TableHeaderCell>
                    ))}
                  </TableHeaderRow>
                }
              >
                {body}
              </Table>
            </Panel>

            {factbox ? (
              <FlexBox direction="Column" style={{ flex: "0 0 20rem", minWidth: 0 }}>
                <TabContainer headerBackgroundDesign="Transparent" contentBackgroundDesign="Transparent">
                  <Tab text="Details" selected>
                    {current && cust ? (
                      <FlexBox direction="Column" style={{ gap: "1rem" }}>
                        <Panel headerText="Customer Details">
                          <Facts>
                            <Fact label="Customer No.">
                              <Link>{current.customer}</Link>
                            </Fact>
                            <Fact label="Name">{cust.name}</Fact>
                            <Fact label="Phone No.">{cust.phone}</Fact>
                            <Fact label="Email">{cust.email}</Fact>
                            <Fact label="VAT Reg. No.">{cust.vat}</Fact>
                          </Facts>
                        </Panel>
                        <Panel headerText="Customer Statistics">
                          <Facts>
                            <Fact label="Balance (LCY)">
                              <Link>{cust.balance}</Link>
                            </Fact>
                            <Fact label="Overdue Amounts (LCY)">
                              <ObjectStatus state={cust.overdue === "0.00" ? "None" : "Negative"}>{cust.overdue}</ObjectStatus>
                            </Fact>
                            <Fact label="Credit Limit (LCY)">{cust.limit}</Fact>
                          </Facts>
                        </Panel>
                      </FlexBox>
                    ) : (
                      <Text>Select an invoice to see its details.</Text>
                    )}
                  </Tab>
                  <Tab text="Attachments (0)">
                    <Text>No files are attached to this invoice yet.</Text>
                  </Tab>
                </TabContainer>
              </FlexBox>
            ) : null}
          </FlexBox>
        </FlexBox>
      </DynamicPage>

      <ViewSettingsDialog
        open={settingsOpen}
        sortDescending={state.sort?.desc ?? false}
        onCancel={() => setSettingsOpen(false)}
        onConfirm={(e) => {
          const by = COLS.find((c) => c.header === e.detail.sortByItem?.text)?.key;
          const group = COLS.find((c) => c.header === e.detail.groupByItem?.text)?.key ?? null;
          setState((s) => ({ ...s, sort: by ? { by, desc: e.detail.sortDescending } : null, group }));
          setSettingsOpen(false);
        }}
        sortItems={COLS.filter((c) => SORTABLE.includes(c.key)).map((c) => (
          <SortItem key={c.key} text={c.header} selected={state.sort?.by === c.key} />
        ))}
        groupItems={COLS.filter((c) => GROUPABLE.includes(c.key)).map((c) => (
          <GroupItem key={c.key} text={c.header} selected={state.group === c.key} />
        ))}
      />

      <Dialog
        open={columnsOpen}
        headerText="Columns"
        onClose={() => setColumnsOpen(false)}
        footer={
          <Bar
            design="Footer"
            endContent={
              <>
                <Button
                  design="Emphasized"
                  disabled={draftColumns.length === 0}
                  onClick={() => {
                    setState((s) => ({ ...s, columns: COLS.map((c) => c.key).filter((k) => draftColumns.includes(k)) }));
                    setColumnsOpen(false);
                  }}
                >
                  OK
                </Button>
                <Button design="Transparent" onClick={() => setColumnsOpen(false)}>
                  Cancel
                </Button>
              </>
            }
          />
        }
      >
        <List
          selectionMode="Multiple"
          onSelectionChange={(e) => setDraftColumns(e.detail.selectedItems.map((i) => i.dataset.key as ColKey))}
        >
          {COLS.map((c) => (
            <ListItemStandard key={c.key} data-key={c.key} selected={draftColumns.includes(c.key)}>
              {c.header}
            </ListItemStandard>
          ))}
        </List>
      </Dialog>

      <Toast open={notice !== null} duration={2500} onClose={() => setNotice(null)}>
        {notice}
      </Toast>
    </>
  );
}
