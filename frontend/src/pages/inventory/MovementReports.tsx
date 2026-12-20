import { useParams, useSearchParams } from "react-router-dom";
import {
  inventoryReportsApi,
  type AvailabilityLine,
  type MovementReport,
  type SalesMarginLine,
  type StockByLocationReport,
  type StockCard,
  type TurnoverReport,
} from "../../api/inventoryReports";
import type { Query } from "../../api/client";
import { amountBlankZero, label } from "../../lib/format";
import { defaultAsOf, defaultPeriod } from "../../lib/period";
import { flatLine, isTotal, withTotal, type TotalRow } from "../../lib/reportView";
import { useLoad } from "../../lib/useLoad";
import { BarLookup, BarText, ReportPage, type ReportColumn } from "../../templates/ReportPage";
import { periodMoves, useReportOptions } from "../reports/reportOptions";
import { locationFilter, inventoryFiles, itemDrill, useNames } from "./ValuationReports";

const keyOf = <R,>(f: (r: TotalRow<R>) => string) => (r: TotalRow<R>) => r.lineKey ?? f(r);

export function StockCardReportPage() {
  const { book = "" } = useParams();
  const names = useNames(book);
  const { opts, setOpts, reset, run, recalculate } = useReportOptions("inventory-stock-card", () => ({
    ...(defaultPeriod() as { from: string | null; to: string }),
    item: null as number | null,
    location: null as number | null,
  }));
  const chosen = opts.item ?? names.items[0]?.id ?? null;
  const query: Query = {
    item: chosen ?? undefined,
    location: opts.location ?? undefined,
    from: opts.from ?? undefined,
    to: opts.to,
  };
  const loaded = useLoad(
    () =>
      chosen === null
        ? Promise.resolve(null)
        : inventoryReportsApi.stockCard(book, {
            item: chosen,
            location: opts.location ?? undefined,
            from: opts.from ?? undefined,
            to: opts.to,
          }),
    [book, chosen, opts.location, opts.from, opts.to, run],
  );
  const card = loaded.data;
  type Line = StockCard["lines"][number];
  type Row = TotalRow<Line>;
  const rows: Row[] = card
    ? [
        { lineKey: "opening", memo: "Opening Balance", balance_qty: card.opening_qty, balance_value: card.opening_value },
        ...withTotal<Line>(card.lines, {
          qty_in: card.total_qty_in,
          qty_out: card.total_qty_out,
          cost: card.total_cost,
          balance_qty: card.closing_qty,
          balance_value: card.closing_value,
        }),
      ]
    : [];
  const columns: ReportColumn<Row>[] = [
    { id: "date", header: "Posting Date", format: "date", value: (l) => l.posting_date },
    { id: "type", header: "Entry Type", value: (l) => (l.kind ? label(l.kind) : "") },
    {
      id: "doc",
      header: "Document No.",
      value: (l) => l.document_no,
      drill: (l) => (l.document_no ? { page: "value-entries", filter: { document_no: l.document_no } } : null),
    },
    { id: "loc", header: "Location", value: (l) => (l.location ? names.location.get(l.location)?.code : "") },
    { id: "desc", header: "Description", hideable: false, value: (l) => (isTotal(l) ? "Total" : l.memo) },
    { id: "in", header: "Quantity In", format: "quantity", value: (l) => l.qty_in },
    { id: "out", header: "Quantity Out", format: "quantity", value: (l) => l.qty_out },
    { id: "cost", header: "Cost Amount", format: "amount", value: (l) => l.cost },
    { id: "bq", header: "Balance Quantity", format: "quantity", sum: false, value: (l) => l.balance_qty },
    { id: "bv", header: "Balance Value", format: "amount", value: (l) => l.balance_value },
    { id: "entry", header: "Entry No.", value: (l) => l.item_entry },
  ];
  return (
    <ReportPage
      caption="Report"
      title="Stock Card"
      reportKey="inventory-stock-card"
      onRecalculate={recalculate}
      period={periodMoves(opts, setOpts)}
      onResetOptions={reset}
      {...inventoryFiles(book, "stock-card", query)}
      bar={{
        dates: { from: opts.from, to: opts.to, onChange: (f, t) => setOpts({ from: f, to: t }) },
        fields: (
          <BarLookup
            label="Item"
            options={names.items.map((i) => ({ id: i.id, code: i.code, name: i.name }))}
            value={chosen}
            onPick={(v) => setOpts({ item: Number(v) })}
          />
        ),
        filters: locationFilter(names, opts.location, (v) => setOpts({ location: v })),
      }}
      heading={{
        facts: card
          ? [
              { label: "Opening Quantity", value: card.opening_qty },
              { label: "Opening Value", value: amountBlankZero(card.opening_value) || "0.00" },
              { label: "Closing Quantity", value: card.closing_qty },
              { label: "Closing Value", value: amountBlankZero(card.closing_value) || "0.00" },
            ]
          : undefined,
      }}
      loading={loaded.loading && !card}
      error={loaded.error}
      table={
        card
          ? {
              label: "Stock Card",
              rows,
              columns,
              line: flatLine,
              rowKey: keyOf((l) => `${l.item_entry}/${l.cost_only}/${l.posting_date}`),
            }
          : undefined
      }
    />
  );
}

