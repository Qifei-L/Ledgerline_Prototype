// The simple entry grid (a page with "entry": "simple"; Slint/src/view/simple.rs): every cell a plain input, always editable.
// Tab right, Enter down, Shift+Enter up; Enter on a typed-in last row adds a row (carry columns from the row above).
// Lookup columns list their options under the cell. A row is written (insert or update through the page's write) when the
// keyboard leaves it and its required cells are filled; a refused row keeps its text and the refused cell turns red.
// Problems show in three layers (Problems.tsx): the reason above the cell (mouse or keyboard on it), a mark in the row's
// status column, and 「N 个问题」 in the page head listing them all.
import Decimal from "decimal.js";
import { useEffect, useLayoutEffect, useRef, useState, type ChangeEvent, type FocusEvent, type KeyboardEvent, type MouseEvent } from "react";
import { Text, Tooltip } from "@fluentui/react-components";
import { DeleteRegular } from "@fluentui/react-icons";
import { forgetLookup, forgetLookups, getData, lookupOptions, Refusal, run, text, write, type Row } from "../api";
import { Actions, type Act } from "../Actions";
import { ColumnDnd, ColumnsMenu, HeaderCell, useGrid, useRowWindow } from "../columns";
import { PageHead } from "../PageHead";
import { fill, fmtMoney, isMoney, isNumeric, parseAmount, parseDate, workDate, type Action, type Column, type Page } from "../desc";
import { FactBoxPane, PaneToggle, usePaneOpen } from "../FactBoxes";
import { Filters, initialValues, type Values } from "../Filters";
import { CellPicker, type PickerOption, type PickerTab } from "../picker/index";
import { PreviewDialog, type Dialog, type DialogError } from "../PreviewDialog";
import { CellTip, ProblemsButton, RowStatus, type Problem, type RowState } from "../Problems";
import { ApplyDialog, type ApplyCtx, type Applied, type ApplyMark } from "../ApplyDialog";

type Texts = Record<string, string>;

interface GRow {
  id: number;
  /** The row as the server sent it; null until it is written. */
  raw: Row | null;
  /** One text per column: what the cell shows, as last read or written, and as last sent. */
  vals: Texts;
  saved: Texts;
  sent: Texts;
  saving: boolean;
  /** The column the server (or reading the text) refused, and why. */
  bad: string | null;
  badMsg: string;
  /** Left with a required cell blank: the blank shows as a problem even while the keyboard is back in the row. */
  left: boolean;
  /** Cells the keyboard has left (checked on leaving), and what was found wrong with them. */
  visited: Set<string>;
  cellBad: Record<string, string>;
  /** Just saved: the status column shows a check that fades. */
  flash: boolean;
  /** 核销 decided in the dialog, written with the row's next save (null: nothing pending). */
  apply: Applied | null;
}

/** The row status column's width (no title, not in the column layout). */
const STATUS_W = 22;
/** Fixed heights (px) of a row, the header and the total row: the rows in view are worked out from them. */
const ROW_H = 23;
const HEAD_H = 25;
const FOOT_H = 23;
/** A text cell being edited grows downward to this many lines, then scrolls inside. */
const GROW_LINES = 5;
const LINE_H = 16;

const same = (a: Texts, b: Texts) => Object.keys(a).every((k) => a[k] === b[k]);
const used = (r: GRow) => r.raw !== null || !same(r.vals, r.saved) || r.apply !== null;
/** Typed or applied since the last write. */
const dirty = (r: GRow) => !same(r.vals, r.saved) || r.apply !== null;
const cellId = (r: GRow, c: Column) => `${r.id}:${c.key}`;

/** What an editable cell shows for the server's row: amounts grouped (blank for 0), `sign: negate` the other way round. */
function editText(c: Column, raw: Row): string {
  const t = text(raw[c.key]);
  if (c.showLabel && c.lookup?.labelTo) return withLabel(t, text(raw[c.lookup.labelTo]));
  if (c.edit === "choice") return c.options?.find((o) => o.value === t)?.label ?? t;
  if (!isNumeric(c) || t === "") return t;
  const n = new Decimal(t);
  return n.isZero() ? "" : fmtMoney(c.sign === "negate" ? n.neg() : n);
}

/** A `showLabel` lookup cell's text: "code name" (just the code when there is no other name). */
const withLabel = (code: string, name: string) => (code && name && name !== code ? `${code} ${name}` : code);

/** The value a cell's text stands for: for a `showLabel` cell, the code when the text is "code name" with the row's
 *  name (`labelTo`), else the text as typed. */
function cellValue(c: Column, vals: Texts, t = vals[c.key]): string {
  if (!c.showLabel || !c.lookup?.labelTo) return t;
  const name = vals[c.lookup.labelTo] ?? "";
  const i = t.indexOf(" ");
  return i > 0 && name && t.slice(i + 1) === name ? t.slice(0, i) : t;
}

/** A cell with a drop-down: a lookup (options from the server) or a choice (the description's options). */
const picks = (c: Column) => c.edit === "lookup" || (c.edit === "choice" && !!c.options?.length);

/** A free-text cell (not a lookup): while edited, text longer than the cell shows whole, wrapped, over the rows below. */
const grows = (c: Column) => c.kind === "text" && c.edit === "text";

type Editor = HTMLInputElement | HTMLTextAreaElement;

/** value, label; for a lookup over several kinds (`types`), the kind's tag and value. */
type Opt = [string, string, string?, string?];

/** The open lookup list: which cell, its options. */
interface PickState {
  cell: string;
  rowId: number;
  col: Column;
  opts: Opt[];
  /** "个客户" → "12 个客户匹配"; "项" → "3 项匹配". */
  noun: string;
  /** Shown instead of the list when there is nothing to list yet ("先选账户"). */
  hint?: string;
}

/** The list's options: the code in grey before the name; over several kinds, each on its kind's tab. */
const pickOptions = (p: PickState): PickerOption[] =>
  p.opts.map(([v, l, , kind]) => (l && l !== v ? { value: v, code: v, label: l, tab: kind } : { value: v, label: v, tab: kind }));
