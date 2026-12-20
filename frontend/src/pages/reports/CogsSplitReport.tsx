import { useNavigate, useParams } from "react-router-dom";
import { makeStyles, tokens } from "@fluentui/react-components";
import { DocumentSearchRegular, TableRegular } from "@fluentui/react-icons";
import { arApApi } from "../../api/arAp";
import { inventoryApi } from "../../api/inventory";
import {
  reportsApi,
  type CogsGlAccountReconciliation,
  type CogsSplitGroupBy,
  type CogsSplitQuery,
  type CogsSplitRow,
} from "../../api/reports";
import { drillPath, type DrillTarget } from "../../lib/drill";
import { amount, label } from "../../lib/format";
import { defaultPeriod, monthOf } from "../../lib/period";
import { isTotal, withTotal, type TotalRow } from "../../lib/reportView";
import { useLoad } from "../../lib/useLoad";
import { BarChoice, BarLookup, BarText, ReportPage, type ReportColumn } from "../../templates/ReportPage";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FastTab } from "../../templates/parts/FastTab";
import { periodMoves, useReportOptions } from "./reportOptions";

type Line = TotalRow<CogsSplitRow>;

const UNIT_COST_DECIMALS = 5;

interface ReconRow extends CogsGlAccountReconciliation {
  total?: boolean;
}

const useStyles = makeStyles({
  diffDanger: {
    color: tokens.colorPaletteRedForeground1,
    fontWeight: tokens.fontWeightSemibold,
  },
});

const GROUP_CHOICES: { value: CogsSplitGroupBy; text: string }[] = [
  { value: "detail", text: "Detail Ledger" },
  { value: "item", text: "Item" },
  { value: "customer", text: "Customer" },
  { value: "location", text: "Location" },
  { value: "category", text: "Item Category" },
  { value: "month", text: "Month" },
];

const KEY_COLUMNS: Record<CogsSplitGroupBy, string[]> = {
  detail: ["date", "doc", "cust", "item", "loc"],
  item: ["item_no", "item", "cat"],
  customer: ["cust_no", "cust"],
  location: ["loc"],
  category: ["cat"],
  month: ["month"],
};

function isNonZero(v: string | null | undefined): boolean {
  return Boolean(v && /[1-9]/.test(v));
}

function monthBounds(ym: string): { from: string; to: string } | null {
  return /^\d{4}-\d{2}$/.test(ym) ? monthOf(`${ym}-01`) : null;
}

