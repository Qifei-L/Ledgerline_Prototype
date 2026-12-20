import { useId, useRef, useState, type CSSProperties, type ReactNode } from "react";
import {
  Badge,
  Button,
  Combobox,
  Dropdown,
  Input,
  Option,
  SpinButton,
  spinButtonClassNames,
  Switch,
  switchClassNames,
  makeStyles,
  mergeClasses,
  tokens,
  InfoButton,
} from "@fluentui/react-components";
import { isDecimal } from "../../lib/decimal";
import type { LocalLanguageInfo } from "../../lib/localLanguage";
import { FastTab } from "./FastTab";
import { useLookupStyles } from "./Cells";
import { FullListDialog, useFullListLookup } from "./FullListDialog";
import { AddRegular } from "@fluentui/react-icons";

const useStyles = makeStyles({
  grid: {
    display: "grid",
    gridTemplateColumns: "1fr 1fr",
    columnGap: tokens.spacingHorizontalXXXL,
    rowGap: tokens.spacingVerticalS,
    "@media (max-width: 960px)": {
      gridTemplateColumns: "1fr",
    },
  },
  column: { display: "grid", rowGap: tokens.spacingVerticalS, alignContent: "start" },
  field: { display: "grid", gridTemplateColumns: "minmax(150px, 44%) 1fr", alignItems: "center", minHeight: "29px" },
  label: {
    display: "flex",
    alignItems: "center",
    alignSelf: "stretch",
    marginRight: tokens.spacingHorizontalM,
    fontSize: tokens.fontSizeBase300,
    color: tokens.colorNeutralForeground2,
    overflow: "hidden",
    whiteSpace: "nowrap",
    backgroundImage: `radial-gradient(circle, ${tokens.colorNeutralStroke1} 1px, transparent 1.5px)`,
    backgroundSize: "9px 4px",
    backgroundRepeat: "repeat-x",
    backgroundPosition: "0 calc(50% + 4px)",
  },
  captionText: { overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap", minWidth: 0 },
  infoPop: {
    maxWidth: "320px",
    whiteSpace: "normal",
    lineHeight: tokens.lineHeightBase300,
  },
  caption: {
    display: "inline-flex",
    alignItems: "center",
    columnGap: tokens.spacingHorizontalXXS,
    backgroundColor: tokens.colorNeutralBackground1,
    paddingRight: tokens.spacingHorizontalS,
    maxWidth: "100%",
    minWidth: 0,
  },
  mandatory: {
    color: tokens.colorPaletteRedForeground1,
    fontWeight: tokens.fontWeightSemibold,
  },
  localInput: {
    height: "30px",
    minHeight: "30px",
    backgroundColor: tokens.colorNeutralBackground2,
    borderLeft: `2px solid ${tokens.colorBrandStroke1}`,
    "& input": { lineHeight: "22px" },
    ":hover": {
      borderLeft: `2px solid ${tokens.colorBrandStroke1}`,
    },
  },
  localSection: {
    marginTop: tokens.spacingVerticalL,
    paddingTop: tokens.spacingVerticalM,
    borderTop: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
  },
  localSectionHead: {
    display: "flex",
    alignItems: "center",
    columnGap: tokens.spacingHorizontalS,
    marginBottom: tokens.spacingVerticalS,
  },
  localSectionTitle: {
    fontSize: tokens.fontSizeBase200,
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorBrandForeground1,
    textTransform: "uppercase",
    letterSpacing: "0.03em",
  },
  control: {
    minWidth: 0,
    width: "100%",
    height: "28px",
    minHeight: "28px",
    borderRadius: tokens.borderRadiusNone,
    border: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke1Pressed}`,
    ":hover": { border: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStrokeAccessible}` },
    "::after": { borderRadius: tokens.borderRadiusNone },
  },
  switch: {
    height: "28px",
    alignItems: "center",
    [`& .${switchClassNames.indicator}`]: { marginTop: 0, marginBottom: 0, marginLeft: 0 },
  },
  dropdownButton: {
    height: "26px",
    minHeight: "26px",
    paddingTop: 0,
    paddingBottom: 0,
    whiteSpace: "nowrap",
    overflow: "hidden",
    textOverflow: "ellipsis",
  },
  readOnly: {
    backgroundColor: tokens.colorNeutralBackground5,
    border: `${tokens.strokeWidthThin} solid transparent`,
    ":hover": { border: `${tokens.strokeWidthThin} solid transparent` },
  },
  number: { "& input": { textAlign: "right" } },
  problem: {
    gridColumnStart: 2,
    paddingTop: tokens.spacingVerticalXXS,
    color: tokens.colorPaletteRedForeground1,
    fontSize: tokens.fontSizeBase200,
    lineHeight: tokens.lineHeightBase200,
  },
  range: { display: "flex", alignItems: "center", columnGap: tokens.spacingHorizontalXS, minWidth: 0 },
  dots: { color: tokens.colorNeutralForeground2 },
  strong: { "& input": { fontWeight: tokens.fontWeightSemibold } },
  spin: {
    width: "100%",
    boxSizing: "border-box",
    height: "28px",
    minHeight: "28px",
    [`& .${spinButtonClassNames.input}`]: { textAlign: "right" },
  },
  monthYear: { display: "flex", alignItems: "center", columnGap: tokens.spacingHorizontalS, minWidth: 0 },
  month: { flex: "1 1 auto", minWidth: 0 },
  yearBox: { width: "108px", flexShrink: 0 },
});

