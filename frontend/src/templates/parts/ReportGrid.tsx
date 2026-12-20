import { useEffect, useMemo, useRef, useState } from "react";
import {
  Button,
  Link,
  Menu,
  MenuItem,
  MenuList,
  MenuPopover,
  MenuTrigger,
  Table,
  TableBody,
  TableCell,
  TableHeader,
  TableHeaderCell,
  TableRow,
  makeStyles,
  mergeClasses,
  tokens,
} from "@fluentui/react-components";
import { ArrowDownRegular, ArrowUpRegular, MoreHorizontalRegular } from "@fluentui/react-icons";
import { useNavigate, useParams } from "react-router-dom";
import { drillPath, type DrillTarget } from "../../lib/drill";
import { amountBlankZero, amountFixed, date as formatDate } from "../../lib/format";
import {
  groupSums,
  opensGroup,
  searchFilter,
  sortedOrder,
  type LineShape,
  type SortValue,
  type ViewSort,
} from "../../lib/reportView";
import type { Action } from "./ActionBar";

export interface ReportColumn<R> {
  id: string;
  header: string;
  format?: "text" | "amount" | "quantity" | "date";
  decimals?: number;
  sum?: false;
  indent?: boolean;
  code?: boolean;
  hideable?: boolean;
  defaultHidden?: boolean;
  exportIds?: string[];
  value: (row: R) => string | number | null | undefined;
  drill?: (row: R) => DrillTarget | null;
}

export interface ReportTableSpec<R> {
  label: string;
  rows: R[];
  columns: ReportColumn<R>[];
  line: (row: R) => LineShape;
  rowKey: (row: R) => string;
  rowActions?: (row: R) => Action[];
}

export interface ReportViewState {
  hidden: string[] | null;
  sort: ViewSort | null;
  codes: boolean;
}

export const NO_VIEW: ReportViewState = { hidden: null, sort: null, codes: true };

const INDENT = tokens.spacingHorizontalXL;
const INDENT_PX = 20;
const CELL_PAD = 24;
const SORT_ROOM = 16;
const MORE_ROOM = 28;
const MEASURE_ROWS = 3000;
const TALL_AFTER = 8;

const LIMITS: Record<"text" | "date" | "quantity" | "amount" | "label", [number, number]> = {
  text: [48, 320],
  date: [0, 400],
  quantity: [56, 240],
  amount: [96, 360],
  label: [180, 440],
};

