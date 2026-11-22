// The Picker's open part, shared by the field (Picker) and the grid cell (CellPicker): tabs with counts, the chosen
// bar of a multiple Picker, the list (group headings, indents, a grey code, note and second line), "N more". Ported
// from Core's Picker / PickerTabs / PickerOptionRow, drawn with Fluent's tokens. Clicks never take the keyboard: the
// search box or the grid cell keeps it.
import { useId, useRef, useState, type KeyboardEvent, type ReactNode } from "react";
import { makeStyles, mergeClasses, Tab, TabList, tokens } from "@fluentui/react-components";
import { CheckmarkRegular, DismissRegular } from "@fluentui/react-icons";
import { search, SHOWN, toRows, tabWithMatches, type PickerOption, type PickerTab, type Row } from "./rows";

const useStyles = makeStyles({
  tabs: { borderBottom: `1px solid ${tokens.colorNeutralStroke2}`, padding: "0 4px" },
  tab: { minWidth: 0 },
  count: { color: tokens.colorNeutralForeground3, fontSize: tokens.fontSizeBase200, marginLeft: "4px", fontVariantNumeric: "tabular-nums" },
  hint: { padding: "0 8px 4px", color: tokens.colorNeutralForeground3, fontSize: tokens.fontSizeBase200 },
  chosen: {
    display: "flex", justifyContent: "space-between", alignItems: "center", padding: "3px 8px",
    borderBottom: `1px solid ${tokens.colorNeutralStroke2}`, color: tokens.colorNeutralForeground3, fontSize: tokens.fontSizeBase200,
  },
  clear: {
    display: "inline-flex", alignItems: "center", gap: "2px", border: "none", background: "none", padding: 0, cursor: "pointer",
    color: "inherit", font: "inherit", ":hover": { color: tokens.colorNeutralForeground1 },
  },
  list: { maxHeight: "260px", overflowY: "auto", padding: "4px", outlineStyle: "none" },
  heading: { padding: "6px 8px 2px", color: tokens.colorNeutralForeground3, fontSize: tokens.fontSizeBase200, fontWeight: tokens.fontWeightSemibold },
  option: {
    display: "flex", alignItems: "center", gap: "8px", minHeight: "24px", padding: "2px 8px", borderRadius: tokens.borderRadiusMedium,
    cursor: "pointer", color: tokens.colorNeutralForeground1, whiteSpace: "nowrap",
  },
  active: { backgroundColor: tokens.colorNeutralBackground1Hover },
  main: { display: "flex", flexDirection: "column", flex: 1, minWidth: 0 },
  line: { overflow: "hidden", textOverflow: "ellipsis" },
  code: { color: tokens.colorNeutralForeground3, display: "inline-block", minWidth: "64px", marginRight: "8px" },
  grey: { color: tokens.colorNeutralForeground3, fontSize: tokens.fontSizeBase200, overflow: "hidden", textOverflow: "ellipsis" },
  note: { color: tokens.colorNeutralForeground3, fontSize: tokens.fontSizeBase200, flexShrink: 0 },
  check: { flexShrink: 0, color: tokens.colorCompoundBrandForeground1, fontSize: "14px" },
  empty: { padding: "16px 8px", textAlign: "center", color: tokens.colorNeutralForeground3 },
  more: { padding: "4px 8px", color: tokens.colorNeutralForeground3, fontSize: tokens.fontSizeBase200 },
  mark: { backgroundColor: tokens.colorPaletteYellowBackground2, color: "inherit", padding: 0 },
});

/** The lines for one tab and the typed text, and every option that fits the text (the tabs count them). */
function linesFor(options: PickerOption[], tabs: PickerTab[] | undefined, tab: string, query: string, none?: string) {
  const found = search(options, query);
  const matching = tabs ? found.filter((o) => o.tab === tab) : found;
  // "全部 …" (none) heads the list in both modes: in a multiple Picker it clears the choice.
  const withNone: PickerOption[] = none !== undefined && !query.trim() ? [{ value: "", label: none }, ...matching] : matching;
  return { found, rows: toRows(withNone) };
}

export type PickerListState = ReturnType<typeof usePickerList>;

/** The open list's state: the tab, the highlighted row, moving through it. */
export function usePickerList({ options, tabs, query, none }: { options: PickerOption[]; tabs?: PickerTab[]; query: string; none?: string }) {
  const [tab, setTab] = useState(tabs?.[0]?.value ?? "");
  const [active, setActive] = useState(0);
  const listId = useId();
  const list = useRef<HTMLDivElement>(null);
  const { found, rows } = linesFor(options, tabs, tab, query, none);
  // Only drawn rows can be highlighted; typing narrows the rest down.
  const optionRows = rows.slice(0, SHOWN).flatMap((r, index) => (r.kind === "option" ? [index] : []));
  /** The highlighted row (-1: none); a group heading never is, so Enter right after typing picks. */
  const current = rows[active]?.kind === "option" && active < SHOWN ? active : optionRows[0] ?? -1;
  const counts = tabs?.map((item) => found.filter((o) => o.tab === item.value).length) ?? [];

  const goTo = (next: number) => {
    setActive(next);
    list.current?.querySelector(`#${CSS.escape(`${listId}-${next}`)}`)?.scrollIntoView({ block: "nearest" });
  };
  const move = (step: number) => {
    const at = optionRows.indexOf(current);
    goTo(optionRows[Math.min(Math.max(at + step, 0), optionRows.length - 1)] ?? 0);
  };
  const chooseTab = (next: string) => {
    setTab(next);
    setActive(0);
  };
  const turn = (step: number) => {
    if (!tabs?.length) return;
    const at = tabs.findIndex((item) => item.value === tab);
    chooseTab(tabs[(at + step + tabs.length) % tabs.length]?.value ?? "");
  };
  /** The text changed: back to the top, on the tab that has it (a tab chosen by hand stays while it has a match). */
  const retab = (text: string) => {
    setActive(0);
    if (tabs) setTab(tabWithMatches(search(options, text), tabs, tab));
  };
  /** Opening: the tab of the chosen option, the chosen option highlighted. */
  const start = (chosen: string[], text: string) => {
    const preferred = options.find((o) => chosen.includes(o.value))?.tab ?? tabs?.[0]?.value ?? "";
    const startTab = text.trim() ? tabWithMatches(search(options, text), tabs ?? [], preferred) : preferred;
    setTab(startTab);
    const at = linesFor(options, tabs, startTab, text, none).rows.findIndex((r) => r.kind === "option" && chosen.includes(r.option.value));
    setActive(Math.max(0, at));
  };
  const option = (rows[current] as Extract<Row, { kind: "option" }> | undefined)?.option;
  return { tab, tabs, rows, current, option, optionRows, counts, listId, list, setActive, goTo, move, chooseTab, turn, retab, start };
}

