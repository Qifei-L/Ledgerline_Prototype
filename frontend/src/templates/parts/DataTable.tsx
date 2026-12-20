import {
  isValidElement,
  memo,
  useEffect,
  useMemo,
  useRef,
  useState,
  type KeyboardEvent as ReactKeyboardEvent,
  type ReactNode,
} from "react";
import {
  getCoreRowModel,
  getSortedRowModel,
  useReactTable,
  type ColumnDef,
  type ColumnSizingState,
  type SortingState,
  type VisibilityState,
} from "@tanstack/react-table";
import {
  Button,
  MenuItemCheckbox,
  Menu,
  MenuItem,
  MenuList,
  MenuPopover,
  MenuTrigger,
  Spinner,
  Table,
  TableBody,
  TableCell,
  TableHeader,
  TableHeaderCell,
  TableRow,
  Text,
  checkboxClassNames,
  makeStyles,
  mergeClasses,
  tokens,
} from "@fluentui/react-components";
import {
  ArrowDownRegular,
  ArrowRightRegular,
  ArrowUpRegular,
  ChevronDownRegular,
  ChevronRightRegular,
  MoreVerticalRegular,
} from "@fluentui/react-icons";
import { shortCaption } from "../../lib/columnCaption";
import type { PagedList } from "../../lib/usePagedList";
import { useSession } from "../../session";
import { useOverlayList } from "../../shell/cardOverlay";
import type { ListLayoutPref } from "../../api/auth";
import type { Action } from "./ActionBar";

export interface Column<T> {
  id: string;
  header: string;
  width: number;
  minWidth?: number;
  align?: "start" | "end";
  indented?: boolean;
  sortValue?: (row: T) => string | number;
  defaultHidden?: boolean;
  render: (row: T) => ReactNode;
}

const INDENT = tokens.spacingHorizontalMNudge;

let measureCtx: CanvasRenderingContext2D | null | undefined;
function measure(t: string): number {
  if (measureCtx === undefined) {
    measureCtx = typeof document === "undefined" ? null : document.createElement("canvas").getContext("2d");
    if (measureCtx) measureCtx.font = '14px "Segoe UI", system-ui, sans-serif';
  }
  return measureCtx ? measureCtx.measureText(t).width : t.length * 7;
}

function captionWidth(caption: string): number {
  const words = caption.split(" ");
  let best = measure(caption);
  for (let i = 1; i < words.length; i++) {
    best = Math.min(best, Math.max(measure(words.slice(0, i).join(" ")), measure(words.slice(i).join(" "))));
  }
  return Math.ceil(best) + 32;
}

function nodeText(n: ReactNode): string {
  if (n === null || n === undefined || typeof n === "boolean") return "";
  if (typeof n === "string" || typeof n === "number") return String(n);
  if (Array.isArray(n)) return n.map(nodeText).join("");
  if (isValidElement(n)) return nodeText((n.props as { children?: ReactNode }).children);
  return "";
}

const TOKEN_SAMPLE_ROWS = 200;
const TOKEN_MAX_WIDTH = 240;

function tokenWidth<T>(c: Column<T>, rows: T[], first: boolean): number {
  let widest = 0;
  for (const r of rows.slice(0, TOKEN_SAMPLE_ROWS)) {
    const t = nodeText(c.render(r)).trim();
    if (t === "" || /\s/.test(t)) continue;
    widest = Math.max(widest, measure(t));
  }
  if (widest === 0) return 0;
  return Math.min(TOKEN_MAX_WIDTH, Math.ceil(widest) + 24 + (first ? 26 : 0));
}

