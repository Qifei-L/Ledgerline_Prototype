import { useMemo, useState } from "react";
import type { Dimension, ReportingCurrencyStatus } from "../../api/gl";
import { shiftPeriod } from "../../lib/period";
import { useRemembered } from "../../lib/useRemembered";
import type { ReportCurrency } from "../../api/reports";
import { BarChoice, type ReportToggle } from "../../templates/ReportPage";
import type { DimFilter } from "../../lib/report";

export function DimensionFilterFields(props: {
  dimensions: Dimension[];
  value: DimFilter;
  onChange: (value: DimFilter) => void;
}) {
  return (
    <>
      {props.dimensions
        .filter((d) => !d.blocked)
        .map((d) => (
          <BarChoice
            key={d.code}
            label={d.name || d.code}
            value={props.value[d.code] ?? ""}
            choices={[
              { value: "", text: "" },
              ...Object.entries(d.values).map(([code, v]) => ({ value: code, text: v.name ? `${code} ${v.name}` : code })),
            ]}
            onChange={(v) => props.onChange({ ...props.value, [d.code]: v })}
          />
        ))}
    </>
  );
}

export function reportingCurrencyToggle(
  status: ReportingCurrencyStatus | null | undefined,
  value: ReportCurrency,
  onChange: (value: ReportCurrency) => void,
): ReportToggle[] {
  const code = status?.reporting_currency;
  if (!code) return [];
  return [{ label: `Show Amounts in ${code}`, checked: value === "reporting", onChange: (v) => onChange(v ? "reporting" : "base") }];
}

export function reportCurrencyCode(status: ReportingCurrencyStatus | null | undefined, value: ReportCurrency): string | undefined {
  return value === "reporting" && status?.reporting_currency ? status.reporting_currency : undefined;
}

export function useReportOptions<T extends object>(key: string, make: () => T) {
  const defaults = useMemo(make, []);
  const [opts, setOpts, reset] = useRemembered(key, defaults);
  const [run, setRun] = useState(0);
  return { opts, setOpts, reset, run, recalculate: () => setRun((n) => n + 1) };
}

export function periodMoves<T extends { from: string | null; to: string }>(opts: T, set: (patch: Partial<T>) => void) {
  const move = (step: 1 | -1) => {
    const next = shiftPeriod(opts.from, opts.to, step);
    set({ from: next.from ?? opts.from, to: next.to } as Partial<T>);
  };
  return { previous: () => move(-1), next: () => move(1) };
}
