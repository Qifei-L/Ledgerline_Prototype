import { useMemo, useState } from "react";
import { useLocation, useNavigate, useParams } from "react-router-dom";
import {
  AnalyticalTable,
  Button,
  DateRangePicker,
  DynamicPage,
  DynamicPageHeader,
  DynamicPageTitle,
  FlexBox,
  FilterBar,
  FilterGroupItem,
  Icon,
  Input,
  Label,
  Link,
  MessageBox,
  MessageStrip,
  MultiComboBox,
  MultiComboBoxItem,
  ObjectStatus,
  Option,
  Select,
  Title,
  Toast,
  Toolbar,
  ToolbarButton,
  ToolbarSpacer,
  type AnalyticalTableCellInstance,
  type AnalyticalTableColumnDefinition,
} from "@ui5/webcomponents-react";
import { arApApi, type Party } from "../../api/arAp";
import { tradeApi } from "../../api/trade";
import { amount, date } from "../../lib/format";
import { notifyDataChanged } from "../../lib/dataChanged";
import { useLoad } from "../../lib/useLoad";
import { STATUS_STATE, STATUS_TEXT, invoiceStatus, todayIso, type InvoiceStatus } from "./invoiceStatus";

interface Row {
  id: string;
  draftNo: number | null;
  postedNo: number;
  no: string;
  partyId: number;
  code: string;
  name: string;
  posting: string;
  due: string;
  cur: string;
  total: string;
  balance: string;
  status: InvoiceStatus;
}

interface Filters {
  search: string;
  customers: number[];
  posting: [string, string] | null;
  due: [string, string] | null;
}

type View = InvoiceStatus | "all";

const EMPTY: Filters = { search: "", customers: [], posting: null, due: null };
const VIEWS: View[] = ["all", "draft", "open", "overdue", "closed", "cancelled"];

const rowOf = (c: AnalyticalTableCellInstance) => c.row.original as unknown as Row;
const byAmount = (k: "total" | "balance") => (a: { original: Record<string, unknown> }, b: { original: Record<string, unknown> }) =>
  Number((a.original as unknown as Row)[k] || "0") - Number((b.original as unknown as Row)[k] || "0");

function splitRange(v: string): [string, string] | null {
  const parts = v.split(" - ").map((s) => s.trim());
  if (parts.length !== 2 || parts[0] === "" || parts[1] === "") return null;
  return [parts[0], parts[1]];
}

const inRange = (d: string, r: [string, string] | null) => r === null || (d >= r[0] && d <= r[1]);

function filterSummary(f: Filters): string {
  const active = [f.customers.length > 0 ? "Customer" : null, f.posting ? "Posting Date" : null, f.due ? "Due Date" : null].filter(
    (x): x is string => x !== null,
  );
  if (active.length === 0) return "No filters active";
  if (active.length === 1) return `1 filter active: ${active[0]}`;
  return `${active.length} filters active: ${active.join(", ")}`;
}