const useStyles = makeStyles({
  wrap: {
    overflowX: "auto",
    outline: "none",
  },
  table: { tableLayout: "fixed" },
  headRow: {
    borderBottom: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke1}`,
    ":hover": { backgroundColor: "transparent" },
  },
  head: {
    position: "relative",
    height: "auto",
    verticalAlign: "bottom",
    fontSize: tokens.fontSizeBase300,
    fontWeight: tokens.fontWeightRegular,
    color: tokens.colorNeutralForeground3,
    whiteSpace: "normal",
    lineHeight: tokens.lineHeightBase200,
    paddingTop: tokens.spacingVerticalS,
    paddingBottom: tokens.spacingVerticalSNudge,
    userSelect: "none",
  },
  headInner: {
    display: "inline-flex",
    alignItems: "center",
    columnGap: tokens.spacingHorizontalXXS,
    maxWidth: "100%",
  },
  headText: {
    minWidth: 0,
    whiteSpace: "normal",
    overflowWrap: "break-word",
    overflow: "hidden",
  },
  sortable: {
    cursor: "pointer",
    ":hover": { color: tokens.colorNeutralForeground1 },
  },
  resizeHandle: {
    position: "absolute",
    top: 0,
    right: 0,
    bottom: 0,
    width: "6px",
    cursor: "col-resize",
    touchAction: "none",
    userSelect: "none",
    ":hover": { backgroundColor: tokens.colorBrandStroke1 },
  },
  resizing: {
    backgroundColor: tokens.colorBrandStroke1,
  },
  colMenuBtn: {
    minWidth: "20px",
    width: "20px",
    height: "20px",
    padding: 0,
    color: tokens.colorNeutralForeground3,
  },
  row: {
    height: "28px",
    cursor: "default",
    backgroundColor: "transparent",
    borderBottom: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke1}`,
    ":hover .ll-row-more": { opacity: 1 },
  },
  clickable: {
    cursor: "pointer",
  },
  muted: {
    color: tokens.colorNeutralForeground3,
  },
  cell: {
    height: "28px",
    fontSize: tokens.fontSizeBase300,
    overflow: "hidden",
    whiteSpace: "nowrap",
    textOverflow: "ellipsis",
    [`& .${checkboxClassNames.indicator}`]: { marginTop: 0, marginBottom: 0 },
  },
  firstCellWrap: {
    display: "flex",
    alignItems: "center",
    justifyContent: "space-between",
    columnGap: tokens.spacingHorizontalXS,
    minWidth: 0,
  },
  firstCellContent: {
    display: "flex",
    alignItems: "center",
    minWidth: 0,
    overflow: "hidden",
    textOverflow: "ellipsis",
    flexGrow: 1,
  },
  rowMore: {
    minWidth: "22px",
    width: "22px",
    height: "22px",
    padding: 0,
    flexShrink: 0,
    opacity: 0,
    color: tokens.colorNeutralForeground2,
  },
  rowMoreVisible: {
    opacity: 1,
  },
  marker: { color: tokens.colorNeutralForeground1 },
  end: { textAlign: "right", "& > *": { justifyContent: "flex-end" }, fontVariantNumeric: "tabular-nums" },
  selected: {
    backgroundColor: tokens.colorBrandBackground2Hover,
    ":hover": { backgroundColor: tokens.colorBrandBackground2Hover },
  },
  strong: { fontWeight: tokens.fontWeightBold },
  gridHead: { whiteSpace: "normal", verticalAlign: "bottom" },
  gridHeadText: { whiteSpace: "normal", overflow: "visible", lineHeight: tokens.lineHeightBase200 },
  gridCell: { borderRight: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke3}`, fontSize: tokens.fontSizeBase200 },
  gridSelected: { backgroundColor: "transparent", ":hover": { backgroundColor: tokens.colorNeutralBackground1Hover } },
  gridMarker: { backgroundColor: tokens.colorBrandBackground2Hover },
  filler: { height: "28px", borderBottom: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke3}` },
  level1: { paddingLeft: INDENT },
  level2: { paddingLeft: `calc(2 * ${INDENT})` },
  level3: { paddingLeft: `calc(3 * ${INDENT})` },
  level4: { paddingLeft: `calc(4 * ${INDENT})` },
  pager: {
    display: "flex",
    alignItems: "center",
    columnGap: tokens.spacingHorizontalM,
    paddingTop: tokens.spacingVerticalS,
    paddingBottom: tokens.spacingVerticalS,
    paddingLeft: tokens.spacingHorizontalS,
    color: tokens.colorNeutralForeground3,
    fontSize: tokens.fontSizeBase200,
  },
  empty: {
    paddingTop: tokens.spacingVerticalM,
    paddingBottom: tokens.spacingVerticalM,
    paddingLeft: tokens.spacingHorizontalXXL,
    fontSize: tokens.fontSizeBase300,
    color: tokens.colorNeutralForeground3,
  },
  twisty: {
    display: "inline-flex",
    alignItems: "center",
    justifyContent: "center",
    width: "20px",
    marginRight: tokens.spacingHorizontalXS,
    padding: 0,
    border: "none",
    background: "none",
    color: tokens.colorNeutralForeground2,
    cursor: "pointer",
    verticalAlign: "middle",
  },
});

