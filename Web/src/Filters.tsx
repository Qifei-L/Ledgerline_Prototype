// The filter bar of a described page. Values are one flat map: each filter's key; a period also sets `from` / `to`
// (what the data sources read), its own key holds the preset's name.
import { useEffect, useState } from "react";
import { Field, Input, makeStyles, Text, tokens, Tooltip } from "@fluentui/react-components";
import { SearchRegular } from "@fluentui/react-icons";
import { lookupOptions } from "./api";
import { PERIODS, periodRange, workDate, type Filter } from "./desc";
import { Picker, type PickerOption } from "./picker/index";

export type Values = Record<string, string>;

export function initialValues(filters: Filter[] = []): Values {
  const v: Values = {};
  for (const f of filters) {
    if (f.kind === "period") {
      const name = PERIODS.includes(f.default ?? "") ? f.default! : "本年";
      v[f.key] = name;
      [v.from, v.to] = periodRange(name);
    } else if (f.kind === "choice") {
      const d = f.default ?? "";
      v[f.key] = f.options?.some((o) => o.value === d) ? d : f.options?.[0]?.value ?? "";
    } else v[f.key] = f.default === "workdate" ? workDate() : f.default ?? "";
  }
  return v;
}

const useStyles = makeStyles({
  bar: { display: "flex", flexWrap: "wrap", gap: `${tokens.spacingVerticalXS} ${tokens.spacingHorizontalM}`, alignItems: "flex-end" },
  range: { display: "flex", gap: tokens.spacingHorizontalXS, alignItems: "center" },
  label: { color: tokens.colorNeutralForeground3, fontSize: tokens.fontSizeBase200 },
  date: { width: "128px" },
});

/** A drop-down of (value, text) pairs; a blank value is the Picker's "nothing" (全部). */
function Pick({ value, opts, set, width }: { value: string; opts: [string, string][]; set: (v: string) => void; width?: number }) {
  const none = opts.find(([v]) => v === "")?.[1];
  const options = opts.filter(([v]) => v !== "").map(([v, label]) => ({ value: v, label }));
  return <Picker value={value} onChange={set} width={Math.max(width ?? 100, 90)} options={options} none={none} />;
}

/** A lookup filter shows "value label" (a batch: 「收款 2 行未过账」, as on the desktop); `version` re-reads the options. */
function LookupFilter({ f, value, set, version }: { f: Filter; value: string; set: (v: string) => void; version?: unknown }) {
  const [opts, setOpts] = useState<[string, string][]>([]);
  useEffect(() => {
    if (f.lookup) lookupOptions(f.lookup.source, {}, f.lookup.value, f.lookup.label).then(setOpts, () => setOpts([]));
  }, [f, version]);
  const known = opts.some(([v]) => v === value);
  // A grid's scope (`rowField`) shows names (the code on a grey line) and has no blank choice; a batch (`labelAside`)
  // shows its name, its line count on a grey line; others show the code in grey before the name.
  const list: PickerOption[] = opts.map(([v, l]) =>
    f.rowField ? { value: v, label: l || v, detail: l && l !== v ? v : undefined }
      : f.labelAside ? { value: v, label: v, detail: l || undefined }
      : { value: v, label: l || v, code: l && l !== v ? v : undefined });
  if (value && !known) list.unshift({ value, label: value });
  const pick = <Picker value={value} onChange={set} options={list} width={f.width ?? 100}
    none={f.rowField || f.labelAside ? undefined : f.placeholder ?? "全部"} />;
  if (!f.labelAside) return pick;
  const aside = opts.find(([v]) => v === value)?.[1] ?? "";
  return (
    <span style={{ display: "inline-flex", alignItems: "center", gap: 8 }}>
      {pick}
      {aside && <span style={{ color: "var(--colorNeutralForeground3)", fontSize: "var(--fontSizeBase200)", whiteSpace: "nowrap" }}>{aside}</span>}
    </span>
  );
}

/** A text box that applies when typing pauses (a server filter), or at once (`live`, the client-side search). */
function TextFilter({ f, value, set, live }: { f: Filter; value: string; set: (v: string) => void; live?: boolean }) {
  const [t, setT] = useState(value);
  useEffect(() => setT(value), [value]);
  useEffect(() => {
    if (live || t === value) return;
    const h = setTimeout(() => set(t), 400);
    return () => clearTimeout(h);
  }, [t]);
  return (
    <Input size="small" type="search" value={t} placeholder={f.placeholder} style={{ width: f.width ?? (live ? 220 : 140) }}
      contentBefore={live ? <SearchRegular /> : undefined}
      onChange={(_, d) => { setT(d.value); if (live) set(d.value); }}
      onKeyDown={(e) => { if (e.key === "Enter") set(t); }} />
  );
}

const DateBox = ({ value, set, cls }: { value: string; set: (v: string) => void; cls: string }) => (
  <Input size="small" type="date" className={cls} value={value} onChange={(_, d) => set(d.value)} />
);

export function Filters({ filters, values, onChange, version }: { filters: Filter[]; values: Values; onChange: (v: Values) => void; version?: unknown }) {
  const s = useStyles();
  const set = (k: string, v: string) => onChange({ ...values, [k]: v });
  return (
    <div className={s.bar}>
      {filters.map((f) => {
        const field = (
          <Field key={f.key} size="small" label={{ children: f.title, className: s.label }}>
            {f.kind === "lookup" ? <LookupFilter f={f} value={values[f.key] ?? ""} set={(v) => set(f.key, v)} version={version} />
              : f.kind === "choice" ? <Pick value={values[f.key] ?? ""} opts={(f.options ?? []).map((o) => [o.value, o.label])} set={(v) => set(f.key, v)} width={f.width} />
              : f.kind === "date" ? <DateBox cls={s.date} value={values[f.key] ?? ""} set={(v) => set(f.key, v)} />
              : f.kind === "text" ? <TextFilter f={f} value={values[f.key] ?? ""} set={(v) => set(f.key, v)} />
              : f.kind === "search" ? <TextFilter f={f} value={values[f.key] ?? ""} set={(v) => set(f.key, v)} live />
              : f.kind === "period" ? (
                <div className={s.range}>
                  <Pick value={values[f.key] ?? "全部"} width={90} opts={[...PERIODS, "自定义"].map((n) => [n, n])}
                    set={(name) => {
                      const [from, to] = name === "自定义" ? [values.from ?? "", values.to ?? ""] : periodRange(name);
                      onChange({ ...values, [f.key]: name, from, to });
                    }} />
                  {values[f.key] === "自定义" && (
                    <>
                      <DateBox cls={s.date} value={values.from ?? ""} set={(v) => set("from", v)} />
                      <Text>至</Text>
                      <DateBox cls={s.date} value={values.to ?? ""} set={(v) => set("to", v)} />
                    </>
                  )}
                </div>
              ) : <span />}
          </Field>
        );
        return f.hint ? <Tooltip key={f.key} content={f.hint} relationship="description" positioning="above-start">{field}</Tooltip> : field;
      })}
    </div>
  );
}

/** The query a list sends: every filter but the client-side search, a period as from / to. */
export function filterQuery(filters: Filter[] = [], values: Values, clientSearch: boolean): Values {
  const q: Values = {};
  for (const f of filters) {
    if (f.kind === "period") {
      q.from = values.from ?? "";
      q.to = values.to ?? "";
    } else if (!(f.kind === "search" && clientSearch)) q[f.key] = (values[f.key] ?? "").trim();
  }
  return q;
}
