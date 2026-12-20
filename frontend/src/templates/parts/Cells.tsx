import { useLayoutEffect, useRef, useState, type CSSProperties, type ReactNode } from "react";
import { Button, Checkbox, Combobox, Dropdown, Input, Link, Option, makeStyles, mergeClasses, shorthands, tokens } from "@fluentui/react-components";
import { AddRegular } from "@fluentui/react-icons";
import { isDecimal } from "../../lib/decimal";
import { cellAmount } from "../../lib/format";
import type { CellStyle } from "../../lib/ledger";
import { cellText, optionText } from "../../lib/lookup";
import { FullListDialog, useFullListLookup } from "./FullListDialog";


const flat = {
  backgroundColor: "transparent",
  ...shorthands.borderColor("transparent"),
  "& .fui-Combobox__expandIcon, & .fui-Dropdown__expandIcon": { display: "none" },
  ":hover": {
    backgroundColor: tokens.colorNeutralBackground1,
    ...shorthands.borderColor(tokens.colorNeutralStroke1),
    "& .fui-Combobox__expandIcon, & .fui-Dropdown__expandIcon": { display: "flex" },
  },
  ":focus-within": {
    backgroundColor: tokens.colorNeutralBackground1,
    ...shorthands.borderColor(tokens.colorNeutralStroke1),
    "& .fui-Combobox__expandIcon, & .fui-Dropdown__expandIcon": { display: "flex" },
  },
} as const;

