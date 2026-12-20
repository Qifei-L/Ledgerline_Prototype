import { useNavigate, useParams } from "react-router-dom";
import { Link } from "@fluentui/react-components";
import { glApi } from "../../api/gl";
import { inventoryApi, type ValuationLine } from "../../api/inventory";
import {
  AGING_BUCKETS,
  inventoryReportsApi,
  type AgingLine,
  type CategoryValuationLine,
  type GlReconciliation,
  type InventoryReportKind,
} from "../../api/inventoryReports";
import type { Query } from "../../api/client";
import { amountBlankZero } from "../../lib/format";
import { defaultAsOf, defaultPeriod } from "../../lib/period";
import { drillPath, type DrillTarget } from "../../lib/drill";
import { flatLine, isTotal, withTotal, type TotalRow } from "../../lib/reportView";
import { useLoad } from "../../lib/useLoad";
import { BarLookup, ReportPage, type ReportBar, type ReportColumn, type ReportView } from "../../templates/ReportPage";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FastTab } from "../../templates/parts/FastTab";
import { periodMoves, useReportOptions } from "../reports/reportOptions";

export function useNames(book: string) {
  const loaded = useLoad(() => Promise.all([inventoryApi.items(book), inventoryApi.locations(book)]), [book]);
  const [items, locations] = loaded.data ?? [[], []];
  const item = new Map(items.map((i) => [i.id, i]));
  const location = new Map(locations.map((l) => [l.id, l]));
  return { items, locations, item, location };
}

export function inventoryFiles(book: string, kind: InventoryReportKind, query: Query) {
  return {
    print: () => inventoryReportsApi.reportPdf(book, kind, query),
    excel: (view: ReportView) => inventoryReportsApi.reportXlsx(book, kind, { ...query, ...view }),
    exportData: () => inventoryReportsApi.reportData(book, kind, query),
  };
}

export function locationFilter(
  names: ReturnType<typeof useNames>,
  value: number | null,
  onChange: (v: number | null) => void,
): ReportBar["filters"] {
  return {
    count: value === null ? 0 : 1,
    content: (
      <BarLookup
        label="Location"
        options={names.locations.map((l) => ({
          id: l.id,
          code: l.code,
          name: l.name,
        }))}
        value={value}
        onPick={(v) => onChange(Number(v))}
        onClear={() => onChange(null)}
      />
    ),
    onClear: () => onChange(null),
  };
}

export function itemDrill(item: number | undefined, location?: number | null): DrillTarget | null {
  if (item === undefined) return null;
  return {
    page: "item-entries",
    filter: { item, location: location ?? undefined },
  };
}

type ValueRow = Omit<ValuationLine, "item" | "category" | "location" | "average_unit_cost">;

function valueColumns<T extends Partial<ValueRow>>(drill: (r: T) => DrillTarget | null): ReportColumn<T>[] {
  const m = (id: keyof ValueRow & string, header: string): ReportColumn<T> => ({
    id,
    header,
    format: "amount",
    value: (r) => r[id] as string | undefined,
    drill,
  });
  const q = (id: keyof ValueRow & string, header: string): ReportColumn<T> => ({
    id,
    header,
    format: "quantity",
    value: (r) => r[id] as string | undefined,
  });
  return [
    q("opening_qty", "Quantity (Start)"),
    m("opening_value", "Value (Start)"),
    q("increases_qty", "Increases Qty."),
    m("increases_value", "Increases (LCY)"),
    q("decreases_qty", "Decreases Qty."),
    m("decreases_value", "Decreases (LCY)"),
    q("ending_qty", "Quantity (End)"),
    m("ending_value", "Value (End)"),
    { ...m("expected_value", "Expected Cost"), defaultHidden: true },
    m("cost_posted_to_gl", "Cost Posted to G/L"),
  ];
}

const keyOf =
  <R,>(f: (r: TotalRow<R>) => string) =>
  (r: TotalRow<R>) =>
    r.lineKey ?? f(r);

