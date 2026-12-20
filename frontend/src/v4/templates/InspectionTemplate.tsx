import { type ReactNode } from "react";
import {
  Button,
  makeStyles,
  mergeClasses,
  tokens,
} from "@fluentui/react-components";
import { ArrowLeftRegular } from "@fluentui/react-icons";
import type { DocumentAction } from "./DocumentTemplate";

export interface DocumentMetaRow {
  label: string;
  value: ReactNode;
  mono?: boolean;
}

export interface InspectionTemplateProps {
  onBack?: () => void;
  backLabel?: string;
  secondaryActions?: DocumentAction[];
  primaryAction?: DocumentAction;
  banner?: { tone: "error" | "success"; message: string } | null;
  documentTitle: string;
  statusStamp?: { label: string; tone: "draft" | "posted" | "reversed" } | null;
  narration?: string;
  companyName: string;
  metaRows: DocumentMetaRow[];
  children: ReactNode;
  taxSummary?: ReactNode;
  signatures?: { label: string; value?: string }[];
  auditFootnote?: ReactNode;
}

const useStyles = makeStyles({
  root: {
    display: "flex",
    flexDirection: "column",
  },
  // Quiet utility bar outside the printable document
  actionBar: {
    maxWidth: "1080px",
    width: "100%",
    display: "flex",
    alignItems: "center",
    justifyContent: "space-between",
    paddingBottom: "14px",
    borderBottom: `1px solid ${tokens.colorNeutralStroke2}`,
    marginBottom: "22px",
    columnGap: "12px",
    flexWrap: "wrap",
    rowGap: "8px",
    "@media print": {
      display: "none",
    },
  },
  actionRight: {
    display: "flex",
    alignItems: "center",
    columnGap: "6px",
    marginLeft: "auto",
  },
  banner: {
    maxWidth: "1080px",
    width: "100%",
    boxSizing: "border-box",
    padding: "9px 12px",
    marginBottom: "18px",
    fontSize: "13px",
    borderLeft: "3px solid",
    "@media print": {
      display: "none",
    },
  },
  bannerError: {
    borderLeftColor: "#DC2626",
    backgroundColor: "#FEF2F2",
    color: "#991B1B",
  },
  bannerSuccess: {
    borderLeftColor: "#059669",
    backgroundColor: "#ECFDF5",
    color: "#065F46",
  },
  // Manager.io-style clean printable accounting document sheet (zero cards, flat sharp-edged paper)
  docSheet: {
    maxWidth: "1080px",
    width: "100%",
    backgroundColor: "#FFFFFF",
    border: "1px solid #CBD5E1",
    padding: "36px 44px 30px 44px",
    boxSizing: "border-box",
    color: "#0F172A",
    "@media print": {
      border: "none",
      padding: 0,
      maxWidth: "100%",
    },
  },
  docHeader: {
    display: "flex",
    alignItems: "flex-start",
    justifyContent: "space-between",
    columnGap: "32px",
    paddingBottom: "20px",
    borderBottom: "2px solid #0F172A",
    marginBottom: "18px",
  },
  docHeaderLeft: {
    display: "flex",
    flexDirection: "column",
    rowGap: "8px",
    maxWidth: "60%",
  },
  docTitleRow: {
    display: "flex",
    alignItems: "center",
    columnGap: "12px",
  },
  docTitle: {
    fontSize: "23px",
    lineHeight: "28px",
    fontWeight: tokens.fontWeightBold,
    letterSpacing: "0.02em",
    color: "#0F172A",
    textTransform: "uppercase",
    margin: 0,
  },
  stamp: {
    fontSize: "11px",
    fontWeight: tokens.fontWeightBold,
    letterSpacing: "0.08em",
    textTransform: "uppercase",
    padding: "2px 7px",
    border: "1px solid",
  },
  stampDraft: {
    color: "#92400E",
    borderColor: "#D97706",
    backgroundColor: "#FFFBEB",
  },
  stampReversed: {
    color: "#991B1B",
    borderColor: "#DC2626",
    backgroundColor: "#FEF2F2",
  },
  narration: {
    fontSize: "13.5px",
    lineHeight: "20px",
    color: "#334155",
  },
  docHeaderRight: {
    display: "flex",
    flexDirection: "column",
    alignItems: "flex-end",
    rowGap: "8px",
    textAlign: "right",
  },
  companyName: {
    fontSize: "15px",
    fontWeight: tokens.fontWeightBold,
    color: "#0F172A",
  },
  metaTable: {
    borderCollapse: "collapse",
    fontSize: "12.5px",
  },
  metaLabel: {
    padding: "2px 14px 2px 0",
    color: "#64748B",
    fontWeight: tokens.fontWeightSemibold,
    textAlign: "right",
  },
  metaVal: {
    padding: "2px 0",
    color: "#0F172A",
    fontWeight: tokens.fontWeightMedium,
    textAlign: "right",
  },
  mono: {
    fontFamily: tokens.fontFamilyMonospace,
    fontVariantNumeric: "tabular-nums",
  },
  taxSummaryBlock: {
    marginTop: "16px",
    display: "flex",
    justifyContent: "flex-end",
  },
  signRow: {
    marginTop: "34px",
    paddingTop: "16px",
    borderTop: "1px solid #E2E8F0",
    display: "grid",
    gridTemplateColumns: "repeat(3, 1fr)",
    columnGap: "36px",
  },
  signCol: {
    display: "flex",
    flexDirection: "column",
    rowGap: "4px",
  },
  signLabel: {
    fontSize: "11px",
    color: "#64748B",
    textTransform: "uppercase",
    letterSpacing: "0.05em",
  },
  signVal: {
    fontSize: "13px",
    color: "#0F172A",
    minHeight: "20px",
    borderBottom: "1px solid #CBD5E1",
    paddingBottom: "4px",
  },
  auditFoot: {
    marginTop: "14px",
    display: "flex",
    justifyContent: "space-between",
    fontSize: "11.5px",
    color: "#94A3B8",
    fontFamily: tokens.fontFamilyMonospace,
  },
});