function fitWidths(cols: { size: number; min: number }[], avail: number): number[] {
  const sizes = cols.map((c) => c.size);
  const need = sizes.reduce((a, b) => a + b, 0);
  if (avail <= 0 || need <= avail) return sizes;
  const mins = cols.map((c) => Math.min(c.size, Math.max(c.min, Math.ceil(c.size * 0.6))));
  const slack = sizes.reduce((sum, w, i) => sum + (w - mins[i]), 0);
  if (need - slack > avail) return mins;
  const cut = need - avail;
  return sizes.map((w, i) => Math.floor(w - ((w - mins[i]) * cut) / slack));
}

function compareValues(a: unknown, b: unknown): number {
  if (typeof a === "number" && typeof b === "number") return a - b;
  return String(a ?? "").localeCompare(String(b ?? ""), undefined, { numeric: true, sensitivity: "base" });
}

function isEditableTarget(el: EventTarget | null): boolean {
  if (!(el instanceof HTMLElement)) return false;
  const tag = el.tagName;
  if (tag === "INPUT" || tag === "TEXTAREA" || tag === "SELECT" || el.isContentEditable) return true;
  if (el.closest('[role="combobox"], [role="listbox"], [role="menu"]')) return true;
  return false;
}

function toVisibilityState(hidden: string[]): VisibilityState {
  const out: VisibilityState = {};
  for (const id of hidden) out[id] = false;
  return out;
}

function fromVisibilityState(vis: VisibilityState): string[] {
  return Object.entries(vis)
    .filter(([, visible]) => visible === false)
    .map(([id]) => id);
}

function toSortingState(sort: { col: string; dir: "asc" | "desc" } | null | undefined): SortingState {
  return sort ? [{ id: sort.col, desc: sort.dir === "desc" }] : [];
}

function fromSortingState(sorting: SortingState): { col: string; dir: "asc" | "desc" } | null {
  if (sorting.length === 0) return null;
  return { col: sorting[0].id, dir: sorting[0].desc ? "desc" : "asc" };
}