export function InventoryValuationReportPage() {
  const { book = "" } = useParams();
  const { opts, setOpts, reset, run, recalculate } = useReportOptions("inventory-valuation", () => ({
    ...(defaultPeriod() as { from: string | null; to: string }),
    byLocation: false,
    location: null as number | null,
  }));
  const names = useNames(book);
  const query: Query = {
    from: opts.from ?? undefined,
    to: opts.to,
    by_location: String(opts.byLocation),
    location: opts.location ?? undefined,
  };
  const loaded = useLoad(
    () => inventoryReportsApi.valuation(book, query),
    [book, opts.from, opts.to, opts.byLocation, opts.location, run],
  );
  type Row = TotalRow<ValuationLine>;
  const columns: ReportColumn<Row>[] = [
    {
      id: "no",
      header: "Item No.",
      value: (r) => (r.item === undefined ? "" : names.item.get(r.item)?.code),
      drill: (r) => itemDrill(r.item, r.location),
    },
    {
      id: "desc",
      header: "Description",
      hideable: false,
      value: (r) => (isTotal(r) ? "Total" : r.item === undefined ? "" : names.item.get(r.item)?.name),
    },
    ...(opts.byLocation
      ? [
          {
            id: "loc",
            header: "Location",
            value: (r: Row) => (r.location ? names.location.get(r.location)?.code : ""),
          },
        ]
      : []),
    ...valueColumns<Row>((r) => (r.item === undefined ? null : { page: "value-entries", filter: { item: r.item } })),
  ];
  const report = loaded.data;
  return (
    <ReportPage
      caption="Report"
      title="Inventory Valuation"
      reportKey="inventory-valuation"
      onRecalculate={recalculate}
      period={periodMoves(opts, setOpts)}
      onResetOptions={reset}
      {...inventoryFiles(book, "valuation", query)}
      bar={{
        dates: {
          from: opts.from,
          to: opts.to,
          onChange: (f, t) => setOpts({ from: f, to: t }),
        },
        filters: locationFilter(names, opts.location, (v) => setOpts({ location: v })),
        toggles: [
          {
            label: "By Location",
            checked: opts.byLocation,
            onChange: (v) => setOpts({ byLocation: v }),
          },
        ],
      }}
      loading={loaded.loading && !report}
      error={loaded.error}
      table={
        report
          ? {
              label: "Inventory Valuation",
              rows: withTotal(report.rows, report.totals),
              columns,
              line: flatLine,
              rowKey: keyOf((r) => `${r.item}/${r.location ?? ""}`),
            }
          : undefined
      }
    />
  );
}

export function ValuationByCategoryReportPage() {
  const { book = "" } = useParams();
  const { opts, setOpts, reset, run, recalculate } = useReportOptions("inventory-valuation-by-category", () => ({
    ...(defaultPeriod() as { from: string | null; to: string }),
  }));
  const query: Query = { from: opts.from ?? undefined, to: opts.to };
  const loaded = useLoad(() => inventoryReportsApi.byCategory(book, query), [book, opts.from, opts.to, run]);
  type Row = TotalRow<CategoryValuationLine>;
  const columns: ReportColumn<Row>[] = [
    {
      id: "cat",
      header: "Item Category Code",
      value: (r) => r.category ?? "",
    },
    {
      id: "name",
      header: "Description",
      hideable: false,
      value: (r) => (isTotal(r) ? "Total" : r.category_name),
    },
    {
      id: "count",
      header: "Items",
      format: "quantity",
      value: (r) => r.item_count,
    },
    ...valueColumns<Row>(() => null),
  ];
  const report = loaded.data;
  return (
    <ReportPage
      caption="Report"
      title="Inventory Valuation by Category"
      reportKey="inventory-valuation-by-category"
      onRecalculate={recalculate}
      period={periodMoves(opts, setOpts)}
      onResetOptions={reset}
      {...inventoryFiles(book, "valuation-by-category", query)}
      bar={{
        dates: {
          from: opts.from,
          to: opts.to,
          onChange: (f, t) => setOpts({ from: f, to: t }),
        },
      }}
      loading={loaded.loading && !report}
      error={loaded.error}
      table={
        report
          ? {
              label: "Inventory Valuation by Category",
              rows: withTotal(report.rows, report.totals),
              columns,
              line: flatLine,
              rowKey: keyOf((r) => r.category ?? "uncategorized"),
            }
          : undefined
      }
    />
  );
}

export function InventoryAgingReportPage() {
  const { book = "" } = useParams();
  const { opts, setOpts, reset, run, recalculate } = useReportOptions("inventory-aging", () => ({
    to: defaultAsOf(),
    byLocation: false,
    location: null as number | null,
  }));
  const names = useNames(book);
  const query: Query = {
    to: opts.to,
    by_location: String(opts.byLocation),
    location: opts.location ?? undefined,
  };
  const loaded = useLoad(
    () => inventoryReportsApi.aging(book, query),
    [book, opts.to, opts.byLocation, opts.location, run],
  );
  type Row = TotalRow<AgingLine>;
  const report = loaded.data;
  const columns: ReportColumn<Row>[] = [
    {
      id: "no",
      header: "Item No.",
      value: (r) => (r.item === undefined ? "" : names.item.get(r.item)?.code),
      drill: (r) => itemDrill(r.item, r.location),
    },
    {
      id: "desc",
      header: "Description",
      hideable: false,
      value: (r) => (isTotal(r) ? "Total" : r.item === undefined ? "" : names.item.get(r.item)?.name),
    },
    ...(opts.byLocation
      ? [
          {
            id: "loc",
            header: "Location Code",
            value: (r: Row) => (r.location ? names.location.get(r.location)?.code : ""),
          },
        ]
      : []),
    ...AGING_BUCKETS.map((h, i): ReportColumn<Row> => ({
      id: `b${i}`,
      header: h,
      format: "amount",
      value: (r) => (isTotal(r) ? report?.totals.bucket_values[i] : r.buckets?.[i]?.value),
    })),
    {
      id: "qty",
      header: "Quantity",
      format: "quantity",
      value: (r) => r.total_quantity,
    },
    {
      id: "value",
      header: "Total Value",
      format: "amount",
      value: (r) => (isTotal(r) ? report?.totals.total_value : r.total_value),
      drill: (r) => (r.item === undefined ? null : { page: "value-entries", filter: { item: r.item } }),
    },
    {
      id: "age",
      header: "Average Age (Days)",
      format: "quantity",
      sum: false,
      decimals: 1,
      value: (r) => r.average_age_days,
    },
  ];
  return (
    <ReportPage
      caption="Report"
      title="Inventory Aging"
      reportKey="inventory-aging"
      onRecalculate={recalculate}
      onResetOptions={reset}
      {...inventoryFiles(book, "aging", query)}
      bar={{
        dates: {
          from: null,
          to: opts.to,
          asOf: true,
          onChange: (_, t) => setOpts({ to: t }),
        },
        filters: locationFilter(names, opts.location, (v) => setOpts({ location: v })),
        toggles: [
          {
            label: "By Location",
            checked: opts.byLocation,
            onChange: (v) => setOpts({ byLocation: v }),
          },
        ],
      }}
      loading={loaded.loading && !report}
      error={loaded.error}
      table={
        report
          ? {
              label: "Inventory Aging",
              rows: withTotal<AgingLine>(report.rows, {}),
              columns,
              line: flatLine,
              rowKey: keyOf((r) => `${r.item}/${r.location ?? ""}`),
            }
          : undefined
      }
    />
  );
}