export function MovementReportPage() {
  const { book = "" } = useParams();
  const names = useNames(book);
  const { opts, setOpts, reset, run, recalculate } = useReportOptions("inventory-movement", () => ({
    ...(defaultPeriod() as { from: string | null; to: string }),
    location: null as number | null,
    includeZero: false,
  }));
  const query: Query = {
    from: opts.from ?? undefined,
    to: opts.to,
    location: opts.location ?? undefined,
    include_zero: String(opts.includeZero),
  };
  const loaded = useLoad(
    () =>
      inventoryReportsApi.movement(book, {
        from: opts.from ?? undefined,
        to: opts.to,
        location_id: opts.location ?? undefined,
        include_zero: opts.includeZero ? "true" : "false",
      }),
    [book, opts.from, opts.to, opts.location, opts.includeZero, run],
  );
  const r = loaded.data;
  type Row = TotalRow<MovementReport["rows"][number]>;
  const pair = (id: string, header: string, q: keyof Row & string, c: keyof Row & string): ReportColumn<Row>[] => [
    { id: `${id}q`, header: `${header} Qty.`, format: "quantity", value: (x) => x[q] as string | undefined },
    {
      id: `${id}c`,
      header: `${header} (LCY)`,
      format: "amount",
      value: (x) => x[c] as string | undefined,
      drill: (x) => (x.item_id === undefined ? null : { page: "value-entries", filter: { item: x.item_id } }),
    },
  ];
  const columns: ReportColumn<Row>[] = [
    { id: "no", header: "Item No.", value: (x) => x.item_code, drill: (x) => itemDrill(x.item_id, x.location_id) },
    { id: "desc", header: "Description", hideable: false, value: (x) => (isTotal(x) ? "Total" : x.item_name) },
    { id: "loc", header: "Location", value: (x) => x.location_code },
    { id: "uom", header: "Unit of Measure", value: (x) => x.uom },
    ...pair("o", "Opening", "opening_qty", "opening_cost"),
    ...pair("i", "Inbound", "inbound_qty", "inbound_cost"),
    ...pair("u", "Outbound", "outbound_qty", "outbound_cost"),
    ...pair("a", "Adjustment", "adjustment_qty", "adjustment_cost"),
    ...pair("c", "Closing", "closing_qty", "closing_cost"),
  ];
  return (
    <ReportPage
      caption="Report"
      title="Inventory Movement"
      reportKey="inventory-movement"
      onRecalculate={recalculate}
      period={periodMoves(opts, setOpts)}
      onResetOptions={reset}
      {...inventoryFiles(book, "movement", query)}
      bar={{
        dates: { from: opts.from, to: opts.to, onChange: (f, t) => setOpts({ from: f, to: t }) },
        filters: locationFilter(names, opts.location, (v) => setOpts({ location: v })),
        toggles: [
          { label: "Include Items without Movement", checked: opts.includeZero, onChange: (v) => setOpts({ includeZero: v }) },
        ],
      }}
      loading={loaded.loading && !r}
      error={loaded.error}
      table={
        r
          ? {
              label: "Inventory Movement",
              rows: withTotal(r.rows, r.totals),
              columns,
              line: flatLine,
              rowKey: keyOf((x) => `${x.item_id}/${x.location_id}`),
            }
          : undefined
      }
    />
  );
}

