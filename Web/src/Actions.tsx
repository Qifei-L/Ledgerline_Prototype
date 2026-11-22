// The page's actions in description order (Slint/src/view.rs action_models): actions with the same `group` become one
// drop-down where the first of them stood. Every action shows; one that is a placeholder, or that the web cannot run
// yet, is disabled with a tip saying why.
import { useLayoutEffect, useRef, useState } from "react";
import type { Action } from "./desc";

export interface Act {
  action: Action;
  /** Undefined: the web has no implementation (yet). */
  run?: () => void;
  enabled: boolean;
}

function tipOf(a: Act): string {
  const bc = a.action.bcName ? `BC：${a.action.bcName}` : "";
  if (a.action.placeholder) return bc ? `${bc}，原型还没实现` : "原型还没实现";
  if (!a.run) return bc ? `${bc}，网页版还没有` : "网页版还没有";
  return bc;
}

const live = (a: Act) => !!a.run && !a.action.placeholder && a.enabled;

function Menu({ title, items }: { title: string; items: Act[] }) {
  const [open, setOpen] = useState(false);
  const box = useRef<HTMLDivElement>(null);
  useLayoutEffect(() => {
    if (!open) return;
    const away = (e: MouseEvent) => { if (!box.current?.contains(e.target as Node)) setOpen(false); };
    const esc = (e: KeyboardEvent) => { if (e.key === "Escape") setOpen(false); };
    document.addEventListener("mousedown", away);
    document.addEventListener("keydown", esc);
    return () => {
      document.removeEventListener("mousedown", away);
      document.removeEventListener("keydown", esc);
    };
  }, [open]);
  return (
    <div className="menu" ref={box}>
      <button className={open ? "on" : ""} onClick={() => setOpen(!open)}>{title} ▾</button>
      {open && (
        <div className="popup">
          {items.map((a) => (
            <button key={a.action.key} className="item" disabled={!live(a)} title={tipOf(a)}
              onClick={() => { setOpen(false); a.run!(); }}>
              {a.action.title}
            </button>
          ))}
        </div>
      )}
    </div>
  );
}

export function Actions({ acts }: { acts: Act[] }) {
  const out: ({ kind: "one"; act: Act } | { kind: "group"; title: string; items: Act[] })[] = [];
  const groups = new Map<string, Act[]>();
  for (const a of acts) {
    const g = a.action.group;
    if (!g) {
      out.push({ kind: "one", act: a });
      continue;
    }
    let items = groups.get(g);
    if (!items) {
      items = [];
      groups.set(g, items);
      out.push({ kind: "group", title: g, items });
    }
    items.push(a);
  }
  return (
    <>
      {out.map((x) =>
        x.kind === "one" ? (
          <button key={x.act.action.key} disabled={!live(x.act)} title={tipOf(x.act)} onClick={() => x.act.run!()}>
            {x.act.action.title}
          </button>
        ) : (
          <Menu key={"g:" + x.title} title={x.title} items={x.items} />
        ),
      )}
    </>
  );
}
