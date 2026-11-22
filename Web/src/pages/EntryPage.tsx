// The simple entry grid (a page with "entry": "simple"; Slint/src/view/simple.rs): every cell a plain input, always editable.
// Tab right, Enter down, Shift+Enter up; Enter on a typed-in last row adds a row (carry columns from the row above).
// Lookup columns list their options under the cell. A row is written (insert or update through the page's write) when the
// keyboard leaves it and its required cells are filled; a refused row keeps its text, the refused cell turns red and the
// message shows under the table.
import Decimal from "decimal.js";
import { useEffect, useLayoutEffect, useRef, useState, type KeyboardEvent } from "react";
import { forgetLookups, getData, lookupOptions, Refusal, run, text, write, type Row } from "../api";
import { PageHead } from "../PageHead";
import { fill, fmtMoney, isNumeric, parseAmount, parseDate, shownColumns, widthOf, workDate, type Action, type Column, type Page } from "../desc";
import { Filters, initialValues, type Values } from "../Filters";
import { Picker, matchesOf, type PickState } from "../Picker";
import { PreviewDialog, type Dialog } from "../PreviewDialog";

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
  /** The column the server refused. */
  bad: string | null;
}

const same = (a: Texts, b: Texts) => Object.keys(a).every((k) => a[k] === b[k]);
const used = (r: GRow) => r.raw !== null || !same(r.vals, r.saved);
const cellId = (r: GRow, c: Column) => `${r.id}:${c.key}`;

/** What an editable cell shows for the server's row: amounts grouped (blank for 0), `sign: negate` the other way round. */
function editText(c: Column, raw: Row): string {
  const t = text(raw[c.key]);
  if (c.edit === "choice") return c.options?.find((o) => o.value === t)?.label ?? t;
  if (!isNumeric(c) || t === "") return t;
  const n = new Decimal(t);
  return n.isZero() ? "" : fmtMoney(c.sign === "negate" ? n.neg() : n);
}

