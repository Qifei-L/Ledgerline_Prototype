import { useMemo, useState } from "react";
import { useParams } from "react-router-dom";
import { glApi } from "../../api/gl";
import { reportsApi, type ReportCurrency, type TrialBalanceLine, type TrialBalanceQuery } from "../../api/reports";
import type { DrillTarget } from "../../lib/drill";
import { dimCount, dimsParam, type DimFilter } from "../../lib/report";
import { defaultPeriod, shiftPeriod } from "../../lib/period";
import { useLoad } from "../../lib/useLoad";
import { useRemembered } from "../../lib/useRemembered";
import { BarText, ReportPage, type ReportColumn } from "../../templates/ReportPage";
import { DimensionFilterFields, reportCurrencyCode, reportingCurrencyToggle } from "./reportOptions";

interface Options {
  from: string | null;
  to: string;
  excludeClosing: boolean;
  showZero: boolean;
  filter: string;
  currency: ReportCurrency;
  dims: DimFilter;
}

const lineOf = (l: TrialBalanceLine) => ({ kind: l.kind, level: l.level });
const keyOf = (l: TrialBalanceLine) => `${l.kind}:${l.no}:${l.name}`;

export function TrialBalanceReportPage() {
  const { book = "" } = useParams();
  const defaults = useMemo<Options>(() => {
    return { ...defaultPeriod(), excludeClosing: false, showZero: false, filter: "", currency: "base", dims: {} };
  }, []);
  const [opts, setOpts, resetOpts] = useRemembered("trial-balance", defaults);
  const [run, setRun] = useState(0);

  const query: TrialBalanceQuery = {
    from: opts.from,
    to: opts.to,
    exclude_closing: opts.excludeClosing,
    show_zero: opts.showZero,
    account_filter: opts.filter || undefined,
    dims: dimsParam(opts.dims),
    currency: opts.currency,
  };
  const parallels = useLoad(() => glApi.parallelCurrencies(book), [book]);
  const dimensions = useLoad(() => glApi.dimensions(book).catch(() => []), [book]);
  const loaded = useLoad(
    () => reportsApi.trialBalance(book, query),
    [book, opts.from, opts.to, opts.excludeClosing, opts.showZero, opts.filter, query.dims, opts.currency, run],
  );
  const tb = loaded.data;
  const decimals = tb?.decimals ?? 2;

  const drill = (balance: boolean) => (l: TrialBalanceLine): DrillTarget | null => {
    const ids = l.account_ids ?? [];
    if (ids.length === 0) return null;
    return {
      page: "gl-entries",
      filter: { account_ids: ids, from: balance ? null : opts.from, to: opts.to, dims: query.dims },
    };
  };
  const money = (id: keyof TrialBalanceLine & string, header: string, balance: boolean): ReportColumn<TrialBalanceLine> => ({
    id,
    header,
    format: "amount",
    decimals,
    value: (l) => l[id] as string,
    drill: drill(balance),
  });
  const columns: ReportColumn<TrialBalanceLine>[] = [
    { id: "no", header: "No.", code: true, value: (l) => l.no },
    { id: "name", header: "Account", indent: true, hideable: false, value: (l) => l.name },
    money("net_change_debit", "Net Change Debit", false),
    money("net_change_credit", "Net Change Credit", false),
    money("balance_debit", "Balance Debit", true),
    money("balance_credit", "Balance Credit", true),
  ];

  const move = (step: 1 | -1) => {
    const next = shiftPeriod(opts.from, opts.to, step);
    setOpts({ from: next.from, to: next.to });
  };

  return (
    <ReportPage
      caption="Report"
      title="Trial Balance"
      reportKey="trial-balance"
      onRecalculate={() => setRun((n) => n + 1)}
      period={{ previous: () => move(-1), next: () => move(1) }}
      template="gl.trial-balance"
      print={() => reportsApi.trialBalanceFile(book, query, "pdf")}
      excel={(view) => reportsApi.trialBalanceFile(book, { ...query, ...view }, "xlsx")}
      exportData={() => reportsApi.trialBalanceData(book, query)}
      onResetOptions={resetOpts}
      bar={{
        dates: { from: opts.from, to: opts.to, onChange: (f, t) => setOpts({ from: f, to: t }) },
        filters: {
          count: (opts.filter ? 1 : 0) + dimCount(opts.dims),
          content: (
            <>
              <BarText label="No. Filter" placeholder="e.g. 1000..1999" value={opts.filter} onCommit={(v) => setOpts({ filter: v })} />
              <DimensionFilterFields dimensions={dimensions.data ?? []} value={opts.dims} onChange={(v) => setOpts({ dims: v })} />
            </>
          ),
          onClear: () => setOpts({ filter: "", dims: {} }),
        },
        toggles: [
          { label: "Exclude Closing Entries", checked: opts.excludeClosing, onChange: (v) => setOpts({ excludeClosing: v }) },
          { label: "Show All Lines", checked: opts.showZero, onChange: (v) => setOpts({ showZero: v }) },
          ...reportingCurrencyToggle(parallels.data?.reporting, opts.currency, (v) => setOpts({ currency: v })),
        ],
      }}
      heading={{ currency: reportCurrencyCode(parallels.data?.reporting, opts.currency) }}
      loading={loaded.loading && !tb}
      error={loaded.error}
      table={tb ? { label: "Trial Balance", rows: tb.lines, columns, line: lineOf, rowKey: keyOf } : undefined}
    />
  );
}