/**
 * Manager.io-style Read-Only Accounting Document View Template:
 * Separates slim top actions from a pure, monochrome, print-ready accounting document sheet.
 */
export function InspectionTemplate(props: InspectionTemplateProps) {
  const s = useStyles();

  return (
    <div className={s.root}>
      {/* Top Action Strip (outside the document sheet) */}
      <div className={s.actionBar}>
        <div>
          {props.onBack && (
            <Button size="small" appearance="subtle" icon={<ArrowLeftRegular />} onClick={props.onBack}>
              {props.backLabel ?? "Back"}
            </Button>
          )}
        </div>

        <div className={s.actionRight}>
          {props.secondaryActions?.map((act) => (
            <Button
              key={act.key}
              size="small"
              appearance="outline"
              icon={act.icon}
              disabled={act.disabled}
              onClick={act.onClick}
            >
              {act.label}
            </Button>
          ))}
          {props.primaryAction && (
            <Button
              size="small"
              appearance="primary"
              icon={props.primaryAction.icon}
              disabled={props.primaryAction.disabled}
              onClick={props.primaryAction.onClick}
            >
              {props.primaryAction.label}
            </Button>
          )}
        </div>
      </div>

      {props.banner && (
        <div
          className={mergeClasses(
            s.banner,
            props.banner.tone === "error" ? s.bannerError : s.bannerSuccess,
          )}
        >
          {props.banner.message}
        </div>
      )}

      {/* Pure Manager.io-style Printable Accounting Document */}
      <article className={s.docSheet}>
        <header className={s.docHeader}>
          <div className={s.docHeaderLeft}>
            <div className={s.docTitleRow}>
              <h1 className={s.docTitle}>{props.documentTitle}</h1>
              {props.statusStamp && props.statusStamp.tone !== "posted" && (
                <span
                  className={mergeClasses(
                    s.stamp,
                    props.statusStamp.tone === "draft" ? s.stampDraft : s.stampReversed,
                  )}
                >
                  {props.statusStamp.label}
                </span>
              )}
            </div>
            {props.narration && <div className={s.narration}>{props.narration}</div>}
          </div>

          <div className={s.docHeaderRight}>
            <div className={s.companyName}>{props.companyName}</div>
            <table className={s.metaTable}>
              <tbody>
                {props.metaRows.map((m, i) => (
                  <tr key={i}>
                    <td className={s.metaLabel}>{m.label}</td>
                    <td className={mergeClasses(s.metaVal, m.mono && s.mono)}>{m.value}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </header>

        {/* Flat Single Table with Dynamic Columns */}
        <div>{props.children}</div>

        {/* Optional Tax Breakdown Block (Manager.io style) */}
        {props.taxSummary && <div className={s.taxSummaryBlock}>{props.taxSummary}</div>}

        {/* Accounting Sign-off Lines */}
        {props.signatures && props.signatures.length > 0 && (
          <div className={s.signRow}>
            {props.signatures.map((sig, idx) => (
              <div key={idx} className={s.signCol}>
                <span className={s.signLabel}>{sig.label}</span>
                <span className={s.signVal}>{sig.value || ""}</span>
              </div>
            ))}
          </div>
        )}

        {props.auditFootnote && <div className={s.auditFoot}>{props.auditFootnote}</div>}
      </article>
    </div>
  );
}