export function DataTable<T>(props: {
  rows: T[];
  columns: Column<T>[];
  rowKey: (row: T) => string | number;
  selectedKey?: string | number | null;
  onSelect?: (row: T) => void;
  onOpen?: (row: T) => void;
  rowStrong?: (row: T) => boolean;
  rowMuted?: (row: T) => boolean;
  level?: (row: T) => number;
  tree?: { expanded: (row: T) => boolean | null; onToggle: (row: T) => void };
  rowActions?: (row: T) => Action[];
  layoutKey?: string;
  label: string;
  emptyTitle?: string;
  hideEmpty?: boolean;
  grid?: { minRows: number };
  paging?: PagedList<unknown>;
  sort?: { col: string | null; desc: boolean; onToggle: (col: string) => void };
  columnChooser?: { hidden: string[]; onChange: (hidden: string[]) => void; onReset?: () => void };
  rowDeps?: unknown[];
}) {
  const s = useStyles();
  const { activeBook, bookPreferences, patchBookPreferences } = useSession();
  const savedLayout: ListLayoutPref | undefined = props.layoutKey
    ? (bookPreferences?.list_layouts?.[props.layoutKey] as ListLayoutPref | undefined)
    : undefined;

  const [columnSizing, setColumnSizing] = useState<ColumnSizingState>(() => savedLayout?.widths ?? {});
  const defaultHidden = props.columns.filter((c) => c.defaultHidden).map((c) => c.id);
  const [columnVisibility, setColumnVisibility] = useState<VisibilityState>(() =>
    toVisibilityState(savedLayout?.hidden ?? defaultHidden),
  );
  const [sorting, setSorting] = useState<SortingState>(() => toSortingState(savedLayout?.sort));
  const syncedKey = useRef<string | undefined>(undefined);
  const saveTimer = useRef<number | undefined>(undefined);

  useEffect(() => {
    const key = `${activeBook ?? ""}:${props.layoutKey ?? ""}`;
    if (!props.layoutKey || !savedLayout) return;
    if (syncedKey.current === key) return;
    syncedKey.current = key;
    if (savedLayout.widths) setColumnSizing(savedLayout.widths);
    if (savedLayout.hidden) setColumnVisibility(toVisibilityState(savedLayout.hidden));
    if (savedLayout.sort !== undefined) setSorting(toSortingState(savedLayout.sort));
  }, [activeBook, props.layoutKey, savedLayout]);

  useEffect(() => () => window.clearTimeout(saveTimer.current), []);

  const persistLayout = (next: ListLayoutPref) => {
    if (!props.layoutKey || !activeBook) return;
    window.clearTimeout(saveTimer.current);
    saveTimer.current = window.setTimeout(() => {
      void patchBookPreferences(activeBook, { list_layouts: { [props.layoutKey!]: next } }).catch(() => undefined);
    }, 600);
  };

  const colById = new Map(props.columns.map((c) => [c.id, c]));
  const stableGrid = Boolean(props.grid && props.rowDeps);
  const colsKey = props.columns.map((c) => `${c.id}:${c.width}:${c.header}`).join("|");
  const tokenKey = `${colsKey}#${props.rows.length}`;
  const latestCols = useRef({ columns: props.columns, rows: props.rows });
  latestCols.current = { columns: props.columns, rows: props.rows };
  const tokenWidths = useMemo(
    () => {
      const { columns, rows } = latestCols.current;
      return new Map(columns.map((c, idx) => [c.id, tokenWidth(c, rows, idx === 0)]));
    },
    [stableGrid ? tokenKey : props.columns, stableGrid ? tokenKey : props.rows],
  );

  const columnDefs = useMemo<ColumnDef<T>[]>(
    () =>
      latestCols.current.columns.map((c, idx) => ({
        id: c.id,
        header: c.header,
        size: Math.max(c.width, captionWidth(shortCaption(c.header)), tokenWidths.get(c.id) ?? 0),
        minSize: 56,
        maxSize: 600,
        enableHiding: idx > 0,
        enableSorting: Boolean(c.sortValue) || Boolean(props.sort),
        enableResizing: Boolean(props.layoutKey),
        accessorFn: c.sortValue ? (row) => c.sortValue!(row) : props.sort ? () => 0 : undefined,
        sortingFn: (rowA, rowB, columnId) => compareValues(rowA.getValue(columnId), rowB.getValue(columnId)),
      })),
    [stableGrid ? colsKey : props.columns, props.layoutKey, props.sort, tokenWidths],
  );
  const chooser = props.columnChooser;
  const controlledSort = props.sort;

  const table = useReactTable({
    data: props.rows,
    columns: columnDefs,
    getRowId: (row) => String(props.rowKey(row)),
    state: {
      sorting: controlledSort ? toSortingState(controlledSort.col ? { col: controlledSort.col, dir: controlledSort.desc ? "desc" : "asc" } : null) : sorting,
      columnVisibility: chooser ? toVisibilityState(chooser.hidden) : columnVisibility,
      columnSizing,
    },
    manualSorting: Boolean(controlledSort),
    columnResizeMode: "onChange",
    onSortingChange: (updater) => {
      setSorting((prev) => {
        const next = typeof updater === "function" ? updater(prev) : updater;
        persistLayout({
          widths: columnSizing,
          hidden: fromVisibilityState(columnVisibility),
          sort: fromSortingState(next),
        });
        return next;
      });
    },
    onColumnVisibilityChange: (updater) => {
      setColumnVisibility((prev) => {
        const next = typeof updater === "function" ? updater(prev) : updater;
        persistLayout({
          widths: columnSizing,
          hidden: fromVisibilityState(next),
          sort: fromSortingState(sorting),
        });
        return next;
      });
    },
    onColumnSizingChange: (updater) => {
      setColumnSizing((prev) => {
        const next = typeof updater === "function" ? updater(prev) : updater;
        persistLayout({
          widths: next,
          hidden: fromVisibilityState(columnVisibility),
          sort: fromSortingState(sorting),
        });
        return next;
      });
    },
    getCoreRowModel: getCoreRowModel(),
    getSortedRowModel: getSortedRowModel(),
  });

  const visibleHeaders = table.getFlatHeaders();
  const tableRows = table.getRowModel().rows;
  const levels = [undefined, s.level1, s.level2, s.level3, s.level4];
  const selectedRowRef = useRef<HTMLElement | null>(null);
  const selectedKey = props.selectedKey;

  useEffect(() => {
    selectedRowRef.current?.scrollIntoView({ block: "nearest" });
  }, [selectedKey, tableRows.length]);

  const latest = useRef({ onSelect: props.onSelect, first: tableRows[0]?.original });
  useEffect(() => {
    latest.current = { onSelect: props.onSelect, first: tableRows[0]?.original };
  });
  useOverlayList(
    props.onOpen && !props.grid
      ? {
          rows: tableRows.map((r) => r.original),
          selectedIndex: tableRows.findIndex((r) => props.rowKey(r.original) === selectedKey),
          select: (row) => props.onSelect?.(row as T),
          open: (row) => props.onOpen?.(row as T),
        }
      : null,
  );
  const lazyKeys = useRef<Set<string | number> | null>(null);
  if (lazyKeys.current === null && stableGrid && tableRows.length > 0) {
    lazyKeys.current = new Set(
      tableRows.length > LAZY_FROM_ROWS ? tableRows.slice(LAZY_EAGER_ROWS).map((r) => props.rowKey(r.original)) : [],
    );
  }
  const lazyStart = lazyKeys.current && lazyKeys.current.size > 0 ? LAZY_EAGER_ROWS : null;
  const firstKey = tableRows.length > 0 ? tableRows[0].id : null;
  const autoSelect = Boolean(props.onSelect) && !props.grid;
  useEffect(() => {
    if (!autoSelect || firstKey === null) return;
    if (selectedKey !== undefined && selectedKey !== null) return;
    const { onSelect, first } = latest.current;
    if (first !== undefined) onSelect?.(first);
  }, [autoSelect, selectedKey, firstKey]);

  const paging = props.paging;
  const sentinelRef = useRef<HTMLDivElement | null>(null);
  const canLoadMore = Boolean(paging?.hasMore && !paging.loadingMore && !paging.loading);
  const loadMore = paging?.loadMore;
  useEffect(() => {
    const el = sentinelRef.current;
    if (!el || !canLoadMore || !loadMore || typeof IntersectionObserver === "undefined") return;
    const io = new IntersectionObserver((items) => {
      if (items.some((i) => i.isIntersecting)) loadMore();
    }, { rootMargin: "200px" });
    io.observe(el);
    return () => io.disconnect();
  }, [canLoadMore, loadMore, tableRows.length]);

  const wrapRef = useRef<HTMLDivElement | null>(null);
  const [avail, setAvail] = useState(0);
  useEffect(() => {
    const el = wrapRef.current;
    if (!el || typeof ResizeObserver === "undefined") return;
    const ro = new ResizeObserver(() => setAvail(el.clientWidth));
    ro.observe(el);
    setAvail(el.clientWidth);
    return () => ro.disconnect();
  }, []);
  const widths = fitWidths(
    visibleHeaders.map((h) => ({
      size: h.getSize(),
      min:
        columnSizing[h.id] !== undefined
          ? h.getSize()
          : Math.max(
              56,
              captionWidth(shortCaption(colById.get(h.id)?.header ?? h.id)),
              tokenWidths.get(h.id) ?? 0,
              colById.get(h.id)?.minWidth ?? 0,
            ),
    })),
    avail - 32,
  );
  const total = 32 + widths.reduce((sum, w) => sum + w, 0);
  const hasCustomLayout =
    fromVisibilityState(columnVisibility).length > 0 ||
    Object.keys(columnSizing).length > 0 ||
    sorting.length > 0;

  const handleKeyDown = (e: ReactKeyboardEvent<HTMLDivElement>) => {
    if (isEditableTarget(e.target)) return;
    if (tableRows.length === 0) return;

    const currentIdx =
      selectedKey !== undefined && selectedKey !== null
        ? tableRows.findIndex((r) => props.rowKey(r.original) === selectedKey)
        : -1;

    if (e.key === "ArrowDown" && props.onSelect) {
      e.preventDefault();
      const nextIdx = currentIdx < tableRows.length - 1 ? currentIdx + 1 : tableRows.length - 1;
      props.onSelect(tableRows[Math.max(0, nextIdx)].original);
    } else if (e.key === "ArrowUp" && props.onSelect) {
      e.preventDefault();
      const nextIdx = currentIdx > 0 ? currentIdx - 1 : 0;
      props.onSelect(tableRows[nextIdx].original);
    } else if (e.key === "Home" && props.onSelect) {
      e.preventDefault();
      props.onSelect(tableRows[0].original);
    } else if (e.key === "End" && props.onSelect) {
      e.preventDefault();
      props.onSelect(tableRows[tableRows.length - 1].original);
    } else if (e.key === "Enter" && props.onOpen && currentIdx >= 0) {
      e.preventDefault();
      props.onOpen(tableRows[currentIdx].original);
    }
  };

  return (
    <div
      ref={wrapRef}
      className={s.wrap}
      tabIndex={props.onSelect || props.onOpen ? 0 : undefined}
      onKeyDown={props.onSelect || props.onOpen ? handleKeyDown : undefined}
    >
      <Table className={s.table} size="extra-small" aria-label={props.label} style={{ minWidth: total }}>
        <colgroup>
          <col style={{ width: 32 }} />
          {visibleHeaders.map((h, i) => (
            <col key={h.id} style={{ width: widths[i] }} />
          ))}
        </colgroup>
        <TableHeader>
          <TableRow className={s.headRow}>
            <TableHeaderCell className={s.head} aria-label="Columns">
              {(props.layoutKey || chooser) && props.columns.length > 1 && (
                <Menu
                  positioning="below-start"
                  checkedValues={{
                    columns: table
                      .getAllLeafColumns()
                      .filter((col) => col.getCanHide() && col.getIsVisible())
                      .map((col) => col.id),
                  }}
                  onCheckedValueChange={(_, d) => {
                    const on = new Set(d.checkedItems);
                    if (chooser) {
                      chooser.onChange(
                        table
                          .getAllLeafColumns()
                          .filter((col) => col.getCanHide() && !on.has(col.id))
                          .map((col) => col.id),
                      );
                      return;
                    }
                    for (const col of table.getAllLeafColumns()) {
                      if (col.getCanHide() && col.getIsVisible() !== on.has(col.id)) col.toggleVisibility();
                    }
                  }}
                >
                  <MenuTrigger disableButtonEnhancement>
                    <Button
                      className={s.colMenuBtn}
                      appearance="transparent"
                      size="small"
                      icon={<MoreVerticalRegular fontSize={14} />}
                      aria-label="Choose columns"
                    />
                  </MenuTrigger>
                  <MenuPopover>
                    <MenuList>
                      {table
                        .getAllLeafColumns()
                        .filter((col) => col.getCanHide())
                        .map((col) => (
                          <MenuItemCheckbox key={col.id} name="columns" value={col.id}>
                            {colById.get(col.id)?.header ?? col.id}
                          </MenuItemCheckbox>
                        ))}
                      {chooser?.onReset && (
                        <MenuItem onClick={chooser.onReset}>Reset columns</MenuItem>
                      )}
                      {!chooser && hasCustomLayout && (
                        <MenuItem
                          onClick={() => {
                            setColumnVisibility(toVisibilityState(defaultHidden));
                            setColumnSizing({});
                            setSorting([]);
                            if (props.layoutKey && activeBook) {
                              void patchBookPreferences(activeBook, { list_layouts: { [props.layoutKey]: null } }).catch(
                                () => undefined,
                              );
                            }
                          }}
                        >
                          Reset columns
                        </MenuItem>
                      )}
                    </MenuList>
                  </MenuPopover>
                </Menu>
              )}
            </TableHeaderCell>
            {visibleHeaders.map((header) => {
              const c = colById.get(header.column.id);
              const sorted = header.column.getIsSorted();
              const canSort = header.column.getCanSort();
              const canResize = header.column.getCanResize();
              return (
                <TableHeaderCell
                  key={header.id}
                  className={mergeClasses(s.head, c?.align === "end" && s.end, canSort && s.sortable, props.grid && s.gridHead)}
                  onClick={
                    canSort
                      ? controlledSort
                        ? () => controlledSort.onToggle(header.column.id)
                        : header.column.getToggleSortingHandler()
                      : undefined
                  }
                >
                  <span className={s.headInner}>
                    <span className={mergeClasses(s.headText, props.grid && s.gridHeadText)} title={c?.header ?? header.id}>
                      {props.grid ? (c?.header ?? header.id) : shortCaption(c?.header ?? header.id)}
                    </span>
                    {sorted === "asc" && <ArrowUpRegular fontSize={12} />}
                    {sorted === "desc" && <ArrowDownRegular fontSize={12} />}
                  </span>
                  {canResize && (
                    <span
                      className={mergeClasses(s.resizeHandle, header.column.getIsResizing() && s.resizing)}
                      onClick={(e) => e.stopPropagation()}
                      onMouseDown={header.getResizeHandler()}
                      onTouchStart={header.getResizeHandler()}
                    />
                  )}
                </TableHeaderCell>
              );
            })}
          </TableRow>
        </TableHeader>
        <TableBody>
          {tableRows.map((tRow, rowIndex) => {
            const row = tRow.original;
            const key = props.rowKey(row);
            const selected = selectedKey !== undefined && selectedKey === key;
            const renderRow = (lazyRef?: (el: HTMLElement | null) => void) => {
              const level = Math.min(props.level?.(row) ?? 0, levels.length - 1);
              const actions = props.rowActions?.(row) ?? [];
              const visibleCells = tRow.getVisibleCells();
              return (
                <TableRow
                  key={key}
                  ref={(el) => {
                    if (selected) selectedRowRef.current = el;
                    lazyRef?.(el);
                  }}
                  className={mergeClasses(
                    s.row,
                    Boolean(props.onSelect || props.onOpen) && s.clickable,
                    selected && (props.grid ? s.gridSelected : s.selected),
                    props.rowStrong?.(row) && s.strong,
                    props.rowMuted?.(row) && s.muted,
                  )}
                  aria-selected={selected}
                  onClick={() => props.onSelect?.(row)}
                  onDoubleClick={(e) => {
                    if (isEditableTarget(e.target)) return;
                    props.onOpen?.(row);
                  }}
                >
                  <TableCell className={mergeClasses(s.cell, s.marker, props.grid && selected && s.gridMarker)}>
                    {selected ? <ArrowRightRegular /> : null}
                  </TableCell>
                  {visibleCells.map((cell, i) => {
                    const c = colById.get(cell.column.id);
                    if (!c) return null;
                    return (
                      <TableCell
                        key={cell.id}
                        className={mergeClasses(s.cell, c.align === "end" && s.end, c.indented && levels[level], props.grid && s.gridCell)}
                      >
                        {i === 0 && actions.length > 0 ? (
                          <div className={s.firstCellWrap}>
                            <div className={s.firstCellContent}>
                              {props.tree && <Twisty row={row} tree={props.tree} />}
                              {c.render(row)}
                            </div>
                            <Menu positioning="below-end">
                              <MenuTrigger disableButtonEnhancement>
                                <Button
                                  className={mergeClasses("ll-row-more", s.rowMore, selected && s.rowMoreVisible)}
                                  appearance="subtle"
                                  size="small"
                                  icon={<MoreVerticalRegular fontSize={14} />}
                                  aria-label="More options"
                                  onClick={(e) => {
                                    e.stopPropagation();
                                    props.onSelect?.(row);
                                  }}
                                />
                              </MenuTrigger>
                              <MenuPopover>
                                <MenuList>
                                  {actions.map((a) => (
                                    <MenuItem
                                      key={a.label}
                                      icon={a.icon}
                                      disabled={a.disabled}
                                      onClick={(e) => {
                                        e.stopPropagation();
                                        a.onClick();
                                      }}
                                    >
                                      {a.label}
                                    </MenuItem>
                                  ))}
                                </MenuList>
                              </MenuPopover>
                            </Menu>
                          </div>
                        ) : (
                          <>
                            {i === 0 && props.tree && <Twisty row={row} tree={props.tree} />}
                            {c.render(row)}
                          </>
                        )}
                      </TableCell>
                    );
                  })}
                </TableRow>
              );
            };
            if (!stableGrid) return renderRow();
            return (
              <GridRow
                key={key}
                row={row}
                selected={selected}
                strong={props.rowStrong?.(row) ?? false}
                colsKey={colsKey}
                deps={props.rowDeps ?? []}
                lazy={lazyStart !== null && rowIndex >= lazyStart && (lazyKeys.current?.has(key) ?? false)}
                cells={visibleHeaders.length + 1}
                render={renderRow}
              />
            );
          })}
          {props.grid &&
            Array.from({ length: Math.max(0, props.grid.minRows - tableRows.length) }, (_, i) => (
              <TableRow key={`filler-${i}`} className={s.filler} aria-hidden>
                <TableCell className={s.cell} />
                {visibleHeaders.map((h) => (
                  <TableCell key={h.id} className={mergeClasses(s.cell, s.gridCell)} />
                ))}
              </TableRow>
            ))}
        </TableBody>
      </Table>
      {paging && tableRows.length > 0 && (
        <div ref={sentinelRef} className={s.pager} aria-live="polite">
          <Text size={200}>
            {paging.hasMore
              ? `${tableRows.length.toLocaleString()} of ${paging.total.toLocaleString()} shown`
              : `${paging.total.toLocaleString()} ${paging.total === 1 ? "record" : "records"}`}
          </Text>
          {paging.loadingMore || (paging.loading && paging.rows.length > 0) ? (
            <Spinner size="extra-tiny" />
          ) : (
            paging.hasMore && (
              <Button size="small" appearance="subtle" onClick={paging.loadMore}>
                Load more
              </Button>
            )
          )}
        </div>
      )}
      {tableRows.length === 0 && !props.hideEmpty && (
        <div className={s.empty}>{props.emptyTitle ?? "(There is nothing to show in this view)"}</div>
      )}
    </div>
  );
}