export function FieldGrid(props: { left: ReactNode; right?: ReactNode }) {
  const s = useStyles();
  return (
    <div className={s.grid}>
      <div className={s.column}>{props.left}</div>
      <div className={s.column}>{props.right}</div>
    </div>
  );
}

export function Field(props: {
  label: string;
  required?: boolean;
  badge?: string;
  info?: ReactNode;
  problem?: string | null;
  children: (id: string) => ReactNode;
}) {
  const s = useStyles();
  const id = useId();
  return (
    <div className={s.field}>
      <div className={s.label}>
        <label className={s.caption} htmlFor={id}>
          <span className={s.captionText} title={typeof props.label === "string" ? props.label : undefined}>
            {props.label}
          </span>
          {props.badge && (
            <Badge size="small" shape="rounded" appearance="tint" color="brand">
              {props.badge}
            </Badge>
          )}
          {props.required && (
            <span className={s.mandatory} aria-hidden="true">
              *
            </span>
          )}
        </label>
        {props.info && (
          <InfoButton
            size="small"
            aria-label={`About ${props.label}`}
            info={{ children: props.info, className: s.infoPop }}
          />
        )}
      </div>
      {props.children(id)}
      {props.problem && (
        <span className={s.problem} role="alert">
          {props.problem}
        </span>
      )}
    </div>
  );
}

export function TextField(props: {
  label: string;
  value: string;
  onChange?: (value: string) => void;
  onCommit?: () => void;
  readOnly?: boolean;
  required?: boolean;
  number?: boolean;
  strong?: boolean;
  type?: "text" | "date" | "password";
  invalid?: boolean;
  placeholder?: string;
  contentAfter?: ReactNode;
  title?: string;
  info?: ReactNode;
  problem?: string | null;
}) {
  const s = useStyles();
  const readOnly = props.readOnly || !props.onChange;
  const invalid = props.problem ? true : props.invalid ?? (!!props.number && !readOnly && props.value.trim() !== "" && !isDecimal(props.value));
  return (
    <Field label={props.label} required={props.required} info={props.info} problem={props.problem}>
      {(id) => (
        <Input
          id={id}
          className={mergeClasses(
            s.control,
            readOnly && s.readOnly,
            props.number && s.number,
            props.strong && s.strong,
          )}
          type={props.type ?? "text"}
          lang={props.type === "date" ? "en" : undefined}
          value={props.value}
          placeholder={props.placeholder}
          title={props.title ?? (invalid && props.number ? "Enter a number." : undefined)}
          readOnly={readOnly}
          aria-invalid={invalid || undefined}
          contentAfter={props.contentAfter as never}
          onChange={(_, d) => props.onChange?.(d.value)}
          onBlur={() => props.onCommit?.()}
        />
      )}
    </Field>
  );
}

