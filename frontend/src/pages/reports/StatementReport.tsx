import { useParams } from "react-router-dom";
import { MessageBar, MessageBarBody } from "@fluentui/react-components";
import { glApi } from "../../api/gl";
import { reportsApi, type ReportCurrency, type StatementKind, type StatementQuery, type StatementRow } from "../../api/reports";
import type { DrillTarget } from "../../lib/drill";
import { amountBlankZero } from "../../lib/format";
import { defaultAsOf, defaultPeriod } from "../../lib/period";
import { dimCount, dimsParam, type DimFilter } from "../../lib/report";
import type { LineKind } from "../../lib/reportView";
import { useLoad } from "../../lib/useLoad";
import { ReportPage, type ReportColumn } from "../../templates/ReportPage";
import { DimensionFilterFields, periodMoves, reportingCurrencyToggle, useReportOptions } from "./reportOptions";

export const STATEMENTS: Record<StatementKind, string> = {
  "balance-sheet": "Balance Sheet",
  "profit-and-loss": "Income Statement",
  "cash-flow": "Cash Flow Statement",
};

const COLUMN_DEFINITIONS = [
  { value: "", text: "None" },
  { value: "year-to-date", text: "Year to Date" },
  { value: "prior-year", text: "Prior Year" },
  { value: "year-to-date,prior-year", text: "Year to Date and Prior Year" },
];

interface Line {
  kind: LineKind;
  level: number;
  key: string;
  row: StatementRow;
  section: string;
}

function flatten(rows: StatementRow[], level: number, section: string, out: Line[]) {
  for (const r of rows) {
    if (r.kind === "section") {
      out.push({ kind: "group", level, key: r.id, row: r, section });
      const kids = r.children ?? [];
      flatten(
        kids.filter((c) => c.kind !== "subtotal"),
        level + 1,
        r.caption,
        out,
      );
      for (const c of kids.filter((k) => k.kind === "subtotal")) out.push({ kind: "subtotal", level, key: c.id, row: c, section });
    } else {
      out.push({ kind: r.kind === "account" ? "detail" : r.kind, level, key: r.id, row: r, section });
    }
  }
}

export function StatementReportPage() {
  const { book = "", kind = "balance-sheet" } = useParams();
  const statement = (kind in STATEMENTS ? kind : "balance-sheet") as StatementKind;
  const balance = statement === "balance-sheet";
  const { opts, setOpts, reset, run, recalculate } = useReportOptions(`statement-${statement}`, () => {
    const period = defaultPeriod();
    return {
      from: (balance ? null : period.from) as string | null,
      to: balance ? defaultAsOf() : period.to,
      compare: "",
      showZero: false,
      dims: {} as DimFilter,
      currency: "base" as ReportCurrency,
    };
  });

  const query: StatementQuery = {
    from: balance ? null : opts.from,
    to: opts.to,
    show_zero: opts.showZero,
    compare: opts.compare || undefined,
    dims: dimsParam(opts.dims),
    currency: opts.currency,
  };
  const setup = useLoad(() => Promise.all([glApi.dimensions(book), glApi.parallelCurrencies(book)]), [book]);
  const loaded = useLoad(
    () => reportsApi.statement(book, statement, query),
    [book, statement, query.from, opts.to, opts.compare, opts.showZero, query.dims, opts.currency, run],
  );
  const [dimensions, parallels] = setup.data ?? [[], null];
  const report = loaded.data;
  const title = report?.title ?? STATEMENTS[statement];
  const lines: Line[] = [];
  if (report) flatten(report.rows, 0, "", lines);

  const drill =
    (col: number) =>
    (l: Line): DrillTarget | null => {
      const c = report?.columns[col];
      const ids = l.row.account_ids ?? [];
      if (!c || ids.length === 0) return null;
      return { page: "gl-entries", filter: { account_ids: ids, from: c.from, to: c.to, dims: query.dims } };
    };

  const columns: ReportColumn<Line>[] = [
    { id: "no", header: "No.", code: true, value: (l) => l.row.account_no ?? "" },
    { id: "description", header: "Account", indent: true, hideable: false, value: (l) => l.row.caption },
    { id: "section", header: "Section", defaultHidden: true, value: (l) => l.section },
    ...(report?.columns ?? []).map(
      (c, i): ReportColumn<Line> => ({
        id: c.key,
        header: c.caption,
        format: "amount",
        decimals: report?.decimals ?? 2,
        value: (l) => l.row.amounts?.[i],
        drill: drill(i),
      }),
    ),
  ];

  return (
    <ReportPage
      caption="Financial Report"
      title={title}
      reportKey={`statement-${statement}`}
      onRecalculate={recalculate}
      period={periodMoves(opts, setOpts)}
      template="gl.financial-statements"
      print={() => reportsApi.statementFile(book, statement, query, "pdf")}
      excel={(view) => reportsApi.statementFile(book, statement, { ...query, ...view }, "xlsx")}
      exportData={() => reportsApi.statementData(book, statement, query)}
      onResetOptions={reset}
      // BACKEND-GAP(missing): Business Central's Definitions tab (Edit report / row / column
      // definition, Dimension perspective, Category, Introductory/closing paragraphs, Excel
      // Layouts, Schedules) and the Column tab are left out: the backend's statements are fixed,
      // with no stored row or column definitions.
      bar={{
        dates: { from: balance ? null : opts.from, to: opts.to, asOf: balance, onChange: (f, t) => setOpts({ from: balance ? null : f, to: t }) },
        compare: {
          value: opts.compare,
          choices: COLUMN_DEFINITIONS.filter((c) => !balance || !c.value.includes("year-to-date")),
          onChange: (v) => setOpts({ compare: v }),
        },
        filters:
          dimensions.length > 0
            ? {
                count: dimCount(opts.dims),
                content: <DimensionFilterFields dimensions={dimensions} value={opts.dims} onChange={(v) => setOpts({ dims: v })} />,
                onClear: () => setOpts({ dims: {} }),
              }
            : undefined,
        toggles: [
          { label: "Show All Lines", checked: opts.showZero, onChange: (v) => setOpts({ showZero: v }) },
          ...reportingCurrencyToggle(parallels?.reporting, opts.currency, (v) => setOpts({ currency: v })),
        ],
      }}
      heading={{ currency: report?.currency }}
      loading={loaded.loading && !report}
      error={loaded.error}
      table={
        report
          ? { label: title, rows: lines, columns, line: (l) => ({ kind: l.kind, level: l.level }), rowKey: (l) => l.key }
          : undefined
      }
    >
      {report?.check && (report.check.balanced === false || report.check.reconciled === false) && (
        <MessageBar intent="warning">
          <MessageBarBody>
            {report.check.balanced === false ? "Not balanced." : "Not reconciled."} Difference:{" "}
            {report.check.difference.map((d) => amountBlankZero(d) || "0.00").join(", ")}
          </MessageBarBody>
        </MessageBar>
      )}
    </ReportPage>
  );
}
