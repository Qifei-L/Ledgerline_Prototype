// 选择（字段）：所有下拉都用它，从 Ledgerline Core 的 Picker 搬来（所有者 2026-11-13 定的样子）。单选或多选（multiple）；
// 超过 10 项出现搜索框；可分组、可缩进；最多列出 200 项，其余打字缩小范围；上下键、回车、Esc。
// 单选时 '' 表示「无」（none 写它的名字）；多选时什么都不选表示「全部」，选中的显示在按钮上，多了显示「+N」，可一次清除。
// 给了 tabs 时，列表上面是几个标签页（客户 | 供应商 | 科目 | 银行），每页只列自己的选项、带个数，一直有搜索框，
// 搜索框里按 Tab 换页；打的字在本页没有、在别的页有时，自动换到有的那页。没有搜索框时打字母跳到以它开头的一项，
// Home / End 到第一项、最后一项。关着的按钮是 Fluent 下拉框的样子；按钮上按下箭头或直接打字也会打开。
import { useEffect, useRef, useState, type KeyboardEvent } from "react";
import { Input, makeStyles, mergeClasses, Popover, PopoverSurface, PopoverTrigger, tokens } from "@fluentui/react-components";
import { ChevronDownRegular, SearchRegular } from "@fluentui/react-icons";
import { PickerList, usePickerList } from "./PickerList";
import { SEARCH_FROM, summaryOf, typeAheadRow, TYPE_AHEAD_MS, type PickerOption, type PickerTab } from "./rows";