export function EntryPage({ page }: { page: Page }) {
  const cols = page.columns;
  const shown = shownColumns(page);
  const firstEdit = shown.find((c) => c.edit)!;
  const sumCol = shown.find((c) => isNumeric(c) && c.edit);

  const [values, setValues] = useState<Values>(() => initialValues(page.filters));
  const valuesRef = useRef(values);
  valuesRef.current = values;
  const [, setTick] = useState(0);
  const redraw = () => setTick((t) => t + 1);
  const [message, setMessage] = useState("");
  const [status, setStatus] = useState("");
  const [dialog, setDialog] = useState<Dialog | null>(null);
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
  }).current;

  // ---------- rows ----------

  function newRow(): GRow {
    const above = g.rows[g.rows.length - 1];
    const vals: Texts = {};
    for (const c of cols) {
      const up = above?.vals[c.key] ?? "";
      vals[c.key] = !c.carry ? "" : up !== "" ? up : c.default ?? (c.edit === "date" ? workDate() : "");
    }
    return { id: g.nextId++, raw: null, vals, saved: { ...vals }, sent: {}, saving: false, bad: null };
  }

  function fromServer(raw: Row): GRow {
    const vals: Texts = {};
    for (const c of cols) vals[c.key] = editText(c, raw);
    return { id: g.nextId++, raw, vals, saved: { ...vals }, sent: {}, saving: false, bad: null };
  }

  /** Keep one blank row at the end. */
  function ensureBlank() {
    const last = g.rows[g.rows.length - 1];
    if (!last || used(last)) g.rows.push(newRow());
  }

  /** The page's rows arrived: rebuild, keeping rows typed but not written yet. */
  function showRows(j: any) {
    const keep = g.rows.filter((r) => r.raw === null && !same(r.vals, r.saved));
    g.rows = ((j?.rows ?? []) as Row[]).map(fromServer).concat(keep);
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
      showRows(j);
      // Fetch the blank row's lookup lists now, so they open at once.
      const blank = g.rows[g.rows.length - 1];
      for (const c of shown)
        if (c.lookup) lookupOptions(c.lookup.source, lookupParams(c, blank), c.lookup.value, c.lookup.label).catch(() => {});
      if (!g.loaded) {
        g.loaded = true;
        focusTo.current = cellId(g.rows[g.rows.length - 1], firstEdit);
      }
    } catch (e) {
      if (gen === g.gen) setMessage((e as Error).message);
    }
  }

  const sourceKey = JSON.stringify(fill(page.source.params, values));
  useEffect(() => {
    if (g.cur !== null) leave(g.cur);
    load();
  }, [sourceKey]);

  useLayoutEffect(() => {
    if (!focusTo.current) return;
    body.current?.querySelector<HTMLInputElement>(`input[data-cell="${CSS.escape(focusTo.current)}"]`)?.focus();
    focusTo.current = null;
  });

  // ---------- writing a row ----------

  function red(r: GRow, c: Column) {
    return r.bad === c.key || (!!c.required && !r.vals[c.key].trim() && used(r) && g.cur !== r.id);
  }

  /** The row was left: write it when something changed and its required cells are filled. */
  function leave(id: number) {
    const r = g.rows.find((x) => x.id === id);
    if (!r || r.saving || !used(r) || same(r.vals, r.saved)) return;
    if (cols.some((c) => c.required && !r.vals[c.key].trim())) return;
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
        // A picked code, a code or name typed in full, else the first option the text matches; else the server decides.
        const opts = await lookupOptions(c.lookup.source, lookupParams(c, r), c.lookup.value, c.lookup.label).catch(() => []);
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
      const values: Texts = {};
      for (const c of cols) {
        const t = r.sent[c.key];
        if (!c.edit || (insert && !t.trim()) || (!insert && t === r.saved[c.key])) continue;
        const v = await normalize(c, t, r);
        if (typeof v !== "string") {
          r.saving = false;
          return refused(r, v[0], v[1]);
        }
        values[c.key] = v;
      }
      const key = insert ? null : Object.fromEntries(w.key.map((k) => [k, r.raw![k]]));
      const params = fill(w.params, valuesRef.current);
      try {
        const j = await write(w.name, { op: insert ? "insert" : "update", key, values, params });
        r.saving = false;
        if (gen !== g.gen) return;
        merge(r, j);
        setStatus(`已保存第 ${g.rows.indexOf(r) + 1} 行`);
      } catch (e) {
        r.saving = false;
        if (gen !== g.gen) return;
        const f = e instanceof Refusal ? e.field : "";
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
    for (const c of cols) {
      const t = editText(c, raw);
      if (r.vals[c.key] === r.sent[c.key]) r.vals[c.key] = t;
      r.saved[c.key] = t;
    }
    ensureBlank();
    redraw();
    // Typed again while it was being written: write again once it is left.
    if (!same(r.vals, r.saved) && g.cur !== r.id) leave(r.id);
  }

  function refused(r: GRow, key: string, msg: string) {
    r.bad = key;
    setMessage(`第 ${g.rows.indexOf(r) + 1} 行没有保存：${msg}`);
    setStatus("");
    redraw();
  }

  // ---------- the lookup list ----------

  /** The row as a lookup's params read it: the server's values, then what is typed (choices as their values). */
  function lookupParams(c: Column, r: GRow): Texts {
    const row: Row = { ...(r.raw ?? {}) };
    for (const x of cols) {
      const t = r.vals[x.key];
      row[x.key] = x.options?.find((o) => o.label === t)?.value ?? t;
    }
    return fill(c.lookup?.params, row, valuesRef.current);
  }

  function openPick(r: GRow, c: Column, input: HTMLInputElement) {
    const l = c.lookup!;
    const params = lookupParams(c, r);
    const id = cellId(r, c);
    lookupOptions(l.source, params, l.value, l.label).then((opts) => {
      if (document.activeElement !== input) return;
      g.pick = { cell: id, rowId: r.id, col: c, opts, hi: 0, noun: params.type ? `个${params.type}` : "项" };
      redraw();
    }, (e) => setMessage(`读不到「${c.title}」的选项：${e.message}`));
  }

  function closePick() {
    if (g.pick) {
      g.pick = null;
      redraw();
    }
  }

  /** A pick (Enter / Tab / a click): the option's value in the cell, its label where the lookup says (`labelTo`). */
  function choose(k: number) {
    const p = g.pick;
    const r = g.rows.find((x) => x.id === p?.rowId);
    if (!p || !r) return;
    const m = matchesOf(p, r.vals[p.col.key]);
    const [value, label] = p.opts[m[k]] ?? [];
    g.pick = null;
    if (value !== undefined) {
      r.vals[p.col.key] = value;
      if (p.col.lookup?.labelTo && r.vals[p.col.lookup.labelTo] !== undefined) r.vals[p.col.lookup.labelTo] = label;
      if (r.bad === p.col.key) r.bad = null;
    }
    redraw();
  }

  // ---------- keyboard and focus ----------

  function onFocus(r: GRow, c: Column, input: HTMLInputElement) {
    const old = g.cur;
    g.cur = r.id;
    g.last = r.id;
    if (g.pick && g.pick.cell !== cellId(r, c)) g.pick = null;
    if (old !== null && old !== r.id) leave(old);
    if (c.edit === "lookup") openPick(r, c, input);
    redraw();
  }

  /** The keyboard left the grid (not for another cell): the row is left. */
  function onBlur() {
    setTimeout(() => {
      if (body.current?.contains(document.activeElement)) return;
      g.pick = null;
      if (g.cur !== null) {
        const id = g.cur;
        g.cur = null;
        leave(id);
      }
      redraw();
    }, 0);
  }

  function onChange(r: GRow, c: Column, v: string, input: HTMLInputElement) {
    r.vals[c.key] = v;
    if (r.bad === c.key) r.bad = null;
    setMessage("");
    if (c.edit === "lookup") {
      if (g.pick?.cell === cellId(r, c)) g.pick.hi = 0;
      else openPick(r, c, input);
    }
    redraw();
  }

  function onKey(e: KeyboardEvent<HTMLInputElement>, r: GRow, c: Column) {
    const p = g.pick;
    const n = p && p.cell === cellId(r, c) ? matchesOf(p, r.vals[c.key]).length : 0;
    if (p && p.cell === cellId(r, c)) {
      if (e.key === "Escape") return e.preventDefault(), closePick();
      if (n && (e.key === "ArrowDown" || e.key === "ArrowUp")) {
        e.preventDefault();
        p.hi = (p.hi + (e.key === "ArrowDown" ? 1 : n - 1)) % n;
        return redraw();
      }
      if (n && (e.key === "Enter" || e.key === "Tab") && r.vals[c.key].trim()) {
        choose(p.hi);
        if (e.key === "Enter") return e.preventDefault();
        return; // Tab still moves right
      }
    }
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

  // ---------- actions ----------

  async function settle() {
    if (g.cur !== null && !body.current?.contains(document.activeElement)) {
      const id = g.cur;
      g.cur = null;
      leave(id);
    }
    while (g.pending.size) await Promise.allSettled([...g.pending]);
  }

  async function deleteLine() {
    await settle();
    const r = g.rows.find((x) => x.id === g.last);
    if (!r) return setMessage("先点一下要删除的行。");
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
      setMessage("");
      setStatus("已删除一行");
      if (j?.rows) showRows(j);
      else load();
    } catch (e) {
      setMessage(`没有删除：${(e as Error).message}`);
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
      setDialog({ title: a.title, busy: false, tables: [], message: `不能过账：${(e as Error).message}` });
    }
  }

  async function confirmPost(a: Action, params: Texts) {
    setDialog((d) => d && { ...d, busy: true, message: "正在过账…", confirm: undefined });
    try {
      const j = await run(a.action!, params, false);
      setDialog(null);
      setMessage("");
      setStatus(text(j?.result?.message) || "已过账");
    } catch (e) {
      setDialog(null);
      setMessage(`${a.title}：没有完成。${(e as Error).message}`);
    }
    forgetLookups();
    g.rows = [];
    load();
  }

  const actions = (page.actions ?? []).filter((a) => !a.placeholder && (a.kind === "deleteLine" || ((a.kind === "preview" || a.kind === "post") && a.action)));
  // A row typed but not written yet counts: it is written before the action runs.
  const enabled = (a: Action) => a.kind === "deleteLine" || !a.if || !!g.record[a.if] || g.rows.some((r) => r.raw === null && used(r));
  const total = sumCol ? g.rows.reduce((s, r) => s.plus(parseAmount(r.vals[sumCol.key]) ?? 0), new Decimal(0)) : null;
  const pickRow = g.pick && g.rows.find((r) => r.id === g.pick!.rowId);
  const curRow = g.rows.find((r) => r.id === (g.cur ?? g.last));

  return (
    <div className="page">
      <PageHead page={page}>
        {actions.map((a) => (
          <button key={a.key} disabled={!enabled(a)} onClick={() => (a.kind === "deleteLine" ? deleteLine() : runAction(a))}>{a.title}</button>
        ))}
      </PageHead>
      <div className="bar">
        <Filters filters={page.filters ?? []} values={values} onChange={setValues} />
      </div>
      <div className="scroll">
        <table className="entry" style={{ width: "100%", minWidth: shown.reduce((w, c) => w + widthOf(c) + (c.edit === "lookup" ? 24 : 0), 0) }}>
          <colgroup>{shown.map((c) => <col key={c.key} style={{ width: widthOf(c) + (c.edit === "lookup" ? 24 : 0) }} />)}</colgroup>
          <thead>
            <tr>
              {shown.map((c) => (
                <th key={c.key} className={isNumeric(c) ? "num" : ""} title={c.hint}>
                  {c.title}{c.required && <span className="req">*</span>}
                </th>
              ))}
            </tr>
          </thead>
          <tbody ref={body} onBlur={onBlur}>
            {g.rows.map((r) => (
              <tr key={r.id}>
                {shown.map((c) =>
                  c.edit ? (
                    <td key={c.key} className={red(r, c) ? "missing" : ""}>
                      <input data-cell={cellId(r, c)} className={isNumeric(c) ? "num" : ""} value={r.vals[c.key]} spellCheck={false} autoComplete="off"
                        onFocus={(e) => onFocus(r, c, e.currentTarget)}
                        onChange={(e) => onChange(r, c, e.target.value, e.currentTarget)}
                        onKeyDown={(e) => onKey(e, r, c)} />
                    </td>
                  ) : (
                    <td key={c.key} className={"ro" + (isNumeric(c) ? " num" : "")} title={r.vals[c.key]}>{r.vals[c.key]}</td>
                  ),
                )}
              </tr>
            ))}
          </tbody>
          <tfoot>
            <tr>
              {shown.map((c, j) => (
                <td key={c.key} className={isNumeric(c) ? "num" : ""}>{c === sumCol ? fmtMoney(total) : j === 0 ? "合计" : ""}</td>
              ))}
            </tr>
          </tfoot>
        </table>
      </div>
      <div className="foot-fields">
        <label>账户名称<span>{curRow?.vals.accountName ?? ""}</span></label>
        <label>对方账户<span>{curRow?.vals.balAccountNo ?? ""}</span></label>
        <label>合计<span className="num">{fmtMoney(total)}</span></label>
      </div>
      {message && <div className="message">{message}</div>}
      {!message && status && <div className="status">{status}</div>}
      {g.pick && pickRow && (
        <Picker pick={g.pick} query={pickRow.vals[g.pick.col.key]} onChoose={choose} />
      )}
      {dialog && <PreviewDialog dialog={dialog} onClose={() => setDialog(null)} />}
    </div>
  );
}
