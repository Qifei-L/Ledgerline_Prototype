import { useEffect, useMemo, useRef, useState, type ReactNode } from "react";
import {
  Button,
  Combobox,
  Dropdown,
  Field,
  Input,
  Menu,
  MenuDivider,
  MenuGroup,
  MenuGroupHeader,
  MenuItem,
  MenuItemCheckbox,
  MenuList,
  MenuPopover,
  MenuTrigger,
  Option,
  Popover,
  PopoverSurface,
  PopoverTrigger,
  SearchBox,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import { DatePicker } from "@fluentui/react-datepicker-compat";
import { CheckmarkRegular, ChevronDownRegular, FilterRegular, MoreHorizontalRegular } from "@fluentui/react-icons";
import { date as formatDate } from "../../lib/format";
import { datePresets, dateToIso, isIsoDate, isoToDate, presetOf } from "../../lib/period";

const useStyles = makeStyles({
  bar: {
    display: "flex",
    flexWrap: "wrap",
    alignItems: "flex-end",
    columnGap: tokens.spacingHorizontalM,
    rowGap: tokens.spacingVerticalS,
    paddingTop: tokens.spacingVerticalM,
    paddingBottom: tokens.spacingVerticalM,
    borderBottom: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
  },
  spacer: { flexGrow: 1 },
  search: { width: "240px" },
  field: { width: "180px" },
  control: { minWidth: 0, width: "100%" },
  trigger: { justifyContent: "space-between", minWidth: "200px", fontWeight: tokens.fontWeightRegular },
  surface: {
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalS,
    minWidth: "260px",
  },
  presets: { display: "flex", flexDirection: "column" },
  preset: { justifyContent: "flex-start", fontWeight: tokens.fontWeightRegular },
  presetMark: { width: "16px", display: "inline-flex" },
  custom: {
    display: "flex",
    columnGap: tokens.spacingHorizontalS,
    paddingTop: tokens.spacingVerticalS,
    borderTop: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
  },
  dateInput: { width: "150px" },
  filterSurface: {
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalM,
    width: "320px",
  },
  filterFoot: { display: "flex", justifyContent: "flex-end" },
  plainButton: { fontWeight: tokens.fontWeightRegular },
});

export interface ReportDates {
  from: string | null;
  to: string;
  asOf?: boolean;
  onChange: (from: string | null, to: string) => void;
}

export interface ReportToggle {
  label: string;
  checked: boolean;
  onChange: (checked: boolean) => void;
}

export interface ReportBar {
  dates?: ReportDates;
  compare?: { value: string; choices: { value: string; text: string }[]; onChange: (value: string) => void };
  fields?: ReactNode;
  filters?: { count: number; content: ReactNode; onClear?: () => void };
  toggles?: ReportToggle[];
}

export interface ColumnChoice {
  id: string;
  label: string;
  visible: boolean;
}

const BLANK = "__blank";

export function BarChoice(props: {
  label: string;
  value: string;
  choices: { value: string; text: string }[];
  onChange: (value: string) => void;
}) {
  const s = useStyles();
  const current = props.choices.find((c) => c.value === props.value);
  return (
    <Field label={props.label} size="small" className={s.field}>
      <Dropdown
        size="small"
        className={s.control}
        value={current?.text ?? ""}
        selectedOptions={[props.value === "" ? BLANK : props.value]}
        onOptionSelect={(_, d) => d.optionValue !== undefined && props.onChange(d.optionValue === BLANK ? "" : d.optionValue)}
      >
        {props.choices.map((c) => (
          <Option key={c.value || BLANK} value={c.value === "" ? BLANK : c.value} text={c.text || " "}>
            {c.text || "(All)"}
          </Option>
        ))}
      </Dropdown>
    </Field>
  );
}

export function BarText(props: { label: string; value: string; placeholder?: string; onCommit: (value: string) => void }) {
  const s = useStyles();
  const [text, setText] = useState(props.value);
  const [seen, setSeen] = useState(props.value);
  if (seen !== props.value) {
    setSeen(props.value);
    setText(props.value);
  }
  const latest = useRef({ text, value: props.value, onCommit: props.onCommit });
  latest.current = { text, value: props.value, onCommit: props.onCommit };
  const commit = () => {
    const l = latest.current;
    if (l.text.trim() !== l.value) l.onCommit(l.text.trim());
  };
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(() => commit, []);
  return (
    <Field label={props.label} size="small" className={s.field}>
      <Input
        size="small"
        value={text}
        placeholder={props.placeholder}
        onChange={(_, d) => setText(d.value)}
        onBlur={commit}
        onKeyDown={(e) => (e.key === "Enter" || e.key === "Escape") && commit()}
      />
    </Field>
  );
}

export function BarLookup(props: {
  label: string;
  value: number | string | null;
  options: { id: number | string; code: string; name: string }[];
  onPick: (id: number | string) => void;
  onClear?: () => void;
}) {
  const s = useStyles();
  const current = props.options.find((o) => o.id === props.value);
  const shownText = (o: { code: string; name: string }) => (o.name ? `${o.code} - ${o.name}` : o.code);
  const [typed, setTyped] = useState<string | null>(null);
  const needle = (typed ?? "").trim().toLowerCase();
  const list = useMemo(
    () =>
      (needle === ""
        ? props.options
        : props.options.filter((o) => `${o.code} ${o.name}`.toLowerCase().includes(needle))
      ).slice(0, 200),
    [props.options, needle],
  );
  return (
    <Field label={props.label} size="small" className={s.field}>
      <Combobox
        size="small"
        className={s.control}
        clearable={Boolean(props.onClear)}
        value={typed ?? (current ? shownText(current) : "")}
        selectedOptions={props.value === null ? [] : [String(props.value)]}
        onChange={(e) => setTyped(e.target.value)}
        onBlur={() => setTyped(null)}
        onOptionSelect={(_, d) => {
          setTyped(null);
          if (d.optionValue === undefined) {
            props.onClear?.();
            return;
          }
          const hit = props.options.find((o) => String(o.id) === d.optionValue);
          if (hit) props.onPick(hit.id);
        }}
      >
        {list.map((o) => (
          <Option key={String(o.id)} value={String(o.id)} text={shownText(o)}>
            {shownText(o)}
          </Option>
        ))}
      </Combobox>
    </Field>
  );
}

function IsoDateField(props: { label: string; value: string; onChange: (iso: string) => void }) {
  const s = useStyles();
  return (
    <Field label={props.label} size="small">
      <DatePicker
        size="small"
        inlinePopup
        allowTextInput
        className={s.dateInput}
        placeholder="YYYY-MM-DD"
        value={isoToDate(props.value)}
        formatDate={(d) => (d ? dateToIso(d) : "")}
        parseDateFromString={(t) => (isIsoDate(t) ? isoToDate(t) : null)}
        onSelectDate={(d) => d && props.onChange(dateToIso(d))}
      />
    </Field>
  );
}

function DateRange(props: { dates: ReportDates }) {
  const s = useStyles();
  const { dates } = props;
  const asOf = Boolean(dates.asOf);
  const [open, setOpen] = useState(false);
  const presets = datePresets(asOf);
  const current = presetOf(presets, dates.from, dates.to, asOf);
  const [custom, setCustom] = useState(false);
  const showCustom = custom || current === null;
  const caption = `${asOf ? "As at" : "Date range"}: ${current?.label ?? "Custom"}`;
  const shown = asOf || !dates.from ? formatDate(dates.to) : `${formatDate(dates.from)} – ${formatDate(dates.to)}`;
  const item = (id: string, text: string, checked: boolean, onClick: () => void) => (
    <Button
      key={id}
      appearance="subtle"
      size="small"
      className={s.preset}
      role="option"
      aria-selected={checked}
      icon={<span className={s.presetMark}>{checked && <CheckmarkRegular />}</span>}
      onClick={onClick}
    >
      {text}
    </Button>
  );
  return (
    <Field label={caption} size="small">
      <Popover
        open={open}
        onOpenChange={(_, d) => {
          setOpen(d.open);
          if (d.open) setCustom(false);
        }}
        positioning="below-start"
        trapFocus
      >
        <PopoverTrigger disableButtonEnhancement>
          <Button size="small" className={s.trigger} icon={<ChevronDownRegular />} iconPosition="after">
            {shown}
          </Button>
        </PopoverTrigger>
        <PopoverSurface className={s.surface}>
          <div className={s.presets} role="listbox" aria-label="Date range">
            {presets.map((p) =>
              item(p.id, p.label, !showCustom && current?.id === p.id, () => {
                dates.onChange(asOf ? null : p.from, p.to);
                setOpen(false);
              }),
            )}
            {item("custom", "Custom", showCustom, () => setCustom(true))}
          </div>
          {showCustom && (
            <div className={s.custom}>
              {!asOf && (
                <IsoDateField label="From" value={dates.from ?? ""} onChange={(v) => dates.onChange(v, dates.to)} />
              )}
              <IsoDateField
                label={asOf ? "As at" : "To"}
                value={dates.to}
                onChange={(v) => dates.onChange(asOf ? null : dates.from, v)}
              />
            </div>
          )}
        </PopoverSurface>
      </Popover>
    </Field>
  );
}

function Filters(props: { filters: NonNullable<ReportBar["filters"]> }) {
  const s = useStyles();
  const { count, content, onClear } = props.filters;
  return (
    <Popover positioning="below-start" trapFocus>
      <PopoverTrigger disableButtonEnhancement>
        <Button size="small" className={s.plainButton} icon={<FilterRegular />} appearance={count > 0 ? "primary" : "secondary"}>
          {count > 0 ? `Filter (${count})` : "Filter"}
        </Button>
      </PopoverTrigger>
      <PopoverSurface className={s.filterSurface} aria-label="Filters">
        {content}
        {onClear && count > 0 && (
          <div className={s.filterFoot}>
            <Button size="small" appearance="subtle" onClick={onClear}>
              Clear filters
            </Button>
          </div>
        )}
      </PopoverSurface>
    </Popover>
  );
}

function More(props: {
  toggles: ReportToggle[];
  codes?: ReportToggle;
  columns: ColumnChoice[];
  onColumns: (visible: string[]) => void;
  onResetColumns?: () => void;
}) {
  const s = useStyles();
  const options = [...props.toggles, ...(props.codes ? [props.codes] : [])];
  if (options.length === 0 && props.columns.length === 0) return null;
  return (
    <Menu
      persistOnItemClick
      positioning={{ position: "below", align: "start", autoSize: "height" }}
      checkedValues={{
        options: options.filter((t) => t.checked).map((t) => t.label),
        columns: props.columns.filter((c) => c.visible).map((c) => c.id),
      }}
      onCheckedValueChange={(_, d) => {
        if (d.name === "options") {
          const on = new Set(d.checkedItems);
          for (const t of options) if (t.checked !== on.has(t.label)) t.onChange(on.has(t.label));
        } else if (d.name === "columns") props.onColumns(d.checkedItems);
      }}
    >
      <MenuTrigger disableButtonEnhancement>
        <Button size="small" className={s.plainButton} icon={<MoreHorizontalRegular />}>
          More
        </Button>
      </MenuTrigger>
      <MenuPopover>
        <MenuList>
          {options.length > 0 && (
            <MenuGroup>
              <MenuGroupHeader>Options</MenuGroupHeader>
              {options.map((t) => (
                <MenuItemCheckbox key={t.label} name="options" value={t.label}>
                  {t.label}
                </MenuItemCheckbox>
              ))}
            </MenuGroup>
          )}
          {options.length > 0 && props.columns.length > 0 && <MenuDivider />}
          {props.columns.length > 0 && (
            <MenuGroup>
              <MenuGroupHeader>Columns</MenuGroupHeader>
              {props.columns.map((c) => (
                <MenuItemCheckbox key={c.id} name="columns" value={c.id}>
                  {c.label}
                </MenuItemCheckbox>
              ))}
              {props.onResetColumns && <MenuItem onClick={props.onResetColumns}>Reset columns</MenuItem>}
            </MenuGroup>
          )}
        </MenuList>
      </MenuPopover>
    </Menu>
  );
}

export function ReportOptionsBar(props: {
  bar?: ReportBar;
  codes?: ReportToggle;
  columns: ColumnChoice[];
  onColumns: (visible: string[]) => void;
  onResetColumns?: () => void;
  search?: { value: string; onChange: (value: string) => void };
}) {
  const s = useStyles();
  const bar = props.bar ?? {};
  return (
    <div className={s.bar} role="toolbar" aria-label="Report options">
      {bar.dates && <DateRange dates={bar.dates} />}
      {bar.compare && (
        <BarChoice label="Compare" value={bar.compare.value} choices={bar.compare.choices} onChange={bar.compare.onChange} />
      )}
      {bar.fields}
      {bar.filters && <Filters filters={bar.filters} />}
      <More
        toggles={bar.toggles ?? []}
        codes={props.codes}
        columns={props.columns}
        onColumns={props.onColumns}
        onResetColumns={props.onResetColumns}
      />
      <span className={s.spacer} />
      {props.search && (
        <SearchBox
          className={s.search}
          size="small"
          placeholder="Search"
          value={props.search.value}
          onChange={(_, d) => props.search?.onChange(d.value)}
        />
      )}
    </div>
  );
}