function Marked({ text, q, cls }: { text: string; q: string; cls: string }) {
  const i = q ? text.toLowerCase().indexOf(q) : -1;
  if (i < 0) return <>{text}</>;
  return <>{text.slice(0, i)}<mark className={cls}>{text.slice(i, i + q.length)}</mark>{text.slice(i + q.length)}</>;
}

/** One option: a grey code, the name (and a grey second line), a grey note, a check when chosen. */
function OptionRow({ id, option, selected, active, q, onPick, onHover }: {
  id: string; option: PickerOption; selected: boolean; active: boolean; q: string; onPick: () => void; onHover: () => void;
}) {
  const s = useStyles();
  return (
    <div id={id} role="option" aria-selected={selected} title={option.label}
      className={mergeClasses(s.option, active && s.active)} style={{ paddingLeft: 8 + Math.min(option.depth ?? 0, 5) * 16 }}
      onMouseDown={(e) => e.preventDefault()} onClick={onPick} onMouseMove={onHover}>
      <span className={s.main}>
        <span className={s.line}>
          {option.code !== undefined && <span className={s.code}><Marked text={option.code} q={q} cls={s.mark} /></span>}
          <Marked text={option.label} q={q} cls={s.mark} />
        </span>
        {option.detail && <span className={s.grey}><Marked text={option.detail} q={q} cls={s.mark} /></span>}
      </span>
      {option.note && <span className={s.note}>{option.note}</span>}
      {selected && <CheckmarkRegular className={s.check} />}
    </div>
  );
}

export function PickerList({ state, query, chosen, multiple, onPick, onClear, hint, head, focusable, onKeyDown }: {
  state: PickerListState;
  /** The typed text (marked in the options). */
  query: string;
  chosen: string[];
  multiple?: boolean;
  onPick: (option: PickerOption) => void;
  onClear?: () => void;
  /** The line under the tabs: how to change tab. */
  hint?: string;
  /** Above the tabs (the search box). */
  head?: ReactNode;
  /** Without a search box the list itself takes the keys. */
  focusable?: boolean;
  onKeyDown?: (e: KeyboardEvent) => void;
}) {
  const s = useStyles();
  const { rows, current, listId, list, tabs } = state;
  const q = query.trim().toLowerCase();
  return (
    <>
      {head}
      {tabs && (
        <div className={s.tabs} onMouseDown={(e) => e.preventDefault()}>
          <TabList size="small" selectedValue={state.tab} onTabSelect={(_, d) => state.chooseTab(String(d.value))}>
            {tabs.map((item, index) => (
              <Tab key={item.value} value={item.value} tabIndex={-1} className={s.tab}>
                {item.label}<span className={s.count}>{state.counts[index] ?? 0}</span>
              </Tab>
            ))}
          </TabList>
          {hint && <div className={s.hint}>{hint}</div>}
        </div>
      )}
      {multiple && chosen.length > 0 && (
        <div className={s.chosen}>
          已选 {chosen.length} 项
          <button type="button" className={s.clear} onMouseDown={(e) => e.preventDefault()} onClick={onClear}>
            <DismissRegular />清除
          </button>
        </div>
      )}
      <div ref={list} id={listId} role="listbox" aria-multiselectable={multiple || undefined} className={s.list}
        tabIndex={focusable ? 0 : -1} onKeyDown={focusable ? onKeyDown : undefined}
        aria-activedescendant={focusable && current >= 0 ? `${listId}-${current}` : undefined}>
        {rows.length === 0 && <div className={s.empty}>没有匹配的项</div>}
        {rows.slice(0, SHOWN).map((row, index) =>
          row.kind === "heading" ? (
            <div key={row.key} className={s.heading}>{row.label}</div>
          ) : (
            <OptionRow key={row.key} id={`${listId}-${index}`} option={row.option} q={q}
              selected={chosen.includes(row.option.value) || (row.option.value === "" && chosen.length === 0)}
              active={index === current} onPick={() => onPick(row.option)} onHover={() => state.setActive(index)} />
          ),
        )}
        {rows.length > SHOWN && <div className={s.more}>还有 {rows.length - SHOWN} 项没列出，打字缩小范围</div>}
      </div>
    </>
  );
}