export function TurnoverReportPage() {
  const { book = "" } = useParams();
  const names = useNames(book);
  const { opts, setOpts, reset, run, recalculate } = useReportOptions("inventory-turnover", () => ({
    ...(defaultPeriod() as { from: string | null; to: string }),
    location: null as number | null,
    slowDays: "90",
  }));
  const slow = /^\d+$/.test(opts.slowDays.trim()) ? Number(opts.slowDays.trim()) : undefined;
  const query: Query = { from: opts.from ?? undefined, to: opts.to, location: opts.location ?? undefined, slow_days: slow };
  const loaded = useLoad(
    () =>
      inventoryReportsApi.turnover(book, {
        from: opts.from ?? undefined,
        to: opts.to,
        location_id: opts.location ?? undefined,
        slow_days: slow,
      }),
    [book, opts.from, opts.to, opts.location, slow, run],
  );
  const r = loaded.data;
  type Row = TotalRow<TurnoverReport["rows"][number]>;
  const m = (id: keyof Row & string, header: string): ReportColumn<Row> => ({
    id,
    header,
    format: "amount",
    value: (x) => x[id] as string | undefined,
  });
  const columns: ReportColumn<Row>[] = [
    { id: "no", header: "Item No.", value: (x) => x.item_code, drill: (x) => itemDrill(x.item_id) },
    { id: "desc", header: "Description", hideable: false, value: (x) => (isTotal(x) ? "Total" : x.item_name) },
    m("opening_value", "Opening Value"),
    { id: "closing_qty", header: "Closing Quantity", format: "quantity", value: (x) => x.closing_qty },
    m("closing_value", "Closing Value"),
    m("average_value", "Average Value"),
    {
      ...m("cogs_out", "COGS (LCY)"),
      drill: (x) => (x.item_id === undefined ? null : { page: "value-entries", filter: { item: x.item_id } }),
    },
    { id: "ratio", header: "Turnover Ratio", format: "quantity", sum: false, decimals: 2, value: (x) => x.turnover_ratio },
    {
      id: "dio",
      header: "Days Inventory Outstanding",
      format: "quantity",
      sum: false,
      decimals: 1,
      value: (x) => x.days_inventory_outstanding,
    },
    { id: "last", header: "Last Outbound Date", format: "date", value: (x) => x.last_outbound_date },
    { id: "since", header: "Days Since Last Outbound", format: "quantity", sum: false, value: (x) => x.days_since_last_outbound },
    {
      id: "slow",
      header: "Slow Moving",
      value: (x) => (x.is_slow_moving === undefined ? "" : x.is_slow_moving ? "Yes" : "No"),
    },
  ];
  return (
    <ReportPage
      caption="Report"
      title="Inventory Turnover"
      reportKey="inventory-turnover"
      onRecalculate={recalculate}
      period={periodMoves(opts, setOpts)}
      onResetOptions={reset}
      {...inventoryFiles(book, "turnover", query)}
      bar={{
        dates: { from: opts.from, to: opts.to, onChange: (f, t) => setOpts({ from: f, to: t }) },
        fields: <BarText label="Slow Moving After (Days)" value={opts.slowDays} onCommit={(v) => setOpts({ slowDays: v })} />,
        filters: locationFilter(names, opts.location, (v) => setOpts({ location: v })),
      }}
      heading={{
        facts: r
          ? [
              { label: "Slow Moving Value", value: amountBlankZero(r.slow_moving_value) || "0.00" },
              { label: "Slow Moving Items", value: String(r.slow_moving_count) },
            ]
          : undefined,
      }}
      loading={loaded.loading && !r}
      error={loaded.error}
      table={
        r
          ? {
              label: "Inventory Turnover",
              rows: withTotal(r.rows, r.totals),
              columns,
              line: flatLine,
              rowKey: keyOf((x) => String(x.item_id)),
            }
          : undefined
      }
    />
  );
}