const useStyles = makeStyles({
  scroll: { overflow: "auto", flexGrow: 0, flexShrink: 1, flexBasis: "auto", minHeight: 0 },
  tall: { minHeight: "240px" },
  table: { tableLayout: "fixed", width: "100%" },
  headRow: { ":hover": { backgroundColor: "transparent" } },
  head: {
    position: "sticky",
    top: 0,
    zIndex: 1,
    height: "32px",
    backgroundColor: tokens.colorNeutralBackground1,
    boxShadow: `inset 0 -${tokens.strokeWidthThin} 0 ${tokens.colorNeutralStroke1}`,
    fontSize: tokens.fontSizeBase200,
    fontWeight: tokens.fontWeightRegular,
    color: tokens.colorNeutralForeground3,
    whiteSpace: "nowrap",
    userSelect: "none",
  },
  headFrozen: { zIndex: 2 },
  headInner: { display: "inline-flex", alignItems: "center", columnGap: tokens.spacingHorizontalXXS, whiteSpace: "nowrap" },
  sortable: { cursor: "pointer", ":hover": { color: tokens.colorNeutralForeground1 } },
  row: {
    height: "32px",
    borderBottom: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke3}`,
    ":hover .ll-report-more": { opacity: 1 },
    ":hover .ll-report-frozen": { backgroundColor: tokens.colorSubtleBackgroundHover },
  },
  heading: {
    height: "40px",
    borderBottom: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke1}`,
    ":hover": { backgroundColor: "transparent" },
    ":hover .ll-report-frozen": { backgroundColor: tokens.colorNeutralBackground1 },
  },
  total: {
    ":hover": { backgroundColor: "transparent" },
    ":hover .ll-report-frozen": { backgroundColor: tokens.colorNeutralBackground1 },
  },
  totalCell: {
    borderTop: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralForeground1}`,
    borderBottom: `${tokens.strokeWidthThickest} double ${tokens.colorNeutralForeground1}`,
  },
  frozen: { position: "sticky", zIndex: 1, backgroundColor: tokens.colorNeutralBackground1 },
  frozenEdge: { boxShadow: `inset -${tokens.strokeWidthThin} 0 0 ${tokens.colorNeutralStroke2}` },
  headFrozenEdge: {
    boxShadow: `inset -${tokens.strokeWidthThin} 0 0 ${tokens.colorNeutralStroke2}, inset 0 -${tokens.strokeWidthThin} 0 ${tokens.colorNeutralStroke1}`,
  },
  cell: {
    fontSize: tokens.fontSizeBase300,
    color: tokens.colorNeutralForeground1,
    overflow: "hidden",
    whiteSpace: "nowrap",
    textOverflow: "ellipsis",
  },
  headingCell: {
    verticalAlign: "bottom",
    paddingBottom: tokens.spacingVerticalXS,
    fontSize: tokens.fontSizeBase400,
    fontWeight: tokens.fontWeightSemibold,
  },
  strong: { fontWeight: tokens.fontWeightSemibold },
  end: { textAlign: "right", fontVariantNumeric: "tabular-nums", "& > *": { justifyContent: "flex-end" } },
  labelWrap: { display: "flex", alignItems: "center", columnGap: tokens.spacingHorizontalXS, minWidth: 0 },
  labelText: { flexGrow: 1, minWidth: 0, overflow: "hidden", textOverflow: "ellipsis" },
  more: { minWidth: "24px", width: "24px", height: "24px", padding: 0, flexShrink: 0, opacity: 0 },
  drill: {
    color: tokens.colorBrandForeground1,
    fontWeight: "inherit",
    fontSize: "inherit",
    fontVariantNumeric: "tabular-nums",
    ":hover": { color: tokens.colorBrandForeground2 },
  },
  empty: {
    paddingTop: tokens.spacingVerticalM,
    paddingBottom: tokens.spacingVerticalM,
    fontSize: tokens.fontSizeBase300,
    color: tokens.colorNeutralForeground3,
  },
  level1: { paddingLeft: `calc(${INDENT} + ${tokens.spacingHorizontalS})` },
  level2: { paddingLeft: `calc(2 * ${INDENT} + ${tokens.spacingHorizontalS})` },
  level3: { paddingLeft: `calc(3 * ${INDENT} + ${tokens.spacingHorizontalS})` },
  level4: { paddingLeft: `calc(4 * ${INDENT} + ${tokens.spacingHorizontalS})` },
  note: {
    paddingTop: tokens.spacingVerticalS,
    fontSize: tokens.fontSizeBase200,
    color: tokens.colorNeutralForeground3,
  },
});

const isNumber = <R,>(c: ReportColumn<R>) => c.format === "amount" || c.format === "quantity";
const adds = <R,>(c: ReportColumn<R>) => c.format === "quantity" && c.sum !== false;

function formatValue<R>(c: ReportColumn<R>, v: string | number | null | undefined): string {
  if (v === null || v === undefined) return "";
  if (c.format === "amount") return amountFixed(String(v), c.decimals ?? 2);
  if (c.format === "quantity") return amountBlankZero(String(v), c.decimals ?? 0);
  if (c.format === "date") return formatDate(String(v));
  return String(v);
}

export function cellText<R>(c: ReportColumn<R>, row: R): string {
  return formatValue(c, c.value(row));
}

export function labelColumn<R>(columns: ReportColumn<R>[]): ReportColumn<R> {
  return columns.find((c) => c.indent) ?? columns.find((c) => c.hideable === false && !c.code) ?? columns[0];
}

export function codeColumn<R>(columns: ReportColumn<R>[]): ReportColumn<R> | undefined {
  return columns.find((c) => c.code);
}

export function hiddenColumns<R>(columns: ReportColumn<R>[], view: ReportViewState): string[] {
  return view.hidden ?? columns.filter((c) => c.defaultHidden).map((c) => c.id);
}

export function shownColumns<R>(columns: ReportColumn<R>[], view: ReportViewState): ReportColumn<R>[] {
  const label = labelColumn(columns);
  const code = codeColumn(columns);
  const hidden = hiddenColumns(columns, view);
  return columns.filter((c) => c === label || (c !== code && (c.hideable === false || !hidden.includes(c.id))));
}

export function choosableColumns<R>(columns: ReportColumn<R>[]): ReportColumn<R>[] {
  const label = labelColumn(columns);
  const code = codeColumn(columns);
  return columns.filter((c) => c !== label && c !== code && c.hideable !== false);
}

export function exportedColumns<R>(columns: ReportColumn<R>[], view: ReportViewState): string[] {
  const label = labelColumn(columns);
  const code = codeColumn(columns);
  return shownColumns(columns, view).flatMap((c) => [
    ...(c === label && code && view.codes ? (code.exportIds ?? [code.id]) : []),
    ...(c.exportIds ?? [c.id]),
  ]);
}

let canvas: HTMLCanvasElement | null = null;

function textWidth(text: string, font: string): number {
  if (text === "") return 0;
  canvas ??= document.createElement("canvas");
  const ctx = canvas.getContext("2d");
  if (!ctx) return text.length * 8;
  ctx.font = font;
  return ctx.measureText(text).width;
}

function clamp(v: number, [min, max]: [number, number]): number {
  return Math.min(max, Math.max(min, v));
}

export function ReportGrid<R>(props: {
  spec: ReportTableSpec<R>;
  view: ReportViewState;
  onSort: (col: string) => void;
  search: string;
}) {
  const s = useStyles();
  const levels = [undefined, s.level1, s.level2, s.level3, s.level4];
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const { spec, view } = props;
  const label = labelColumn(spec.columns);
  const code = codeColumn(spec.columns);
  const merge = Boolean(code && view.codes);
  const visible = shownColumns(spec.columns, view);
  const sortCol = view.sort ? spec.columns.find((c) => c.id === view.sort?.col) : undefined;
  const scrollRef = useRef<HTMLDivElement>(null);
  const [family, setFamily] = useState("Segoe UI, sans-serif");
  const [overflowing, setOverflowing] = useState(false);

  useEffect(() => {
    const el = scrollRef.current;
    if (!el) return;
    setFamily(getComputedStyle(el).fontFamily || "sans-serif");
    const check = () => setOverflowing(el.scrollWidth > el.clientWidth + 1);
    check();
    const ro = new ResizeObserver(check);
    ro.observe(el);
    if (el.firstElementChild) ro.observe(el.firstElementChild);
    return () => ro.disconnect();
  }, []);

  const lines = useMemo(() => spec.rows.map(spec.line), [spec.rows, spec.line]);
  const sums = useMemo(() => {
    const out = new Map<string, (string | null)[]>();
    for (const c of spec.columns) {
      if (!adds(c)) continue;
      const blankTotal = lines.some((l, i) => {
        if (l.kind !== "total" && l.kind !== "subtotal") return false;
        const v = c.value(spec.rows[i]);
        return v === null || v === undefined || v === "";
      });
      if (blankTotal) out.set(c.id, groupSums(lines, (i) => c.value(spec.rows[i])));
    }
    return out;
  }, [spec.columns, spec.rows, lines]);

  const rawText = (c: ReportColumn<R>, row: R, i: number): string => {
    const own = c.value(row);
    const auto = sums.get(c.id)?.[i];
    const blank = own === null || own === undefined || own === "";
    return formatValue(c, blank && auto != null ? auto : own);
  };
  const labelText = (row: R, i: number) => {
    const own = rawText(label, row, i);
    const no = merge && code ? rawText(code, row, i) : "";
    return no && own ? `${no} - ${own}` : no || own;
  };
  const text = (c: ReportColumn<R>, row: R, i: number) => (c === label ? labelText(row, i) : rawText(c, row, i));

  const order = useMemo(() => {
    const value = sortCol ? (i: number): SortValue => sortCol.value(spec.rows[i]) : null;
    return sortedOrder(lines, value, view.sort?.desc ?? false, sortCol ? isNumber(sortCol) : false);
  }, [lines, spec.rows, sortCol, view.sort?.desc]);
  const needle = props.search.trim().toLowerCase();
  const shown = needle
    ? searchFilter(order, lines, (i) => visible.some((c) => text(c, spec.rows[i], i).toLowerCase().includes(needle)))
    : order;
  const totalsHidden = needle !== "" && order.some((i) => lines[i].kind === "total" && !shown.includes(i));

  const measured = useMemo(() => {
    const body = (weight: number, size: number) => `${weight} ${size}px ${family}`;
    const content = new Map<string, number>();
    const actions = Boolean(spec.rowActions);
    for (const c of visible) {
      let w = 0;
      const limit = Math.min(spec.rows.length, MEASURE_ROWS);
      for (let i = 0; i < limit; i++) {
        const row = spec.rows[i];
        const line = lines[i];
        const strong = line.kind !== "detail";
        const headingLike = line.kind === "group" && c === label;
        const t = text(c, row, i);
        const px = textWidth(t, body(strong ? 600 : 400, headingLike ? 16 : 14));
        const indent = c === label ? (line.kind === "total" ? 0 : Math.min(line.level + (line.kind === "subtotal" ? 1 : 0), 4)) * INDENT_PX : 0;
        w = Math.max(w, px + indent);
      }
      content.set(c.id, Math.ceil(w) + CELL_PAD + (c === label && actions ? MORE_ROOM : 0));
    }
    const head = (c: ReportColumn<R>) => Math.ceil(textWidth(c.header, body(400, 12))) + CELL_PAD + SORT_ROOM;
    const amountCols = visible.filter((c) => c.format === "amount");
    const amountWidth = Math.max(
      clamp(Math.max(0, ...amountCols.map((c) => content.get(c.id) ?? 0)), LIMITS.amount),
      ...amountCols.map(head),
    );
    const widths = new Map<string, number>();
    const clipped = new Set<string>();
    for (const c of visible) {
      const own = content.get(c.id) ?? 0;
      const kind = c === label ? "label" : c.format === "amount" ? "amount" : c.format === "quantity" ? "quantity" : c.format === "date" ? "date" : "text";
      const fitted = kind === "amount" ? amountWidth : clamp(own, LIMITS[kind]);
      if (own > fitted && kind !== "amount") clipped.add(c.id);
      widths.set(c.id, Math.max(fitted, head(c)));
    }
    return { widths, clipped };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [visible.map((c) => `${c.id}:${c.header}:${c.decimals ?? ""}`).join("|"), spec.rows, lines, family, sums, merge]);

  const widthOf = (c: ReportColumn<R>) => measured.widths.get(c.id) ?? LIMITS.text[0];
  const absorb = label.format === undefined || label.format === "text" ? label : null;
  const fixed = visible.filter((c) => c !== absorb).reduce((sum, c) => sum + widthOf(c), 0);
  const tableWidth = absorb ? { minWidth: fixed + widthOf(absorb) } : { width: fixed, minWidth: fixed };
  const labelAt = visible.indexOf(label);
  const frozenCount = visible.length > 2 && (labelAt === 1 || visible[0].format === "date") ? 2 : 1;
  const frozenLeft = (pos: number) => (pos === 0 ? 0 : pos < frozenCount ? widthOf(visible[0]) : null);

  const renderValue = (c: ReportColumn<R>, row: R, value: string, placeholder: boolean) => {
    if (value === "") return placeholder ? "-" : "";
    const target = c.drill?.(row);
    if (!target) return value;
    return (
      <Link
        className={s.drill}
        onClick={(e) => {
          e.stopPropagation();
          navigate(drillPath(book, target.page, target.filter));
        }}
      >
        {value}
      </Link>
    );
  };

  return (
    <>
      <div ref={scrollRef} className={mergeClasses(s.scroll, shown.length > TALL_AFTER && s.tall)}>
        <Table className={s.table} size="small" aria-label={spec.label} style={tableWidth}>
          <colgroup>
            {visible.map((c) => (
              <col key={c.id} style={c === absorb ? undefined : { width: widthOf(c) }} />
            ))}
          </colgroup>
          <TableHeader>
            <TableRow className={s.headRow}>
              {visible.map((c, pos) => {
                const sorted = view.sort?.col === c.id ? (view.sort.desc ? "desc" : "asc") : null;
                const left = frozenLeft(pos);
                return (
                  <TableHeaderCell
                    key={c.id}
                    className={mergeClasses(
                      s.head,
                      s.sortable,
                      isNumber(c) && s.end,
                      left !== null && s.headFrozen,
                      left !== null && overflowing && pos === frozenCount - 1 && s.headFrozenEdge,
                    )}
                    style={left !== null ? { left } : undefined}
                    onClick={() => props.onSort(c.id)}
                    sortDirection={sorted === "asc" ? "ascending" : sorted === "desc" ? "descending" : undefined}
                  >
                    <span className={s.headInner}>
                      {c.header}
                      {sorted === "asc" && <ArrowUpRegular fontSize={12} />}
                      {sorted === "desc" && <ArrowDownRegular fontSize={12} />}
                    </span>
                  </TableHeaderCell>
                );
              })}
            </TableRow>
          </TableHeader>
          <TableBody>
            {shown.map((i, pos) => {
              const row = spec.rows[i];
              const line = lines[i];
              const heading =
                opensGroup(shown, lines, pos) ||
                (line.kind === "group" &&
                  visible.filter(isNumber).every((c) => {
                    const v = c.value(row);
                    return v === null || v === undefined || v === "";
                  }));
              const closing = line.kind === "subtotal" || (line.kind === "group" && !heading);
              const strong = line.kind !== "detail";
              const depth = line.kind === "total" ? 0 : closing ? line.level + 1 : line.level;
              const actions = spec.rowActions?.(row) ?? [];
              return (
                <TableRow
                  key={spec.rowKey(row)}
                  className={mergeClasses(s.row, heading && s.heading, line.kind === "total" && s.total)}
                >
                  {visible.map((c, colPos) => {
                    const value = text(c, row, i);
                    const isLabel = c === label;
                    const left = frozenLeft(colPos);
                    const clipped = measured.clipped.has(c.id) && value !== "";
                    return (
                      <TableCell
                        key={c.id}
                        className={mergeClasses(
                          s.cell,
                          left !== null && "ll-report-frozen",
                          left !== null && s.frozen,
                          left !== null && overflowing && colPos === frozenCount - 1 && s.frozenEdge,
                          strong && s.strong,
                          heading && s.headingCell,
                          line.kind === "total" && s.totalCell,
                          isNumber(c) && s.end,
                          isLabel && levels[Math.min(depth, levels.length - 1)],
                        )}
                        style={left !== null ? { left } : undefined}
                        title={clipped && !isLabel ? value : undefined}
                      >
                        {isLabel ? (
                          <span className={s.labelWrap}>
                            <span className={s.labelText} title={clipped ? value : undefined}>
                              {renderValue(c, row, value, false)}
                            </span>
                            {actions.length > 0 && (
                              <Menu positioning="below-end">
                                <MenuTrigger disableButtonEnhancement>
                                  <Button
                                    className={mergeClasses("ll-report-more", s.more)}
                                    appearance="subtle"
                                    size="small"
                                    icon={<MoreHorizontalRegular />}
                                    aria-label="Row actions"
                                  />
                                </MenuTrigger>
                                <MenuPopover>
                                  <MenuList>
                                    {actions.map((a) => (
                                      <MenuItem key={a.label} icon={a.icon} disabled={a.disabled} onClick={a.onClick}>
                                        {a.label}
                                      </MenuItem>
                                    ))}
                                  </MenuList>
                                </MenuPopover>
                              </Menu>
                            )}
                          </span>
                        ) : heading && isNumber(c) ? null : (
                          renderValue(c, row, value, isNumber(c))
                        )}
                      </TableCell>
                    );
                  })}
                </TableRow>
              );
            })}
          </TableBody>
        </Table>
      </div>
      {shown.length === 0 && (
        <div className={s.empty}>{needle ? "Nothing matches the search." : "(There is nothing to show in this view)"}</div>
      )}
      {totalsHidden && shown.length > 0 && (
        <div className={s.note}>Totals are left out while searching, because they add up every row, not only the ones found.</div>
      )}
    </>
  );
}
