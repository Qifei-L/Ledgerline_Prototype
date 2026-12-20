import { useState, type ReactNode } from "react";
import {
  Button,
  Input,
  Spinner,
  Switch,
  Tab,
  TabList,
  Text,
  makeStyles,
  mergeClasses,
  tokens,
} from "@fluentui/react-components";
import {
  ArrowClockwiseRegular,
  ArrowDownloadRegular,
  CheckmarkCircleRegular,
  ChevronDownRegular,
  ChevronRightRegular,
  DocumentPdfRegular,
} from "@fluentui/react-icons";

export interface ReportSheetColumn {
  key: string;
  label: string;
  align?: "left" | "right";
}

export interface ReportSheetRow {
  id: string;
  kind: "section" | "account" | "subtotal" | "total";
  code?: string;
  label: string;
  indent?: number;
  sectionId?: string;
  values: string[];
  onDrillDown?: () => void;
}

export interface ReportSwitcherItem {
  key: string;
  label: string;
}

export interface ReportTemplateProps {
  switcher?: {
    items: ReportSwitcherItem[];
    activeKey: string;
    onChange: (key: string) => void;
  };
  title: string;
  companyName: string;
  periodLabel: string;
  currencyCode: string;
  balanced?: boolean;
  fromDate?: string;
  toDate: string;
  hideFromDate?: boolean;
  onFromDateChange?: (v: string) => void;
  onToDateChange: (v: string) => void;
  onPresetSelect?: (preset: "month" | "quarter" | "ytd") => void;
  activePreset?: "month" | "quarter" | "ytd" | "custom";
  includeZero: boolean;
  onIncludeZeroChange: (v: boolean) => void;
  onRefresh: () => void;
  onExportExcel: () => void;
  onExportPdf: () => void;
  columns: ReportSheetColumn[];
  rows: ReportSheetRow[];
  loading?: boolean;
  footerNote?: ReactNode;
}

