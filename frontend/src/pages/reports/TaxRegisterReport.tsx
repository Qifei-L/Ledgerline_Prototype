import { useParams } from "react-router-dom";
import { MessageBar, MessageBarBody } from "@fluentui/react-components";
import { reportsApi, type TaxRegisterQuery, type TaxRegisterRow } from "../../api/reports";
import { isDecimal, sumDecimals } from "../../lib/decimal";
import type { DrillTarget } from "../../lib/drill";
import { useBookLocalLanguage } from "../../lib/localLanguage";
import { defaultPeriod } from "../../lib/period";
import type { LineKind } from "../../lib/reportView";
import { useLoad } from "../../lib/useLoad";
import { BarChoice, BarText, ReportPage, type ReportColumn } from "../../templates/ReportPage";
import { periodMoves, useReportOptions } from "./reportOptions";

const TAX_KIND_TEXT: Record<string, string> = {
  vat: "VAT",
  wht: "Withholding Tax",
  other: "Other",
  non_tax: "Non-Taxable",
};

const DOC_TYPE_TEXT: Record<string, string> = {
  invoice: "Invoice",
  credit_memo: "Credit Memo",
  voucher: "Voucher",
  journal: "Journal",
  payment: "Payment",
  refund: "Refund",
};

interface Line {
  kind: LineKind;
  level: number;
  key: string;
  row: TaxRegisterRow | null;
  name: string;
  base: string | null;
  tax: string | null;
  gross: string | null;
  pbase: string | null;
  ptax: string | null;
}

const rateText = (rate: string) => (isDecimal(rate) ? String(Number(rate)) : rate);
const groupKey = (r: TaxRegisterRow) => `${r.tax_kind}|${r.tax_code}|${rateText(r.rate_pct)}|${r.business_group}`;
const groupName = (r: TaxRegisterRow) =>
  [`${r.tax_code} ${rateText(r.rate_pct)}%`, r.business_group].filter((x) => x && x.trim() !== "").join(" · ");

function sumLine(kind: LineKind, key: string, name: string, rows: TaxRegisterRow[], parallel: boolean): Line {
  const add = (pick: (r: TaxRegisterRow) => string | null | undefined) =>
    sumDecimals(rows.map((r) => pick(r) ?? "0").filter(isDecimal), 0);
  return {
    kind,
    level: 0,
    key,
    row: null,
    name,
    base: add((r) => r.base_amount),
    tax: add((r) => r.tax_amount),
    gross: add((r) => r.gross_amount),
    pbase: parallel ? add((r) => r.parallel_base_amount) : null,
    ptax: parallel ? add((r) => r.parallel_tax_amount) : null,
  };
}

function detailLine(r: TaxRegisterRow, level: number): Line {
  return {
    kind: "detail",
    level,
    key: `d:${r.seq}:${r.document_no}:${groupKey(r)}`,
    row: r,
    name: r.document_no,
    base: r.base_amount,
    tax: r.tax_amount,
    gross: r.gross_amount,
    pbase: r.parallel_base_amount ?? null,
    ptax: r.parallel_tax_amount ?? null,
  };
}

