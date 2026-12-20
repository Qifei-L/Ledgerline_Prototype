import { useMemo, useRef, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import {
  AnalyticalTable,
  AnalyticalTableHooks,
  Breadcrumbs,
  BreadcrumbsItem,
  DatePicker,
  DynamicPage,
  DynamicPageHeader,
  DynamicPageTitle,
  FilterBar,
  FilterGroupItem,
  Link,
  MessageStrip,
  Option,
  Select,
  Switch,
  Text,
  Title,
  Toolbar,
  ToolbarButton,
  ToolbarSpacer,
  type AnalyticalTableCellInstance,
  type AnalyticalTableColumnDefinition,
} from "@ui5/webcomponents-react";
import "@ui5/webcomponents-icons/dist/expand-all.js";
import "@ui5/webcomponents-icons/dist/collapse-all.js";
import "@ui5/webcomponents-icons/dist/excel-attachment.js";
import "@ui5/webcomponents-icons/dist/print.js";
import { glApi } from "../../api/gl";
import { reportsApi, type ReportCurrency, type StatementQuery, type StatementRow } from "../../api/reports";
import { openFile, saveFile } from "../../lib/download";
import { amountBlankZero, date } from "../../lib/format";
import { monthEndsUpTo, monthLabel, today } from "../../lib/period";
import { amountDifference, dimsParam, percentChange, statementsSideBySide, withoutRepeatedTotals, type DimFilter } from "../../lib/report";
import { useLoad } from "../../lib/useLoad";

interface Line {
  id: string;
  kind: StatementRow["kind"];
  caption: string;
  accountNo: string;
  accountIds: number[];
  amounts: string[] | null;
  closedAmounts: string[] | null;
  subRows: Line[];
}

const COMPARE = [
  { value: "", text: "None" },
  { value: "prior-year", text: "Same Date Last Year" },
  { value: "monthly", text: "Month Ends, Last 12 Months" },
];

const TABLE_HOOKS = [AnalyticalTableHooks.useStickyColumns()];

const BOLD = { fontFamily: "var(--sapFontBoldFamily)" } as const;

function toLine(row: StatementRow): Line {
  const children = row.children ?? [];
  return {
    id: row.id,
    kind: row.kind,
    caption: row.caption,
    accountNo: row.account_no ?? "",
    accountIds: row.account_ids && row.account_ids.length > 0 ? row.account_ids : row.account_id ? [row.account_id] : [],
    amounts: row.amounts,
    closedAmounts: row.amounts ?? children.find((c) => c.kind === "subtotal")?.amounts ?? null,
    subRows: children.map(toLine),
  };
}

function sectionIds(lines: Line[]): Record<string, boolean> {
  const out: Record<string, boolean> = {};
  const walk = (ls: Line[]) =>
    ls.forEach((l) => {
      if (l.subRows.length > 0) {
        out[l.id] = true;
        walk(l.subRows);
      }
    });
  walk(lines);
  return out;
}

type Row = { original: Line; isExpanded?: boolean };
const rowOf = (cell: AnalyticalTableCellInstance) => cell.row as unknown as Row;

export default function BalanceSheet() {
  const { book = "" } = useParams();
  const navigate = useNavigate();
  const [to, setTo] = useState(today());
  const [compare, setCompare] = useState("");
  const [showZero, setShowZero] = useState(false);
  const [currency, setCurrency] = useState<ReportCurrency>("base");
  const [dims, setDims] = useState<DimFilter>({});
  const table = useRef<{ toggleAllRowsExpanded?: (open?: boolean) => void } | null>(null);

  const monthly = compare === "monthly";
  const query: StatementQuery = {
    from: null,
    to,
    show_zero: showZero,
    compare: compare && !monthly ? compare : undefined,
    dims: dimsParam(dims),
    currency,
  };
  const setup = useLoad(() => Promise.all([glApi.dimensions(book), glApi.parallelCurrencies(book)]), [book]);
  // BACKEND-GAP(missing): statements have no month-by-month columns, so the page asks for 12 dates and puts them side by side; the xlsx / pdf export cannot do this view.
  const loaded = useLoad(async () => {
    if (!monthly) return reportsApi.statement(book, "balance-sheet", query);
    const dates = monthEndsUpTo(to, 12);
    const all = await Promise.all(dates.map((d) => reportsApi.statement(book, "balance-sheet", { ...query, to: d, show_zero: true })));
    const columns = dates.map((d) => ({ key: d, caption: monthLabel(d), kind: "balance", to: d, postingDateFilter: "" }));
    return statementsSideBySide(all, columns, showZero);
  }, [book, to, compare, showZero, query.dims, currency]);
  const [dimensions, parallels] = setup.data ?? [[], null];
  const reportingCode = parallels?.reporting.reporting_currency ?? null;
  const report = loaded.data;
  const decimals = report?.decimals ?? 2;
  const lines = useMemo(() => (report ? withoutRepeatedTotals(report.rows).map(toLine) : []), [report]);
  const expanded = useMemo(() => sectionIds(lines), [lines]);
  const comparing = compare === "prior-year" && (report?.columns.length ?? 0) > 1;

  const drill = (line: Line, col: number) => {
    const c = report?.columns[col];
    if (!c || line.accountIds.length === 0) return;
    const p = new URLSearchParams({ account_ids: line.accountIds.join(","), to: c.to });
    if (c.from) p.set("from", c.from);
    if (query.dims) p.set("dims", query.dims);
    navigate(`/b/${encodeURIComponent(book)}/gl/entries?${p.toString()}`);
  };

  const shown = (row: Row) => (row.isExpanded ? row.original.amounts : row.original.closedAmounts);
  const strong = (line: Line) => line.kind !== "account";

  const columns = useMemo<AnalyticalTableColumnDefinition[]>(() => {
    const amountColumns: AnalyticalTableColumnDefinition[] = (report?.columns ?? []).map((c, i) => ({
      id: c.key,
      Header: c.caption,
      hAlign: "End",
      width: monthly ? 125 : 170,
      disableSortBy: true,
      disableFilters: true,
      disableGroupBy: true,
      Cell: (cell: AnalyticalTableCellInstance) => {
        const row = rowOf(cell);
        const text = amountBlankZero(shown(row)?.[i], decimals);
        if (!text) return null;
        if (row.original.kind === "account" && row.original.accountIds.length > 0)
          return <Link onClick={() => drill(row.original, i)}>{text}</Link>;
        return <Text style={strong(row.original) ? BOLD : undefined}>{text}</Text>;
      },
    }));
    const compareColumns: AnalyticalTableColumnDefinition[] = comparing
      ? [
          {
            id: "difference",
            Header: "Difference",
            hAlign: "End",
            width: 150,
            disableSortBy: true,
            disableFilters: true,
            disableGroupBy: true,
            Cell: (cell: AnalyticalTableCellInstance) => {
              const row = rowOf(cell);
              const a = shown(row);
              const text = a ? amountBlankZero(amountDifference(a[0], a[a.length - 1]), decimals) : "";
              return text ? <Text style={strong(row.original) ? BOLD : undefined}>{text}</Text> : null;
            },
          },
          {
            id: "percent",
            Header: "Difference %",
            hAlign: "End",
            width: 120,
            disableSortBy: true,
            disableFilters: true,
            disableGroupBy: true,
            Cell: (cell: AnalyticalTableCellInstance) => {
              const row = rowOf(cell);
              const a = shown(row);
              const text = a ? percentChange(a[0], a[a.length - 1]) : "";
              return text ? <Text style={strong(row.original) ? BOLD : undefined}>{text}</Text> : null;
            },
          },
        ]
      : [];
    return [
      {
        id: "caption",
        sticky: "start",
        Header: "Line Item",
        minWidth: monthly ? 260 : 320,
        disableSortBy: true,
        disableFilters: true,
        disableGroupBy: true,
        Cell: (cell: AnalyticalTableCellInstance) => {
          const row = rowOf(cell);
          return (
            <Text style={strong(row.original) ? BOLD : undefined}>
              {row.original.accountNo ? `${row.original.accountNo}  ${row.original.caption}` : row.original.caption}
            </Text>
          );
        },
      },
      ...amountColumns,
      ...compareColumns,
    ];
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [report, comparing, decimals, monthly]);

  const unit = report ? (currency === "reporting" && reportingCode ? reportingCode : report.currency) : "";
  const check = report?.check;
  const unbalanced = check && (check.balanced === false || check.reconciled === false);

  return (
    <DynamicPage
      style={{ height: "100%" }}
      titleArea={
        <DynamicPageTitle
          breadcrumbs={
            <Breadcrumbs>
              <BreadcrumbsItem>Financial Reports</BreadcrumbsItem>
              <BreadcrumbsItem>Balance Sheet</BreadcrumbsItem>
            </Breadcrumbs>
          }
          heading={<Title level="H2">{report?.title ?? "Balance Sheet"}</Title>}
          snappedHeading={<Title level="H3">{report?.title ?? "Balance Sheet"}</Title>}
          subheading={<Text>{`As of ${date(to)}${unit ? ` · Amounts in ${unit}` : ""}`}</Text>}
          snappedSubheading={<Text>{`As of ${date(to)}${unit ? ` · ${unit}` : ""}`}</Text>}
        />
      }
      headerArea={
        <DynamicPageHeader>
          <FilterBar hideToolbar hideFilterConfiguration>
            <FilterGroupItem filterKey="to" label="As of" required>
              <DatePicker
                accessibleName="As of"
                formatPattern="yyyy-MM-dd"
                value={to}
                onChange={(e) => e.target.value && setTo(e.target.value)}
              />
            </FilterGroupItem>
            <FilterGroupItem filterKey="compare" label="Comparison">
              <Select accessibleName="Comparison" onChange={(e) => setCompare(e.detail.selectedOption.dataset.value ?? "")}>
                {COMPARE.map((c) => (
                  <Option key={c.value} data-value={c.value} selected={c.value === compare}>
                    {c.text}
                  </Option>
                ))}
              </Select>
            </FilterGroupItem>
            <FilterGroupItem filterKey="zero" label="Show All Lines">
              <Switch accessibleName="Show All Lines" checked={showZero} onChange={(e) => setShowZero(e.target.checked)} />
            </FilterGroupItem>
            {reportingCode ? (
              <FilterGroupItem filterKey="currency" label="Currency">
                <Select
                  accessibleName="Currency"
                  onChange={(e) => setCurrency((e.detail.selectedOption.dataset.value as ReportCurrency) ?? "base")}
                >
                  <Option data-value="base" selected={currency === "base"}>
                    {parallels?.base_currency ?? "Base"}
                  </Option>
                  <Option data-value="reporting" selected={currency === "reporting"}>
                    {reportingCode}
                  </Option>
                </Select>
              </FilterGroupItem>
            ) : null}
            {dimensions
              .filter((d) => !d.blocked)
              .map((d) => (
                <FilterGroupItem key={d.code} filterKey={`dim-${d.code}`} label={d.name || d.code}>
                  <Select
                    accessibleName={d.name || d.code}
                    onChange={(e) => setDims({ ...dims, [d.code]: e.detail.selectedOption.dataset.value ?? "" })}
                  >
                    <Option data-value="" selected={!dims[d.code]}>
                      All
                    </Option>
                    {Object.entries(d.values).map(([code, v]) => (
                      <Option key={code} data-value={code} selected={dims[d.code] === code}>
                        {v.name ? `${code} ${v.name}` : code}
                      </Option>
                    ))}
                  </Select>
                </FilterGroupItem>
              ))}
          </FilterBar>
        </DynamicPageHeader>
      }
    >
      {loaded.error ? (
        <MessageStrip design="Negative" hideCloseButton style={{ marginBlockEnd: "0.5rem" }}>
          {loaded.error}
        </MessageStrip>
      ) : null}
      {unbalanced ? (
        <MessageStrip design="Critical" hideCloseButton style={{ marginBlockEnd: "0.5rem" }}>
          {`${check?.balanced === false ? "Not balanced" : "Not reconciled"}. Difference: ${(check?.difference ?? [])
            .map((d) => amountBlankZero(d, decimals) || "0.00")
            .join(", ")}`}
        </MessageStrip>
      ) : null}
      <AnalyticalTable
        key={Object.keys(expanded).join(",")}
        header={
          <Toolbar design="Transparent" style={{ borderBottom: "none" }}>
            <Title level="H5">{report?.title ?? "Balance Sheet"}</Title>
            <ToolbarSpacer />
            <ToolbarButton
              design="Transparent"
              icon="expand-all"
              tooltip="Expand All"
              accessibleName="Expand All"
              onClick={() => table.current?.toggleAllRowsExpanded?.(true)}
            />
            <ToolbarButton
              design="Transparent"
              icon="collapse-all"
              tooltip="Collapse All"
              accessibleName="Collapse All"
              onClick={() => table.current?.toggleAllRowsExpanded?.(false)}
            />
            <ToolbarButton
              design="Transparent"
              icon="excel-attachment"
              tooltip={monthly ? "Export is for one date only; choose another comparison" : "Export to Spreadsheet"}
              accessibleName="Export to Spreadsheet"
              disabled={monthly}
              onClick={() => void reportsApi.statementFile(book, "balance-sheet", query, "xlsx").then(saveFile)}
            />
            <ToolbarButton
              design="Transparent"
              icon="print"
              tooltip={monthly ? "Print is for one date only; choose another comparison" : "Print"}
              accessibleName="Print"
              disabled={monthly}
              onClick={() => void reportsApi.statementFile(book, "balance-sheet", query, "pdf").then(openFile)}
            />
          </Toolbar>
        }
        data={lines}
        columns={columns}
        isTreeTable
        tableHooks={TABLE_HOOKS}
        loading={loaded.loading}
        noDataText="No balances on this date."
        visibleRowCountMode="AutoWithEmptyRows"
        style={{ height: "calc(100vh - 16rem)" }}
        tableInstance={table as never}
        reactTableOptions={{ getRowId: (row: Line) => row.id, initialState: { expanded } }}
      />
    </DynamicPage>
  );
}
