// 选择（格子）：表格里的格子仍是普通的 <input>，用户就在里面打字；同一个 Picker 列表（标签页、分组、灰色说明）挂在格子下面。
// 格子拿到焦点就打开，按打的字筛选（编号或名称、说明的任意部分，不分大小写，中文也行）；上下键移动，Enter / Tab 选中，
// Esc 关上；可以打列表里没有的字；选中后不再自动打开（再打字才打开）；从不抢格子的焦点。
// 打的字在本页没有、在别的页有时，自动换到有的那页；PgUp / PgDn 换页，也可以点标签页。
//
// 用法：格子获得焦点（选项也读到了）时放上 <CellPicker anchor={input} query={input 的文字} options tabs onPick onClose />。
// 键盘由它自己挂在 anchor 上，先于表格的 onKeyDown：它用掉的键（上下、PgUp/PgDn、Enter 选中、Esc）表格收不到；
// Tab 选中后照常交给表格 / 浏览器去下一格；没打字时 Enter、Tab 不选，照常交给表格。
import { useEffect, useLayoutEffect, useRef, useState } from "react";
import { makeStyles, Portal, tokens } from "@fluentui/react-components";
import { PickerList, usePickerList } from "./PickerList";
import { search, wordsOf, type PickerOption, type PickerTab } from "./rows";

const useStyles = makeStyles({
  box: {
    position: "fixed", zIndex: 1000, maxWidth: "560px", overflow: "hidden", backgroundColor: tokens.colorNeutralBackground1,
    borderRadius: tokens.borderRadiusMedium, boxShadow: tokens.shadow16, border: `1px solid ${tokens.colorTransparentStroke}`,
    fontSize: tokens.fontSizeBase300,
  },
  count: { padding: "3px 8px", color: tokens.colorNeutralForeground3, fontSize: tokens.fontSizeBase200, borderBottom: `1px solid ${tokens.colorNeutralStroke3}` },
});

export interface CellPickerProps {
  /** The grid cell's input the list hangs under; it keeps the keyboard. */
  anchor: HTMLInputElement | HTMLTextAreaElement | null;
  /** What the cell holds (the typed text). */
  query: string;
  options: PickerOption[];
  /** Tabs above the list (客户 | 供应商 | 科目 | 银行); each option names its tab. */
  tabs?: PickerTab[];
  /** An option was picked (Enter, Tab or a click); the list closes. */
  onPick: (option: PickerOption) => void;
  /** The list closed without a pick (Esc, the cell lost focus). */
  onClose?: () => void;
  /** Without tabs, a count line: 「12 个客户匹配」 for "个客户". */
  noun?: string;
  /** Nothing to list yet: this line instead of the list ("先选账户"). */
  hint?: string;
}

export function CellPicker({ anchor, query, options, tabs, onPick, onClose, noun, hint }: CellPickerProps) {
  const s = useStyles();
  const [open, setOpen] = useState(() => !!anchor && document.activeElement === anchor);
  const state = usePickerList({ options, tabs, query });
  const box = useRef<HTMLDivElement>(null);
  // The cell's own value (a code, or "code name", typed in full or picked): its tab opens, it is ticked.
  const typed = query.trim().toLowerCase();
  const chosen = options.find((o) => o.value.toLowerCase() === typed || wordsOf(o).toLowerCase() === typed)?.value;
  const latest = useRef({ state, open, chosen, onPick, onClose });
  latest.current = { state, open, chosen, onPick, onClose };

  const pick = (option: PickerOption) => {
    setOpen(false);
    latest.current.onPick(option);
  };

  // Opened already focused: start on the cell value's tab.
  useEffect(() => {
    if (open) state.start(chosen ? [chosen] : [], query);
  }, []);

  // The keyboard and focus stay on the cell: listen there, before the grid's own handlers.
  useEffect(() => {
    if (!anchor) return;
    const el: HTMLElement = anchor;
    const show = () => {
      const l = latest.current;
      setOpen(true);
      l.state.start(l.chosen ? [l.chosen] : [], anchor.value);
    };
    const close = () => {
      if (!latest.current.open) return;
      setOpen(false);
      latest.current.onClose?.();
    };
    const onInput = () => {
      setOpen(true);
      latest.current.state.retab(anchor.value);
    };
    const onKey = (e: KeyboardEvent) => {
      const { state: l, open: isOpen } = latest.current;
      const done = () => (e.preventDefault(), e.stopPropagation());
      if (!isOpen) {
        if (e.key === "ArrowDown" && e.altKey) done(), show();
        return;
      }
      if (e.key === "Escape") done(), close();
      else if ((e.key === "ArrowDown" || e.key === "ArrowUp") && l.optionRows.length) done(), l.move(e.key === "ArrowDown" ? 1 : -1);
      else if ((e.key === "PageDown" || e.key === "PageUp") && l.tabs?.length) done(), l.turn(e.key === "PageDown" ? 1 : -1);
      else if ((e.key === "Enter" || e.key === "Tab") && l.option && anchor.value.trim()) {
        // Tab still moves on to the next cell.
        if (e.key === "Enter") done();
        pick(l.option);
      }
    };
    el.addEventListener("focus", show);
    el.addEventListener("blur", close);
    el.addEventListener("input", onInput);
    el.addEventListener("keydown", onKey);
    return () => {
      el.removeEventListener("focus", show);
      el.removeEventListener("blur", close);
      el.removeEventListener("input", onInput);
      el.removeEventListener("keydown", onKey);
    };
  }, [anchor]);

  // Under the cell (above it when there is no room below), at least as wide; follows scrolling.
  useLayoutEffect(() => {
    if (!anchor) return;
    anchor.setAttribute("aria-expanded", String(open));
    if (open) anchor.setAttribute("aria-controls", state.listId);
    if (open && state.current >= 0) anchor.setAttribute("aria-activedescendant", `${state.listId}-${state.current}`);
    else anchor.removeAttribute("aria-activedescendant");
    const el = box.current;
    if (!open || !el) return;
    const place = () => {
      const r = anchor.getBoundingClientRect();
      el.style.minWidth = `${Math.max(r.width, tabs ? 384 : 320)}px`;
      const h = el.offsetHeight;
      const below = innerHeight - r.bottom;
      el.style.top = `${h > below - 4 && r.top > below ? r.top - h - 1 : r.bottom + 1}px`;
      el.style.left = `${Math.max(4, Math.min(r.left, innerWidth - el.offsetWidth - 4))}px`;
    };
    place();
    state.list.current?.querySelector(`#${CSS.escape(`${state.listId}-${state.current}`)}`)?.scrollIntoView({ block: "nearest" });
    addEventListener("scroll", place, true);
    addEventListener("resize", place);
    return () => {
      removeEventListener("scroll", place, true);
      removeEventListener("resize", place);
    };
  });

  if (!open || !anchor) return null;
  const count = search(options, query).length;
  return (
    <Portal>
      <div ref={box} className={s.box} onMouseDown={(e) => e.preventDefault()}>
        {hint ? <div className={s.count}>{hint}</div> : noun && !tabs && <div className={s.count}>{count} {noun}{query.trim() ? "匹配" : ""}</div>}
        {!hint && <PickerList state={state} query={query} chosen={chosen ? [chosen] : []} onPick={pick} hint={tabs ? "PgUp / PgDn 换页" : undefined} />}
      </div>
    </Portal>
  );
}
