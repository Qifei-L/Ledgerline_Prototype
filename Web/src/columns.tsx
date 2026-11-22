// The grids' columns and rows, on TanStack Table (column model: widths, drag-to-resize edges, visibility, order) and
// TanStack Virtual (only the rows in view are drawn). Each column's width comes from the page description (`w`, px);
// the one column without `w` (the description text) takes the room left, at least FLEX_MIN. Widths, the columns shown and
// their order are remembered per page; when the columns do not fit, the table scrolls sideways. Headers are dragged to
// reorder (dnd-kit, as in TanStack's column DnD example); 「列…」 picks the columns shown.
import { useEffect, useMemo, useState, type CSSProperties, type ReactNode, type RefCallback } from "react";
import {
  getCoreRowModel, useReactTable, type ColumnOrderState, type ColumnSizingState, type Header, type Updater, type VisibilityState,
} from "@tanstack/react-table";
import { useVirtualizer } from "@tanstack/react-virtual";
import {
  closestCenter, DndContext, MouseSensor, TouchSensor, useSensor, useSensors, type DragEndEvent,
} from "@dnd-kit/core";
import { restrictToHorizontalAxis } from "@dnd-kit/modifiers";
import { arrayMove, horizontalListSortingStrategy, SortableContext, useSortable } from "@dnd-kit/sortable";
import { CSS } from "@dnd-kit/utilities";
import { Button, Checkbox, Input, makeStyles, Popover, PopoverSurface, PopoverTrigger, tokens } from "@fluentui/react-components";
import { ColumnTripleEditRegular, SearchRegular } from "@fluentui/react-icons";
import type { Column, Page } from "./desc";

const FLEX_MIN = 160;
const DEFAULT_W = 120;
const EMPTY: unknown[] = [];

interface Saved {
  sizing: ColumnSizingState;
  visibility: VisibilityState;
  order: ColumnOrderState;
}

const storeKey = (p: Page) => `ledgerline.grid.${p.id}`;

function defaults(p: Page): Saved {
  return {
    sizing: {},
    visibility: Object.fromEntries(p.columns.map((c) => [c.key, c.importance !== "additional"])),
    order: p.columns.map((c) => c.key),
  };
}

function load(p: Page): Saved {
  const d = defaults(p);
  try {
    const s = JSON.parse(localStorage.getItem(storeKey(p)) ?? "null");
    if (s && typeof s === "object") {
      // A column added to the description since: at its place at the end, shown as the description says.
      const order = (Array.isArray(s.order) ? s.order : []).filter((k: string) => d.order.includes(k));
      return { sizing: s.sizing ?? {}, visibility: { ...d.visibility, ...s.visibility }, order: [...order, ...d.order.filter((k) => !order.includes(k))] };
    }
  } catch {
    // no storage: the defaults
  }
  return d;
}

function store(p: Page, s: Saved | null) {
  try {
    if (s) localStorage.setItem(storeKey(p), JSON.stringify(s));
    else localStorage.removeItem(storeKey(p));
  } catch {
    // no storage: for this visit only
  }
}

export interface Grid {
  /** The columns drawn, in order, with their widths. */
  cols: Column[];
  widths: number[];
  /** Header cells in order (for the resize handle and dragging). */
  headers: Header<unknown, unknown>[];
  width: number;
  visible: VisibilityState;
  setVisible: (key: string, on: boolean) => void;
  showAll: () => void;
  reset: () => void;
  setOrder: (order: ColumnOrderState) => void;
  order: ColumnOrderState;
  /** Put on the scroll area: its width shares out the room, it is what the rows scroll in. */
  ref: RefCallback<HTMLElement>;
  el: HTMLElement | null;
}

/** The page's columns. `reserve`: room taken by columns outside the description (the row status column). */
export function useGrid(page: Page, reserve = 0): Grid {
  const [saved, setSaved] = useState(() => load(page));
  const [el, setEl] = useState<HTMLElement | null>(null);
  const [room, setRoom] = useState(0);

  useEffect(() => {
    if (!el) return;
    setRoom(el.clientWidth);
    const ro = new ResizeObserver(([e]) => setRoom(Math.floor(e.contentRect.width)));
    ro.observe(el);
    return () => ro.disconnect();
  }, [el]);

  const flexKey = page.columns.find((c) => c.w === undefined && saved.visibility[c.key] && saved.sizing[c.key] === undefined)?.key;
  const defs = useMemo(() => {
    const size = (c: Column) => saved.sizing[c.key] ?? c.w ?? DEFAULT_W;
    const others = page.columns.filter((c) => saved.visibility[c.key] && c.key !== flexKey).reduce((s, c) => s + size(c), 0);
    return page.columns.map((c) => ({
      id: c.key,
      size: c.key === flexKey ? Math.max(FLEX_MIN, room - reserve - 2 - others) : c.w ?? DEFAULT_W,
      minSize: c.w === undefined ? FLEX_MIN : 40,
      maxSize: 1200,
    }));
  }, [page, room, reserve, saved, flexKey]);

  const change = <K extends keyof Saved>(k: K) => (u: Updater<Saved[K]>) =>
    setSaved((prev) => {
      const next = { ...prev, [k]: typeof u === "function" ? (u as (o: Saved[K]) => Saved[K])(prev[k]) : u };
      store(page, next);
      return next;
    });

  const table = useReactTable({
    data: EMPTY,
    columns: defs,
    getCoreRowModel: getCoreRowModel(),
    state: { columnSizing: saved.sizing, columnVisibility: saved.visibility, columnOrder: saved.order },
    onColumnSizingChange: change("sizing"),
    onColumnVisibilityChange: change("visibility"),
    onColumnOrderChange: change("order"),
    columnResizeMode: "onChange",
  });

  const headers = table.getHeaderGroups()[0].headers;
  const byKey = new Map(page.columns.map((c) => [c.key, c]));
  const widths = headers.map((h) => h.getSize());
  return {
    cols: headers.map((h) => byKey.get(h.column.id)!),
    widths,
    headers,
    width: widths.reduce((a, b) => a + b, 0),
    visible: saved.visibility,
    setVisible: (key, on) => table.getColumn(key)?.toggleVisibility(on),
    showAll: () => table.toggleAllColumnsVisible(true),
    reset: () => {
      store(page, null);
      setSaved(defaults(page));
    },
    order: saved.order,
    setOrder: (o) => table.setColumnOrder(o),
    ref: setEl,
    el,
  };
}

