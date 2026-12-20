import { useParams, useSearchParams } from "react-router-dom";
import { glApi } from "../../api/gl";
import { reportsApi, type DetailTrialBalanceQuery, type ReportCurrency } from "../../api/reports";
import type { DrillTarget } from "../../lib/drill";
import { defaultPeriod } from "../../lib/period";
import { dimCount, dimsParam, type DimFilter } from "../../lib/report";
import type { LineKind } from "../../lib/reportView";
import { useLoad } from "../../lib/useLoad";
import { BarText, ReportPage, type ReportColumn } from "../../templates/ReportPage";
import { DimensionFilterFields, periodMoves, reportCurrencyCode, reportingCurrencyToggle, useReportOptions } from "./reportOptions";

interface Line {
  kind: LineKind;
  level: number;
  key: string;
  accountId: number | null;
  no: string;
  name: string;
  date: string;
  doc: string;
  desc: string;
  debit: string | null;
  credit: string | null;
  balance: string | null;
}

export function DetailTrialBalanceReportPage() {
  const { book = "" } = useParams();
  const [params] = useSearchParams();
  const urlFilter = params.get("account_filter");
  const { opts, setOpts, reset, run, recalculate } = useReportOptions("detail-trial-balance", () => {
    return {
      ...defaultPeriod(),
      includeClosing: false,
      includeReversed: true,
      excludeBalanceOnly: false,
      filter: "",
      dims: {} as DimFilter,
      currency: "base" as ReportCurrency,
    };
  });
  const filter = urlFilter ?? opts.filter;

  const query: DetailTrialBalanceQuery = {
    from: opts.from,
    to: opts.to,
    include_closing: opts.includeClosing,
    include_reversed: opts.includeReversed,
    exclude_balance_only: opts.excludeBalanceOnly,
    account_filter: filter || undefined,
    dims: dimsParam(opts.dims),
    currency: opts.currency,
  };
  const dimensions = useLoad(() => glApi.dimensions(book), [book]);
  const parallels = useLoad(() => glApi.parallelCurrencies(book), [book]);
  const loaded = useLoad(
    () => reportsApi.detailTrialBalance(book, query),
    [
      book,
      opts.from,
      opts.to,
      opts.includeClosing,
      opts.includeReversed,
      opts.excludeBalanceOnly,
      filter,
      query.dims,
      opts.currency,
      run,
    ],
  );
  const data = loaded.data;
  const decimals = data?.decimals ?? 2;

  const lines: Line[] = [];
  if (data) {
    for (const a of data.accounts) {
      const id = a.account_id ?? null;
      lines.push({
        kind: "group",
        level: 0,
        key: `a${a.no}`,
        accountId: id,
        no: a.no,
        name: a.name,
        date: "",
        doc: "",
        desc: "",
        debit: null,
        credit: null,
        balance: null,
      });
      lines.push({
        kind: "detail",
        level: 1,
        key: `a${a.no}:o`,
        accountId: id,
        no: "",
        name: "",
        date: "",
        doc: "",
        desc: "Opening Balance",
        debit: null,
        credit: null,
        balance: a.opening,
      });
      a.entries.forEach((e, i) =>
        lines.push({
          kind: "detail",
          level: 1,
          key: `a${a.no}:${i}`,
          accountId: id,
          no: "",
          name: "",
          date: e.date,
          doc: e.document_id,
          desc: e.description,
          debit: e.debit,
          credit: e.credit,
          balance: e.balance,
        }),
      );
      lines.push({
        kind: "subtotal",
        level: 0,
        key: `a${a.no}:t`,
        accountId: id,
        no: "",
        name: "",
        date: "",
        doc: "",
        desc: `Total ${a.no} ${a.name}`,
        debit: a.debit,
        credit: a.credit,
        balance: a.closing,
      });
    }
    lines.push({
      kind: "total",
      level: 0,
      key: "total",
      accountId: null,
      no: "",
      name: "",
      date: "",
      doc: "",
      desc: "Total",
      debit: data.total_debit,
      credit: data.total_credit,
      balance: null,
    });
  }

  const drill = (l: Line): DrillTarget | null =>
    l.accountId === null
      ? null
      : {
          page: "gl-entries",
          filter: {
            account_ids: [l.accountId],
            from: opts.from,
            to: opts.to,
            dims: query.dims,
            document_no: l.doc || undefined,
          },
        };
  const columns: ReportColumn<Line>[] = [
    { id: "no", header: "No.", code: true, value: (l) => l.no },
    {
      id: "name",
      header: "Account / Description",
      indent: true,
      hideable: false,
      exportIds: ["name", "desc"],
      value: (l) => (l.kind === "group" ? l.name : l.desc),
      drill: (l) => (l.kind === "group" ? drill(l) : null),
    },
    { id: "date", header: "Posting Date", format: "date", value: (l) => l.date },
    { id: "doc", header: "Document No.", value: (l) => l.doc, drill: (l) => (l.doc ? drill(l) : null) },
    { id: "debit", header: "Debit Amount", format: "amount", decimals, value: (l) => l.debit, drill },
    { id: "credit", header: "Credit Amount", format: "amount", decimals, value: (l) => l.credit, drill },
    { id: "balance", header: "Balance", format: "amount", decimals, value: (l) => l.balance },
  ];

  return (
    <ReportPage
      caption="Report"
      title={data?.title ?? "Detail Trial Balance"}
      reportKey="detail-trial-balance"
      onRecalculate={recalculate}
      period={periodMoves(opts, setOpts)}
      template="gl.detail-trial-balance"
      print={() => reportsApi.detailTrialBalanceFile(book, query, "pdf")}
      excel={(view) => reportsApi.detailTrialBalanceFile(book, { ...query, ...view }, "xlsx")}
      exportData={() => reportsApi.detailTrialBalanceData(book, query)}
      onResetOptions={reset}
      bar={{
        dates: { from: opts.from, to: opts.to, onChange: (f, t) => setOpts({ from: f ?? opts.from, to: t }) },
        filters: {
          count: (filter ? 1 : 0) + dimCount(opts.dims),
          content: (
            <>
              <BarText label="No. Filter" placeholder="e.g. 1000..1999" value={filter} onCommit={(v) => setOpts({ filter: v })} />
              <DimensionFilterFields dimensions={dimensions.data ?? []} value={opts.dims} onChange={(v) => setOpts({ dims: v })} />
            </>
          ),
          onClear: () => setOpts({ filter: "", dims: {} }),
        },
        toggles: [
          { label: "Include Closing Entries", checked: opts.includeClosing, onChange: (v) => setOpts({ includeClosing: v }) },
          { label: "Include Reversed Entries", checked: opts.includeReversed, onChange: (v) => setOpts({ includeReversed: v }) },
          {
            label: "Exclude Accounts with Balance Only",
            checked: opts.excludeBalanceOnly,
            onChange: (v) => setOpts({ excludeBalanceOnly: v }),
          },
          ...reportingCurrencyToggle(parallels.data?.reporting, opts.currency, (v) => setOpts({ currency: v })),
        ],
      }}
      heading={{ currency: reportCurrencyCode(parallels.data?.reporting, opts.currency) }}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
      table={
        data
          ? {
              label: "Detail Trial Balance",
              rows: lines,
              columns,
              line: (l) => ({ kind: l.kind, level: l.level }),
              rowKey: (l) => l.key,
            }
          : undefined
      }
    />
  );
}
