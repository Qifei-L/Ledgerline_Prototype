import { useEffect, useMemo, useState } from "react";
import { makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import { CheckmarkCircleRegular, CheckmarkRegular } from "@fluentui/react-icons";
import { fmtMoney, type NativeGlAccount, type NativeJournalPreviewOut } from "../api";
import { PopupTemplate, type PopupTabItem } from "../templates";

type PreviewTabKey = "gl" | "vat" | "bank" | "customer" | "vendor" | "fa";

export interface PostingPreviewPopupProps {
  open: boolean;
  onClose: () => void;
  preview: NativeJournalPreviewOut | null;
  glById: Map<number, NativeGlAccount>;
  busy?: boolean;
  onConfirmPost: () => void;
}

const DOC_TYPE_LABELS: Record<string, string> = {
  bank_entry: "Bank Ledger Entry",
  receipt: "Customer Receipt",
  payment: "Vendor Payment",
  invoice: "Invoice",
  credit_memo: "Credit Memo",
  acquisition: "Acquisition Cost",
  depreciation: "Depreciation",
  write_down: "Write-down",
  disposal: "Disposal",
};

const useStyles = makeStyles({
  table: {
    width: "100%",
    borderCollapse: "collapse",
    tableLayout: "fixed",
  },
  th: {
    padding: "9px 16px",
    fontSize: "12px",
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground3,
    borderBottom: `1px solid ${tokens.colorNeutralStroke2}`,
    backgroundColor: "#FFFFFF",
    textAlign: "left",
    position: "sticky",
    top: 0,
  },
  thRight: {
    textAlign: "right",
  },
  tr: {
    borderBottom: "1px solid #F1F5F9",
    ":hover": {
      backgroundColor: "#FAFBFD",
    },
  },
  td: {
    padding: "10px 16px",
    fontSize: "13px",
    color: tokens.colorNeutralForeground1,
    verticalAlign: "middle",
    overflow: "hidden",
    textOverflow: "ellipsis",
    whiteSpace: "nowrap",
  },
  tdNum: {
    padding: "10px 16px",
    textAlign: "right",
    fontFamily: tokens.fontFamilyMonospace,
    fontVariantNumeric: "tabular-nums",
    fontSize: "13.5px",
    whiteSpace: "nowrap",
  },
  tdTotalLabel: {
    padding: "10px 16px",
    fontWeight: tokens.fontWeightSemibold,
    borderTop: `1px solid ${tokens.colorNeutralForeground1}`,
    borderBottom: `3px double ${tokens.colorNeutralForeground1}`,
  },
  tdTotalNum: {
    padding: "10px 16px",
    textAlign: "right",
    fontFamily: tokens.fontFamilyMonospace,
    fontVariantNumeric: "tabular-nums",
    fontWeight: tokens.fontWeightBold,
    borderTop: `1px solid ${tokens.colorNeutralForeground1}`,
    borderBottom: `3px double ${tokens.colorNeutralForeground1}`,
  },
  emptyBox: {
    padding: "64px 24px",
    textAlign: "center",
    color: tokens.colorNeutralForeground3,
    fontSize: "13px",
  },
  footerOk: {
    display: "inline-flex",
    alignItems: "center",
    columnGap: "6px",
    color: "#059669",
    fontWeight: tokens.fontWeightMedium,
  },
});

export function PostingPreviewPopup(props: PostingPreviewPopupProps) {
  const s = useStyles();
  const [tab, setTab] = useState<PreviewTabKey>("gl");
  const pv = props.preview;

  useEffect(() => {
    if (props.open) setTab("gl");
  }, [props.open]);

  const vatLines = useMemo(() => pv?.vat_lines ?? [], [pv]);
  const subLines = useMemo(() => pv?.subledger_lines ?? [], [pv]);
  const bankLines = useMemo(() => subLines.filter((l) => l.subledger === "bank"), [subLines]);
  const custLines = useMemo(() => subLines.filter((l) => l.subledger === "customer"), [subLines]);
  const vendLines = useMemo(() => subLines.filter((l) => l.subledger === "vendor"), [subLines]);
  const faLines = useMemo(() => subLines.filter((l) => l.subledger === "fa"), [subLines]);

  const tabs: PopupTabItem[] = [
    { key: "gl", label: "G/L Entries", count: pv?.gl_lines.length ?? 0 },
    { key: "vat", label: "Tax (VAT)", count: vatLines.length },
    { key: "bank", label: "Bank Ledger", count: bankLines.length },
    { key: "customer", label: "Receivables (AR)", count: custLines.length },
    { key: "vendor", label: "Payables (AP)", count: vendLines.length },
    { key: "fa", label: "Fixed Assets", count: faLines.length },
  ];

  const activeSubRows =
    tab === "bank" ? bankLines : tab === "customer" ? custLines : tab === "vendor" ? vendLines : faLines;

  return (
    <PopupTemplate
      open={props.open}
      onClose={props.onClose}
      width="lg"
      title="Posting Preview"
      subtitle={pv ? `Voucher ${pv.voucher_no} · Non-persistent sandbox simulation` : ""}
      tabs={tabs}
      activeTab={tab}
      onTabChange={(k) => setTab(k as PreviewTabKey)}
      cancelLabel="Back to Edit"
      footerLeft={
        pv && (
          <span className={s.footerOk}>
            <CheckmarkCircleRegular fontSize={15} />
            <span>
              Balanced ({fmtMoney(pv.total_debit_lcy)} USD) · {pv.gl_lines.length} G/L, {vatLines.length} VAT,{" "}
              {subLines.length} Subledger
            </span>
          </span>
        )
      }
      primaryAction={{
        label: "Confirm & Post",
        icon: <CheckmarkRegular />,
        disabled: props.busy || !pv?.balanced,
        onClick: props.onConfirmPost,
      }}
    >
      {!pv ? (
        <div className={s.emptyBox}>No preview data</div>
      ) : tab === "gl" ? (
        <table className={s.table}>
          <thead>
            <tr>
              <th className={s.th} style={{ width: "215px" }}>
                G/L Account
              </th>
              <th className={s.th}>Description</th>
              <th className={s.th} style={{ width: "148px" }}>
                Origin
              </th>
              <th className={mergeClasses(s.th, s.thRight)} style={{ width: "126px" }}>
                Debit (USD)
              </th>
              <th className={mergeClasses(s.th, s.thRight)} style={{ width: "126px" }}>
                Credit (USD)
              </th>
            </tr>
          </thead>
          <tbody>
            {pv.gl_lines.map((gl, idx) => {
              const acc = props.glById.get(gl.account_id);
              const amt = Number(gl.amount);
              return (
                <tr key={idx} className={s.tr}>
                  <td className={s.td} title={`${acc?.code ?? gl.account_id} ${acc?.name ?? ""}`}>
                    <strong style={{ fontFamily: tokens.fontFamilyMonospace, marginRight: "8px" }}>
                      {acc?.code ?? gl.account_id}
                    </strong>
                    <span>{acc?.name ?? ""}</span>
                  </td>
                  <td className={s.td} style={{ color: tokens.colorNeutralForeground2 }} title={gl.description}>
                    {gl.description}
                  </td>
                  <td className={s.td} style={{ fontSize: "12px", color: gl.system_created ? "#0F766E" : "#64748B" }}>
                    {gl.system_created ? "Auto Control / Tax" : "Direct G/L"}
                  </td>
                  <td className={s.tdNum}>{amt > 0 ? fmtMoney(amt) : "—"}</td>
                  <td className={s.tdNum}>{amt < 0 ? fmtMoney(Math.abs(amt)) : "—"}</td>
                </tr>
              );
            })}
          </tbody>
          <tfoot>
            <tr>
              <td colSpan={3} className={s.tdTotalLabel}>
                Total G/L Posting
              </td>
              <td className={s.tdTotalNum}>{fmtMoney(pv.total_debit_lcy)}</td>
              <td className={s.tdTotalNum}>{fmtMoney(pv.total_credit_lcy)}</td>
            </tr>
          </tfoot>
        </table>
      ) : tab === "vat" ? (
        vatLines.length === 0 ? (
          <div className={s.emptyBox}>No VAT ledger entries generated for this journal entry</div>
        ) : (
          <table className={s.table}>
            <thead>
              <tr>
                <th className={s.th} style={{ width: "116px" }}>
                  Tax Code
                </th>
                <th className={s.th} style={{ width: "96px" }}>
                  Direction
                </th>
                <th className={s.th} style={{ width: "138px" }}>
                  Posting Setup
                </th>
                <th className={s.th}>Tax G/L Account</th>
                <th className={mergeClasses(s.th, s.thRight)} style={{ width: "118px" }}>
                  Tax Base (USD)
                </th>
                <th className={mergeClasses(s.th, s.thRight)} style={{ width: "114px" }}>
                  VAT Amount
                </th>
              </tr>
            </thead>
            <tbody>
              {vatLines.map((vl, idx) => {
                const taxAcc = vl.mapped_gl_account_id ? props.glById.get(vl.mapped_gl_account_id) : undefined;
                return (
                  <tr key={idx} className={s.tr}>
                    <td className={s.td} style={{ fontFamily: tokens.fontFamilyMonospace, fontWeight: 600 }}>
                      {vl.tax_type_code} ({Number(vl.rate_pct)}%)
                    </td>
                    <td className={s.td} style={{ color: "#0F766E", fontWeight: 600 }}>
                      {vl.direction === "input" ? "Input VAT" : "Output VAT"}
                    </td>
                    <td className={s.td} style={{ fontFamily: tokens.fontFamilyMonospace, fontSize: "12px" }}>
                      {vl.bus_group_code} × {vl.prod_group_code}
                    </td>
                    <td className={s.td} style={{ fontSize: "12.5px", color: "#0F766E" }}>
                      {taxAcc ? `${taxAcc.code} · ${taxAcc.name}` : "—"}
                    </td>
                    <td className={s.tdNum}>{fmtMoney(vl.base_amount)}</td>
                    <td className={s.tdNum}>{fmtMoney(vl.vat_amount)}</td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        )
      ) : activeSubRows.length === 0 ? (
        <div className={s.emptyBox}>No entries in this subledger for the current journal entry</div>
      ) : (
        <table className={s.table}>
          <thead>
            <tr>
              <th className={s.th} style={{ width: "225px" }}>
                Subledger Account
              </th>
              <th className={s.th} style={{ width: "150px" }}>
                Document Type
              </th>
              <th className={s.th} style={{ width: "130px" }}>
                Applies-to Doc.
              </th>
              <th className={s.th}>Mapped Control G/L</th>
              <th className={mergeClasses(s.th, s.thRight)} style={{ width: "136px" }}>
                Amount (USD)
              </th>
            </tr>
          </thead>
          <tbody>
            {activeSubRows.map((sl, idx) => {
              const ctrl = props.glById.get(sl.mapped_gl_account_id);
              const amt = Number(sl.amount_lcy);
              return (
                <tr key={idx} className={s.tr}>
                  <td className={s.td}>
                    <strong style={{ fontFamily: tokens.fontFamilyMonospace, marginRight: "8px" }}>{sl.code}</strong>
                    <span>{sl.name}</span>
                  </td>
                  <td className={s.td} style={{ fontSize: "12.5px", color: tokens.colorNeutralForeground2 }}>
                    {DOC_TYPE_LABELS[sl.doc_type] ?? sl.doc_type}
                  </td>
                  <td className={s.td} style={{ fontFamily: tokens.fontFamilyMonospace, fontSize: "12.5px" }}>
                    {sl.applies_to_doc_no || "—"}
                  </td>
                  <td className={s.td} style={{ fontSize: "12.5px", color: "#0F766E" }}>
                    {ctrl ? `${ctrl.code} · ${ctrl.name}` : sl.mapped_gl_account_id}
                  </td>
                  <td className={s.tdNum}>{amt > 0 ? `+${fmtMoney(amt)}` : fmtMoney(amt)}</td>
                </tr>
              );
            })}
          </tbody>
        </table>
      )}
    </PopupTemplate>
  );
}
