// The Picker's list logic, ported from Ledgerline Core (web/src/components/shared/pickerRows.ts, owner 2026-11-13):
// options as lines with group headings, the tab that has what is typed, type-ahead, the closed Picker's words.

export interface PickerOption {
  value: string;
  label: string;
  /** A grey code before the label (an account's or a customer's number); searched too. */
  code?: string;
  /** Heading the option sits under (options of one group must be next to each other). */
  group?: string;
  /** Indent for nested options (groups under groups). */
  depth?: number;
  /** A grey word after the label (「停用」). */
  note?: string;
  /** A second, grey line under the label (an item's unit, an account's type); searched too. */
  detail?: string;
  /** The tab it is listed under, when the Picker has tabs. */
  tab?: string;
}

export interface PickerTab {
  value: string;
  label: string;
}

/** More options than this and the list gets a search box. */
export const SEARCH_FROM = 10;
/** At most this many options are drawn; typing narrows the rest down. */
export const SHOWN = 200;
/** Letters typed closer together than this make one type-ahead word. */
export const TYPE_AHEAD_MS = 500;

/** A line of the Picker's list: a group heading or an option. */
export type Row =
  | { kind: "heading"; label: string; key: string }
  | { kind: "option"; option: PickerOption; key: string };

/** Whether an option fits what is typed: any part of its code, value, name or detail, case-insensitive. */
export function fits(o: PickerOption, q: string): boolean {
  const code = (o.code ?? o.value).toLowerCase();
  const label = o.label.toLowerCase();
  return code.includes(q) || label.includes(q) || `${code} ${label}`.includes(q) || !!o.detail?.toLowerCase().includes(q);
}

/** The options that fit the typed text (all of them for no text). */
export function search(options: PickerOption[], text: string): PickerOption[] {
  const q = text.trim().toLowerCase();
  return q ? options.filter((o) => fits(o, q)) : options;
}

/** Options as list lines, with a heading before each group. */
export function toRows(options: PickerOption[]): Row[] {
  const rows: Row[] = [];
  let group: string | undefined;
  options.forEach((option, index) => {
    if (option.group && option.group !== group) rows.push({ kind: "heading", label: option.group, key: `h-${option.group}-${index}` });
    group = option.group;
    rows.push({ kind: "option", option, key: `o-${option.group ?? ""}-${option.value}` });
  });
  return rows;
}

/**
 * The tab to show for what is typed: the current one while it has a match, otherwise the first tab that has one, so
 * typing a supplier's name on the 客户 tab lands on the 供应商 tab and Enter picks.
 */
export function tabWithMatches(found: PickerOption[], tabs: PickerTab[], current: string): string {
  if (found.some((o) => o.tab === current)) return current;
  return tabs.find((item) => found.some((o) => o.tab === item.value))?.value ?? current;
}

/**
 * Type-ahead: the row to highlight for the letters typed so far. A word stays on the current option while it still
 * fits; the same letter again moves on to the next option starting with it.
 */
export function typeAheadRow(rows: Row[], current: number, text: string): number | undefined {
  const first = text.charAt(0);
  const again = [...text].every((letter) => letter === first);
  return again ? rowStartingWith(rows, current, first) : rowStartingWith(rows, current - 1, text);
}

/** The first option row after `from` (wrapping round) whose label or code starts with `text`. */
function rowStartingWith(rows: Row[], from: number, text: string): number | undefined {
  const lower = text.toLowerCase();
  for (let step = 1; step <= rows.length; step++) {
    const index = (from + step + rows.length) % rows.length;
    const row = rows[index];
    if (row?.kind !== "option") continue;
    const o = row.option;
    if (o.label.toLowerCase().startsWith(lower) || !!o.code?.toLowerCase().startsWith(lower)) return index;
  }
  return undefined;
}

/** An option as words on the closed Picker: its code and name. */
export const wordsOf = (o: PickerOption) => (o.code && o.code !== o.label ? `${o.code} ${o.label}` : o.label);

/** The chosen options as words on the closed Picker: up to two names, then "+N". */
export function summaryOf(chosen: string[], options: PickerOption[], empty: string): string {
  const words = (v: string) => {
    const o = options.find((x) => x.value === v);
    return o ? wordsOf(o) : v;
  };
  if (chosen.length === 0) return empty;
  if (chosen.length <= 2) return chosen.map(words).join("，");
  return `${chosen.slice(0, 2).map(words).join("，")} +${chosen.length - 2}`;
}
