import { useMemo, useState, type ReactNode } from "react";
import { Link, MessageBar, MessageBarActions, MessageBarBody, Text, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import {
  ArrowClockwiseRegular,
  ArrowDownloadRegular,
  ArrowResetRegular,
  ArrowNextRegular,
  ArrowPreviousRegular,
  DocumentTableArrowRightRegular,
  FilterDismissRegular,
  FilterRegular,
  DocumentSettingsRegular,
  PrintRegular,
} from "@fluentui/react-icons";
import { useNavigate, useParams } from "react-router-dom";
import type { ApiFile } from "../api/client";
import { glApi } from "../api/gl";
import { setupApi } from "../api/setup";
import { openFile, saveFile } from "../lib/download";
import { longDate } from "../lib/period";
import { useLoad } from "../lib/useLoad";
import { useRemembered } from "../lib/useRemembered";
import { reportLayoutsPath, usePrintTemplates } from "../lib/printTemplates";
import { ActionBar, type ActionGroup } from "./parts/ActionBar";
import {
  NO_VIEW,
  ReportGrid,
  choosableColumns,
  codeColumn,
  exportedColumns,
  hiddenColumns,
  type ReportTableSpec,
  type ReportViewState,
} from "./parts/ReportGrid";
import { ReportOptionsBar, type ReportBar } from "./parts/ReportBar";
import { PageHeader } from "./parts/PageHeader";
import { usePageKind } from "../shell/pageKind";
import { Body, LoadState, PageSurface } from "./Layout";

export type { ReportColumn, ReportTableSpec } from "./parts/ReportGrid";
export type { ReportBar, ReportDates, ReportToggle } from "./parts/ReportBar";
export { BarChoice, BarLookup, BarText } from "./parts/ReportBar";

const useStyles = makeStyles({
  report: { marginTop: tokens.spacingVerticalL },
  fill: { flexGrow: 1, flexShrink: 1, flexBasis: "auto", minHeight: 0, display: "flex", flexDirection: "column" },
  fillReport: { flexGrow: 1, flexShrink: 1, flexBasis: "auto", minHeight: 0, display: "flex", flexDirection: "column" },
  keep: { flexShrink: 0 },
  message: { marginTop: tokens.spacingVerticalS },
  heading: {
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalXXS,
    marginBottom: tokens.spacingVerticalL,
  },
  title: { fontSize: tokens.fontSizeBase500, fontWeight: tokens.fontWeightSemibold, lineHeight: tokens.lineHeightBase500 },
  sub: { fontSize: tokens.fontSizeBase300, color: tokens.colorNeutralForeground2 },
  facts: {
    display: "flex",
    flexWrap: "wrap",
    columnGap: tokens.spacingHorizontalXL,
    marginTop: tokens.spacingVerticalXS,
    fontSize: tokens.fontSizeBase300,
  },
  factLabel: { color: tokens.colorNeutralForeground3, marginRight: tokens.spacingHorizontalS },
  factValue: { fontVariantNumeric: "tabular-nums", fontWeight: tokens.fontWeightSemibold },
});

export interface ReportView {
  columns: string;
  sort?: string;
}

export interface ReportHeading {
  period?: string;
  currency?: string | null;
  facts?: { label: string; value: string }[];
}

function currencyName(code: string): string {
  try {
    return new Intl.DisplayNames(["en"], { type: "currency" }).of(code) ?? code;
  } catch {
    return code;
  }
}

function periodText(bar: ReportBar | undefined): string {
  const d = bar?.dates;
  if (!d) return "";
  if (d.asOf || !d.from) return `As at ${longDate(d.to)}`;
  return `For the period ${longDate(d.from)} to ${longDate(d.to)}`;
}

function Frame(props: { fill: boolean; className: string; children: ReactNode }) {
  return props.fill ? <div className={props.className}>{props.children}</div> : <Body>{props.children}</Body>;
}

export function ReportPage<R = never>(props: {
  caption: string;
  title: string;
  onRecalculate: () => void;
  period?: { previous: () => void; next: () => void };
  print?: () => Promise<ApiFile>;
  excel?: (view: ReportView) => Promise<ApiFile>;
  exportData?: () => Promise<ApiFile>;
  onResetOptions?: () => void;
  reportKey?: string;
  table?: ReportTableSpec<R>;
  template?: string;
  groups?: ActionGroup[];
  reportTabLast?: boolean;
  options?: ReactNode;
  bar?: ReportBar;
  heading?: ReportHeading;
  footer?: ReactNode;
  loading: boolean;
  error: string | null;
  children?: ReactNode;
}) {
  const s = useStyles();
  usePageKind("sheet");
  const [showOptions, setShowOptions] = useState(true);
  const [busy, setBusy] = useState(false);
  const [fileError, setFileError] = useState<string | null>(null);
  const [search, setSearch] = useState("");
  const { book = "" } = useParams();
  const navigate = useNavigate();
  const templates = usePrintTemplates(props.template ? book : null);
  const printBlocked = props.template ? templates.block(props.template, "pdf") : null;
  const excelBlocked = props.template && !props.table ? templates.block(props.template, "excel") : null;
  const [view, setView] = useRemembered<ReportViewState>(`${props.reportKey ?? props.title}.view`, NO_VIEW);
  const company = useLoad(
    () =>
      Promise.all([
        setupApi.company(book).then((c) => c.name).catch(() => ""),
        glApi.parallelCurrencies(book).then((p) => p.base_currency).catch(() => ""),
      ]),
    [book],
  );
  const [companyName, baseCurrency] = company.data ?? ["", ""];

  const spec = props.table;
  const columns = spec?.columns ?? [];
  const code = codeColumn(columns);
  const hidden = hiddenColumns(columns, view);
  const choosable = choosableColumns(columns);
  const exportView = (): ReportView => ({
    columns: exportedColumns(columns, view).join(","),
    sort: view.sort ? `${view.sort.col}:${view.sort.desc ? "desc" : "asc"}` : undefined,
  });
  const toggleSort = (col: string) => {
    const cur = view.sort;
    setView({ sort: cur?.col !== col ? { col, desc: false } : cur.desc ? null : { col, desc: true } });
  };

  const fetchFile = (get: () => Promise<ApiFile>, hand: (f: ApiFile) => void) => async () => {
    setBusy(true);
    setFileError(null);
    try {
      hand(await get());
    } catch (e) {
      setFileError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  const promoted = [
    { label: "Recalculate", icon: <ArrowClockwiseRegular />, onClick: props.onRecalculate },
    ...(props.period
      ? [
          { label: "Previous Period", icon: <ArrowPreviousRegular />, onClick: props.period.previous },
          { label: "Next Period", icon: <ArrowNextRegular />, onClick: props.period.next },
        ]
      : []),
    ...(props.excel
      ? [
          {
            label: "Open in Excel",
            icon: <DocumentTableArrowRightRegular />,
            disabled: busy || Boolean(excelBlocked),
            hint: excelBlocked ?? undefined,
            onClick: () => void fetchFile(() => props.excel!(exportView()), saveFile)(),
          },
        ]
      : []),
    ...(props.exportData
      ? [
          {
            label: "Export Data",
            icon: <ArrowDownloadRegular />,
            disabled: busy,
            hint: "Download every detail line as an Excel table, for pivot tables",
            onClick: () => void fetchFile(props.exportData!, saveFile)(),
          },
        ]
      : []),
    ...(props.print
      ? [
          {
            label: "Print",
            icon: <PrintRegular />,
            disabled: busy || Boolean(printBlocked),
            hint: printBlocked ?? undefined,
            onClick: () => void fetchFile(props.print!, openFile)(),
          },
        ]
      : []),
    ...((props.print && printBlocked) || (props.excel && excelBlocked)
      ? [
          {
            label: "Report Layouts",
            icon: <DocumentSettingsRegular />,
            onClick: () => navigate(reportLayoutsPath(book)),
          },
        ]
      : []),
    ...(props.onResetOptions
      ? [
          {
            label: "Reset Options",
            icon: <ArrowResetRegular />,
            onClick: () => {
              props.onResetOptions?.();
              setSearch("");
            },
          },
        ]
      : []),
    ...(props.options
      ? [
          {
            label: showOptions ? "Hide Options" : "Show Options",
            icon: showOptions ? <FilterDismissRegular /> : <FilterRegular />,
            onClick: () => setShowOptions((v) => !v),
          },
        ]
      : []),
  ];

  const reportGroup: ActionGroup = { label: "Report", actions: promoted };
  const groups: ActionGroup[] = props.reportTabLast
    ? [...(props.groups ?? []), reportGroup]
    : [reportGroup, ...(props.groups ?? [])];

  const period = props.heading?.period ?? periodText(props.bar);
  const currency = props.heading?.currency === undefined ? baseCurrency : props.heading.currency;
  const subline = [period, currency ? `Expressed in ${currencyName(currency)}` : ""].filter(Boolean).join(" · ");
  const codesToggle = useMemo(
    () =>
      code ? { label: "Show Account Numbers", checked: view.codes, onChange: (v: boolean) => setView({ codes: v }) } : undefined,
    [code, view.codes, setView],
  );

  return (
    <PageSurface tone="card" header={<PageHeader caption={props.caption} title={props.title} />}>
      <ActionBar groups={groups} />
      <Frame fill={Boolean(spec)} className={s.fill}>
        {fileError && (
          <MessageBar intent="error" className={s.message}>
            <MessageBarBody>{fileError}</MessageBarBody>
            {fileError.includes("Report Layouts") && (
              <MessageBarActions>
                <Link onClick={() => navigate(reportLayoutsPath(book))}>Open Report Layouts</Link>
              </MessageBarActions>
            )}
          </MessageBar>
        )}
        {props.options && showOptions && props.options}
        {(props.bar || spec) && (
          <ReportOptionsBar
            bar={props.bar}
            codes={codesToggle}
            columns={choosable.map((c) => ({ id: c.id, label: c.header, visible: !hidden.includes(c.id) }))}
            onColumns={(on) => setView({ hidden: choosable.filter((c) => !on.includes(c.id)).map((c) => c.id) })}
            onResetColumns={view.hidden || view.sort ? () => setView({ hidden: null, sort: null }) : undefined}
            search={spec ? { value: search, onChange: setSearch } : undefined}
          />
        )}
        <section className={mergeClasses(s.report, spec && s.fillReport)} aria-label={props.title}>
          {props.loading || props.error ? (
            <LoadState loading={props.loading} error={props.error} />
          ) : (
            <>
              {spec && (
                <header className={mergeClasses(s.heading, s.keep)}>
                  <Text className={s.title}>{props.title}</Text>
                  {companyName && <Text className={s.sub}>{companyName}</Text>}
                  {subline && <Text className={s.sub}>{subline}</Text>}
                  {props.heading?.facts && props.heading.facts.length > 0 && (
                    <div className={s.facts}>
                      {props.heading.facts.map((f) => (
                        <span key={f.label}>
                          <span className={s.factLabel}>{f.label}</span>
                          <span className={s.factValue}>{f.value}</span>
                        </span>
                      ))}
                    </div>
                  )}
                </header>
              )}
              {props.children && <div className={s.keep}>{props.children}</div>}
              {spec && <ReportGrid spec={spec} view={view} onSort={toggleSort} search={search} />}
              {props.footer && <div className={s.keep}>{props.footer}</div>}
            </>
          )}
        </section>
      </Frame>
    </PageSurface>
  );
}