const LAZY_FROM_ROWS = 60;
const LAZY_EAGER_ROWS = 40;

function sameDeps(a: unknown[], b: unknown[]): boolean {
  if (a.length !== b.length) return false;
  for (let i = 0; i < a.length; i++) if (!Object.is(a[i], b[i])) return false;
  return true;
}

interface GridRowProps {
  row: unknown;
  selected: boolean;
  strong: boolean;
  colsKey: string;
  deps: unknown[];
  lazy: boolean;
  cells: number;
  render: (lazyRef?: (el: HTMLElement | null) => void) => ReactNode;
}

const GridRow = memo(
  function GridRow(props: GridRowProps) {
    const s = useStyles();
    const [shown, setShown] = useState(!props.lazy);
    const io = useRef<IntersectionObserver | null>(null);
    useEffect(() => () => io.current?.disconnect(), []);
    if (shown) return <>{props.render()}</>;
    const watch = (el: HTMLElement | null) => {
      io.current?.disconnect();
      if (!el || typeof IntersectionObserver === "undefined") {
        if (el) setShown(true);
        return;
      }
      io.current = new IntersectionObserver(
        (items) => {
          if (items.some((i) => i.isIntersecting)) {
            io.current?.disconnect();
            setShown(true);
          }
        },
        { rootMargin: "800px 0px" },
      );
      io.current.observe(el);
    };
    return (
      <TableRow ref={watch} className={s.row} aria-hidden>
        {Array.from({ length: props.cells }, (_, i) => (
          <TableCell key={i} className={s.cell} />
        ))}
      </TableRow>
    );
  },
  (a, b) =>
    a.row === b.row &&
    a.selected === b.selected &&
    a.strong === b.strong &&
    a.colsKey === b.colsKey &&
    a.lazy === b.lazy &&
    a.cells === b.cells &&
    sameDeps(a.deps, b.deps),
);

function Twisty<T>(props: { row: T; tree: { expanded: (row: T) => boolean | null; onToggle: (row: T) => void } }) {
  const s = useStyles();
  const open = props.tree.expanded(props.row);
  if (open === null) return <span className={s.twisty} />;
  return (
    <button
      type="button"
      className={s.twisty}
      aria-label={open ? "Collapse" : "Expand"}
      aria-expanded={open}
      onClick={(e) => {
        e.stopPropagation();
        props.tree.onToggle(props.row);
      }}
    >
      {open ? <ChevronDownRegular /> : <ChevronRightRegular />}
    </button>
  );
}