export function CogsSplitReportPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const { opts, setOpts, reset, run, recalculate } = useReportOptions("cogs-split", () => ({
    ...defaultPeriod(),
    groupBy: "detail" as CogsSplitGroupBy,
    customer: null as number | null,
    item: null as number | null,
    location: null as number | null,
    category: "",
    includeExpected: false,
  }));

  const refs = useLoad(
    () =>
      Promise.all([
        arApApi.parties(book, "customer").catch(() => []),
        inventoryApi.items(book).catch(() => []),
        inventoryApi.locations(book).catch(() => []),
      ]),
    [book],
  );
  const [customers, items, locations] = refs.data ?? [[], [], []];

  const query: CogsSplitQuery = {
    from: opts.from,
    to: opts.to,
    group_by: opts.groupBy,
    customer_id: opts.customer ?? undefined,
    item_id: opts.item ?? undefined,
    location_id: opts.location ?? undefined,
    category: opts.category.trim() || undefined,
    include_expected: opts.includeExpected || undefined,
  };
  const loaded = useLoad(
    () => reportsApi.cogsSplit(book, query),
    [
      book,
      opts.from,
      opts.to,
      opts.groupBy,
      opts.customer,
      opts.item,
      opts.location,
      opts.category,
      opts.includeExpected,
      run,
    ],
  );
  const report = loaded.data;
  const ccy = report?.base_currency ?? "";
  const decimals = report?.decimals ?? 2;
  const rows: Line[] = report ? withTotal(report.rows, { document_no: "Total", ...report.totals }) : [];

  const showDetail = (r: Line) => {
    const patch: Partial<typeof opts> = { groupBy: "detail" };
    if (opts.groupBy === "item" && r.item_id) patch.item = r.item_id;
    else if (opts.groupBy === "customer" && r.customer_id) patch.customer = r.customer_id;
    else if (opts.groupBy === "location" && r.location_id) patch.location = r.location_id;
    else if (opts.groupBy === "category" && r.item_category) patch.category = r.item_category;
    else if (opts.groupBy === "month" && r.month) Object.assign(patch, monthBounds(r.month) ?? {});
    setOpts(patch);
  };

  const rowRange = (r: Line) => (r.month ? (monthBounds(r.month) ?? opts) : opts);
  const amountDrill = (r: Line): DrillTarget | null => {
    if (isTotal(r) || !r.item_id) return null;
    if (opts.groupBy === "detail" && r.document_no)
      return {
        page: "value-entries",
        filter: { item: r.item_id, document_no: r.document_no },
      };
    const range = rowRange(r);
    return {
      page: "value-entries",
      filter: { item: r.item_id, from: range.from, to: range.to },
    };
  };
  const keyHidden = (id: string) => !KEY_COLUMNS[opts.groupBy].includes(id);
  const key = (
    id: string,
    header: string,
    value: (r: Line) => string | null | undefined,
    drill?: ReportColumn<Line>["drill"],
  ): ReportColumn<Line> => ({
    id,
    header,
    defaultHidden: keyHidden(id),
    value,
    drill,
  });
  const money = (
    id: string,
    header: string,
    field: keyof CogsSplitRow &
      (
        | "revenue"
        | "actual_direct_cogs"
        | "expected_cogs"
        | "adjustment_cogs"
        | "total_cogs"
        | "material_cogs"
        | "capacity_cogs"
        | "subcontracted_cogs"
        | "overhead_cogs"
        | "variance_other_cogs"
        | "gross_margin"
      ),
    hidden = false,
  ): ReportColumn<Line> => ({
    id,
    header,
    format: "amount",
    decimals,
    defaultHidden: hidden,
    value: (r) => r[field],
    drill: amountDrill,
  });
  const columns: ReportColumn<Line>[] = [
    key("date", "Posting Date", (r) => r.posting_date),
    key(
      "doc",
      "Document No.",
      (r) => r.document_no,
      (r) =>
        isTotal(r) || !r.document_no
          ? null
          : {
              page: "find-entries",
              filter: {
                document_no: r.document_no,
                posting_date: r.posting_date ?? undefined,
              },
            },
    ),
    key(
      "cust_no",
      "Customer No.",
      (r) => r.customer_no,
      (r) => (r.customer_id ? { page: "customer-card", filter: { party: r.customer_id } } : null),
    ),
    key("cust", "Customer Name", (r) => r.customer_name),
    key(
      "item_no",
      "Item No.",
      (r) => r.item_code,
      (r) =>
        r.item_id
          ? {
              page: "item-entries",
              filter: { item: r.item_id, ...rowRange(r) },
            }
          : null,
    ),
    key("item", "Item Description", (r) => r.item_name ?? r.item_code),
    key("cat", "Item Category", (r) => r.item_category),
    key("loc", "Location", (r) => r.location_code),
    key("month", "Month", (r) => r.month),
    {
      id: "etype",
      header: "Entry Type",
      defaultHidden: true,
      value: (r) => (r.entry_type ? label(r.entry_type) : ""),
    },
    {
      id: "lot",
      header: "Lot / Serial No.",
      defaultHidden: true,
      value: (r) => [r.lot_no, r.serial_no].filter(Boolean).join(" / "),
    },
    {
      id: "qty",
      header: "Quantity",
      format: "quantity",
      decimals: 2,
      value: (r) => r.quantity,
    },
    {
      id: "ucost",
      header: "Unit Cost",
      format: "amount",
      decimals: UNIT_COST_DECIMALS,
      value: (r) => r.unit_cost,
    },
    money("rev", "Revenue", "revenue"),
    money("actual", "Actual Direct COGS", "actual_direct_cogs", true),
    money("expected", "Expected COGS", "expected_cogs", true),
    money("adj", "Adjustment COGS", "adjustment_cogs", true),
    money("tcogs", "Total COGS", "total_cogs"),
    money("mat", "Material", "material_cogs", true),
    money("cap", "Capacity / Labor", "capacity_cogs", true),
    money("sub", "Subcontracted", "subcontracted_cogs", true),
    money("oh", "Overhead", "overhead_cogs", true),
    money("var", "Variance / Other", "variance_other_cogs", true),
    money("gm", "Gross Margin", "gross_margin"),
    {
      id: "gmpct",
      header: "Margin %",
      format: "amount",
      decimals: 2,
      value: (r) => r.gross_margin_pct,
    },
    {
      id: "glacct",
      header: "G/L Account",
      defaultHidden: opts.groupBy !== "detail",
      value: (r) => r.gl_account_code,
      drill: (r) =>
        r.gl_account_id
          ? {
              page: "gl-entries",
              filter: {
                account_ids: [r.gl_account_id],
                from: opts.from,
                to: opts.to,
              },
            }
          : null,
    },
    {
      id: "gltx",
      header: "G/L Transaction No.",
      defaultHidden: true,
      value: (r) => (r.gl_tx_no ? String(r.gl_tx_no) : ""),
    },
    {
      id: "glst",
      header: "G/L Status",
      defaultHidden: true,
      value: (r) => (r.gl_status ? label(r.gl_status) : ""),
    },
    {
      id: "ve",
      header: "Value Entry No.",
      defaultHidden: true,
      value: (r) => (r.value_entry_no ? String(r.value_entry_no) : ""),
    },
  ];

  const recon = report?.gl_reconciliation;
  const reconciled = recon ? !isNonZero(recon.difference) : true;
  const reconRows: ReconRow[] = recon
    ? [
        ...recon.accounts,
        {
          account_id: -1,
          account_code: "",
          account_name: "Total COGS",
          gl_amount: recon.gl_total_cogs,
          subledger_posted_amount: recon.subledger_posted_cogs,
          difference: recon.difference,
          total: true,
        },
      ]
    : [];
  const openAccount = (id: number) =>
    void navigate(
      drillPath(book, "gl-entries", {
        account_ids: [id],
        from: opts.from,
        to: opts.to,
      }),
    );
  const reconColumns: Column<ReconRow>[] = [
    {
      id: "code",
      header: "Account No.",
      width: 110,
      render: (r) => r.account_code,
    },
    {
      id: "name",
      header: "Account Name",
      width: 240,
      render: (r) => r.account_name,
    },
    {
      id: "gl",
      header: `G/L Amount (${ccy})`,
      width: 140,
      align: "end",
      render: (r) => amount(r.gl_amount),
    },
    {
      id: "sub",
      header: `Subledger Posted (${ccy})`,
      width: 160,
      align: "end",
      render: (r) => amount(r.subledger_posted_amount),
    },
    {
      id: "diff",
      header: `Difference (${ccy})`,
      width: 135,
      align: "end",
      render: (r) => <span className={isNonZero(r.difference) ? s.diffDanger : undefined}>{amount(r.difference)}</span>,
    },
  ];

  const pick = <T extends { code: string; name: string }>(list: T[], id: (x: T) => number) =>
    list.map((x) => ({ id: id(x), code: x.code, name: x.name }));

  return (
    <ReportPage
      caption="COGS Split & Cost Ledger"
      title="COGS Split & Sales Cost Detail Ledger"
      reportKey="cogs-split"
      onRecalculate={recalculate}
      period={periodMoves(opts, setOpts)}
      template="common.report"
      print={() => reportsApi.cogsSplitFile(book, query, "pdf")}
      excel={(view) => reportsApi.cogsSplitFile(book, { ...query, ...view }, "xlsx")}
      exportData={() => reportsApi.cogsSplitData(book, query)}
      onResetOptions={reset}
      loading={loaded.loading && !loaded.data}
      error={loaded.error ?? refs.error}
      bar={{
        dates: {
          from: opts.from,
          to: opts.to,
          onChange: (from, to) => setOpts({ from: from ?? opts.from, to }),
        },
        fields: (
          <BarChoice
            label="Group By"
            value={opts.groupBy}
            choices={GROUP_CHOICES}
            onChange={(v) => setOpts({ groupBy: v as CogsSplitGroupBy })}
          />
        ),
        filters: {
          count:
            [opts.customer, opts.item, opts.location].filter((v) => v !== null).length + (opts.category.trim() ? 1 : 0),
          content: (
            <>
              <BarLookup
                label="Customer"
                options={customers.map((c) => ({
                  id: c.system_id,
                  code: c.document_no,
                  name: c.name,
                }))}
                value={opts.customer}
                onPick={(v) => setOpts({ customer: Number(v) })}
                onClear={() => setOpts({ customer: null })}
              />
              <BarLookup
                label="Item"
                options={pick(items, (i) => i.id)}
                value={opts.item}
                onPick={(v) => setOpts({ item: Number(v) })}
                onClear={() => setOpts({ item: null })}
              />
              <BarLookup
                label="Location"
                options={pick(locations, (l) => l.id)}
                value={opts.location}
                onPick={(v) => setOpts({ location: Number(v) })}
                onClear={() => setOpts({ location: null })}
              />
              <BarText label="Item Category" value={opts.category} onCommit={(v) => setOpts({ category: v })} />
            </>
          ),
          onClear: () =>
            setOpts({
              customer: null,
              item: null,
              location: null,
              category: "",
            }),
        },
        toggles: [
          {
            label: "Include Expected Cost",
            checked: opts.includeExpected,
            onChange: (v) => setOpts({ includeExpected: v }),
          },
        ],
      }}
      table={
        report
          ? {
              label: "COGS Split and Sales Cost Detail Ledger",
              rows,
              columns,
              line: (r) => ({
                kind: isTotal(r) ? "total" : "detail",
                level: 0,
              }),
              rowKey: (r) => (isTotal(r) ? "total" : `${r.group_key}:${r.value_entry_no ?? ""}`),
              rowActions: (r) =>
                isTotal(r)
                  ? []
                  : [
                      ...(opts.groupBy !== "detail"
                        ? [
                            {
                              label: "Show Detail Lines",
                              icon: <TableRegular />,
                              onClick: () => showDetail(r),
                            },
                          ]
                        : []),
                      ...(r.document_no
                        ? [
                            {
                              label: "Find Entries",
                              icon: <DocumentSearchRegular />,
                              onClick: () =>
                                void navigate(
                                  drillPath(book, "find-entries", {
                                    document_no: r.document_no ?? undefined,
                                    posting_date: r.posting_date ?? undefined,
                                  }),
                                ),
                            },
                          ]
                        : []),
                    ],
            }
          : undefined
      }
      footer={
        recon && (
          <FastTab
            title="G/L COGS Reconciliation"
            defaultOpen={false}
            badge={recon.is_filtered ? "Filtered" : reconciled ? "Reconciled" : "Difference"}
            summary={[
              `G/L: ${amount(recon.gl_total_cogs)}`,
              `Subledger: ${amount(recon.subledger_posted_cogs)}`,
              `Pending: ${amount(recon.subledger_pending_cogs)}`,
              `Diff: ${amount(recon.difference)}`,
            ]}
          >
            <DataTable
              columns={reconColumns}
              rows={reconRows}
              rowKey={(r) => (r.total ? "total" : r.account_id)}
              rowStrong={(r) => Boolean(r.total)}
              onOpen={(r) => !r.total && openAccount(r.account_id)}
              label="G/L COGS Reconciliation"
            />
          </FastTab>
        )
      }
    />
  );
}