export function LocalTextField(props: {
  label: string;
  lang: LocalLanguageInfo;
  value: string;
  onChange?: (value: string) => void;
  onCommit?: () => void;
  readOnly?: boolean;
}) {
  const s = useStyles();
  const readOnly = props.readOnly || !props.onChange;
  return (
    <Field label={`${props.label} (${props.lang.label.replace(/\s*\(.*\)$/, "")})`}>
      {(id) => (
        <Input
          id={id}
          className={mergeClasses(s.control, s.localInput, readOnly && s.readOnly)}
          type="text"
          lang={props.lang.tag}
          value={props.value}
          readOnly={readOnly}
          onChange={(_, d) => props.onChange?.(d.value)}
          onBlur={() => props.onCommit?.()}
        />
      )}
    </Field>
  );
}

export function LocalLanguageSection(props: {
  lang: LocalLanguageInfo;
  summary?: string[];
  defaultOpen?: boolean;
  children: ReactNode;
}) {
  return (
    <FastTab
      title={`Local Statutory Language (${props.lang.label})`}
      badge={props.lang.shortCode}
      summary={props.summary}
      defaultOpen={props.defaultOpen ?? true}
    >
      {props.children}
    </FastTab>
  );
}

export function DateFilterField(props: {
  label?: string;
  from?: string | null;
  to: string;
  onChange: (from: string | null, to: string) => void;
}) {
  const s = useStyles();
  const range = props.from !== undefined;
  return (
    <Field label={props.label ?? "Date Filter"}>
      {(id) => (
        <span className={s.range}>
          {range && (
            <>
              <Input
                id={id}
                className={s.control}
                type="date"
                aria-label="Starting Date"
                value={props.from ?? ""}
                onChange={(_, d) => d.value && props.onChange(d.value, props.to)}
              />
              <span className={s.dots}>..</span>
            </>
          )}
          <Input
            id={range ? undefined : id}
            className={s.control}
            type="date"
            aria-label="Ending Date"
            value={props.to}
            onChange={(_, d) => d.value && props.onChange(range ? (props.from ?? null) : null, d.value)}
          />
        </span>
      )}
    </Field>
  );
}

export function SwitchField(props: {
  label: string;
  checked: boolean;
  onChange?: (checked: boolean) => void;
  info?: ReactNode;
}) {
  const s = useStyles();
  return (
    <Field label={props.label} info={props.info}>
      {(id) => (
        <Switch
          id={id}
          className={s.switch}
          checked={props.checked}
          disabled={!props.onChange}
          onChange={(_, d) => props.onChange?.(d.checked)}
        />
      )}
    </Field>
  );
}

