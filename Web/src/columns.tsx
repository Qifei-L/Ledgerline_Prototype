// Column layout that fits the window (Slint/src/view.rs Spec: measure / layout) and the 「列…」 chooser.
// Each column gets the width its title and content need (codes, dates, amounts are never cut); when the columns do not
// fit, free text shrinks first (down to its width class), then columns drop out from the right: additional, then
// standard (text before numbers), promoted ones last, amounts the very last. Widths are worked out when the rows load
// and when the window changes, never while typing.
import { useEffect, useMemo, useRef, useState, type RefCallback } from "react";
import {
  Button, Menu, MenuDivider, MenuGroup, MenuGroupHeader, MenuItem, MenuItemCheckbox, MenuList, MenuPopover, MenuTrigger,
} from "@fluentui/react-components";
import { ArrowResetRegular, ColumnTripleEditRegular } from "@fluentui/react-icons";
import { classWidth, isNumeric, type Column, type Page } from "./desc";

let ctx: CanvasRenderingContext2D | null = null;
let family = "";

/** Width of `s` in the table font (12px; titles 600). */
export function textWidth(s: string, bold = false): number {
  if (!s) return 0;
  if (!ctx) {
    ctx = document.createElement("canvas").getContext("2d");
    family = getComputedStyle(document.body).fontFamily || "system-ui, sans-serif";
  }
  if (!ctx) return s.length * 12;
  ctx.font = `${bold ? "600 " : ""}12px ${family}`;
  return Math.ceil(ctx.measureText(s).width);
}

/** Room around a cell's text: padding, border, a pixel of slack. */
const PAD = 14;
const SAMPLE_DATE = "2026-11-22";
const MAX_ROWS = 500;

interface Need {
  need: number[];
  /** `need` counts rows (else only titles: the columns keep their width class until data comes). */
  measured: boolean;
}

function measure(cols: Column[], rows: Record<string, string>[]): Need {
  const need = cols.map((c) => textWidth(c.title, true) + PAD + (c.required ? 8 : 0));
  cols.forEach((c, i) => {
    if (c.kind === "date") need[i] = Math.max(need[i], textWidth(SAMPLE_DATE) + PAD);
  });
  for (const r of rows.slice(0, MAX_ROWS))
    cols.forEach((c, i) => {
      const t = r[c.key];
      if (t) need[i] = Math.max(need[i], textWidth(t) + PAD);
    });
  return { need, measured: rows.length > 0 };
}

const isText = (c: Column) => c.kind === "text";

export interface Fit {
  /** The columns drawn, with their widths. */
  shown: { col: Column; w: number }[];
  /** Per page column: chosen in 「列…」. */
  visible: boolean[];
  /** Per page column: chosen but the window is too narrow for it. */
  auto: boolean[];
  /** null: back to the defaults (fitted to the window). */
  setVisible: (v: boolean[] | null) => void;
  /** The element whose width the columns share. */
  ref: RefCallback<HTMLElement>;
}

function layout(cols: Column[], visible: boolean[], { need, measured }: Need, width: number, keep: boolean) {
  const avail = Math.max(200, width - 2);
  const fit = (i: number) => Math.min(need[i], isText(cols[i]) ? 320 : 480);
  // Editable columns keep room to type in; a read-only one asks for its content once rows are measured.
  const pref = (i: number) => (measured && !cols[i].edit ? fit(i) : Math.max(classWidth(cols[i]), fit(i)));
  // The narrowest before a column is hidden: its content (codes, dates, numbers are never cut); free text down to its class.
  const min = (i: number) => (isText(cols[i]) ? Math.min(fit(i), classWidth(cols[i])) : fit(i));

  const vis = cols.map((_, i) => i).filter((i) => visible[i]);
  const auto = cols.map(() => false);
  const rank = (c: Column) => (c.importance === "additional" ? 0 : c.importance === "promoted" ? 2 : 1);
  // Columns the user chose in 「列…」 stay: the table scrolls sideways rather than drop them.
  while (!keep && vis.length > 2 && vis.reduce((s, i) => s + min(i), 0) > avail) {
    const pick = (f: (c: Column, p: number) => boolean) => {
      for (let p = vis.length - 1; p >= 0; p--) if (f(cols[vis[p]], p)) return p;
      return -1;
    };
    let p = -1;
    for (const r of [0, 1]) {
      if (p < 0) p = pick((c) => rank(c) === r && !isNumeric(c));
      if (p < 0) p = pick((c) => rank(c) === r);
    }
    if (p < 0) p = pick((c, at) => at >= 2 && !isNumeric(c));
    if (p < 0) p = vis.length - 1;
    auto[vis[p]] = true;
    vis.splice(p, 1);
  }
  const prefSum = vis.reduce((s, i) => s + pref(i), 0);
  const minSum = vis.reduce((s, i) => s + min(i), 0);
  const w = new Map<number, number>();
  if (avail >= prefSum) {
    // Spare room fills the width: it goes to the text columns (descriptions, names), else to every column.
    const text = vis.filter((i) => isText(cols[i]));
    const grow = text.length ? text : vis;
    const gSum = grow.reduce((s, i) => s + pref(i), 0);
    const extra = avail - prefSum;
    for (const i of vis) {
      const p = pref(i);
      w.set(i, p + (grow.includes(i) && gSum > 0 ? (extra * p) / gSum : 0));
    }
  } else {
    const scale = prefSum > minSum ? Math.min(1, Math.max(0, (avail - minSum) / (prefSum - minSum))) : 0;
    for (const i of vis) w.set(i, min(i) + (pref(i) - min(i)) * scale);
  }
  return { shown: vis.map((i) => ({ col: cols[i], w: Math.floor(w.get(i)!) })), auto };
}