/** Over several kinds (a journal's 账户): a tab each (客户 | 供应商 | 科目 | 银行). */
const pickTabs = (p: PickState): PickerTab[] | undefined => p.col.lookup?.types?.map((t) => ({ value: t.value, label: t.tag }));

/** The edited text cell as tall as its wrapped text (up to GROW_LINES lines, then it scrolls); the row keeps its height. */
function grow(el: HTMLTextAreaElement) {
  el.style.height = "auto";
  const h = Math.min(el.scrollHeight, GROW_LINES * LINE_H + 6);
  el.style.height = `${Math.max(h, ROW_H - 1)}px`;
  el.classList.toggle("grown", h > ROW_H);
}

function shrink(el: HTMLTextAreaElement) {
  el.style.height = "";
  el.classList.remove("grown");
  el.scrollTop = 0;
}

/** On hover, a cell cut short ("…") has its whole text as the tooltip. */
function cutTitle(el: HTMLElement) {
  const cut = el.scrollWidth > el.clientWidth + 1;
  if (el instanceof HTMLInputElement || el instanceof HTMLTextAreaElement) el.title = cut && document.activeElement !== el ? el.value : "";
  else if (el.matches("td.ro")) el.title = cut ? el.textContent ?? "" : "";
}

export function EntryPage({ page }: { page: Page }) {
  const cols = page.columns;

  const [values, setValues] = useState<Values>(() => initialValues(page.filters));
  const valuesRef = useRef(values);
  /** The row whose delete button was clicked once: a second click within 3 s deletes it. */
  const [armed, setArmed] = useState<number | null>(null);
  valuesRef.current = values;
  const [, setTick] = useState(0);
  const redraw = () => setTick((t) => t + 1);
  /** A problem with no cell (the rows did not load, a delete was refused). */
  const [pageErr, setPageErr] = useState("");
  const [status, setStatus] = useState("");
  const [dialog, setDialog] = useState<Dialog | null>(null);
  const [paneOpen, setPaneOpen] = usePaneOpen();
  /** Bumped after posting: the FactBoxes read again (balances changed). */
  const [postNo, setPostNo] = useState(0);
  const body = useRef<HTMLTableSectionElement>(null);
  const focusTo = useRef<string | null>(null);
  const g = useRef({
    rows: [] as GRow[],
    nextId: 1,
    /** Bumped on every (re)load: a write answered for an older grid is not merged. */
    gen: 0,
    /** The row with the keyboard; the row last typed in (删除行 acts on it). */
    cur: null as number | null,
    last: null as number | null,
    record: {} as Row,
    pick: null as PickState | null,
    pending: new Set<Promise<void>>(),
    loaded: false,
    /** Renders spent scrolling a row in to put the keyboard in it. */
    tries: 0,
    /** The scope value the rows were filtered by. */
    scopeVal: "",
    /** The cell under the mouse; the cell with the keyboard. */
    hover: null as string | null,
    focus: null as string | null,
  }).current;
  // The lookup filters' options changed (a batch's line count).
  const [filterVer, setFilterVer] = useState(0);
  const batchesChanged = () => {
    for (const f of page.filters ?? []) if (f.lookup && f.key === "batch") forgetLookup(f.lookup.source);
    setFilterVer((v) => v + 1);
  };

  /** The filter the grid is for (the receiving bank): rows outside it are not shown. */
  const scope = page.filters?.find((f) => f.rowField && f.lookup);
  // The picked filter's codes (the bank accounts). A line whose value is not one of them (e.g. a G/L account as the
  // balancing account) belongs to no bank view, so it shows in every view rather than in none.
  const scopeCodes = useRef<Set<string>>(new Set());
  const inScope = (raw: Row) => {
    const v = scope ? valuesRef.current[scope.key] : "";
    const t = scope ? text(raw[scope.rowField!]) : "";
    return !v || t === "" || t === v || !scopeCodes.current.has(t);
  };

  const grid = useGrid(page, STATUS_W);
  const shown = grid.cols;
  const win = useRowWindow(grid.el, g.rows.length, ROW_H, HEAD_H, FOOT_H);
  const firstEdit = shown.find((c) => c.edit) ?? cols.find((c) => c.edit)!;
  const sumCol = shown.find((c) => isNumeric(c) && c.edit);
  /** The 核销 column (a cash receipt journal): one cell that opens the apply dialog. */
  const applyCol = cols.find((c) => c.edit === "apply");
  const [applyRow, setApplyRow] = useState<{ r: GRow; ctx: ApplyCtx } | null>(null);

  // ---------- rows ----------

  function newRow(): GRow {
    const above = g.rows[g.rows.length - 1];
    const vals: Texts = {};
    for (const c of cols) {
      const up = above?.vals[c.key] ?? "";
      // The scope's field is left blank: the server fills it from the write's params.
      vals[c.key] = !c.carry || c.key === scope?.rowField ? "" : up !== "" ? up : c.default ?? (c.edit === "date" ? workDate() : "");
    }
    return { id: g.nextId++, raw: null, vals, saved: { ...vals }, sent: {}, saving: false, bad: null, badMsg: "", left: false, visited: new Set(), cellBad: {}, flash: false, apply: null };
  }

  function fromServer(raw: Row): GRow {
    const vals: Texts = {};
    for (const c of cols) vals[c.key] = editText(c, raw);
    return { id: g.nextId++, raw, vals, saved: { ...vals }, sent: {}, saving: false, bad: null, badMsg: "", left: false, visited: new Set(), cellBad: {}, flash: false, apply: null };
  }

  /** Keep one blank row at the end. */
  function ensureBlank() {
    const last = g.rows[g.rows.length - 1];
    if (!last || used(last)) g.rows.push(newRow());
  }

  /** The page's rows arrived: rebuild, keeping rows typed but not written yet. */
  function showRows(j: any) {
    const keep = g.rows.filter((r) => r.raw === null && !same(r.vals, r.saved));
    g.rows = ((j?.rows ?? []) as Row[]).filter(inScope).map(fromServer).concat(keep);
    g.scopeVal = scope ? valuesRef.current[scope.key] : "";
    g.record = j?.record ?? {};
    g.cur = null;
    g.pick = null;
    ensureBlank();
    redraw();
  }

  async function load() {
    const gen = ++g.gen;
    try {
      const j = await getData(page.source.name, fill(page.source.params, valuesRef.current));
      if (gen !== g.gen) return;
      if (scope && !scopeCodes.current.size) {
        const l = scope.lookup!;
        scopeCodes.current = new Set((await lookupOptions(l.source, {}, l.value, l.label).catch(() => [] as string[][])).map((o) => o[0]));
        if (gen !== g.gen) return;
      }
      if (scope && !scopeCodes.current.has(valuesRef.current[scope.key] ?? "")) {
        // No bank picked yet: the bank of the lines, else the first bank account — only real bank accounts count.
        const l = scope.lookup!;
        const opts = await lookupOptions(l.source, {}, l.value, l.label).catch(() => [] as string[][]);
        scopeCodes.current = new Set(opts.map((o) => o[0]));
        const first = ((j?.rows ?? []) as Row[]).map((r) => text(r[scope.rowField!])).find((t) => scopeCodes.current.has(t));
        const v = first ?? opts[0]?.[0] ?? "";
        if (gen !== g.gen) return;
        if (v) {
          valuesRef.current = { ...valuesRef.current, [scope.key]: v };
          setValues(valuesRef.current);
        }
      }
      showRows(j);
      // Fetch the blank row's lookup lists now, so they open at once.
      const blank = g.rows[g.rows.length - 1];
      for (const c of shown)
        if (c.lookup) optionsOf(c, blank).catch(() => {});
      if (!g.loaded) {
        g.loaded = true;
        focusTo.current = cellId(g.rows[g.rows.length - 1], firstEdit);
      }
    } catch (e) {
      if (gen === g.gen) setPageErr(`读不到行：${(e as Error).message}`);
    }
  }

  const sourceKey = JSON.stringify(fill(page.source.params, values));
  useEffect(() => {
    if (g.cur !== null) leave(g.cur);
    load();
  }, [sourceKey]);

  // Another bank picked: its rows (what was typed is written first, with the old bank; see changeFilters).
  const scopeNow = scope ? values[scope.key] : "";
  useEffect(() => {
    if (g.loaded && scopeNow !== g.scopeVal) load();
  }, [scopeNow]);

  /** A filter changed: before the scope changes, write what is typed (with the bank it was typed for). */
  async function changeFilters(v: Values) {
    if (scope && v[scope.key] !== valuesRef.current[scope.key]) {
      if (g.cur !== null) {
        const id = g.cur;
        g.cur = null;
        leave(id);
      }
      while (g.pending.size) await Promise.allSettled([...g.pending]);
    }
    setValues(v);
  }

  // The keyboard to `focusTo`; a row not drawn (out of view) is scrolled in first.
  useLayoutEffect(() => {
    const id = focusTo.current;
    if (!id) return;
    const el = body.current?.querySelector<HTMLElement>(`[data-cell="${CSS.escape(id)}"]`);
    const i = g.rows.findIndex((r) => id.startsWith(`${r.id}:`));
    if (el || i < 0 || g.tries++ > 5) {
      focusTo.current = null;
      g.tries = 0;
      if (el && document.activeElement !== el) el.focus();
      return;
    }
    win.show(i);
  });

  // ---------- writing a row ----------

  /** What is wrong with a row, per shown column: the refusal (on the first editable column when its own is hidden), and
   *  required cells left blank (not while the row is first being typed). */
  function rowProblems(r: GRow): { c: Column; msg: string }[] {
    const out: { c: Column; msg: string }[] = [];
    const badCol = r.bad && (shown.some((c) => c.key === r.bad && c.edit) ? r.bad : firstEdit.key);
    for (const c of shown) {
      if (!c.edit) continue;
      if (c.key === badCol) out.push({ c, msg: r.badMsg });
      else if (r.cellBad[c.key]) out.push({ c, msg: r.cellBad[c.key] });
      else if (c.required && !r.vals[c.key].trim() && used(r) && (g.cur !== r.id || r.left || r.visited.has(c.key)))
        out.push({ c, msg: `必填：请填写${c.title}` });
    }
    return out;
  }

  /** A cell was left: check it at once (format, a lookup value that matches nothing, required). */
  async function leaveCell(id: string | null) {
    if (!id) return;
    const [rid, key] = [Number(id.slice(0, id.indexOf(":"))), id.slice(id.indexOf(":") + 1)];
    const r = g.rows.find((x) => x.id === rid);
    const c = cols.find((x) => x.key === key);
    if (!r || !c || !c.edit) return;
    r.visited.add(c.key);
    const text = r.vals[c.key];
    const n = await normalize(c, text, r);
    if (r.vals[c.key] !== text) return; // typed again meanwhile
    let msg = Array.isArray(n) ? n[1] : "";
    const notFound = `找不到${c.title}：${text.trim()}（可以输入编号或名称的一部分搜索）`;
    if (!msg && c.lookup?.types && text.trim()) {
      // One list over several kinds: what is typed must name one option; it sets the row's kind too.
      const opts = await optionsOf(c, r).catch(() => null);
      if (r.vals[c.key] !== text) return;
      const o = opts && oneOf(opts, text, typeOf(r, c));
      if (o) setOpt(r, c, o);
      else if (opts) msg = notFound;
    } else if (!msg && c.edit === "lookup" && c.lookup && text.trim() && n === text.trim()) {
      const opts = await optionsOf(c, r).catch(() => null);
      if (opts && !opts.some(([v]) => v === n)) msg = notFound;
    }
    if (msg) r.cellBad[c.key] = msg;
    else delete r.cellBad[c.key];
    redraw();
  }

  /** The row was left: write it when something changed and its required cells are filled. */
  function leave(id: number) {
    const r = g.rows.find((x) => x.id === id);
    if (!r || r.saving || !used(r) || !dirty(r)) return;
    if (cols.some((c) => c.required && !r.vals[c.key].trim())) return void (r.left = true);
    if (Object.keys(r.cellBad).length) return;
    save(r);
  }

  /** The row's values as the server reads them: Err = [column, message] (nothing is sent). */
  async function normalize(c: Column, t: string, r: GRow): Promise<string | [string, string]> {
    const s = t.trim();
    switch (c.edit) {
      case "date": {
        const d = parseDate(s);
        return d === null ? [c.key, `日期看不懂：${s}`] : d;
      }
      case "number": {
        const n = parseAmount(s);
        if (n === undefined) return [c.key, `${c.title}看不懂：${s}`];
        if (n === null) return "";
        return (c.sign === "negate" ? n.neg() : n).toString();
      }
      case "choice": {
        const o = c.options?.find((o) => o.value === s || o.label === s);
        return o ? o.value : s === "" ? "" : [c.key, `请从列表里选：${c.options?.map((o) => o.label || "（空）").join(" / ")}`];
      }
      case "lookup": {
        if (!s || !c.lookup) return s;
        const all = await optionsOf(c, r).catch(() => [] as Opt[]);
        // Several kinds: only the row's kind (set when the cell was picked or left).
        const opts = c.lookup.types ? all.filter((o) => o[3] === typeOf(r, c)) : all;
        if (c.showLabel) {
          // "code name": a code, a "code name" or a name typed in full that names one option; else the server says it is unknown.
          const v = cellValue(c, r.vals, s).toLowerCase();
          const low = s.toLowerCase();
          const one = (f: (o: Opt) => boolean) => {
            const m = opts.filter(f);
            return m.length === 1 ? m[0][0] : undefined;
          };
          return one(([x]) => x.toLowerCase() === v) ?? one(([x, l]) => withLabel(x, l).toLowerCase() === low)
            ?? one(([, l]) => l.toLowerCase() === low) ?? s;
        }
        // A picked code, a code or name typed in full, else the first option the text matches; else the server decides.
        const low = s.toLowerCase();
        const hit = opts.find(([v, l]) => v.toLowerCase() === low || l.toLowerCase() === low)
          ?? opts.find(([v, l]) => v.toLowerCase().includes(low) || l.toLowerCase().includes(low));
        return hit ? hit[0] : s;
      }
    }
    return s;
  }

  function save(r: GRow) {
    const w = page.write!;
    const insert = r.raw === null;
    r.saving = true;
    r.sent = { ...r.vals };
    const gen = g.gen;
    const job = (async () => {
      const values: Record<string, unknown> = {};
      for (const c of cols) {
        const t = r.sent[c.key];
        if (!c.edit || c.edit === "apply" || (insert && !t.trim()) || (!insert && t === r.saved[c.key])) continue;
        const v = await normalize(c, t, r);
        if (typeof v !== "string") {
          r.saving = false;
          return refused(r, v[0], v[1]);
        }
        values[c.key] = v;
      }
      // 核销 from the dialog: marks (Applies-to ID) replace the old ones; one whole document goes as 核销单据编号.
      const applied = r.apply;
      if (applied) {
        values.appliesToEntries = applied.entries;
        values.appliesToDocNo = applied.docNo;
      }
      const key = insert ? null : Object.fromEntries(w.key.map((k) => [k, r.raw![k]]));
      const params = fill(w.params, valuesRef.current);
      try {
        const j = await write(w.name, { op: insert ? "insert" : "update", key, values, params });
        r.saving = false;
        if (gen !== g.gen) return;
        if (r.apply === applied) r.apply = null;
        merge(r, j);
        if (insert) batchesChanged();
        setStatus("");
      } catch (e) {
        r.saving = false;
        if (gen !== g.gen) return;
        let f = e instanceof Refusal ? e.field : "";
        if (applyCol && ["entryNo", "amountToApply", "appliesToEntries", "appliesToDocNo"].includes(f)) f = applyCol.key;
        const col = shown.find((c) => c.key === f) ?? cols.find((c) => c.key === f && c.edit) ?? firstEdit;
        refused(r, shown.includes(col) ? col.key : firstEdit.key, (e as Error).message);
      }
    })();
    g.pending.add(job);
    job.finally(() => g.pending.delete(job));
  }

  /** The write answered with the batch's rows: take this row's values where nobody typed since it was sent. */
  function merge(r: GRow, j: any) {
    const key = j?.key ?? {};
    const raw = ((j?.rows ?? []) as Row[]).find((x) => page.write!.key.every((k) => text(x[k]) === text(key[k])));
    g.record = j?.record ?? g.record;
    if (!raw) return void load();
    r.raw = raw;
    r.bad = null;
    r.left = false;
    r.flash = true;
    setTimeout(() => {
      r.flash = false;
      redraw();
    }, 1600);
    for (const c of cols) {
      const t = editText(c, raw);
      if (r.vals[c.key] === r.sent[c.key]) r.vals[c.key] = t;
      r.saved[c.key] = t;
    }
    ensureBlank();
    redraw();
    // Typed again while it was being written: write again once it is left.
    if (dirty(r) && g.cur !== r.id) leave(r.id);
  }

  function refused(r: GRow, key: string, msg: string) {
    const c = cols.find((x) => x.key === key);
    r.bad = key;
    // A lookup value the server does not know: say how to find the right one.
    r.badMsg = c?.edit === "lookup" && msg.startsWith("找不到") && !msg.includes("（") ? `${msg}（可以输入编号或名称的一部分搜索）` : msg;
    setStatus("");
    redraw();
  }

  // ---------- the lookup list ----------

  /** The row as a lookup's params read it: the server's values, then what is typed (choices as their values). */
  function lookupParams(c: Column, r: GRow): Texts {
    const row: Row = { ...(r.raw ?? {}) };
    for (const x of cols) {
      const t = cellValue(x, r.vals);
      row[x.key] = x.options?.find((o) => o.label === t)?.value ?? t;
    }
    return fill(c.lookup?.params, row, valuesRef.current);
  }

  /** A lookup's options for the row; over several kinds (`types`): each kind's list, tagged, in the description's order. */
  function optionsOf(c: Column, r: GRow): Promise<Opt[]> {
    const l = c.lookup!;
    const params = lookupParams(c, r);
    if (!l.types) return lookupOptions(l.source, params, l.value, l.label);
    const key = Object.keys(l.params ?? {}).find((k) => l.params![k] === `{${l.typeTo}}`) ?? "type";
    return Promise.all(l.types.map((t) =>
      lookupOptions(l.source, { ...params, [key]: t.value }, l.value, l.label).then((os) => os.map(([v, lb]): Opt => [v, lb, t.tag, t.value])),
    )).then((lists) => lists.flat());
  }

  /** The row's kind for a lookup over several kinds (the `typeTo` column's value). */
  function typeOf(r: GRow, c: Column): string {
    const tc = cols.find((x) => x.key === c.lookup?.typeTo);
    const t = tc ? r.vals[tc.key] : "";
    return tc?.options?.find((o) => o.label === t)?.value ?? t;
  }

  /** The one option a typed text names: a code, "code name" or name in full (the row's kind first when several), else the
   *  only option containing it. */
  function oneOf(opts: Opt[], typed: string, kind: string): Opt | null {
    const low = typed.trim().toLowerCase();
    let m = opts.filter(([v, l]) => v.toLowerCase() === low || l.toLowerCase() === low || withLabel(v, l).toLowerCase() === low);
    if (m.length > 1) m = m.filter((o) => o[3] === kind);
    if (!m.length) m = opts.filter(([v, l]) => v.toLowerCase().includes(low) || l.toLowerCase().includes(low));
    return m.length === 1 ? m[0] : null;
  }

  /** An option into the row: the cell, its label (`labelTo`), its kind (`typeTo`). */
  function setOpt(r: GRow, c: Column, [value, label, , kind]: Opt) {
    const l = c.lookup;
    r.vals[c.key] = c.showLabel ? withLabel(value, label) : value;
    if (l?.labelTo && r.vals[l.labelTo] !== undefined) r.vals[l.labelTo] = label;
    const tc = cols.find((x) => x.key === l?.typeTo);
    if (tc && kind !== undefined) r.vals[tc.key] = tc.options?.find((o) => o.value === kind)?.label ?? kind;
    if (r.bad === c.key) r.bad = null;
    delete r.cellBad[c.key];
  }

  function openPick(r: GRow, c: Column, input: Editor) {
    if (c.edit === "choice") {
      const opts = (c.options ?? []).map((o) => [o.label, o.label] as [string, string]);
      g.pick = { cell: cellId(r, c), rowId: r.id, col: c, opts, noun: "项" };
      return redraw();
    }
    const l = c.lookup!;
    const params = lookupParams(c, r);
    const id = cellId(r, c);
    if (l.needs && !params[l.needs]) {
      g.pick = { cell: id, rowId: r.id, col: c, opts: [], noun: "项", hint: l.needsText };
      return redraw();
    }
    optionsOf(c, r).then((opts) => {
      if (document.activeElement !== input) return;
      g.pick = { cell: id, rowId: r.id, col: c, opts, noun: l.types ? `个${c.title}` : params.type ? `个${params.type}` : "项" };
      redraw();
    }, (e) => setPageErr(`读不到「${c.title}」的选项：${e.message}`));
  }

  function closePick() {
    if (g.pick) {
      g.pick = null;
      redraw();
    }
  }

  /** A pick (Enter / Tab / a click): the option's value in the cell, its label where the lookup says (`labelTo`). */
  function choose(picked: PickerOption) {
    const p = g.pick;
    const r = g.rows.find((x) => x.id === p?.rowId);
    if (!p || !r) return;
    const o = p.opts.find(([v, , , kind]) => v === picked.value && kind === picked.tab);
    g.pick = null;
    if (o) setOpt(r, p.col, o);
    redraw();
  }

  // ---------- keyboard and focus ----------

  function onFocus(r: GRow, c: Column, input: HTMLElement) {
    const old = g.cur;
    const oldCell = g.focus;
    g.cur = r.id;
    g.last = r.id;
    g.focus = cellId(r, c);
    if (oldCell && oldCell !== g.focus) leaveCell(oldCell);
    if (g.pick && g.pick.cell !== cellId(r, c)) g.pick = null;
    if (old !== null && old !== r.id) leave(old);
    if (picks(c)) openPick(r, c, input as Editor);
    if (input instanceof HTMLTextAreaElement) grow(input);
    win.show(g.rows.indexOf(r));
    redraw();
  }

  /** The keyboard left the grid (not for another cell): the row is left. */
  function onBlur() {
    setTimeout(() => {
      if (body.current?.contains(document.activeElement)) return;
      g.pick = null;
      const oldCell = g.focus;
      g.focus = null;
      leaveCell(oldCell);
      if (g.cur !== null) {
        const id = g.cur;
        g.cur = null;
        leave(id);
      }
      redraw();
    }, 0);
  }

  function onChange(r: GRow, c: Column, v: string, input: Editor) {
    r.vals[c.key] = v.replace(/[\r\n]+/g, " ");
    if (input instanceof HTMLTextAreaElement) grow(input);
    if (r.bad === c.key) r.bad = null;
    delete r.cellBad[c.key];
    setPageErr("");
    if (picks(c) && g.pick?.cell !== cellId(r, c)) openPick(r, c, input);
    redraw();
  }

  function onKey(e: KeyboardEvent<Editor>, r: GRow, c: Column) {
    // The open list (CellPicker) takes its keys first: arrows, PgUp / PgDn, Esc, Enter on a match; Tab picks and goes on.
    if (e.key !== "Enter") return;
    e.preventDefault();
    const i = g.rows.indexOf(r);
    const target = e.shiftKey ? g.rows[i - 1] : g.rows[i + 1];
    if (target) focusTo.current = cellId(target, c);
    else if (!e.shiftKey && used(r)) {
      // Enter on a typed-in last row: a new row, keyboard to its first cell.
      const nr = newRow();
      g.rows.push(nr);
      focusTo.current = cellId(nr, firstEdit);
    }
    redraw();
  }

  // ---------- 核销 ----------

  /** The row's choice / lookup value of a column (choices as their values, "code name" as the code). */
  const valueOf = (r: GRow, key: string) => {
    const c = cols.find((x) => x.key === key);
    if (!c) return text(r.raw?.[key]);
    const t = cellValue(c, r.vals);
    return c.options?.find((o) => o.label === t)?.value ?? t;
  };

  /** What the 核销 cell shows: grey 「未核销」, the one document, or 「3 张 · 3,500.00」. */
  function applyText(r: GRow): string {
    if (r.apply) return r.apply.count === 0 ? "" : r.apply.count === 1 ? r.apply.first : `${r.apply.count} 张 · ${fmtMoney(r.apply.total)}`;
    const list = (r.raw?.appliesToEntryList ?? []) as Row[];
    if (list.length > 1) {
      const t = list.reduce((s, e) => s.plus(e.sameDirection === true ? new Decimal(text(e.applyCash) || 0).neg() : text(e.applyCash) || 0), new Decimal(0));
      return `${list.length} 张 · ${fmtMoney(t.abs())}`;
    }
    if (list.length === 1) return text(list[0].documentNo);
    return text(r.raw?.appliesToDocNo);
  }

  /** The row's application as the dialog starts from: what is pending, else the marks, else 核销单据编号. */
  function currentApply(r: GRow): ApplyCtx["current"] {
    if (r.apply) return { entries: r.apply.entries, docNo: r.apply.docNo };
    const list = (r.raw?.appliesToEntryList ?? []) as Row[];
    return {
      entries: list.map((e): ApplyMark => ({ entryNo: Number(e.entryNo), amountToApply: text(e.amountToApply) })),
      docNo: text(r.raw?.appliesToDocNo),
    };
  }

  function openApply(r: GRow) {
    closePick();
    const amt = parseAmount(r.vals.amount ?? "");
    setApplyRow({
      r,
      ctx: {
        accountType: valueOf(r, "accountType"), accountNo: valueOf(r, "accountNo"),
        accountName: r.vals.accountName || text(r.raw?.accountName), documentType: valueOf(r, "documentType"),
        postingDate: parseDate(r.vals.postingDate ?? "") ?? workDate(),
        amount: amt && !amt.isZero() ? amt : null,
        current: currentApply(r),
      },
    });
  }

  /** 「确定」: the application (and the amount, when it follows) into the row, then the row is written as usual. */
  async function applyDone(r: GRow, a: Applied, amount: Decimal | null) {
    setApplyRow(null);
    r.apply = a;
    if (amount && sumCol) {
      r.vals[sumCol.key] = fmtMoney(amount);
      delete r.cellBad[sumCol.key];
    }
    if (r.bad === applyCol?.key || r.bad === sumCol?.key) r.bad = null;
    if (applyCol) focusTo.current = cellId(r, applyCol);
    redraw();
    while (g.pending.size) await Promise.allSettled([...g.pending]);
    if (!g.rows.includes(r)) return;
    if (cols.some((c) => c.required && !r.vals[c.key].trim())) r.left = true;
    else if (!r.saving && !Object.keys(r.cellBad).length) save(r);
    redraw();
  }

  // ---------- actions ----------

  async function settle() {
    if (g.cur !== null && !body.current?.contains(document.activeElement)) {
      const id = g.cur;
      g.cur = null;
      leave(id);
    }
    while (g.pending.size) await Promise.allSettled([...g.pending]);
  }

  async function deleteLine(row?: GRow) {
    await settle();
    const r = row ?? g.rows.find((x) => x.id === g.last);
    if (!r) return setStatus("先点一下要删除的行。");
    if (r.raw === null) {
      g.rows = g.rows.filter((x) => x !== r);
      ensureBlank();
      return redraw();
    }
    const w = page.write!;
    try {
      const j = await write(w.name, { op: "delete", key: Object.fromEntries(w.key.map((k) => [k, r.raw![k]])), values: {}, params: fill(w.params, valuesRef.current) });
      g.rows = g.rows.filter((x) => x !== r);
      g.last = null;
      setPageErr("");
      setStatus("已删除一行");
      batchesChanged();
      if (j?.rows) showRows(j);
      else load();
    } catch (e) {
      setPageErr(`没有删除：${(e as Error).message}`);
    }
  }

  async function runAction(a: Action) {
    await settle();
    const params = fill(a.params, g.record, valuesRef.current);
    const post = a.kind === "post";
    setDialog({ title: post ? `${a.title}：预览过账` : `${a.title}（只预览，不过账）`, busy: true, message: "正在计算…", tables: [] });
    try {
      const j = await run(a.action!, params, true);
      const tables = j?.preview?.tables ?? [];
      const summary = tables.map((t: any) => `${t.title} ${t.rows.length} 条`).join("，");
      setDialog({
        title: post ? `${a.title}：预览过账` : `${a.title}（只预览，不过账）`, busy: false, tables,
        message: !tables.length ? "不会写任何分录。" : post ? `过账会写：${summary}。确认无误后点「确认过账」。` : `会写：${summary}。`,
        confirm: post && tables.length ? () => confirmPost(a, params) : undefined,
      });
    } catch (e) {
      setDialog({
        title: post ? `${a.title}：预览过账` : `${a.title}（只预览，不过账）`, busy: false, tables: [], message: "",
        errorTitle: post || a.title.includes("过账") ? "不能过账" : "不能预览", errors: errorsOf(e),
      });
    }
  }

  async function confirmPost(a: Action, params: Texts) {
    setDialog((d) => d && { ...d, busy: true, message: "正在过账…", confirm: undefined });
    try {
      const j = await run(a.action!, params, false);
      setDialog(null);
      setPageErr("");
      setStatus(text(j?.result?.message) || "已过账");
    } catch (e) {
      setDialog({ title: a.title, busy: false, tables: [], message: "", errorTitle: "没有过账", errors: errorsOf(e) });
    }
    forgetLookups();
    setFilterVer((v) => v + 1);
    setPostNo((v) => v + 1);
    g.rows = [];
    load();
  }

  /** A refused run's errors (the server joins them with 「；」), each with the grid line it names: `line:i:field`, 「第 N 行」,
   *  a document number, a posting date. The line is found by its position now; the jump reads the rows then. */
  function errorsOf(e: unknown): DialogError[] {
    const field = e instanceof Refusal ? e.field : "";
    const parts = (e as Error).message.split(/[；\n]+/).map((t) => t.trim()).filter(Boolean);
    return parts.map((t) => {
      const at = lineOf(t, parts.length === 1 ? field : "");
      if (!at) return { text: t };
      return { text: t, row: at.i + 1, go: () => { const r = g.rows[at.i]; if (r) goCell(`${r.id}:${at.key}`); } };
    });
  }

  function lineOf(t: string, field: string): { i: number; key: string } | null {
    const col = (k?: string) => shown.find((c) => c.key === k && c.edit)?.key;
    const find = (f: (r: GRow) => boolean, key: string) => {
      const i = g.rows.findIndex(f);
      return i < 0 ? null : { i, key };
    };
    let m = /^line:(\d+):(\w*)$/.exec(field);
    if (m && +m[1] < g.rows.length) return { i: +m[1], key: col(m[2]) ?? firstEdit.key };
    m = /第\s*(\d+)\s*行/.exec(t);
    if (m && +m[1] >= 1 && +m[1] <= g.rows.length) return { i: +m[1] - 1, key: col(field) ?? firstEdit.key };
    const doc = /单据\s+([^\s，；]+)/.exec(t)?.[1];
    if (doc) return find((r) => text(r.raw?.documentNo) === doc, (sumCol ?? firstEdit).key);
    const date = /过账日期\s+(\d{4}-\d{2}-\d{2})/.exec(t)?.[1];
    if (date) return find((r) => text(r.raw?.postingDate) === date, shown.find((c) => c.edit === "date")?.key ?? firstEdit.key);
    return null;
  }

  /** The keyboard to a cell, scrolled into view; again a moment later, after a closing popover or dialog has put focus back. */
  function goCell(id: string) {
    const go = () => {
      focusTo.current = id;
      redraw();
    };
    setTimeout(go, 0);
    setTimeout(go, 150);
  }

  /** 新建行: the keyboard to the blank row at the end (a new one when the last row is typed in). */
  function newLine() {
    let r = g.rows[g.rows.length - 1];
    if (!r || used(r)) {
      r = newRow();
      g.rows.push(r);
    }
    focusTo.current = cellId(r, firstEdit);
    redraw();
  }

  // A row typed but not written yet counts: it is written before the action runs.
  const enabled = (a: Action) => !a.if || !!g.record[a.if] || g.rows.some((r) => r.raw === null && used(r));
  const acts: Act[] = (page.actions ?? []).map((a) => {
    switch (a.kind) {
      case "newLine":
        return { action: a, run: newLine, enabled: true };
      case "deleteLine":
        return { action: a, run: deleteLine, enabled: true };
      case "preview":
      case "post":
        return a.action ? { action: a, run: () => runAction(a), enabled: enabled(a) } : { action: a, enabled: false };
    }
    return { action: a, enabled: false };
  });
  // The problems, per row and for the page head; the cell whose reason shows (mouse first, then keyboard).
  const probs = new Map<number, Problem[]>();
  const cellMsg = new Map<string, string>();
  const allProbs: Problem[] = pageErr ? [{ row: 0, col: "", msg: pageErr, cell: null }] : [];
  g.rows.forEach((r, i) => {
    const list = rowProblems(r).map(({ c, msg }) => ({ row: i + 1, col: c.title, msg, cell: cellId(r, c) }));
    probs.set(r.id, list);
    for (const p of list) cellMsg.set(p.cell, p.msg);
    allProbs.push(...list);
  });
  const rowState = (r: GRow): RowState =>
    r.saving ? "saving" : probs.get(r.id)!.length ? "error" : r.flash ? "saved" : used(r) && dirty(r) ? "dirty" : "none";
  const tipCell = [g.hover, g.focus].find((id) => id && cellMsg.has(id)) ?? null;
  const tipTarget = tipCell ? body.current?.querySelector<HTMLElement>(`td[data-td="${CSS.escape(tipCell)}"]`) : null;
  const onHover = (e: MouseEvent) => {
    cutTitle(e.target as HTMLElement);
    const id = (e.target as Element).closest?.("td[data-td]")?.getAttribute("data-td") ?? null;
    if (id === g.hover) return;
    g.hover = id;
    if ((id && cellMsg.has(id)) || tipCell) redraw();
  };
  const onLeaveGrid = () => {
    g.hover = null;
    if (tipCell) redraw();
  };

  const total = sumCol ? g.rows.reduce((s, r) => s.plus(parseAmount(r.vals[sumCol.key]) ?? 0), new Decimal(0)) : null;
  const pickRow = g.pick && g.rows.find((r) => r.id === g.pick!.rowId);
  const pickAt = g.pick ? body.current?.querySelector<Editor>(`[data-cell="${CSS.escape(g.pick.cell)}"]`) ?? null : null;
  const curRow = g.rows.find((r) => r.id === (g.cur ?? g.last));
  /** A footer field: the names follow the current row (BC), the balances are the batch's (the data's record). */
  const footText = (c: Column) => {
    const v = c.kind === "text" && curRow ? curRow.vals[c.key] ?? text(curRow.raw?.[c.key]) : text(g.record[c.key]);
    return isMoney(c) ? fmtMoney(v || "0") : v;
  };

  // What the FactBoxes read: the current row (choices as their values), then the batch's record and the filters.
  const boxCtx: Row = { ...valuesRef.current, ...g.record };
  if (curRow) {
    Object.assign(boxCtx, curRow.raw ?? {});
    for (const c of cols) boxCtx[c.key] = c.options?.find((o) => o.label === curRow.vals[c.key])?.value ?? cellValue(c, curRow.vals);
  }

  return (
    <div className="page">
      <PageHead page={page}>
        <ProblemsButton list={allProbs} onGo={(p) => p.cell && goCell(p.cell)} />
        <Actions acts={acts} />
      </PageHead>
      <div className="with-pane">
        <div className="page-main">
          <div className="bar">
            <Filters filters={page.filters ?? []} values={values} onChange={changeFilters} version={filterVer} />
            <span className="grow" />
            {!!page.factboxes?.length && <PaneToggle open={paneOpen} set={setPaneOpen} />}
            <ColumnsMenu page={page} grid={grid} />
          </div>
          <div className="scroll grid-scroll" ref={grid.ref}>
            <ColumnDnd grid={grid}>
              <table className="entry" style={{ width: STATUS_W + grid.width }}>
                <colgroup><col style={{ width: STATUS_W }} />{shown.map((c, j) => <col key={c.key} style={{ width: grid.widths[j] }} />)}</colgroup>
                <thead>
                  <tr>
                    <th className="rs" aria-label="行状态" />
                    {grid.headers.map((h, j) => (
                      <HeaderCell key={h.id} h={h} className={isNumeric(shown[j]) ? "num" : ""} title={shown[j].hint}>
                        {shown[j].title}{shown[j].required && <span className="req">*</span>}
                      </HeaderCell>
                    ))}
                  </tr>
                </thead>
                <tbody ref={body} onBlur={onBlur} onMouseOver={onHover} onMouseLeave={onLeaveGrid}>
                  {win.top > 0 && <tr className="spacer" style={{ height: win.top }}><td colSpan={shown.length + 1} /></tr>}
                  {win.items.map(({ index }) => {
                    const r = g.rows[index];
                    return (
                      <tr key={r.id}>
                        <td className={"rs" + (r.raw !== null || used(r) ? " can-del" : "") + (armed === r.id ? " armed" : "")}>
                          <span className="rs-state"><RowStatus state={rowState(r)} problems={probs.get(r.id)!} /></span>
                          {(r.raw !== null || used(r)) && (
                            <Tooltip content={armed === r.id ? "再点一次删除这一行" : "删除这一行"} relationship="label" positioning="after">
                              <button className="rs-del" tabIndex={-1} aria-label="删除这一行"
                                onMouseDown={(e) => e.preventDefault()}
                                onClick={() => {
                                  if (armed !== r.id) { setArmed(r.id); setTimeout(() => setArmed((a) => (a === r.id ? null : a)), 3000); return; }
                                  setArmed(null);
                                  deleteLine(r);
                                }}>
                                <DeleteRegular />
                              </button>
                            </Tooltip>
                          )}
                        </td>
                        {shown.map((c) => {
                          if (c.edit === "apply") {
                            const id = cellId(r, c);
                            const t = applyText(r);
                            return (
                              <td key={c.key} data-td={id} className={"ap" + (cellMsg.has(id) ? " missing" : "")}>
                                <button type="button" className={"apply-cell" + (t ? "" : " none")} data-cell={id} title={t ? `${t}（点开改核销）` : "点开选要核销的单据"}
                                  onFocus={(e) => onFocus(r, c, e.currentTarget)} onClick={() => openApply(r)}
                                  onKeyDown={(e) => {
                                    if (e.key === "Enter" || e.key === "F4" || e.key === " ") {
                                      e.preventDefault();
                                      openApply(r);
                                    }
                                  }}>
                                  {t || "未核销"}
                                </button>
                              </td>
                            );
                          }
                          if (!c.edit) return <td key={c.key} className={"ro" + (isNumeric(c) ? " num" : "")}>{r.vals[c.key]}</td>;
                          const id = cellId(r, c);
                          const ev = {
                            "data-cell": id, value: r.vals[c.key], spellCheck: false, autoComplete: "off", placeholder: c.blankText,
                            onFocus: (e: FocusEvent<Editor>) => onFocus(r, c, e.currentTarget),
                            onChange: (e: ChangeEvent<Editor>) => onChange(r, c, e.target.value, e.currentTarget),
                            onKeyDown: (e: KeyboardEvent<Editor>) => onKey(e, r, c),
                          };
                          return (
                            <td key={c.key} data-td={id} className={(cellMsg.has(id) ? "missing" : "") + (grows(c) ? " tx" : "")}>
                              {grows(c) ? (
                                <>
                                  <textarea rows={1} {...ev} onBlur={(e) => shrink(e.currentTarget)} />
                                  <span className="cut">{r.vals[c.key]}</span>
                                </>
                              ) : <input className={isNumeric(c) ? "num" : ""} {...ev} />}
                            </td>
                          );
                        })}
                      </tr>
                    );
                  })}
                  {win.bottom > 0 && <tr className="spacer" style={{ height: win.bottom }}><td colSpan={shown.length + 1} /></tr>}
                </tbody>
                <tfoot>
                  <tr>
                    <td className="rs" />
                    {shown.map((c, j) => (
                      <td key={c.key} className={isNumeric(c) ? "num" : ""}>{c === sumCol ? fmtMoney(total) : j === 0 ? "合计" : ""}</td>
                    ))}
                  </tr>
                </tfoot>
              </table>
            </ColumnDnd>
          </div>
          {status && <Text className="status">{status}</Text>}
        </div>
        <FactBoxPane page={page} ctx={boxCtx} open={paneOpen} setOpen={setPaneOpen} version={postNo}
          local={page.footer?.length ? { key: "__line", title: "当前行", rows: page.footer.map((c) => ({ label: c.title, value: footText(c), num: isMoney(c), hint: c.hint })) } : undefined} />
      </div>
      {g.pick && pickRow && pickAt && (
        <CellPicker key={g.pick.cell} anchor={pickAt} query={pickRow.vals[g.pick.col.key]} options={pickOptions(g.pick)} tabs={pickTabs(g.pick)}
          noun={g.pick.noun} hint={g.pick.hint} onPick={choose} onClose={closePick} />
      )}
      <CellTip target={tipTarget} msg={tipCell ? cellMsg.get(tipCell)! : ""} />
      {dialog && <PreviewDialog dialog={dialog} onClose={() => setDialog(null)} />}
      {applyRow && (
        <ApplyDialog ctx={applyRow.ctx} onOk={(a, amount) => applyDone(applyRow.r, a, amount)}
          onCancel={() => {
            const r = applyRow.r;
            setApplyRow(null);
            if (applyCol && g.rows.includes(r)) focusTo.current = cellId(r, applyCol);
          }} />
      )}
    </div>
  );
}