export function LookupField(props: {
  label: string;
  required?: boolean;
  options: { id: number | string; code: string; name: string; localName?: string; extra?: string[] }[];
  value: number | string | null;
  onPick?: (id: number | string) => void;
  onClear?: () => void;
  display?: "name" | "code";
  headers?: string[];
  listTitle?: string;
  onNew?: () => void;
  explainMissing?: (text: string) => string | null;
}) {
  const s = useStyles();
  const l = useLookupStyles();
  const [query, setQuery] = useState<string | null>(null);
  const [miss, setMiss] = useState<string | null>(null);
  const typing = useRef(false);
  const lookup = useFullListLookup();
  const listRef = useRef<HTMLDivElement>(null);
  const chosen = props.options.find((o) => o.id === props.value);
  const q = (query ?? "").trim().toLowerCase();
  const options =
    q === ""
      ? props.options
      : props.options.filter(
          (o) =>
            o.code.toLowerCase().startsWith(q) ||
            o.name.toLowerCase().includes(q) ||
            (o.localName ?? "").toLowerCase().includes(q),
        );
  const optionLabel = (o: { code: string; name: string; localName?: string }) => {
    const parts = [o.code, o.name].filter((p) => p && p.trim() !== "");
    return parts.join(" · ");
  };
  const chosenLabel = !chosen
    ? ""
    : props.display === "code"
      ? chosen.code
      : props.display === "name" && chosen.name.trim() !== ""
      ? chosen.name
      : [chosen.code, chosen.name].filter((p) => p && p.trim() !== "").join(" · ");
  const headers = props.headers ?? ["No.", "Name"];
  const extraHeads = headers.slice(2);
  const codeWidth = Math.min(16, Math.max(4, ...props.options.map((o) => o.code.length))) + 1;
  return (
    <Field label={props.label} required={props.required} problem={miss}>
      {(id) => (
        <>
          <Combobox
            {...lookup.combobox}
            id={id}
            className={s.control}
            title={chosen ? optionLabel(chosen) : undefined}
            disabled={!props.onPick}
            clearable={props.onClear !== undefined && props.onPick !== undefined}
            value={query ?? chosenLabel}
            selectedOptions={chosen ? [String(chosen.id)] : []}
            positioning={{ position: "below", align: "start", autoSize: false }}
            listbox={{
              ref: listRef,
              className: l.listbox,
              style: {
                maxHeight: "320px",
                ...(extraHeads.length > 0 ? { minWidth: `${420 + extraHeads.length * 130}px`, maxWidth: "820px" } : {}),
                "--ll-cols": [`${codeWidth}ch`, "minmax(160px, 1fr)", ...extraHeads.map(() => "130px")].join(" "),
              } as CSSProperties,
            }}
            onOpenChange={(_, d) => {
              lookup.setListOpen(d.open);
              if (d.open)
                requestAnimationFrame(() =>
                  listRef.current?.querySelector('[aria-selected="true"]')?.scrollIntoView({ block: "nearest" }),
                );
            }}
            onChange={(e) => {
              typing.current = true;
              setQuery(e.target.value);
              setMiss(null);
            }}
            onKeyDown={(e) => {
              if (e.key === "Enter" && query !== null && options.length > 0) {
                typing.current = false;
                props.onPick?.(options[0].id);
                setQuery(null);
              }
            }}
            onOptionSelect={(_, d) => {
              if (d.optionValue === undefined && typing.current) return;
              typing.current = false;
              setQuery(null);
              setMiss(null);
              if (d.optionValue === undefined) return props.onClear?.();
              const o = props.options.find((x) => String(x.id) === d.optionValue);
              if (o) props.onPick?.(o.id);
            }}
            onBlur={() => {
              typing.current = false;
              if (query !== null && query.trim() === "" && chosen && props.onClear) props.onClear();
              if (query !== null && query.trim() !== "" && props.onPick) {
                const text = query.trim();
                const exact = props.options.find((o) => o.code.toLowerCase() === text.toLowerCase());
                if (exact) {
                  if (exact.id !== props.value) props.onPick(exact.id);
                } else if (!chosen || text !== chosenLabel)
                  setMiss(props.explainMissing?.(text) ?? `"${text}" is not in the ${props.label} list. Choose a value from the list.`);
              }
              setQuery(null);
            }}
          >
            <div className={l.listHead} role="presentation">
              {headers.map((h) => (
                <span key={h}>{h}</span>
              ))}
            </div>
            {options.map((o) => (
              <Option key={o.id} value={String(o.id)} text={optionLabel(o)}>
                <span className={l.listRow}>
                  <span>{o.code}</span>
                  <span className={l.listName} title={o.name}>
                    {o.name}
                  </span>
                  {extraHeads.map((h, i) => (
                    <span key={h} className={l.listExtra}>
                      {o.extra?.[i] ?? ""}
                    </span>
                  ))}
                </span>
              </Option>
            ))}
            {options.length === 0 && <div className={l.listEmpty}>No matches</div>}
            <div className={l.listFoot} role="presentation" onMouseDown={(e) => e.preventDefault()}>
              <Button
                className={l.listFootButton}
                appearance="transparent"
                size="small"
                icon={<AddRegular />}
                disabled={!props.onNew}
                onClick={props.onNew}
              >
                New
              </Button>
              <Button
                className={l.listFootButton}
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
            headers={headers}
            options={props.options}
            value={props.value}
            onPick={(v) => props.onPick?.(v)}
            onClose={lookup.closeFull}
            onNew={props.onNew}
          />
        </>
      )}
    </Field>
  );
}