export const useLookupStyles = makeStyles({
  cell: { width: "100%", minWidth: 0, ...flat, "& input": { minWidth: 0, width: "100%" } },
  number: { "& input": { textAlign: "right" } },
  invalid: { ...shorthands.borderColor(tokens.colorPaletteRedBorder2) },
  required: {
    "& input::placeholder": {
      color: tokens.colorPaletteRedForeground1,
      fontWeight: tokens.fontWeightSemibold,
      opacity: 1,
    },
  },
  listbox: { minWidth: "420px", maxWidth: "560px", maxHeight: "320px", overflowY: "auto", paddingTop: 0 },
  listHead: {
    position: "sticky",
    top: 0,
    zIndex: 1,
    display: "grid",
    gridTemplateColumns: "var(--ll-cols)",
    columnGap: tokens.spacingHorizontalM,
    paddingTop: tokens.spacingVerticalXS,
    paddingBottom: tokens.spacingVerticalXS,
    paddingLeft: "32px",
    paddingRight: tokens.spacingHorizontalS,
    backgroundColor: tokens.colorNeutralBackground1,
    borderBottom: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
    color: tokens.colorNeutralForeground3,
    fontSize: tokens.fontSizeBase200,
  },
  listRow: {
    display: "grid",
    gridTemplateColumns: "var(--ll-cols)",
    columnGap: tokens.spacingHorizontalM,
    width: "100%",
  },
  listName: { overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap" },
  listEmpty: { padding: tokens.spacingVerticalS, color: tokens.colorNeutralForeground3 },
  listExtra: { overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap", color: tokens.colorNeutralForeground2 },
  listFoot: {
    position: "sticky",
    bottom: 0,
    zIndex: 1,
    display: "flex",
    justifyContent: "space-between",
    alignItems: "center",
    paddingLeft: tokens.spacingHorizontalXS,
    paddingRight: tokens.spacingHorizontalXS,
    backgroundColor: tokens.colorNeutralBackground1,
    borderTop: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
  },
  listFootButton: { fontWeight: tokens.fontWeightRegular, minWidth: 0 },
  dropdown: { minWidth: 0, width: "100%", ...flat },
});

export interface LookupOption {
  id: number | string;
  code: string;
  name: string;
  localName?: string;
  extra?: string[];
}

export interface LookupSource {
  options: LookupOption[];
  headers?: string[];
  listTitle?: string;
  onNew?: () => void;
}

export function useNewCardList<T>(
  loaded: T[] | undefined,
  reload: () => Promise<T[]>,
): { list: T[]; openNew: (url: string) => void } {
  const [fresh, setFresh] = useState<{ from: T[] | undefined; list: T[] } | null>(null);
  const list = fresh && fresh.from === loaded ? fresh.list : (loaded ?? []);
  const openNew = (url: string) => {
    window.open(url, "_blank");
    const onFocus = () => {
      window.removeEventListener("focus", onFocus);
      void reload()
        .then((next) => setFresh({ from: loaded, list: next }))
        .catch(() => undefined);
    };
    window.addEventListener("focus", onFocus);
  };
  return { list, openNew };
}

export function CellText(props: {
  label: string;
  value: string;
  onChange: (v: string) => void;
  onFocus?: () => void;
  onCommit?: () => void;
  number?: boolean;
  amount?: boolean;
  currency?: string | null;
  invalid?: boolean;
  problem?: string | null;
  disabled?: boolean;
  required?: boolean;
  date?: boolean;
}) {
  const s = useLookupStyles();
  const [editing, setEditing] = useState(false);
  const inputRef = useRef<HTMLInputElement>(null);
  useLayoutEffect(() => {
    if (editing && !props.date) inputRef.current?.select();
  }, [editing, props.date]);
  const number = props.number || props.amount;
  const blankZero = props.required && number && !editing && /^\s*0*(\.0*)?\s*$/.test(props.value);
  const shown = blankZero ? "" : props.amount && !editing ? cellAmount(props.value, props.currency) : props.value;
  const invalid = (props.invalid ?? (!!number && props.value.trim() !== "" && !isDecimal(props.value))) || !!props.problem;
  const shownInvalid = invalid && !(number && editing);
  return (
    <Input
      className={mergeClasses(s.cell, number && s.number, shownInvalid && s.invalid, props.required && s.required)}
      size="small"
      type={props.date ? "date" : undefined}
      input={{ ref: inputRef }}
      aria-label={props.label}
      aria-required={props.required || undefined}
      placeholder={props.required ? "*" : undefined}
      inputMode={number ? "decimal" : undefined}
      value={shown}
      disabled={props.disabled}
      aria-invalid={shownInvalid || undefined}
      title={shownInvalid ? (props.problem ?? (number ? "Enter a number." : undefined)) : undefined}
      onChange={(_, d) => props.onChange(d.value)}
      onFocus={() => {
        setEditing(true);
        props.onFocus?.();
      }}
      onBlur={() => {
        setEditing(false);
        props.onCommit?.();
      }}
      onKeyDown={props.onCommit ? (e) => e.key === "Enter" && props.onCommit?.() : undefined}
    />
  );
}

export function CellLookup(
  props: LookupSource & {
    label: string;
    value: number | string | null;
    onPick: (id: number | string) => void;
    onFocus?: () => void;
    disabled?: boolean;
    required?: boolean;
  },
) {
  const s = useLookupStyles();
  const [query, setQuery] = useState<string | null>(null);
  const lookup = useFullListLookup();
  const chosen = props.options.find((o) => o.id === props.value);
  const q = (query ?? "").trim().toLowerCase();
  const options =
    q === ""
      ? props.options
      : props.options.filter(
          (o) =>
            o.code.toLowerCase().startsWith(q) ||
            o.name.toLowerCase().includes(q) ||
            (o.localName ? o.localName.toLowerCase().includes(q) : false),
        );
  const chosenLabel = chosen ? cellText(chosen) : "";
  const codeWidth = Math.min(16, Math.max(4, ...props.options.map((o) => o.code.length))) + 1;
  const listRef = useRef<HTMLDivElement>(null);
  const extraHeads = (props.headers ?? []).slice(2);
  return (
    <>
    <Combobox
      {...lookup.combobox}
      className={mergeClasses(s.cell, props.required && s.required)}
      size="small"
      aria-label={props.label}
      aria-required={props.required || undefined}
      placeholder={props.required ? "*" : undefined}
      title={chosen ? optionText(chosen) : undefined}
      disabled={props.disabled}
      positioning={{ position: "below", align: "start", autoSize: false }}
      listbox={{
        ref: listRef,
        className: s.listbox,
        style: {
          maxHeight: "320px",
          ...(extraHeads.length > 0 ? { minWidth: `${420 + extraHeads.length * 130}px`, maxWidth: "820px" } : {}),
          "--ll-cols": [`${codeWidth}ch`, "minmax(140px, 1fr)", ...extraHeads.map(() => "130px")].join(" "),
        } as CSSProperties,
      }}
      onOpenChange={(_, d) => {
        lookup.setListOpen(d.open);
        if (d.open)
          requestAnimationFrame(() =>
            listRef.current?.querySelector('[aria-selected="true"]')?.scrollIntoView({ block: "nearest" }),
          );
      }}
      value={query ?? chosenLabel}
      selectedOptions={chosen ? [String(chosen.id)] : []}
      onChange={(e) => setQuery(e.target.value)}
      onKeyDown={(e) => {
        if (e.key === "Enter" && query !== null && options.length > 0) {
          props.onPick(options[0].id);
          setQuery(null);
        }
      }}
      onOptionSelect={(_, d) => {
        setQuery(null);
        const o = props.options.find((x) => String(x.id) === d.optionValue);
        if (o) props.onPick(o.id);
      }}
      onBlur={() => setQuery(null)}
      onFocus={props.onFocus}
    >
      <div className={s.listHead} role="presentation">
        <span>{props.headers?.[0] ?? "No."}</span>
        <span>{props.headers?.[1] ?? "Name"}</span>
        {extraHeads.map((h) => (
          <span key={h}>{h}</span>
        ))}
      </div>
      {options.map((o) => (
        <Option key={o.id} value={String(o.id)} text={optionText(o)}>
          <span className={s.listRow}>
            <span>{o.code}</span>
            <span className={s.listName} title={o.name}>
              {o.name}
            </span>
            {extraHeads.map((h, i) => (
              <span key={h} className={s.listExtra}>
                {o.extra?.[i] ?? ""}
              </span>
            ))}
          </span>
        </Option>
      ))}
      {options.length === 0 && <div className={s.listEmpty}>No matches</div>}
      <div className={s.listFoot} role="presentation" onMouseDown={(e) => e.preventDefault()}>
        <Button
          className={s.listFootButton}
          appearance="transparent"
          size="small"
          icon={<AddRegular />}
          disabled={!props.onNew}
          onClick={props.onNew}
        >
          New
        </Button>
        <Button
          className={s.listFootButton}
          appearance="transparent"
          size="small"
          onClick={lookup.openFull}
        >
          Select from full list
        </Button>
      </div>
    </Combobox>
    <FullListDialog
      open={lookup.full}
      title={props.listTitle ?? props.label}
      headers={props.headers ?? ["No.", "Name"]}
      options={props.options}
      value={props.value}
      onPick={props.onPick}
      onClose={lookup.closeFull}
      onNew={props.onNew}
    />
    </>
  );
}

export function CellChoice(props: {
  label: string;
  value: string;
  choices: { value: string; text: string; disabled?: boolean; hint?: string }[];
  onChange: (v: string) => void;
  onFocus?: () => void;
}) {
  const s = useLookupStyles();
  const chosen = props.choices.find((c) => c.value === props.value);
  return (
    <Dropdown
      className={s.dropdown}
      size="small"
      listbox={{ style: { minWidth: "180px" } }}
      aria-label={props.label}
      value={chosen?.text ?? ""}
      selectedOptions={chosen ? [chosen.value] : []}
      onOptionSelect={(_, d) => d.optionValue !== undefined && props.onChange(d.optionValue)}
      onFocus={props.onFocus}
    >
      {props.choices.map((c) => (
        <Option key={c.value} value={c.value} text={c.text} disabled={c.disabled} title={c.hint}>
          {c.text}
        </Option>
      ))}
    </Dropdown>
  );
}


const useStyleTextStyles = makeStyles({
  standard: {},
  favorable: { color: tokens.colorPaletteGreenForeground1, fontWeight: tokens.fontWeightBold },
  unfavorable: { color: tokens.colorPaletteRedForeground1, fontWeight: tokens.fontWeightBold, fontStyle: "italic" },
  attention: { color: tokens.colorPaletteRedForeground1, fontStyle: "italic" },
  strong: { fontWeight: tokens.fontWeightBold },
  link: { fontWeight: "inherit", color: "inherit", fontStyle: "inherit" },
});

export function StyledText(props: { look: CellStyle; children: ReactNode }) {
  const s = useStyleTextStyles();
  if (props.look === "standard") return <>{props.children}</>;
  return <span className={s[props.look]}>{props.children}</span>;
}

const useCheckStyles = makeStyles({
  readOnly: { pointerEvents: "none" },
});

export function ReadOnlyCheck(props: { checked: boolean; label: string }) {
  const s = useCheckStyles();
  return (
    <Checkbox
      className={s.readOnly}
      checked={props.checked}
      aria-label={props.label}
      input={{ readOnly: true, tabIndex: -1, "aria-readonly": true }}
    />
  );
}

export function CellLink(props: { look?: CellStyle; onClick: () => void; children: ReactNode }) {
  const s = useStyleTextStyles();
  const look = props.look ?? "standard";
  return (
    <Link className={look === "standard" ? undefined : mergeClasses(s[look], s.link)} onClick={props.onClick}>
      <span className={look === "standard" ? undefined : s[look]}>{props.children}</span>
    </Link>
  );
}