// Stored as column keys, so a reordered description keeps the choice.
const storeKey = (p: Page) => `ledgerline.columns2.${p.id}`;

/** The columns shown, and whether the user chose them (then the window never hides any). */
function loadVisible(p: Page): { v: boolean[]; chosen: boolean } {
  const dflt = p.columns.map((c) => c.importance !== "additional");
  try {
    const keys = JSON.parse(localStorage.getItem(storeKey(p)) ?? "null");
    if (Array.isArray(keys)) return { v: p.columns.map((c) => keys.includes(c.key)), chosen: true };
  } catch {
    // no storage: the defaults
  }
  return { v: dflt, chosen: false };
}

/** The page's columns laid out in the width of the element `ref` is put on. `rows` (the texts per column key) is read
 *  only when `version` changes: a load, not an edit. */
export function useColumns(page: Page, rows: () => Record<string, string>[], version: unknown, reserve = 0): Fit {
  const cols = page.columns;
  const [{ v: visible, chosen }, setVis] = useState(() => loadVisible(page));
  const [width, setWidth] = useState(0);
  const ro = useRef<ResizeObserver | null>(null);
  const rowsRef = useRef(rows);
  rowsRef.current = rows;

  const need = useMemo(() => measure(cols, rowsRef.current()), [cols, version]);

  const ref: RefCallback<HTMLElement> = useMemo(() => (el) => {
    ro.current?.disconnect();
    ro.current = null;
    if (!el) return;
    setWidth(Math.floor(el.clientWidth));
    ro.current = new ResizeObserver(([e]) => setWidth(Math.floor(e.contentRect.width)));
    ro.current.observe(el);
  }, []);
  useEffect(() => () => ro.current?.disconnect(), []);

  const laid = useMemo(() => layout(cols, visible, need, (width || 1000) - reserve, chosen), [cols, visible, need, width, reserve, chosen]);

  const setVisible = (v: boolean[] | null) => {
    const dflt = page.columns.map((c) => c.importance !== "additional");
    setVis(v ? { v, chosen: true } : { v: dflt, chosen: false });
    try {
      if (v) localStorage.setItem(storeKey(page), JSON.stringify(page.columns.filter((_, i) => v[i]).map((c) => c.key)));
      else localStorage.removeItem(storeKey(page));
    } catch {
      // no storage: chosen for this visit only
    }
  };
  return { ...laid, visible, setVisible, ref };
}

/** 「列…」: every column with a check box; columns the window has no room for say so. */
export function ColumnsMenu({ page, fit }: { page: Page; fit: Fit }) {
  const reset = () => fit.setVisible(null);
  const all = () => fit.setVisible(page.columns.map(() => true));
  const checked = page.columns.filter((_, i) => fit.visible[i]).map((c) => c.key);
  return (
    <Menu persistOnItemClick checkedValues={{ cols: checked }}
      onCheckedValueChange={(_, d) => fit.setVisible(page.columns.map((c) => d.checkedItems.includes(c.key)))}>
      <MenuTrigger disableButtonEnhancement>
        <Button size="small" appearance="subtle" icon={<ColumnTripleEditRegular />}>列…</Button>
      </MenuTrigger>
      <MenuPopover>
        <MenuList style={{ maxHeight: "70vh", overflowY: "auto", minWidth: 260 }}>
          <MenuGroup>
            <MenuGroupHeader>显示的列</MenuGroupHeader>
            {page.columns.map((c, i) => (
              <MenuItemCheckbox key={c.key} name="cols" value={c.key} title={c.hint}
                secondaryContent={fit.visible[i] && fit.auto[i] ? "窗口太窄，暂时隐藏" : undefined}>
                {c.title}
              </MenuItemCheckbox>
            ))}
          </MenuGroup>
          <MenuDivider />
          <MenuItem icon={<ColumnTripleEditRegular />} onClick={all}>全部显示</MenuItem>
          <MenuItem icon={<ArrowResetRegular />} onClick={reset}>恢复默认</MenuItem>
        </MenuList>
      </MenuPopover>
    </Menu>
  );
}
