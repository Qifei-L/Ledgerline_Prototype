import { sumDecimals } from "./decimal";

export type LineKind = "detail" | "group" | "subtotal" | "total";

export interface LineShape {
  kind: LineKind;
  level: number;
}

export type SortValue = string | number | null | undefined;

export interface ViewSort {
  col: string;
  desc: boolean;
}

function isDigit(c: string): boolean {
  return c >= "0" && c <= "9";
}

export function naturalCompare(a: string, b: string): number {
  let i = 0;
  let j = 0;
  while (i < a.length || j < b.length) {
    if (i >= a.length) return -1;
    if (j >= b.length) return 1;
    if (isDigit(a[i]) && isDigit(b[j])) {
      let m = "";
      while (i < a.length && isDigit(a[i])) m += a[i++];
      let n = "";
      while (j < b.length && isDigit(b[j])) n += b[j++];
      m = m.replace(/^0+/, "");
      n = n.replace(/^0+/, "");
      if (m.length !== n.length) return m.length - n.length;
      if (m !== n) return m < n ? -1 : 1;
      continue;
    }
    const p = a[i].toLowerCase();
    const q = b[j].toLowerCase();
    if (p !== q) return p < q ? -1 : 1;
    i++;
    j++;
  }
  return 0;
}

function blank(v: SortValue): boolean {
  return v === null || v === undefined || v === "";
}

export function compareValues(a: SortValue, b: SortValue, numeric: boolean): number {
  if (blank(a) && blank(b)) return 0;
  if (blank(a)) return -1;
  if (blank(b)) return 1;
  if (numeric || (typeof a === "number" && typeof b === "number")) {
    const x = Number(a);
    const y = Number(b);
    if (!Number.isNaN(x) && !Number.isNaN(y)) return x === y ? 0 : x < y ? -1 : 1;
  }
  return naturalCompare(String(a), String(b));
}

interface Node {
  index: number;
  children: Node[];
  footers: number[];
  fixed: boolean;
}

function nodes(lines: LineShape[], start: number, end: number): Node[] {
  const list: Node[] = [];
  let i = start;
  while (i < end) {
    const line = lines[i];
    let j = i + 1;
    while (j < end && lines[j].level > line.level) j++;
    const last = list[list.length - 1];
    if (line.kind === "total" || (line.kind === "subtotal" && (!last || last.fixed))) {
      list.push({ index: i, children: [], footers: [], fixed: true });
      i++;
    } else if (line.kind === "subtotal") {
      last.footers.push(i);
      i++;
    } else {
      list.push({ index: i, children: nodes(lines, i + 1, j), footers: [], fixed: false });
      i = j;
    }
  }
  return list;
}

export function sortedOrder(lines: LineShape[], value: ((index: number) => SortValue) | null, desc: boolean, numeric: boolean): number[] {
  const cell = (n: Node): SortValue => {
    const own = value?.(n.index);
    if (!blank(own) || lines[n.index].kind !== "group") return own;
    for (const f of n.footers) {
      const v = value?.(f);
      if (!blank(v)) return v;
    }
    return own;
  };
  const sortRun = (run: Node[]) =>
    value
      ? [...run].sort((a, b) => {
          const o = compareValues(cell(a), cell(b), numeric);
          return desc ? -o : o;
        })
      : run;
  const out: number[] = [];
  const flatten = (list: Node[]) => {
    const ordered: Node[] = [];
    let run: Node[] = [];
    for (const n of list) {
      if (n.fixed) {
        ordered.push(...sortRun(run), n);
        run = [];
      } else run.push(n);
    }
    ordered.push(...sortRun(run));
    for (const n of ordered) {
      out.push(n.index);
      flatten(n.children);
      out.push(...n.footers);
    }
  };
  flatten(nodes(lines, 0, lines.length));
  return out;
}

export function searchFilter(order: number[], lines: LineShape[], matches: (index: number) => boolean): number[] {
  const kept = new Set<number>();
  const stack: { index: number; level: number; whole: boolean }[] = [];
  const wholeAt = new Map<number, boolean>();
  for (const i of order) {
    const line = lines[i];
    while (stack.length > 0 && stack[stack.length - 1].level >= line.level) stack.pop();
    const insideWhole = stack.some((s) => s.whole);
    if (line.kind === "total" || line.kind === "subtotal") {
      if (insideWhole || (line.kind === "subtotal" && wholeAt.get(line.level))) kept.add(i);
      continue;
    }
    const hit = insideWhole || matches(i);
    if (hit) {
      kept.add(i);
      for (const s of stack) kept.add(s.index);
    }
    if (line.kind === "group") {
      wholeAt.set(line.level, hit);
      stack.push({ index: i, level: line.level, whole: hit });
    }
  }
  return order.filter((i) => kept.has(i));
}

export function opensGroup(order: number[], lines: LineShape[], pos: number): boolean {
  const next = order[pos + 1];
  return next !== undefined && lines[order[pos]].kind === "group" && lines[next].level > lines[order[pos]].level;
}

export type TotalRow<R> = Partial<R> & { lineKind?: LineKind; lineKey?: string };

export function withTotal<R extends object>(rows: R[], totals: Partial<R> | null | undefined): TotalRow<R>[] {
  const out: TotalRow<R>[] = [...rows];
  if (totals) out.push({ ...totals, lineKind: "total", lineKey: "total" });
  return out;
}

export function flatLine<R>(row: TotalRow<R>): LineShape {
  return { kind: row.lineKind ?? "detail", level: 0 };
}

export function isTotal<R>(row: TotalRow<R>): boolean {
  return row.lineKind === "total";
}

function isNumeric(v: SortValue): boolean {
  if (typeof v === "number") return Number.isFinite(v);
  return typeof v === "string" && /^-?\d+(?:\.\d+)?$/.test(v.trim());
}

export function groupSums(lines: LineShape[], value: (index: number) => SortValue): (string | null)[] {
  const out: (string | null)[] = lines.map(() => null);
  const all: string[] = [];
  const open: { level: number; values: string[] }[] = [];
  lines.forEach((line, i) => {
    if (line.kind === "group") {
      while (open.length > 0 && open[open.length - 1].level >= line.level) open.pop();
      open.push({ level: line.level, values: [] });
      return;
    }
    if (line.kind === "subtotal") {
      while (open.length > 0 && open[open.length - 1].level > line.level) open.pop();
      const group = open.length > 0 && open[open.length - 1].level === line.level ? open.pop() : undefined;
      if (group) out[i] = sumDecimals(group.values, 0);
      return;
    }
    if (line.kind === "total") {
      out[i] = sumDecimals(all, 0);
      return;
    }
    const v = value(i);
    if (!isNumeric(v)) return;
    const text = String(v).trim();
    all.push(text);
    for (const g of open) g.values.push(text);
  });
  return out;
}