export function MonthYearField(props: {
  label: string;
  month: string;
  year: string;
  months: Choice[];
  min?: number;
  max?: number;
  onMonth?: (value: string) => void;
  onYear?: (value: string) => void;
}) {
  const s = useStyles();
  const selected = props.months.find((c) => c.value === props.month);
  const n = props.year.trim() === "" ? null : Number(props.year);
  return (
    <Field label={props.label}>
      {(id) => (
        <span className={s.monthYear}>
          <Dropdown
            id={id}
            className={mergeClasses(s.control, s.month)}
            button={{ className: s.dropdownButton }}
            value={selected?.text ?? ""}
            selectedOptions={selected ? [selected.value] : []}
            disabled={!props.onMonth}
            onOptionSelect={(_, data) => data.optionValue !== undefined && props.onMonth?.(data.optionValue)}
          >
            {props.months.map((c) => (
              <Option key={c.value} value={c.value}>
                {c.text}
              </Option>
            ))}
          </Dropdown>
          <SpinButton
            className={mergeClasses(s.control, s.spin, s.yearBox)}
            size="small"
            appearance="outline"
            aria-label="Year"
            min={props.min}
            max={props.max}
            step={1}
            value={n !== null && Number.isFinite(n) ? n : null}
            disabled={!props.onYear}
            onChange={(_, data) => {
              if (data.value === null || data.value === undefined) props.onYear?.(data.displayValue ?? "");
              else props.onYear?.(String(data.value));
            }}
          />
        </span>
      )}
    </Field>
  );
}

export interface Choice {
  value: string;
  text: string;
}

export function SpinField(props: {
  label: string;
  value: string;
  min?: number;
  max?: number;
  onChange?: (value: string) => void;
}) {
  const s = useStyles();
  const n = props.value.trim() === "" ? null : Number(props.value);
  return (
    <Field label={props.label}>
      {(id) => (
        <SpinButton
          id={id}
          className={mergeClasses(s.control, s.spin)}
          size="small"
          appearance="outline"
          min={props.min}
          max={props.max}
          step={1}
          value={n !== null && Number.isFinite(n) ? n : null}
          disabled={!props.onChange}
          onChange={(_, data) => {
            if (data.value === null || data.value === undefined) props.onChange?.(data.displayValue ?? "");
            else props.onChange?.(String(data.value));
          }}
        />
      )}
    </Field>
  );
}

export function ChoiceField(props: {
  label: string;
  required?: boolean;
  value: string;
  choices: Choice[];
  onChange?: (value: string) => void;
  info?: ReactNode;
  problem?: string | null;
}) {
  const s = useStyles();
  const selected = props.choices.find((c) => c.value === props.value);
  return (
    <Field label={props.label} required={props.required} info={props.info} problem={props.problem}>
      {(id) => (
        <Dropdown
          id={id}
          aria-invalid={props.problem ? true : undefined}
          className={s.control}
          button={{ className: s.dropdownButton }}
          value={selected?.text ?? ""}
          selectedOptions={selected ? [selected.value] : []}
          disabled={!props.onChange}
          onOptionSelect={(_, d) => d.optionValue !== undefined && props.onChange?.(d.optionValue)}
        >
          {props.choices.map((c) => (
            <Option key={c.value} value={c.value} text={c.text}>
              {c.text}
            </Option>
          ))}
        </Dropdown>
      )}
    </Field>
  );
}