export default function ArInvoicesPage() {
  const { book = "" } = useParams();
  const navigate = useNavigate();
  const location = useLocation();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const draftsPath = `${bookPath}/sales/invoices`;
  const postedInvoicesPath = `${bookPath}/sales/posted-invoices`;
  const loaded = useLoad(
    () =>
      Promise.all([
        tradeApi.posted(book, "sales", "invoice"),
        tradeApi.drafts(book, "sales", "invoice"),
        arApApi.parties(book, "customer"),
        arApApi.entries(book, "customer", { kind: "customer" }),
      ]),
    [book],
  );
  const [filters, setFilters] = useState<Filters>(EMPTY);
  const [view, setView] = useState<View>("all");
  const [snapped, setSnapped] = useState(false);
  const [selected, setSelected] = useState<Record<string, boolean>>({});
  const [confirm, setConfirm] = useState<{
    drafts: Row[];
    posted: number;
  } | null>(null);
  const [toast, setToast] = useState<string | null>((location.state as { toast?: string } | null)?.toast ?? null);
  const [error, setError] = useState<string | null>(null);

  const [docs, drafts, parties, entries] = loaded.data ?? [[], [], [], []];
  const today = todayIso();

  const allRows = useMemo<Row[]>(() => {
    const partyById = new Map(parties.map((p) => [p.system_id, p]));
    const entryById = new Map(entries.map((e) => [e.system_id, e]));
    const postedRows: Row[] = [...docs]
      .sort((a, b) => b.posting_date.localeCompare(a.posting_date) || b.posted_no - a.posted_no)
      .map((doc) => {
        const entry = entryById.get(doc.cv_entry_id);
        const party: Party | undefined = partyById.get(doc.party);
        return {
          id: String(doc.posted_no),
          draftNo: null,
          postedNo: doc.posted_no,
          no: doc.document_no,
          partyId: doc.party,
          code: party?.document_no ?? "",
          name: party?.name ?? "",
          posting: doc.posting_date,
          due: doc.due_date,
          cur: doc.currency,
          total: doc.total_gross,
          balance: entry?.remaining_foreign ?? "",
          status: invoiceStatus(doc, entry, today),
        };
      });
    const draftRows: Row[] = drafts.map((d) => {
      const party: Party | undefined = partyById.get(d.document.party);
      return {
        id: `d${d.draft_no}`,
        draftNo: d.draft_no,
        postedNo: 0,
        no: d.document.document_no,
        partyId: d.document.party,
        code: party?.document_no ?? "",
        name: party?.name ?? "",
        posting: d.document.posting_date,
        due: d.document.due_date,
        cur: d.document.currency,
        total: "",
        balance: "",
        status: "draft",
      };
    });
    return [...draftRows, ...postedRows];
  }, [docs, drafts, parties, entries, today]);

  const filtered = useMemo(() => {
    const q = filters.search.trim().toLowerCase();
    return allRows.filter((r) => {
      if (filters.customers.length > 0 && !filters.customers.includes(r.partyId)) return false;
      if (!inRange(r.posting, filters.posting)) return false;
      if (!inRange(r.due, filters.due)) return false;
      if (q === "") return true;
      return r.no.toLowerCase().includes(q) || r.name.toLowerCase().includes(q) || r.code.toLowerCase().includes(q);
    });
  }, [allRows, filters]);

  const counts = useMemo(() => {
    const c: Record<View, number> = {
      all: filtered.length,
      draft: 0,
      open: 0,
      overdue: 0,
      closed: 0,
      cancelled: 0,
      unknown: 0,
    };
    for (const r of filtered) c[r.status] += 1;
    return c;
  }, [filtered]);

  const rows = view === "all" ? filtered : filtered.filter((r) => r.status === view);
  const anyFilter = filters.search.trim() !== "" || filters.customers.length > 0 || filters.posting !== null || filters.due !== null;
  const selectedRows = rows.filter((r) => selected[r.id]);

  const openDoc = (r: Row) => navigate(r.draftNo !== null ? `${draftsPath}/${r.draftNo}` : `${postedInvoicesPath}/${r.postedNo}`);

  const onDelete = () => {
    const draftRows = selectedRows.filter((r) => r.draftNo !== null);
    setConfirm({
      drafts: draftRows,
      posted: selectedRows.length - draftRows.length,
    });
  };

  const doDelete = async (targets: Row[]) => {
    setConfirm(null);
    setError(null);
    try {
      for (const r of targets) await tradeApi.deleteDraft(book, "sales", r.draftNo as number);
      setToast(targets.length === 1 ? "Draft deleted" : `${targets.length} drafts deleted`);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    }
    setSelected({});
    notifyDataChanged();
  };

  const confirmText = (() => {
    if (!confirm) return "";
    const k = confirm.drafts.length;
    if (k === 0) return "Posted invoices can't be deleted.";
    if (confirm.posted === 0) return k === 1 ? "Delete this draft?" : `Delete ${k} drafts?`;
    const m = k + confirm.posted;
    return `${confirm.posted} of ${m} selected invoices are posted and can't be deleted. ${k === 1 ? "Delete the remaining draft?" : `Delete the remaining ${k} drafts?`}`;
  })();

  const columns: AnalyticalTableColumnDefinition[] = [
    {
      id: "no",
      Header: "Number",
      accessor: "no",
      width: 140,
      Cell: (c: AnalyticalTableCellInstance) => {
        const r = rowOf(c);
        return (
          <FlexBox direction="Column">
            <Title level="H6" size="H6">
              {r.no || "New A/R Invoice"}
            </Title>
            {r.draftNo !== null ? <Link onClick={() => openDoc(r)}>Draft</Link> : null}
          </FlexBox>
        );
      },
    },
    {
      id: "customer",
      Header: "Customer",
      accessor: "name",
      minWidth: 220,
      Cell: (c: AnalyticalTableCellInstance) => {
        const r = rowOf(c);
        if (!r.code) return null;
        return (
          <Link
            onClick={(e) => {
              e.stopPropagation();
              navigate(`${bookPath}/customers/${r.partyId}`);
            }}
          >
            {`${r.code} · ${r.name}`}
          </Link>
        );
      },
    },
    {
      id: "posting",
      Header: "Posting Date",
      accessor: "posting",
      width: 120,
      Cell: (c: AnalyticalTableCellInstance) => date(rowOf(c).posting),
    },
    {
      id: "due",
      Header: "Due Date",
      accessor: "due",
      width: 120,
      Cell: (c: AnalyticalTableCellInstance) => date(rowOf(c).due),
    },
    {
      id: "total",
      Header: "Total",
      accessor: "total",
      width: 160,
      hAlign: "End",
      sortType: byAmount("total"),
      // BACKEND-GAP(missing): drafts list carries no document total, so draft rows show an empty Total.
      Cell: (c: AnalyticalTableCellInstance) => (rowOf(c).total ? `${amount(rowOf(c).total)} ${rowOf(c).cur}` : ""),
    },
    {
      id: "balance",
      Header: "Balance Due",
      accessor: "balance",
      width: 160,
      hAlign: "End",
      sortType: byAmount("balance"),
      Cell: (c: AnalyticalTableCellInstance) => (rowOf(c).balance ? `${amount(rowOf(c).balance)} ${rowOf(c).cur}` : ""),
    },
    {
      id: "status",
      Header: "Status",
      accessor: "status",
      width: 120,
      vAlign: "Middle",
      Cell: (c: AnalyticalTableCellInstance) => {
        const s = rowOf(c).status;
        if (s === "draft") return null;
        return (
          <FlexBox alignItems="Center" style={{ height: "100%" }}>
            <ObjectStatus state={STATUS_STATE[s]}>{STATUS_TEXT[s]}</ObjectStatus>
          </FlexBox>
        );
      },
    },
    {
      id: "nav",
      Header: "",
      width: 44,
      minWidth: 44,
      disableSortBy: true,
      disableResizing: true,
      disableDragAndDrop: true,
      Cell: () => <Icon name="slim-arrow-right" accessibleName="Open" />,
    },
  ];

  return (
    <DynamicPage
      style={{ height: "100%" }}
      hidePinButton
      headerSnapped={snapped}
      onTitleToggle={() => setSnapped(!snapped)}
      titleArea={
        <DynamicPageTitle
          heading={<Title level="H3">A/R Invoices</Title>}
          snappedHeading={<Title level="H3">A/R Invoices</Title>}
          snappedSubheading={<Label>{filterSummary(filters)}</Label>}
          actionsBar={
            <Toolbar design="Transparent">
              <ToolbarButton
                design="Transparent"
                text={snapped ? "Show Filters" : "Hide Filters"}
                onClick={(e) => {
                  e.stopPropagation();
                  setSnapped(!snapped);
                }}
              />
            </Toolbar>
          }
        />
      }
      headerArea={
        <DynamicPageHeader>
          <FilterBar
            hideToolbar
            hideFilterConfiguration
            search={
              <Input
                placeholder="Search"
                accessibleName="Search"
                value={filters.search}
                icon={<Icon name="search" />}
                onInput={(e) => setFilters({ ...filters, search: e.target.value })}
              />
            }
          >
            <FilterGroupItem filterKey="customer" label="Customer">
              <MultiComboBox
                accessibleName="Customer"
                onSelectionChange={(e) =>
                  setFilters({
                    ...filters,
                    customers: e.detail.items.map((i) => Number(i.dataset.id)),
                  })
                }
              >
                {parties.map((p) => (
                  <MultiComboBoxItem
                    key={p.system_id}
                    data-id={p.system_id}
                    text={`${p.document_no} · ${p.name}`}
                    selected={filters.customers.includes(p.system_id)}
                  />
                ))}
              </MultiComboBox>
            </FilterGroupItem>
            <FilterGroupItem filterKey="posting" label="Posting Date">
              <DateRangePicker
                accessibleName="Posting Date"
                formatPattern="yyyy-MM-dd"
                value={filters.posting ? filters.posting.join(" - ") : ""}
                onChange={(e) =>
                  setFilters({
                    ...filters,
                    posting: splitRange(e.target.value),
                  })
                }
              />
            </FilterGroupItem>
            <FilterGroupItem filterKey="due" label="Due Date">
              <DateRangePicker
                accessibleName="Due Date"
                formatPattern="yyyy-MM-dd"
                value={filters.due ? filters.due.join(" - ") : ""}
                onChange={(e) => setFilters({ ...filters, due: splitRange(e.target.value) })}
              />
            </FilterGroupItem>
          </FilterBar>
        </DynamicPageHeader>
      }
    >
      {loaded.error || error ? (
        <MessageStrip design="Negative" hideCloseButton={!error} onClose={() => setError(null)} style={{ marginBottom: "0.5rem" }}>
          {error ?? loaded.error}
        </MessageStrip>
      ) : null}
      <AnalyticalTable
        header={
          <Toolbar design="Transparent" style={{ width: "100%" }}>
            <Title level="H5">{`A/R Invoices (${rows.length})`}</Title>
            <Select
              accessibleName="View"
              style={{ width: "12rem" }}
              onChange={(e) => setView((e.detail.selectedOption.dataset.view ?? "all") as View)}
            >
              {VIEWS.map((v) => (
                <Option key={v} data-view={v} selected={view === v}>
                  {`${v === "all" ? "All" : STATUS_TEXT[v]} (${counts[v]})`}
                </Option>
              ))}
            </Select>
            <ToolbarSpacer />
            <Button design="Transparent" onClick={() => navigate(`${draftsPath}/new`)}>
              Create
            </Button>
            <Button design="Transparent" disabled={selectedRows.length === 0} onClick={onDelete}>
              Delete
            </Button>
          </Toolbar>
        }
        columns={columns}
        data={rows as unknown as Record<string, unknown>[]}
        loading={loaded.loading}
        sortable
        selectionMode="Multiple"
        selectionBehavior="RowSelector"
        selectedRowIds={selected}
        reactTableOptions={{
          getRowId: (r: Row) => r.id,
          autoResetSelectedRows: false,
        }}
        onRowSelect={(e) => setSelected({ ...(e?.detail.selectedRowIds ?? {}) })}
        onRowClick={(e) => {
          if ((e.target as HTMLElement | null)?.closest?.('[data-selection-cell="true"]')) return;
          const r = e.detail.row?.original as unknown as Row | undefined;
          if (r) openDoc(r);
        }}
        visibleRowCountMode="Auto"
        rowHeight={52}
        noDataText={
          anyFilter || view !== "all"
            ? "No data found. Try adjusting the filter settings."
            : "No A/R invoices yet. Create one to get started."
        }
      />
      <MessageBox
        open={confirm !== null}
        type={confirm && confirm.drafts.length === 0 ? "Error" : "Warning"}
        titleText={confirm && confirm.drafts.length === 0 ? "Error" : "Delete"}
        actions={confirm && confirm.drafts.length === 0 ? ["Close"] : ["Delete", "Cancel"]}
        emphasizedAction={confirm && confirm.drafts.length === 0 ? "Close" : "Delete"}
        onClose={(action) => {
          const targets = confirm?.drafts ?? [];
          if (action === "Delete" && targets.length > 0) void doDelete(targets);
          else setConfirm(null);
        }}
      >
        {confirmText}
      </MessageBox>
      <Toast open={toast !== null} onClose={() => setToast(null)}>
        {toast}
      </Toast>
    </DynamicPage>
  );
}