const useStyles = makeStyles({
  trigger: {
    display: "flex", alignItems: "center", gap: "4px", boxSizing: "border-box", minHeight: "24px", width: "100%", padding: "0 4px 0 8px",
    border: `1px solid ${tokens.colorNeutralStroke1}`, borderBottomColor: tokens.colorNeutralStrokeAccessible,
    borderRadius: tokens.borderRadiusMedium, backgroundColor: tokens.colorNeutralBackground1, color: tokens.colorNeutralForeground1,
    font: "inherit", fontSize: tokens.fontSizeBase300, textAlign: "left", cursor: "pointer",
    ":hover": { borderTopColor: tokens.colorNeutralStroke1Hover, borderLeftColor: tokens.colorNeutralStroke1Hover, borderRightColor: tokens.colorNeutralStroke1Hover, borderBottomColor: tokens.colorNeutralStrokeAccessibleHover },
    ":focus-visible": { outlineWidth: "2px", outlineStyle: "solid", outlineColor: tokens.colorStrokeFocus2, outlineOffset: "-1px" },
    ":disabled": { cursor: "not-allowed", color: tokens.colorNeutralForegroundDisabled, borderTopColor: tokens.colorNeutralStrokeDisabled, borderLeftColor: tokens.colorNeutralStrokeDisabled, borderRightColor: tokens.colorNeutralStrokeDisabled, borderBottomColor: tokens.colorNeutralStrokeDisabled },
  },
  open: { borderBottomColor: tokens.colorCompoundBrandStroke, ":hover": { borderBottomColor: tokens.colorCompoundBrandStroke } },
  invalid: { borderBottomColor: tokens.colorPaletteRedBorder2, ":hover": { borderBottomColor: tokens.colorPaletteRedBorder2 } },
  summary: { flex: 1, minWidth: 0, overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap" },
  empty: { color: tokens.colorNeutralForeground3 },
  chevron: { flexShrink: 0, color: tokens.colorNeutralForeground3, fontSize: "14px" },
  surface: { padding: 0, maxWidth: "480px", overflow: "hidden" },
  search: { display: "flex", padding: "4px", borderBottom: `1px solid ${tokens.colorNeutralStroke2}` },
  searchBox: { flex: 1 },
  footer: {
    display: "block", width: "100%", padding: "6px 12px", border: "none", borderTop: `1px solid ${tokens.colorNeutralStroke2}`,
    background: "none", font: "inherit", textAlign: "left", cursor: "pointer", ":hover": { backgroundColor: tokens.colorNeutralBackground1Hover },
  },
});

type Value =
  | { multiple?: false; value: string; onChange: (value: string) => void }
  | { multiple: true; value: string[]; onChange: (value: string[]) => void };

export function Picker({ id, label, options, none, placeholder, disabled = false, invalid = false, footer, tabs, width, ...value }: Value & {
  id?: string;
  /** Its name when no visible label names it (read aloud by screen readers). */
  label?: string;
  options: PickerOption[];
  /** A first option meaning "nothing" (value ''), also shown when nothing is chosen. */
  none?: string;
  /** Shown when nothing is chosen, without offering "nothing" as a choice (e.g. "—"). */
  placeholder?: string;
  disabled?: boolean;
  invalid?: boolean;
  /** A last line that is an action, not a choice. */
  footer?: { label: string; onSelect: () => void };
  /** Tabs above the list; each option names its tab. */
  tabs?: PickerTab[];
  /** The closed button's width in px (the list is at least as wide). */
  width?: number;
}) {
  const s = useStyles();
  const [open, setOpen] = useState(false);
  const [query, setQuery] = useState("");
  const trigger = useRef<HTMLButtonElement>(null);
  const searchBox = useRef<HTMLInputElement>(null);
  const typed = useRef({ text: "", at: 0 });
  const state = usePickerList({ options, tabs, query, none });

  const chosen = value.multiple ? value.value : value.value ? [value.value] : [];
  const searchable = options.length > SEARCH_FROM || tabs !== undefined;

  const show = (next: boolean, text = "") => {
    setOpen(next);
    setQuery(text);
    if (next) state.start(chosen, text);
  };
  // Opened: the search box takes the keys; without one the list does (arrows, Home / End, type-ahead).
  useEffect(() => {
    if (open) (searchable ? searchBox.current : state.list.current)?.focus({ preventScroll: true });
  }, [open]);
  const close = () => {
    show(false);
    trigger.current?.focus();
  };
  const pick = (option: PickerOption) => {
    if (value.multiple && option.value === "") value.onChange([]);
    else if (value.multiple) {
      const has = value.value.includes(option.value);
      value.onChange(has ? value.value.filter((v) => v !== option.value) : [...value.value, option.value]);
    } else {
      value.onChange(option.value);
      close();
    }
  };
  // Without a search box, letters jump to the option that starts with them (like a native select).
  const typeAhead = (key: string, now: number) => {
    const text = now - typed.current.at > TYPE_AHEAD_MS ? key : typed.current.text + key;
    typed.current = { text, at: now };
    const next = typeAheadRow(state.rows, state.current, text);
    if (next !== undefined) state.goTo(next);
  };
  const onKey = (event: KeyboardEvent) => {
    const { optionRows } = state;
    if (event.key === "Tab" && tabs) state.turn(event.shiftKey ? -1 : 1);
    else if (event.key === "ArrowDown") state.move(1);
    else if (event.key === "ArrowUp") state.move(-1);
    // In the search box Home and End keep moving the text cursor.
    else if (event.key === "Home" && !searchable) state.goTo(optionRows[0] ?? 0);
    else if (event.key === "End" && !searchable) state.goTo(optionRows.at(-1) ?? 0);
    else if (event.key === "Enter") {
      if (state.option) pick(state.option);
    } else if (event.key === "Escape") close();
    else if (!searchable && /^\S$/u.test(event.key) && !event.ctrlKey && !event.metaKey && !event.altKey) typeAhead(event.key, event.timeStamp);
    else return;
    event.preventDefault();
    event.stopPropagation();
  };
  // On the closed button: the down arrow opens it, a letter opens it with the letter in the search box.
  const onTriggerKey = (event: KeyboardEvent) => {
    if (open) return;
    if (event.key === "ArrowDown") show(true);
    else if (searchable && /^\S$/u.test(event.key) && !event.ctrlKey && !event.metaKey && !event.altKey) {
      show(true, event.key);
    } else return;
    event.preventDefault();
  };

  const summary = summaryOf(chosen, options, none ?? placeholder ?? "");
  const minWidth = Math.max(trigger.current?.offsetWidth ?? 0, tabs ? 384 : 224);
  return (
    <Popover open={open} onOpenChange={(_, d) => show(d.open)} positioning={{ position: "below", align: "start", offset: 2 }}>
      <PopoverTrigger disableButtonEnhancement>
        <button ref={trigger} id={id} type="button" role="combobox" aria-label={label} aria-expanded={open} aria-controls={state.listId}
          aria-invalid={invalid || undefined} disabled={disabled} title={summary} style={width ? { width } : undefined}
          className={mergeClasses(s.trigger, open && s.open, invalid && s.invalid)} onKeyDown={onTriggerKey}>
          <span className={mergeClasses(s.summary, chosen.length === 0 && s.empty)}>{summary}</span>
          <ChevronDownRegular className={s.chevron} />
        </button>
      </PopoverTrigger>
      <PopoverSurface className={s.surface} style={{ minWidth }}>
        <PickerList state={state} query={query} chosen={chosen} multiple={value.multiple} onPick={pick}
          onClear={() => value.multiple && value.onChange([])} hint={searchable ? "按 Tab 换页" : undefined}
          focusable={!searchable} onKeyDown={onKey}
          head={searchable && (
            // Tab turns the page here: Tabster must not move the focus out.
            <div className={s.search} data-tabster={tabs ? '{"focusable":{"ignoreKeydown":{"Tab":true}}}' : undefined}>
              <Input ref={searchBox} size="small" appearance="filled-lighter" className={s.searchBox} contentBefore={<SearchRegular />}
                placeholder="搜索" value={query} aria-controls={state.listId}
                aria-activedescendant={state.current >= 0 ? `${state.listId}-${state.current}` : undefined}
                onChange={(_, d) => {
                  setQuery(d.value);
                  // Typed text found nothing on this tab: show the tab that has it.
                  state.retab(d.value);
                }}
                onKeyDown={onKey} />
            </div>
          )} />
        {footer && (
          <button type="button" className={s.footer} onClick={() => { close(); footer.onSelect(); }}>{footer.label}</button>
        )}
      </PopoverSurface>
    </Popover>
  );
}
