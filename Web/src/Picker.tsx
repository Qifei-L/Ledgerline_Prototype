// The searchable drop-down under a lookup cell: matches the code or any part of the name, case-insensitive; the matched
// text marked. Clicks use mousedown so the cell keeps the keyboard. Our own list (not Fluent's Combobox: the grid owns
// the keys and the cell stays a plain input), drawn as Fluent's Listbox / Option with its tokens.
import { useLayoutEffect, useRef } from "react";
import { makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import type { Column } from "./desc";

const MAX = 200;

const useStyles = makeStyles({
  box: {
    position: "fixed", zIndex: 10, minWidth: "320px", maxHeight: "260px", overflowY: "auto", padding: tokens.spacingHorizontalXS,
    backgroundColor: tokens.colorNeutralBackground1, borderRadius: tokens.borderRadiusMedium, boxShadow: tokens.shadow16,
    border: `1px solid ${tokens.colorTransparentStroke}`,
  },
  count: { padding: "2px 8px 4px", color: tokens.colorNeutralForeground3, fontSize: tokens.fontSizeBase200, borderBottom: `1px solid ${tokens.colorNeutralStroke3}`, marginBottom: "2px" },
  opt: {
    padding: "3px 8px", borderRadius: tokens.borderRadiusMedium, cursor: "pointer", whiteSpace: "nowrap", color: tokens.colorNeutralForeground1,
    ":hover": { backgroundColor: tokens.colorNeutralBackground1Hover },
  },
  on: { backgroundColor: tokens.colorNeutralBackground1Selected, ":hover": { backgroundColor: tokens.colorNeutralBackground1Selected } },
  code: { color: tokens.colorNeutralForeground3, display: "inline-block", minWidth: "64px", marginRight: "8px" },
  tag: { color: tokens.colorNeutralForeground4, fontSize: tokens.fontSizeBase100, display: "inline-block", minWidth: "36px" },
  mark: { backgroundColor: tokens.colorPaletteYellowBackground2, color: "inherit", padding: 0 },
});

/** value, label; for a lookup over several kinds (`types`), the kind's tag and value. */
export type Opt = [string, string, string?, string?];

export interface PickState {
  cell: string;
  rowId: number;
  col: Column;
  opts: Opt[];
  hi: number;
  /** "个客户" → "12 个客户匹配"; "项" → "3 项匹配". */
  noun: string;
  /** Shown instead of the count when there is nothing to list yet ("先选账户"). */
  hint?: string;
}

function filtered(p: PickState, query: string): number[] {
  const q = query.trim().toLowerCase();
  const out: number[] = [];
  p.opts.forEach(([v, l], i) => {
    const vl = v.toLowerCase(), ll = l.toLowerCase();
    if (!q || vl.includes(q) || ll.includes(q) || `${vl} ${ll}`.includes(q)) out.push(i);
  });
  return out;
}

/** The options shown for what the cell holds (at most MAX), as indexes into p.opts. */
export const matchesOf = (p: PickState, query: string) => filtered(p, query).slice(0, MAX);

function Marked({ text, q }: { text: string; q: string }) {
  const s = useStyles();
  const i = q ? text.toLowerCase().indexOf(q) : -1;
  if (i < 0) return <>{text}</>;
  return <>{text.slice(0, i)}<mark className={s.mark}>{text.slice(i, i + q.length)}</mark>{text.slice(i + q.length)}</>;
}

export function Picker({ pick, query, onChoose }: { pick: PickState; query: string; onChoose: (k: number) => void }) {
  const s = useStyles();
  const box = useRef<HTMLDivElement>(null);
  const all = filtered(pick, query);
  const shown = all.slice(0, MAX);
  const q = query.trim().toLowerCase();

  useLayoutEffect(() => {
    const input = document.querySelector<HTMLInputElement>(`[data-cell="${CSS.escape(pick.cell)}"]`);
    const el = box.current;
    if (!input || !el) return;
    const r = input.getBoundingClientRect();
    el.style.left = `${r.left}px`;
    el.style.top = `${r.bottom}px`;
    el.querySelector("[aria-selected=true]")?.scrollIntoView({ block: "nearest" });
  });

  return (
    <div className={s.box} ref={box} role="listbox" onMouseDown={(e) => e.preventDefault()}>
      <div className={s.count}>{pick.hint ?? <>{all.length} {pick.noun}</>}{q ? "匹配" : ""}{!pick.hint && all.length > MAX ? `，只列出前 ${MAX} 个` : ""}</div>
      {shown.map((i, k) => (
        <div key={i} role="option" aria-selected={k === pick.hi} className={mergeClasses(s.opt, k === pick.hi && s.on)}
          onMouseDown={() => onChoose(k)}>
          {pick.opts[i][2] && <span className={s.tag}>{pick.opts[i][2]}</span>}
          <span className={s.code}><Marked text={pick.opts[i][0]} q={q} /></span>
          {pick.opts[i][1] !== pick.opts[i][0] && <Marked text={pick.opts[i][1]} q={q} />}
        </div>
      ))}
    </div>
  );
}
