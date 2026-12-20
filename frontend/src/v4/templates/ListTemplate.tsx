import { type ReactNode } from "react";
import {
  Button,
  SearchBox,
  Spinner,
  Tab,
  TabList,
  Text,
  makeStyles,
  mergeClasses,
  tokens,
} from "@fluentui/react-components";
import {
  ArrowDownloadRegular,
  ChevronLeftRegular,
  ChevronRightRegular,
  DismissRegular,
} from "@fluentui/react-icons";

export interface V4FilterTab {
  key: string;
  label: string;
  count?: number;
}

export interface V4Column<T> {
  key: string;
  header: string;
  width?: string;
  align?: "left" | "right" | "center";
  mono?: boolean;
  render: (row: T) => ReactNode;
}

export interface ListTemplateProps<T> {
  title: string;
  primaryAction?: {
    label: string;
    icon?: ReactNode;
    onClick: () => void;
  };
  onExport?: () => void;
  exportLabel?: string;
  tabs?: V4FilterTab[];
  activeTab?: string;
  onTabChange?: (key: string) => void;
  searchPlaceholder?: string;
  searchValue?: string;
  onSearchChange?: (val: string) => void;
  toolbarExtra?: ReactNode;
  activeFilterChip?: { label: string; onClear: () => void } | null;
  columns: V4Column<T>[];
  rows: T[];
  getRowKey: (row: T) => string | number;
  onRowClick?: (row: T) => void;
  loading?: boolean;
  emptyTitle?: string;
  footerSummary?: ReactNode;
  pagination?: {
    page: number;
    pageSize: number;
    total: number;
    onPageChange: (nextPage: number) => void;
  };
}

const useStyles = makeStyles({
  root: {
    display: "flex",
    flexDirection: "column",
  },
  header: {
    display: "flex",
    alignItems: "center",
    justifyContent: "space-between",
    columnGap: "16px",
    paddingBottom: "14px",
  },
  titleRow: {
    display: "flex",
    alignItems: "baseline",
    columnGap: "10px",
  },
  title: {
    fontSize: "20px",
    lineHeight: "26px",
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground1,
    letterSpacing: "-0.01em",
  },
  countText: {
    fontSize: "13px",
    color: tokens.colorNeutralForeground3,
    fontVariantNumeric: "tabular-nums",
  },
  actions: {
    display: "flex",
    alignItems: "center",
    columnGap: "8px",
  },
  toolbar: {
    display: "flex",
    alignItems: "center",
    justifyContent: "space-between",
    borderBottom: `1px solid ${tokens.colorNeutralStroke2}`,
    paddingBottom: "6px",
    columnGap: "12px",
    flexWrap: "wrap",
    rowGap: "8px",
  },
  toolbarLeft: {
    display: "flex",
    alignItems: "center",
    columnGap: "12px",
  },
  tabCount: {
    marginLeft: "5px",
    fontSize: "11.5px",
    color: tokens.colorNeutralForeground3,
    fontVariantNumeric: "tabular-nums",
  },
  filterTag: {
    display: "inline-flex",
    alignItems: "center",
    columnGap: "4px",
    fontSize: "12px",
    color: tokens.colorBrandForeground1,
    backgroundColor: "#E6F4F2",
    border: "none",
    borderRadius: "4px",
    padding: "3px 8px",
    cursor: "pointer",
  },
  toolbarRight: {
    display: "flex",
    alignItems: "center",
    columnGap: "8px",
    marginLeft: "auto",
  },
  searchBox: {
    width: "240px",
  },
  tableWrap: {
    width: "100%",
    overflowX: "auto",
  },
  table: {
    width: "100%",
    borderCollapse: "collapse",
  },
  th: {
    padding: "9px 12px",
    fontSize: "12px",
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground3,
    borderBottom: `1px solid ${tokens.colorNeutralStroke2}`,
    textAlign: "left",
    whiteSpace: "nowrap",
    userSelect: "none",
  },
  tr: {
    borderBottom: "1px solid #F1F5F9",
    transition: "background-color 0.08s ease",
    ":hover": {
      backgroundColor: "#F8FAFC",
    },
  },
  trClickable: {
    cursor: "pointer",
  },
  td: {
    padding: "10px 12px",
    fontSize: "13.5px",
    color: tokens.colorNeutralForeground1,
    verticalAlign: "middle",
  },
  alignRight: {
    textAlign: "right",
  },
  alignCenter: {
    textAlign: "center",
  },
  mono: {
    fontFamily: tokens.fontFamilyMonospace,
    fontVariantNumeric: "tabular-nums",
    fontSize: "13px",
  },
  stateBox: {
    padding: "56px 16px",
    display: "flex",
    justifyContent: "center",
    color: tokens.colorNeutralForeground3,
  },
  footer: {
    display: "flex",
    alignItems: "center",
    justifyContent: "space-between",
    paddingTop: "12px",
    borderTop: `1px solid ${tokens.colorNeutralStroke2}`,
    fontSize: "12.5px",
    color: tokens.colorNeutralForeground3,
    flexWrap: "wrap",
    rowGap: "8px",
  },
  footerLeft: {
    display: "flex",
    alignItems: "center",
    columnGap: "16px",
  },
  pagerBtns: {
    display: "flex",
    alignItems: "center",
    columnGap: "4px",
  },
});