export function TaxRegisterReportPage(props: { kind: "sales" | "purchase" }) {
  const { book = "" } = useParams();
  const { localLang } = useBookLocalLanguage(book);
  const { opts, setOpts, reset, run, recalculate } = useReportOptions(`${props.kind}-tax-register`, () => ({
    ...defaultPeriod(),
    taxKind: "",
    taxCode: "",
    ratePct: "",
    businessGroup: "",
    docType: "",
    hasTin: "" as "" | "true" | "false",
    hideVoids: true,
    grouped: true,
  }));

  const query: TaxRegisterQuery = {
    from: opts.from,
    to: opts.to,
    tax_kind: opts.taxKind || undefined,
    tax_code: opts.taxCode.trim() || undefined,
    rate_pct: isDecimal(opts.ratePct) ? opts.ratePct.trim() : undefined,
    business_group: opts.businessGroup.trim() || undefined,
    document_type: opts.docType || undefined,
    has_tin: opts.hasTin === "" ? undefined : opts.hasTin === "true",
    hide_same_day_voids: opts.hideVoids,
    local_lang: localLang?.tag,
  };

  const sales = props.kind === "sales";
  const loaded = useLoad(
    () => (sales ? reportsApi.salesTaxRegister(book, query) : reportsApi.purchaseTaxRegister(book, query)),
    [
      book,
      props.kind,
      opts.from,
      opts.to,
      opts.taxKind,
      opts.taxCode,
      opts.ratePct,
      opts.businessGroup,
      opts.docType,
      opts.hasTin,
      opts.hideVoids,
      localLang?.tag,
      run,
    ],
  );
  const report = loaded.data;
  const title = sales ? "Sales Tax Register" : "Purchase Tax Register";
  const partyLabel = sales ? "Customer" : "Vendor";
  const baseCur = report?.base_currency ?? "";
  const parCur = report?.parallel_currency ?? null;
  const baseDecimals = report?.base_decimals ?? 2;
  const parDecimals = report?.parallel_decimals ?? 0;
  const localBadge = localLang?.shortCode ?? "Local";

  const lines: Line[] = [];
  if (report) {
    const parallel = Boolean(parCur);
    if (opts.grouped) {
      const groups = new Map<string, TaxRegisterRow[]>();
      for (const r of report.rows) {
        const k = groupKey(r);
        groups.set(k, [...(groups.get(k) ?? []), r]);
      }
      for (const [k, rows] of groups) {
        const name = groupName(rows[0]);
        lines.push({ kind: "group", level: 0, key: `g:${k}`, row: null, name, base: null, tax: null, gross: null, pbase: null, ptax: null });
        for (const r of rows) lines.push(detailLine(r, 1));
        lines.push(sumLine("subtotal", `t:${k}`, `Total ${name}`, rows, parallel));
      }
    } else {
      for (const r of report.rows) lines.push(detailLine(r, 0));
    }
    const kinds = [...new Set(report.rows.map((r) => r.tax_kind))];
    if (kinds.length > 1) {
      for (const k of kinds)
        lines.push(sumLine("total", `total:${k}`, `Total ${k.toUpperCase()}`, report.rows.filter((r) => r.tax_kind === k), parallel));
    } else {
      lines.push(sumLine("total", "total", "Total", report.rows, parallel));
    }
  }

  const findDoc = (l: Line): DrillTarget | null =>
    l.row ? { page: "find-entries", filter: { document_no: l.row.document_no, posting_date: l.row.posting_date } } : null;
  const money = (id: "base" | "tax" | "gross", header: string): ReportColumn<Line> => ({
    id,
    header: `${header} (${baseCur})`,
    format: "amount",
    decimals: baseDecimals,
    value: (l) => l[id],
  });
  const parallelMoney = (id: "pbase" | "ptax", header: string): ReportColumn<Line> => ({
    id,
    header: `${header} (${parCur})`,
    format: "amount",
    decimals: parDecimals,
    value: (l) => l[id],
  });
  const columns: ReportColumn<Line>[] = [
    { id: "doc", header: "Document No.", indent: true, hideable: false, value: (l) => l.name, drill: findDoc },
    { id: "seq", header: "#", value: (l) => (l.row ? String(l.row.seq) : "") },
    { id: "date", header: "VAT Date", format: "date", value: (l) => l.row?.vat_date },
    { id: "type", header: "Type", value: (l) => (l.row ? (DOC_TYPE_TEXT[l.row.document_type] ?? l.row.document_type) : "") },
    { id: "tin", header: "VAT Reg. No.", value: (l) => l.row?.party_vat_registration_no },
    { id: "local", header: `${partyLabel} (${localBadge})`, value: (l) => l.row?.party_name_local },
    { id: "en", header: `${partyLabel} (EN)`, value: (l) => l.row?.party_name_en },
    { id: "code", header: "Tax Type", value: (l) => (l.row ? `${l.row.tax_code} (${rateText(l.row.rate_pct)}%)` : "") },
    money("base", "Base"),
    money("tax", "Tax"),
    money("gross", "Gross"),
    ...(parCur ? [parallelMoney("pbase", "Base"), parallelMoney("ptax", "Tax")] : []),
  ];

  const fetchFile = (fmt: "pdf" | "xlsx") => () =>
    sales ? reportsApi.salesTaxRegisterFile(book, query, fmt) : reportsApi.purchaseTaxRegisterFile(book, query, fmt);

  return (
    <ReportPage
      caption={title}
      title={title}
      reportKey={`${props.kind}-tax-register`}
      onRecalculate={recalculate}
      period={periodMoves(opts, setOpts)}
      template={sales ? "tax.sales-book" : "tax.purchase-book"}
      print={fetchFile("pdf")}
      excel={fetchFile("xlsx")}
      exportData={() => (sales ? reportsApi.salesTaxRegisterData(book, query) : reportsApi.purchaseTaxRegisterData(book, query))}
      onResetOptions={reset}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
      bar={{
        dates: { from: opts.from, to: opts.to, onChange: (from, to) => setOpts({ from: from ?? opts.from, to }) },
        filters: {
          count: [opts.taxKind, opts.taxCode.trim(), opts.ratePct.trim(), opts.businessGroup.trim(), opts.docType, opts.hasTin].filter(
            Boolean,
          ).length,
          content: (
            <>
              <BarChoice
                label="Tax Kind"
                value={opts.taxKind}
                choices={[{ value: "", text: "All" }, ...Object.entries(TAX_KIND_TEXT).map(([value, text]) => ({ value, text }))]}
                onChange={(v) => setOpts({ taxKind: v })}
              />
              <BarText label="Tax Type" value={opts.taxCode} onCommit={(v) => setOpts({ taxCode: v })} />
              <BarText label="Rate %" value={opts.ratePct} onCommit={(v) => setOpts({ ratePct: v })} />
              <BarText label="Business Group" value={opts.businessGroup} onCommit={(v) => setOpts({ businessGroup: v })} />
              <BarChoice
                label="Document Type"
                value={opts.docType}
                choices={[
                  { value: "", text: "All" },
                  { value: "invoice", text: "Invoice" },
                  { value: "credit_memo", text: "Credit Memo" },
                  { value: "journal", text: "Journal" },
                ]}
                onChange={(v) => setOpts({ docType: v })}
              />
              <BarChoice
                label="VAT Reg. No. (TIN)"
                value={opts.hasTin}
                choices={[
                  { value: "", text: "All" },
                  { value: "true", text: "With TIN Only" },
                  { value: "false", text: "Without TIN Only" },
                ]}
                onChange={(v) => setOpts({ hasTin: v as "" | "true" | "false" })}
              />
            </>
          ),
          onClear: () => setOpts({ taxKind: "", taxCode: "", ratePct: "", businessGroup: "", docType: "", hasTin: "" }),
        },
        toggles: [
          { label: "Group by Tax Type", checked: opts.grouped, onChange: (v) => setOpts({ grouped: v }) },
          { label: "Hide Same-Day Voids", checked: opts.hideVoids, onChange: (v) => setOpts({ hideVoids: v }) },
        ],
      }}
      heading={{
        facts: report ? [{ label: "Documents", value: String(report.total_documents) }] : undefined,
      }}
      table={
        report
          ? { label: title, rows: lines, columns, line: (l) => ({ kind: l.kind, level: l.level }), rowKey: (l) => l.key }
          : undefined
      }
    >
      {report && report.hidden_void_doc_count > 0 && (
        <MessageBar intent="info">
          <MessageBarBody>
            {report.hidden_void_doc_count} same-day void pair(s) collapsed. Turn off "Hide Same-Day Voids" in More for the full audit trail.
          </MessageBarBody>
        </MessageBar>
      )}
    </ReportPage>
  );
}
