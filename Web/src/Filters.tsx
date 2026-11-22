// The filter bar of a described page. Values are one flat map: each filter's key; a period also sets `from` / `to`
// (what the data sources read), its own key holds the preset's name.
import { useEffect, useState } from "react";
import { lookupOptions } from "./api";
import { PERIODS, periodRange, workDate, type Filter } from "./desc";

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

/** A lookup filter shows "value label" (a batch: 「收款 2 行未过账」, as on the desktop); `version` re-reads the options. */
function LookupFilter({ f, value, set, version }: { f: Filter; value: string; set: (v: string) => void; version?: unknown }) {
  const [opts, setOpts] = useState<[string, string][]>([]);
  useEffect(() => {
    if (f.lookup) lookupOptions(f.lookup.source, {}, f.lookup.value, f.lookup.label).then(setOpts, () => setOpts([]));
  }, [f, version]);
  const known = opts.some(([v]) => v === value);
  return (
    <select value={value} onChange={(e) => set(e.target.value)} style={{ width: f.width }}>
      <option value="">{f.placeholder ?? "全部"}</option>
      {value && !known && <option value={value}>{value}</option>}
      {opts.map(([v, l]) => (
        <option key={v} value={v}>{l && l !== v ? `${v} ${l}` : v}</option>
      ))}
    </select>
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
    <input type="search" value={t} placeholder={f.placeholder} style={{ width: f.width ?? (live ? 220 : 140) }}
      onChange={(e) => { setT(e.target.value); if (live) set(e.target.value); }}
      onKeyDown={(e) => { if (e.key === "Enter") set(t); }} />
  );
}

export function Filters({ filters, values, onChange, version }: { filters: Filter[]; values: Values; onChange: (v: Values) => void; version?: unknown }) {
  const set = (k: string, v: string) => onChange({ ...values, [k]: v });
  return (
    <div className="filters">
      {filters.map((f) => (
        <label key={f.key} title={f.hint}>
          <span>{f.title}</span>
          {f.kind === "lookup" && <LookupFilter f={f} value={values[f.key] ?? ""} set={(v) => set(f.key, v)} version={version} />}
          {f.kind === "choice" && (
            <select value={values[f.key] ?? ""} onChange={(e) => set(f.key, e.target.value)} style={{ width: f.width }}>
              {f.options?.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
            </select>
          )}
          {f.kind === "date" && <input type="date" value={values[f.key] ?? ""} onChange={(e) => set(f.key, e.target.value)} />}
          {f.kind === "text" && <TextFilter f={f} value={values[f.key] ?? ""} set={(v) => set(f.key, v)} />}
          {f.kind === "search" && <TextFilter f={f} value={values[f.key] ?? ""} set={(v) => set(f.key, v)} live />}
          {f.kind === "period" && (
            <div className="range">
              <select value={values[f.key] ?? "全部"}
                onChange={(e) => {
                  const name = e.target.value;
                  const [from, to] = name === "自定义" ? [values.from ?? "", values.to ?? ""] : periodRange(name);
                  onChange({ ...values, [f.key]: name, from, to });
                }}>
                {[...PERIODS, "自定义"].map((n) => <option key={n}>{n}</option>)}
              </select>
              {values[f.key] === "自定义" && (
                <>
                  <input type="date" value={values.from ?? ""} onChange={(e) => set("from", e.target.value)} />
                  <span className="dash">至</span>
                  <input type="date" value={values.to ?? ""} onChange={(e) => set("to", e.target.value)} />
                </>
              )}
            </div>
          )}
        </label>
      ))}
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