export function SalesMarginReportPage() {
  const { book = "" } = useParams();
  const names = useNames(book);
  const { opts, setOpts, reset, run, recalculate } = useReportOptions("inventory-sales-margin", () => ({
    ...(defaultPeriod() as { from: string | null; to: string }),
  }));
  const query: Query = { from: opts.from ?? undefined, to: opts.to };
  const loaded = useLoad(
    () => inventoryReportsApi.salesMargin(book, { from: opts.from ?? undefined, to: opts.to }),
    [book, opts.from, opts.to, run],
  );
  const columns: ReportColumn<SalesMarginLine>[] = [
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
    { id: "qty", header: "Quantity Sold", format: "quantity", value: (x) => x.quantity_sold },
    { id: "rev", header: "Sales (LCY)", format: "amount", value: (x) => x.revenue },
    {
      id: "cogs",
      header: "COGS (LCY)",
      format: "amount",
      value: (x) => x.cost_of_sales,
      drill: (x) => (x.item === null ? null : { page: "value-entries", filter: { item: x.item } }),
    },
    { id: "profit", header: "Profit (LCY)", format: "amount", value: (x) => x.margin },
    { id: "pct", header: "Profit %", format: "quantity", sum: false, decimals: 2, value: (x) => x.margin_pct },
  ];
  return (
    <ReportPage
      caption="Report"
      title="Item Sales Margin"
      reportKey="inventory-sales-margin"
      onRecalculate={recalculate}
      period={periodMoves(opts, setOpts)}
      onResetOptions={reset}
      {...inventoryFiles(book, "sales-margin", query)}
      bar={{ dates: { from: opts.from, to: opts.to, onChange: (f, t) => setOpts({ from: f, to: t }) } }}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
      table={
        loaded.data
          ? {
              label: "Item Sales Margin",
              rows: loaded.data,
              columns,
              line: (x) => ({ kind: x.item === null ? "total" : "detail", level: 0 }),
              rowKey: (x) => String(x.item ?? "total"),
            }
          : undefined
      }
    />
  );
}

export function StockByLocationReportPage() {
  const { book = "" } = useParams();
  const [params] = useSearchParams();
  const { opts, setOpts, reset, run, recalculate } = useReportOptions("inventory-stock-by-location", () => ({
    to: defaultAsOf(),
    onlyNegative: params.get("only_negative") === "1",
    columnName: false,
  }));
  const query: Query = { to: opts.to, only_negative: String(opts.onlyNegative) };
  const loaded = useLoad(
    () => inventoryReportsApi.stockByLocation(book, { as_of: opts.to, only_negative: opts.onlyNegative ? "true" : "false" }),
    [book, opts.to, opts.onlyNegative, run],
  );
  const r = loaded.data;
  type Row = TotalRow<StockByLocationReport["rows"][number]>;
  const columns: ReportColumn<Row>[] = [
    { id: "no", header: "Item No.", value: (x) => x.item_code, drill: (x) => itemDrill(x.item_id) },
    { id: "desc", header: "Description", hideable: false, value: (x) => (isTotal(x) ? "Total" : x.item_name) },
    { id: "uom", header: "Unit of Measure", value: (x) => x.uom },
    ...(r?.locations ?? []).map(
      (l): ReportColumn<Row> => ({
        id: `l${l.location_id}`,
        header: opts.columnName ? l.name : l.code,
        format: "quantity",
        value: (x) => x.by_location?.find((b) => b.location_id === l.location_id)?.qty,
        drill: (x) => itemDrill(x.item_id, l.location_id),
      }),
    ),
    { id: "tq", header: "Total Quantity", format: "quantity", value: (x) => x.total_qty, drill: (x) => itemDrill(x.item_id) },
    { id: "tc", header: "Total Cost (LCY)", format: "amount", value: (x) => x.total_cost },
  ];
  return (
    <ReportPage
      caption="Report"
      title="Items by Location"
      reportKey="inventory-stock-by-location"
      onRecalculate={recalculate}
      onResetOptions={reset}
      {...inventoryFiles(book, "stock-by-location", query)}
      bar={{
        dates: { from: null, to: opts.to, asOf: true, onChange: (_, t) => setOpts({ to: t }) },
        toggles: [
          { label: "Only Negative Inventory", checked: opts.onlyNegative, onChange: (v) => setOpts({ onlyNegative: v }) },
          { label: "Show Column Name", checked: opts.columnName, onChange: (v) => setOpts({ columnName: v }) },
        ],
      }}
      heading={{ facts: r ? [{ label: "Negative Lines", value: String(r.negative_count) }] : undefined }}
      loading={loaded.loading && !r}
      error={loaded.error}
      table={
        r
          ? {
              label: "Items by Location",
              rows: withTotal(r.rows, { total_qty: r.grand_total_qty, total_cost: r.grand_total_cost }),
              columns,
              line: flatLine,
              rowKey: keyOf((x) => String(x.item_id)),
            }
          : undefined
      }
    />
  );
}