export function InventoryGlReconciliationReportPage() {
  const { book = "" } = useParams();
  const navigate = useNavigate();
  const { opts, setOpts, reset, run, recalculate } = useReportOptions("inventory-gl-reconciliation", () => ({
    to: defaultAsOf(),
  }));
  const names = useNames(book);
  const accounts = useLoad(() => glApi.accounts(book), [book]);
  const query: Query = { to: opts.to };
  const loaded = useLoad(() => inventoryReportsApi.glReconciliation(book, { as_of: opts.to }), [book, opts.to, run]);
  const r = loaded.data;
  const accountById = new Map((accounts.data ?? []).map((a) => [a.id, a]));
  type ItemRow = GlReconciliation["items"][number];
  type AccountRow = GlReconciliation["accounts"][number];
  const itemColumns: ReportColumn<ItemRow>[] = [
    {
      id: "no",
      header: "Item No.",
      value: (x) => (x.item === null ? "" : names.item.get(x.item)?.code),
      drill: (x) => itemDrill(x.item ?? undefined),
    },
    {
      id: "desc",
      header: "Description",
      hideable: false,
      value: (x) => (x.item === null ? "Total" : names.item.get(x.item)?.name),
    },
    ...(
      [
        ["actual", "Cost Amount (Actual)"],
        ["expected", "Cost Amount (Expected)"],
        ["pending_gl", "Not Posted to G/L"],
      ] as const
    ).map(([id, header]): ReportColumn<ItemRow> => ({
      id,
      header,
      format: "amount",
      value: (x) => x[id],
      drill: (x) => (x.item === null ? null : { page: "value-entries", filter: { item: x.item } }),
    })),
  ];
  const accountColumns: Column<AccountRow>[] = [
    {
      id: "no",
      header: "G/L Account No.",
      width: 120,
      render: (x) => accountById.get(x.account)?.code ?? "",
    },
    {
      id: "name",
      header: "Name",
      width: 240,
      render: (x) => accountById.get(x.account)?.name ?? "",
    },
    {
      id: "bal",
      header: "Balance",
      width: 130,
      align: "end",
      render: (x) => (
        <Link
          onClick={() =>
            navigate(
              drillPath(book, "gl-entries", {
                account_ids: [x.account],
                to: opts.to,
              }),
            )
          }
        >
          {amountBlankZero(x.balance) || "0.00"}
        </Link>
      ),
    },
  ];
  return (
    <ReportPage
      caption="Report"
      title="Inventory to G/L Reconcile"
      reportKey="inventory-gl-reconciliation"
      onRecalculate={recalculate}
      onResetOptions={reset}
      {...inventoryFiles(book, "gl-reconciliation", query)}
      bar={{
        dates: {
          from: null,
          to: opts.to,
          asOf: true,
          onChange: (_, t) => setOpts({ to: t }),
        },
      }}
      heading={{
        facts: r
          ? [
              {
                label: "G/L Balance",
                value: amountBlankZero(r.gl_balance) || "0.00",
              },
              {
                label: "Inventory Value",
                value: amountBlankZero(r.inventory_value) || "0.00",
              },
              {
                label: "Difference",
                value: amountBlankZero(r.difference) || "0.00",
              },
            ]
          : undefined,
      }}
      loading={loaded.loading && !r}
      error={loaded.error}
      table={
        r
          ? {
              label: "Items",
              rows: r.items,
              columns: itemColumns,
              line: (x) => ({
                kind: x.item === null ? "total" : "detail",
                level: 0,
              }),
              rowKey: (x) => String(x.item ?? "total"),
            }
          : undefined
      }
      footer={
        <>
          <FastTab title="G/L Accounts">
            <DataTable
              label="G/L Accounts"
              rows={r?.accounts ?? []}
              columns={accountColumns}
              rowKey={(x) => String(x.account)}
            />
          </FastTab>
        </>
      }
    />
  );
}
