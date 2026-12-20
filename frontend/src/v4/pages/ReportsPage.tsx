import { useCallback, useEffect, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import {
  fmtMoney,
  v4Api,
  type NativeEvaluatedReport,
  type NativeTrialBalanceReport,
} from "../api";
import {
  ReportTemplate,
  type ReportSheetColumn,
  type ReportSheetRow,
} from "../templates";

type ReportKind = "income-statement" | "balance-sheet" | "trial-balance";

const REPORT_SWITCHER = [
  { key: "income-statement", label: "Income Statement" },
  { key: "balance-sheet", label: "Balance Sheet" },
  { key: "trial-balance", label: "Trial Balance" },
];

export default function ReportsPage({ kind }: { kind: ReportKind }) {
  const { book = "DEFAULT" } = useParams();
  const navigate = useNavigate();

  const [preset, setPreset] = useState<"month" | "quarter" | "ytd" | "custom">("ytd");
  const [fromDate, setFromDate] = useState("2026-01-01");
  const [toDate, setToDate] = useState("2026-12-31");
  const [includeZero, setIncludeZero] = useState(false);
  const [tick, setTick] = useState(0);

  const [loading, setLoading] = useState(true);
  const [evalRpt, setEvalRpt] = useState<NativeEvaluatedReport | null>(null);
  const [tbRpt, setTbRpt] = useState<NativeTrialBalanceReport | null>(null);

  const handlePreset = (p: "month" | "quarter" | "ytd") => {
    setPreset(p);
    if (p === "month") {
      setFromDate("2026-12-01");
      setToDate("2026-12-31");
    } else if (p === "quarter") {
      setFromDate("2026-10-01");
      setToDate("2026-12-31");
    } else {
      setFromDate("2026-01-01");
      setToDate("2026-12-31");
    }
  };

  useEffect(() => {
    let alive = true;
    setLoading(true);
    if (kind === "trial-balance") {
      v4Api
        .runTrialBalance(book, { fromDate, toDate, includeZero })
        .then((res) => {
          if (alive) {
            setTbRpt(res);
            setEvalRpt(null);
          }
        })
        .finally(() => {
          if (alive) setLoading(false);
        });
    } else {
      const code = kind === "income-statement" ? "STD-IS" : "STD-BS";
      v4Api
        .runFinancialReport(book, code, { fromDate, toDate, includeZero })
        .then((res) => {
          if (alive) {
            setEvalRpt(res);
            setTbRpt(null);
          }
        })
        .finally(() => {
          if (alive) setLoading(false);
        });
    }
    return () => {
      alive = false;
    };
  }, [book, kind, fromDate, toDate, includeZero, tick]);

  const drillToAccount = useCallback(
    (accountCode: string) => {
      if (!accountCode) return;
      navigate(`/v4/b/${encodeURIComponent(book)}/entries?account=${encodeURIComponent(accountCode)}`);
    },
    [book, navigate],
  );

  let title = "Income Statement";
  let currencyCode = "USD";
  let balanced: boolean | undefined = undefined;
  let columns: ReportSheetColumn[] = [];
  let rows: ReportSheetRow[] = [];

  if (kind === "trial-balance" && tbRpt) {
    title = "Trial Balance";
    currencyCode = tbRpt.currency_code;
    balanced = tbRpt.summary.is_balanced;
    columns = [
      { key: "name", label: "Account", align: "left" },
      { key: "open", label: "Opening Balance", align: "right" },
      { key: "dr", label: "Period Debit", align: "right" },
      { key: "cr", label: "Period Credit", align: "right" },
      { key: "close", label: "Closing Balance", align: "right" },
    ];
    rows = tbRpt.items.map((r) => ({
      id: r.account_code,
      kind: "account",
      code: r.account_code,
      label: r.account_name,
      indent: 0,
      values: [
        fmtMoney(r.opening_balance, true),
        fmtMoney(r.period_debit, true),
        fmtMoney(r.period_credit, true),
        fmtMoney(r.closing_balance, false),
      ],
      onDrillDown: () => drillToAccount(r.account_code),
    }));
    rows.push({
      id: "TB_TOTAL",
      kind: "total",
      label: "Total",
      values: [
        fmtMoney(tbRpt.summary.total_opening),
        fmtMoney(tbRpt.summary.total_period_debit),
        fmtMoney(tbRpt.summary.total_period_credit),
        fmtMoney(tbRpt.summary.total_closing),
      ],
    });
  } else if (evalRpt) {
    title = kind === "income-statement" ? "Income Statement" : "Balance Sheet";
    currencyCode = evalRpt.currency_code;
    columns = [
      { key: "label", label: "Line Item", align: "left" },
      ...evalRpt.columns.map((c) => ({ key: c.col_no, label: c.label, align: "right" as const })),
    ];

    let currentSection: string | undefined;
    const byRowNo = new Map<string, number>();

    rows = evalRpt.items.map((it) => {
      byRowNo.set(it.row_no, Number(it.primary_amount ?? 0));

      if (it.row_type === "heading") {
        currentSection = it.row_no;
        return {
          id: it.row_no,
          kind: "section",
          label: it.label,
          values: [],
        };
      }
      const mappedKind: ReportSheetRow["kind"] =
        it.row_type === "total"
          ? "total"
          : it.row_type === "formula" || it.row_type === "subtotal"
            ? "subtotal"
            : "account";

      return {
        id: it.row_no,
        kind: mappedKind,
        code: it.account_code || undefined,
        label: it.label.replace(/^\d+\s*-\s*/, ""),
        indent: it.indent,
        sectionId: mappedKind === "account" ? currentSection : undefined,
        values: evalRpt.columns.map((c) =>
          fmtMoney(it.values[c.col_no] ?? it.primary_amount, mappedKind === "account"),
        ),
        onDrillDown: it.account_code ? () => drillToAccount(it.account_code) : undefined,
      };
    });

    if (kind === "balance-sheet") {
      const diff = byRowNo.get("DIFF") ?? 0;
      balanced = Math.abs(diff) < 0.01;
    }
  }

  const exportKind = kind === "trial-balance" ? "TRIAL-BALANCE" : kind === "income-statement" ? "STD-IS" : "STD-BS";

  return (
    <ReportTemplate
      switcher={{
        items: REPORT_SWITCHER,
        activeKey: kind,
        onChange: (next) => navigate(`/v4/b/${encodeURIComponent(book)}/reports/${next}`),
      }}
      title={title}
      companyName="Ledgerline Trading Co., Ltd."
      periodLabel={kind === "balance-sheet" ? `As of ${toDate}` : `${fromDate} to ${toDate}`}
      currencyCode={currencyCode}
      balanced={balanced}
      fromDate={fromDate}
      toDate={toDate}
      hideFromDate={kind === "balance-sheet"}
      onFromDateChange={(v) => {
        setPreset("custom");
        setFromDate(v);
      }}
      onToDateChange={(v) => {
        setPreset("custom");
        setToDate(v);
      }}
      onPresetSelect={kind === "balance-sheet" ? undefined : handlePreset}
      activePreset={preset}
      includeZero={includeZero}
      onIncludeZeroChange={setIncludeZero}
      onRefresh={() => setTick((n) => n + 1)}
      onExportExcel={() =>
        window.open(v4Api.downloadExportUrl(exportKind, "xlsx", { fromDate, toDate, includeZero }), "_blank")
      }
      onExportPdf={() =>
        window.open(v4Api.downloadExportUrl(exportKind, "pdf", { fromDate, toDate, includeZero }), "_blank")
      }
      columns={columns}
      rows={rows}
      loading={loading}
    />
  );
}