export function AvailabilityReportPage() {
  const { book = "" } = useParams();
  const names = useNames(book);
  const [params] = useSearchParams();
  const onlyItem = params.get("item") ? Number(params.get("item")) : undefined;
  const { opts, setOpts, reset, run, recalculate } = useReportOptions("inventory-availability", () => ({
    to: defaultAsOf(),
    within: "30",
    location: params.get("location") ? Number(params.get("location")) : (null as number | null),
  }));
  const days = /^\d+$/.test(opts.within.trim()) ? Number(opts.within.trim()) : undefined;
  const query: Query = { to: opts.to, within_days: days, location: opts.location ?? undefined, item: onlyItem };
  const loaded = useLoad(
    () =>
      inventoryReportsApi.availability(book, { as_of: opts.to, within_days: days, location: opts.location ?? undefined }),
    [book, opts.to, days, opts.location, run],
  );
  const columns: ReportColumn<AvailabilityLine>[] = [
    { id: "no", header: "Item No.", value: (x) => names.item.get(x.item)?.code },
    { id: "desc", header: "Description", hideable: false, value: (x) => names.item.get(x.item)?.name },
    { id: "loc", header: "Location", value: (x) => names.location.get(x.location)?.code },
    {
      id: "hand",
      header: "Inventory",
      format: "quantity",
      value: (x) => x.on_hand_qty,
      drill: (x) => itemDrill(x.item, x.location),
    },
    { id: "transit", header: "Qty. in Transit", format: "quantity", value: (x) => x.in_transit_qty },
    { id: "bins", header: "Bin Contents", value: (x) => x.bins.map((b) => `${b.bin}: ${b.quantity}`).join(", ") },
    {
      id: "lots",
      header: "Expiring Lots",
      value: (x) => x.expiring_lots.map((l) => `${l.lot_no} ${l.expiration_date} (${l.remaining_qty})`).join(", "),
    },
  ];
  return (
    <ReportPage
      caption="Report"
      title="Item Availability by Location"
      reportKey="inventory-availability"
      onRecalculate={recalculate}
      onResetOptions={reset}
      {...inventoryFiles(book, "availability", query)}
      bar={{
        dates: { from: null, to: opts.to, asOf: true, onChange: (_, t) => setOpts({ to: t }) },
        fields: <BarText label="Lots Expiring Within (Days)" value={opts.within} onCommit={(v) => setOpts({ within: v })} />,
        filters: locationFilter(names, opts.location, (v) => setOpts({ location: v })),
      }}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
      table={
        loaded.data
          ? {
              label: "Item Availability by Location",
              rows: loaded.data.filter((x) => onlyItem === undefined || x.item === onlyItem),
              columns,
              line: () => ({ kind: "detail", level: 0 }),
              rowKey: (x) => `${x.item}/${x.location}`,
            }
          : undefined
      }
    />
  );
}
