// The searchable drop-down under a lookup cell: matches the code or any part of the name, case-insensitive; the matched
// text marked. Clicks use mousedown so the cell keeps the keyboard.
import { useLayoutEffect, useRef } from "react";
import type { Column } from "./desc";

const MAX = 200;

export interface PickState {
  cell: string;
  rowId: number;
  col: Column;
  opts: [string, string][];
  hi: number;
  /** "个客户" → "12 个客户匹配"; "项" → "3 项匹配". */
  noun: string;
}

function filtered(p: PickState, query: string): number[] {
  const q = query.trim().toLowerCase();
  const out: number[] = [];
  p.opts.forEach(([v, l], i) => {
    if (!q || v.toLowerCase().includes(q) || l.toLowerCase().includes(q)) out.push(i);
  });
  return out;
}

/** The options shown for what the cell holds (at most MAX), as indexes into p.opts. */
export const matchesOf = (p: PickState, query: string) => filtered(p, query).slice(0, MAX);

function Marked({ text, q }: { text: string; q: string }) {
  const i = q ? text.toLowerCase().indexOf(q) : -1;
  if (i < 0) return <>{text}</>;
  return <>{text.slice(0, i)}<mark>{text.slice(i, i + q.length)}</mark>{text.slice(i + q.length)}</>;
}

export function Picker({ pick, query, onChoose }: { pick: PickState; query: string; onChoose: (k: number) => void }) {
  const box = useRef<HTMLDivElement>(null);
  const all = filtered(pick, query);
  const shown = all.slice(0, MAX);
  const q = query.trim().toLowerCase();

  useLayoutEffect(() => {
    const input = document.querySelector<HTMLInputElement>(`input[data-cell="${CSS.escape(pick.cell)}"]`);
    const el = box.current;
    if (!input || !el) return;
    const r = input.getBoundingClientRect();
    el.style.left = `${r.left}px`;
    el.style.top = `${r.bottom}px`;
    el.querySelector(".on")?.scrollIntoView({ block: "nearest" });
  });

  return (
    <div className="pick" ref={box} onMouseDown={(e) => e.preventDefault()}>
      <div className="count">{all.length} {pick.noun}{q ? "匹配" : ""}{all.length > MAX ? `，只列出前 ${MAX} 个` : ""}</div>
      {shown.map((i, k) => (
        <div key={pick.opts[i][0]} className={"opt" + (k === pick.hi ? " on" : "")} onMouseDown={() => onChoose(k)}>
          <span className="code"><Marked text={pick.opts[i][0]} q={q} /></span>
          {pick.opts[i][1] !== pick.opts[i][0] && <Marked text={pick.opts[i][1]} q={q} />}
        </div>
      ))}
    </div>
  );
}