/** Around the table: its header cells (HeaderCell) are dragged to reorder the columns. */
export function ColumnDnd({ grid, children }: { grid: Grid; children: ReactNode }) {
  const sensors = useSensors(useSensor(MouseSensor, { activationConstraint: { distance: 4 } }), useSensor(TouchSensor, { activationConstraint: { delay: 200, tolerance: 5 } }));
  const end = ({ active, over }: DragEndEvent) => {
    if (!over || active.id === over.id) return;
    const o = grid.order;
    grid.setOrder(arrayMove(o, o.indexOf(String(active.id)), o.indexOf(String(over.id))));
  };
  return (
    <DndContext sensors={sensors} collisionDetection={closestCenter} modifiers={[restrictToHorizontalAxis]} onDragEnd={end}>
      <SortableContext items={grid.headers.map((h) => h.column.id)} strategy={horizontalListSortingStrategy}>{children}</SortableContext>
    </DndContext>
  );
}

/** A header cell: dragged to reorder, its right edge dragged to resize (double-click: back to the default width). */
export function HeaderCell({ h, className, title, children }: { h: Header<unknown, unknown>; className?: string; title?: string; children: ReactNode }) {
  const { attributes, listeners, setNodeRef, transform, isDragging } = useSortable({ id: h.column.id });
  const style: CSSProperties = {
    width: h.getSize(),
    transform: CSS.Translate.toString(transform),
    opacity: isDragging ? 0.8 : 1,
    zIndex: isDragging ? 3 : undefined,
    cursor: "grab",
  };
  return (
    <th ref={setNodeRef} className={className} title={title} style={style} {...attributes} {...listeners} tabIndex={-1}>
      {children}
      <span className={"col-resize" + (h.column.getIsResizing() ? " on" : "")} onDoubleClick={() => h.column.resetSize()}
        onMouseDown={(e) => { e.stopPropagation(); h.getResizeHandler()(e); }}
        onTouchStart={(e) => { e.stopPropagation(); h.getResizeHandler()(e); }} />
    </th>
  );
}

/** The rows in view of the scroll area (fixed row height); spacer heights above and below them. */
export function useRowWindow(el: HTMLElement | null, count: number, rowH: number, headH: number, footH: number) {
  const v = useVirtualizer({
    count, getScrollElement: () => el, estimateSize: () => rowH, overscan: 12,
    paddingStart: headH, scrollPaddingStart: headH, scrollPaddingEnd: footH,
    initialRect: { width: 0, height: 800 },
  });
  const items = v.getVirtualItems();
  return {
    items,
    top: items.length ? items[0].start - headH : 0,
    bottom: items.length ? v.getTotalSize() - items[items.length - 1].end : 0,
    /** Scroll row `i` in (clear of the sticky header and total row) when it is not. */
    show: (i: number) => v.scrollToIndex(i, { align: "auto" }),
  };
}

const useStyles = makeStyles({
  surface: { width: "280px", padding: tokens.spacingVerticalS, display: "flex", flexDirection: "column", gap: tokens.spacingVerticalS },
  list: { maxHeight: "55vh", overflowY: "auto", overflowX: "hidden", display: "flex", flexDirection: "column" },
  item: { minWidth: 0, "& label": { overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap" } },
  foot: { display: "flex", gap: tokens.spacingHorizontalS, justifyContent: "flex-end", borderTop: `1px solid ${tokens.colorNeutralStroke2}`, paddingTop: tokens.spacingVerticalS },
});

/** 「列…」: search, a check box per column, 全部显示 / 恢复默认 (columns, order and widths). */
export function ColumnsMenu({ page, grid }: { page: Page; grid: Grid }) {
  const s = useStyles();
  const [q, setQ] = useState("");
  const low = q.trim().toLowerCase();
  const list = page.columns.filter((c) => !low || c.title.toLowerCase().includes(low));
  return (
    <Popover positioning="below-end" onOpenChange={(_, d) => !d.open && setQ("")}>
      <PopoverTrigger disableButtonEnhancement>
        <Button size="small" appearance="subtle" icon={<ColumnTripleEditRegular />}>列…</Button>
      </PopoverTrigger>
      <PopoverSurface className={s.surface}>
        <Input size="small" value={q} onChange={(_, d) => setQ(d.value)} placeholder="搜索列" contentBefore={<SearchRegular />} />
        <div className={s.list}>
          {list.map((c) => (
            <Checkbox key={c.key} className={s.item} title={c.hint} label={c.title} checked={!!grid.visible[c.key]}
              onChange={(_, d) => grid.setVisible(c.key, !!d.checked)} />
          ))}
          {!list.length && <span style={{ color: tokens.colorNeutralForeground3, padding: 6 }}>没有匹配的列</span>}
        </div>
        <div className={s.foot}>
          <Button size="small" onClick={grid.showAll}>全部显示</Button>
          <Button size="small" onClick={grid.reset}>恢复默认</Button>
        </div>
      </PopoverSurface>
    </Popover>
  );
}
