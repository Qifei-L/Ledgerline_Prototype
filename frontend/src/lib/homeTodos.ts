import { date, label } from "./format";

export interface HomeRow {
  id: string;
  name: string;
  detail: string;
  to: string | null;
}

export interface JobRun {
  task: string;
  end: string;
  status: string;
}

export function taskKey(task: unknown): string {
  if (typeof task === "string") return task;
  if (task && typeof task === "object") return Object.keys(task as object)[0] ?? "";
  return "";
}

export function latestRun(runs: JobRun[], tasks: string[]): JobRun | null {
  const want = new Set(tasks);
  let best: JobRun | null = null;
  for (const run of runs) {
    if (!want.has(run.task)) continue;
    if (!best || run.end > best.end) best = run;
  }
  return best;
}

export function runDetail(run: JobRun | null): string {
  if (!run) return "";
  const day = run.end.slice(0, 10);
  const shown = /^\d{4}-\d{2}-\d{2}$/.test(day) ? date(day) : run.end;
  return `${shown} ${label(run.status)}`.trim();
}

export function periodRows(input: {
  enabled: Set<string>;
  runs: JobRun[];
  lockDate: string | null;
  closedYears: number[];
}): HomeRow[] {
  const rows: HomeRow[] = [];
  if (input.enabled.has("inventory")) {
    rows.push({
      id: "inventory-cost",
      name: "Inventory Cost",
      detail: runDetail(latestRun(input.runs, ["adjust_cost", "post_inventory_cost"])),
      to: "inventory/periods",
    });
  }
  if (input.enabled.has("assets")) {
    rows.push({
      id: "depreciation",
      name: "Depreciation",
      detail: runDetail(latestRun(input.runs, ["depreciation"])),
      to: "assets/cards",
    });
  }
  rows.push({
    id: "fx",
    name: "Exchange Rate Adjustment",
    detail: runDetail(latestRun(input.runs, ["fx_valuation"])),
    to: "gl/rate-adjustments",
  });
  if (input.enabled.has("tax")) {
    rows.push({
      id: "vat",
      name: "VAT Settlement",
      detail: runDetail(latestRun(input.runs, ["vat_settlement"])),
      to: "reports/sales-tax-register",
    });
  }
  rows.push(
    {
      id: "close-year",
      name: "Close Income Statement",
      detail: input.closedYears.join(", "),
      to: "settings/gl-setup",
    },
    {
      id: "lock-date",
      name: "Lock Date",
      detail: date(input.lockDate),
      to: "settings/gl-setup",
    },
  );
  return rows;
}