export function ListTemplate<T>(props: ListTemplateProps<T>) {
  const s = useStyles();
  const pg = props.pagination;
  const totalPages = pg ? Math.max(1, Math.ceil(pg.total / pg.pageSize)) : 1;
  const startRow = pg && pg.total > 0 ? (pg.page - 1) * pg.pageSize + 1 : 0;
  const endRow = pg ? Math.min(pg.total, pg.page * pg.pageSize) : props.rows.length;

  return (
    <div className={s.root}>
      <div className={s.header}>
        <div className={s.titleRow}>
          <Text as="h1" className={s.title}>
            {props.title}
          </Text>
          {pg && <span className={s.countText}>{pg.total} records</span>}
        </div>

        <div className={s.actions}>
          {props.onExport && (
            <Button size="medium" appearance="subtle" icon={<ArrowDownloadRegular />} onClick={props.onExport}>
              {props.exportLabel ?? "Export"}
            </Button>
          )}
          {props.primaryAction && (
            <Button
              size="medium"
              appearance="primary"
              icon={props.primaryAction.icon}
              onClick={props.primaryAction.onClick}
            >
              {props.primaryAction.label}
            </Button>
          )}
        </div>
      </div>

      {(props.tabs || props.onSearchChange || props.toolbarExtra || props.activeFilterChip) && (
        <div className={s.toolbar}>
          <div className={s.toolbarLeft}>
            {props.tabs && props.tabs.length > 0 && (
              <TabList
                size="small"
                selectedValue={props.activeTab}
                onTabSelect={(_, d) => props.onTabChange?.(String(d.value))}
              >
                {props.tabs.map((t) => (
                  <Tab key={t.key} value={t.key}>
                    <span>{t.label}</span>
                    {t.count !== undefined && <span className={s.tabCount}>{t.count}</span>}
                  </Tab>
                ))}
              </TabList>
            )}

            {props.activeFilterChip && (
              <button type="button" className={s.filterTag} onClick={props.activeFilterChip.onClear}>
                <span>{props.activeFilterChip.label}</span>
                <DismissRegular fontSize={12} />
              </button>
            )}
          </div>

          <div className={s.toolbarRight}>
            {props.toolbarExtra}
            {props.onSearchChange && (
              <SearchBox
                className={s.searchBox}
                size="small"
                appearance="underline"
                placeholder={props.searchPlaceholder ?? "Search…"}
                value={props.searchValue ?? ""}
                onChange={(_, d) => props.onSearchChange?.(d.value)}
              />
            )}
          </div>
        </div>
      )}

      <div className={s.tableWrap}>
        {props.loading ? (
          <div className={s.stateBox}>
            <Spinner size="small" label="Loading…" />
          </div>
        ) : props.rows.length === 0 ? (
          <div className={s.stateBox}>
            <Text>{props.emptyTitle ?? "No records found"}</Text>
          </div>
        ) : (
          <table className={s.table}>
            <thead>
              <tr>
                {props.columns.map((col) => (
                  <th
                    key={col.key}
                    style={col.width ? { width: col.width } : undefined}
                    className={mergeClasses(
                      s.th,
                      col.align === "right" && s.alignRight,
                      col.align === "center" && s.alignCenter,
                    )}
                  >
                    {col.header}
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {props.rows.map((row) => (
                <tr
                  key={props.getRowKey(row)}
                  className={mergeClasses(s.tr, Boolean(props.onRowClick) && s.trClickable)}
                  onClick={() => props.onRowClick?.(row)}
                >
                  {props.columns.map((col) => (
                    <td
                      key={col.key}
                      className={mergeClasses(
                        s.td,
                        col.align === "right" && s.alignRight,
                        col.align === "center" && s.alignCenter,
                        col.mono && s.mono,
                      )}
                    >
                      {col.render(row)}
                    </td>
                  ))}
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>

      {pg && (
        <div className={s.footer}>
          <div className={s.footerLeft}>
            <span>
              Showing {startRow}–{endRow} of {pg.total}
            </span>
            {props.footerSummary}
          </div>
          <div className={s.pagerBtns}>
            <Button
              size="small"
              appearance="subtle"
              icon={<ChevronLeftRegular />}
              disabled={pg.page <= 1}
              onClick={() => pg.onPageChange(pg.page - 1)}
            >
              Previous
            </Button>
            <Text size={200} style={{ padding: "0 6px", fontVariantNumeric: "tabular-nums" }}>
              {pg.page} / {totalPages}
            </Text>
            <Button
              size="small"
              appearance="subtle"
              icon={<ChevronRightRegular />}
              iconPosition="after"
              disabled={pg.page >= totalPages}
              onClick={() => pg.onPageChange(pg.page + 1)}
            >
              Next
            </Button>
          </div>
        </div>
      )}
    </div>
  );
}
