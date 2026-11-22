// The page's actions in description order (Slint/src/view.rs action_models): actions with the same `group` become one
// drop-down where the first of them stood. Every action shows; one that is a placeholder, or that the web cannot run
// yet, is disabled with a tip saying why.
import { Fragment, type ReactElement } from "react";
import { Menu, MenuButton, MenuItem, MenuList, MenuPopover, MenuTrigger, Toolbar, ToolbarButton, Tooltip } from "@fluentui/react-components";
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

/** A tip on a control (disabled ones too: they stay focusable so the tip shows). */
const tipped = (tip: string, el: ReactElement) => (tip ? <Tooltip content={tip} relationship="description">{el}</Tooltip> : el);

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
  // Promoted actions (BC: Promoted) also stand on their own as buttons, after the menus; 过账 is the primary one.
  const promoted = acts.filter((a) => a.action.promoted);
  return (
    <Toolbar size="small" style={{ justifyContent: "flex-end", flexWrap: "wrap", gap: 4 }}>
      {out.map((x) =>
        x.kind === "one" ? (
          <Fragment key={x.act.action.key}>
            {tipped(tipOf(x.act),
              <ToolbarButton appearance="subtle" style={{ minWidth: 0 }} disabledFocusable={!live(x.act)} onClick={() => live(x.act) && x.act.run!()}>
                {x.act.action.title}
              </ToolbarButton>)}
          </Fragment>
        ) : (
          <Menu key={"g:" + x.title}>
            <MenuTrigger disableButtonEnhancement>
              <MenuButton appearance="subtle" size="small">{x.title}</MenuButton>
            </MenuTrigger>
            <MenuPopover>
              <MenuList>
                {x.items.map((a) => (
                  <Fragment key={a.action.key}>
                    {tipped(tipOf(a),
                      <MenuItem disabled={!live(a)} onClick={() => live(a) && a.run!()}>{a.action.title}</MenuItem>)}
                  </Fragment>
                ))}
              </MenuList>
            </MenuPopover>
          </Menu>
        ),
      )}
      {promoted.map((a) => (
        <Fragment key={"p:" + a.action.key}>
          {tipped(tipOf(a),
            <ToolbarButton appearance={a.action.kind === "post" ? "primary" : undefined} style={{ minWidth: 0 }}
              disabledFocusable={!live(a)} onClick={() => live(a) && a.run!()}>
              {a.action.title}
            </ToolbarButton>)}
        </Fragment>
      ))}
    </Toolbar>
  );
}