const useStyles = makeStyles({
  root: {
    display: "flex",
    flexDirection: "column",
  },
  headerRow: {
    display: "flex",
    alignItems: "center",
    justifyContent: "space-between",
    columnGap: "16px",
    paddingBottom: "10px",
  },
  titleGroup: {
    display: "flex",
    alignItems: "center",
    columnGap: "12px",
  },
  title: {
    fontSize: "20px",
    lineHeight: "26px",
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground1,
    letterSpacing: "-0.01em",
  },
  balanceText: {
    display: "inline-flex",
    alignItems: "center",
    columnGap: "4px",
    fontSize: "12.5px",
    color: "#059669",
    fontWeight: tokens.fontWeightMedium,
  },
  unbalancedText: {
    color: "#DC2626",
  },
  actions: {
    display: "flex",
    alignItems: "center",
    columnGap: "8px",
  },
  tabsRow: {
    borderBottom: `1px solid ${tokens.colorNeutralStroke2}`,
    marginBottom: "12px",
  },
  paramStrip: {
    display: "flex",
    alignItems: "center",
    justifyContent: "space-between",
    paddingBottom: "14px",
    borderBottom: `1.5px solid ${tokens.colorNeutralForeground1}`,
    columnGap: "16px",
    flexWrap: "wrap",
    rowGap: "8px",
  },
  paramLeft: {
    display: "flex",
    alignItems: "center",
    columnGap: "12px",
    flexWrap: "wrap",
  },
  presets: {
    display: "inline-flex",
    alignItems: "center",
    columnGap: "2px",
  },
  presetBtn: {
    border: "none",
    backgroundColor: "transparent",
    color: tokens.colorNeutralForeground2,
    fontSize: "12.5px",
    padding: "4px 9px",
    borderRadius: "4px",
    cursor: "pointer",
    ":hover": {
      backgroundColor: "#F1F5F9",
      color: tokens.colorNeutralForeground1,
    },
  },
  presetBtnActive: {
    backgroundColor: "#E6F4F2",
    color: "#0F766E",
    fontWeight: tokens.fontWeightSemibold,
  },
  dateGroup: {
    display: "inline-flex",
    alignItems: "center",
    columnGap: "6px",
    fontSize: "12.5px",
    color: tokens.colorNeutralForeground3,
  },
  dateInput: {
    width: "132px",
  },
  paramRight: {
    display: "flex",
    alignItems: "center",
    columnGap: "14px",
    fontSize: "12.5px",
    color: tokens.colorNeutralForeground3,
  },
  metaStrip: {
    display: "flex",
    alignItems: "center",
    justifyContent: "space-between",
    padding: "10px 4px 6px 4px",
    fontSize: "12.5px",
    color: tokens.colorNeutralForeground3,
  },
  table: {
    width: "100%",
    borderCollapse: "collapse",
  },
  th: {
    padding: "8px 8px",
    fontSize: "12px",
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground3,
    borderBottom: `1px solid ${tokens.colorNeutralStroke2}`,
    textAlign: "left",
  },
  thRight: {
    textAlign: "right",
  },
  trSection: {
    cursor: "pointer",
    ":hover": {
      backgroundColor: "#FAFBFD",
    },
  },
  tdSection: {
    paddingTop: "16px",
    paddingBottom: "6px",
    paddingLeft: "4px",
    fontSize: "13.5px",
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground1,
  },
  trAccount: {
    borderBottom: "1px solid #F1F5F9",
    ":hover": {
      backgroundColor: "#F8FAFC",
    },
  },
  tdLabel: {
    padding: "8px 8px",
    fontSize: "13.5px",
    color: tokens.colorNeutralForeground1,
  },
  codeText: {
    display: "inline-block",
    width: "56px",
    fontFamily: tokens.fontFamilyMonospace,
    fontSize: "12.5px",
    color: tokens.colorNeutralForeground3,
  },
  tdNum: {
    padding: "8px 8px",
    textAlign: "right",
    fontFamily: tokens.fontFamilyMonospace,
    fontVariantNumeric: "tabular-nums",
    fontSize: "13.5px",
    color: tokens.colorNeutralForeground1,
    whiteSpace: "nowrap",
  },
  drillLink: {
    color: tokens.colorBrandForeground1,
    cursor: "pointer",
    ":hover": {
      textDecorationLine: "underline",
    },
  },
  tdSubtotal: {
    padding: "9px 8px",
    fontWeight: tokens.fontWeightSemibold,
    borderTop: `1px solid ${tokens.colorNeutralStroke1}`,
    borderBottom: `1px solid ${tokens.colorNeutralStroke2}`,
    color: tokens.colorNeutralForeground1,
  },
  tdTotal: {
    padding: "11px 8px",
    fontWeight: tokens.fontWeightBold,
    fontSize: "14px",
    color: tokens.colorNeutralForeground1,
    borderTop: `1px solid ${tokens.colorNeutralForeground1}`,
    borderBottom: `3px double ${tokens.colorNeutralForeground1}`,
  },
  stateBox: {
    padding: "56px 16px",
    display: "flex",
    justifyContent: "center",
  },
  footer: {
    marginTop: "14px",
    display: "flex",
    justifyContent: "space-between",
    fontSize: "12px",
    color: tokens.colorNeutralForeground3,
  },
});

export function ReportTemplate(props: ReportTemplateProps) {
  const s = useStyles();
  const [collapsedSections, setCollapsedSections] = useState<Record<string, boolean>>({});

  const toggleSection = (id: string) => {
    setCollapsedSections((prev) => ({ ...prev, [id]: !prev[id] }));
  };

  return (
    <div className={s.root}>
      <div className={s.headerRow}>
        <div className={s.titleGroup}>
          <Text as="h1" className={s.title}>
            {props.title}
          </Text>
          {props.balanced !== undefined && (
            <span className={mergeClasses(s.balanceText, !props.balanced && s.unbalancedText)}>
              <CheckmarkCircleRegular fontSize={15} />
              <span>{props.balanced ? "Balanced" : "Out of Balance"}</span>
            </span>
          )}
        </div>

        <div className={s.actions}>
          <Button size="medium" appearance="subtle" icon={<ArrowDownloadRegular />} onClick={props.onExportExcel}>
            Export Excel
          </Button>
          <Button size="medium" appearance="primary" icon={<DocumentPdfRegular />} onClick={props.onExportPdf}>
            Export PDF
          </Button>
        </div>
      </div>

      {props.switcher && (
        <div className={s.tabsRow}>
          <TabList
            size="small"
            selectedValue={props.switcher.activeKey}
            onTabSelect={(_, d) => props.switcher?.onChange(String(d.value))}
          >
            {props.switcher.items.map((it) => (
              <Tab key={it.key} value={it.key}>
                {it.label}
              </Tab>
            ))}
          </TabList>
        </div>
      )}

      <div className={s.paramStrip}>
        <div className={s.paramLeft}>
          {props.onPresetSelect && (
            <div className={s.presets}>
              {(
                [
                  ["month", "This Month"],
                  ["quarter", "This Quarter"],
                  ["ytd", "YTD"],
                ] as const
              ).map(([key, label]) => (
                <button
                  key={key}
                  type="button"
                  className={mergeClasses(s.presetBtn, props.activePreset === key && s.presetBtnActive)}
                  onClick={() => props.onPresetSelect?.(key)}
                >
                  {label}
                </button>
              ))}
            </div>
          )}

          <div className={s.dateGroup}>
            {!props.hideFromDate && props.onFromDateChange && (
              <>
                <Input
                  type="date"
                  size="small"
                  appearance="underline"
                  className={s.dateInput}
                  value={props.fromDate ?? ""}
                  onChange={(_, d) => props.onFromDateChange?.(d.value)}
                />
                <span>to</span>
              </>
            )}
            {props.hideFromDate && <span>As of</span>}
            <Input
              type="date"
              size="small"
              appearance="underline"
              className={s.dateInput}
              value={props.toDate}
              onChange={(_, d) => props.onToDateChange(d.value)}
            />
          </div>
        </div>

        <div className={s.paramRight}>
          <Switch
            label="Include zero balances"
            checked={props.includeZero}
            onChange={(_, d) => props.onIncludeZeroChange(d.checked)}
          />
          <Button size="small" appearance="subtle" icon={<ArrowClockwiseRegular />} onClick={props.onRefresh}>
            Refresh
          </Button>
        </div>
      </div>

      <div className={s.metaStrip}>
        <span>Entity: {props.companyName}</span>
        <span>
          {props.periodLabel} · Currency: {props.currencyCode}
        </span>
      </div>

      {props.loading ? (
        <div className={s.stateBox}>
          <Spinner size="small" label="Calculating…" />
        </div>
      ) : (
        <table className={s.table}>
          <thead>
            <tr>
              {props.columns.map((c) => (
                <th key={c.key} className={mergeClasses(s.th, c.align === "right" && s.thRight)}>
                  {c.label}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {props.rows.map((row) => {
              if (row.kind === "section") {
                const isCollapsed = Boolean(collapsedSections[row.id]);
                return (
                  <tr key={row.id} className={s.trSection} onClick={() => toggleSection(row.id)}>
                    <td colSpan={props.columns.length} className={s.tdSection}>
                      <span style={{ display: "inline-flex", alignItems: "center", columnGap: "6px" }}>
                        {isCollapsed ? <ChevronRightRegular /> : <ChevronDownRegular />}
                        <span>{row.label}</span>
                      </span>
                    </td>
                  </tr>
                );
              }

              if (row.sectionId && collapsedSections[row.sectionId] && row.kind === "account") {
                return null;
              }

              const isSub = row.kind === "subtotal";
              const isTot = row.kind === "total";
              const padLeft = 8 + (row.indent ?? 0) * 18;

              return (
                <tr key={row.id} className={mergeClasses(row.kind === "account" && s.trAccount)}>
                  <td
                    style={{ paddingLeft: `${padLeft}px` }}
                    className={mergeClasses(s.tdLabel, isSub && s.tdSubtotal, isTot && s.tdTotal)}
                  >
                    {row.code && <span className={s.codeText}>{row.code}</span>}
                    <span>{row.label}</span>
                  </td>
                  {row.values.map((val, idx) => (
                    <td
                      key={idx}
                      className={mergeClasses(
                        s.tdNum,
                        isSub && s.tdSubtotal,
                        isTot && s.tdTotal,
                        Boolean(row.onDrillDown) && s.drillLink,
                      )}
                      onClick={row.onDrillDown}
                    >
                      {val}
                    </td>
                  ))}
                </tr>
              );
            })}
          </tbody>
        </table>
      )}

      <div className={s.footer}>
        <span>{props.footerNote ?? "Click any account amount to drill down into G/L entries"}</span>
        <span>Ledgerline</span>
      </div>
    </div>
  );
}
