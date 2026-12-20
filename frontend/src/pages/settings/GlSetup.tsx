import { useState } from "react";
import { useNavigate, useParams, useSearchParams } from "react-router-dom";
import {
  ArrowSwapRegular,
  ArrowResetRegular,
  ArrowSyncRegular,
  ArrowTrendingRegular,
  CopyRegular,
  TaskListLtrRegular,
  CloudRegular,
  TableRegular,
} from "@fluentui/react-icons";
import { MessageBar, MessageBarBody } from "@fluentui/react-components";
import {
  glApi,
  type DefaultDimensionEntry,
  type Dimension,
  type DimensionCombinationRule,
  type ForeignCurrency,
  type ParallelCurrency,
  type RateService,
  type ValuePosting,
} from "../../api/gl";
import { arApApi } from "../../api/arAp";
import { assetsApi } from "../../api/assets";
import { bankApi } from "../../api/bank";
import { inventoryApi } from "../../api/inventory";
import { POSTING_ACCOUNTS, ROUNDING_MODES, setupApi, type ExchangeRate } from "../../api/setup";
import {
  ACCT_CLASSES,
  GENERAL_POSTING_SLOT_CLASSES,
  accountOptions,
  type AccountFilterRule,
} from "../../lib/accountFilter";
import { date, label } from "../../lib/format";
import { today } from "../../lib/period";
import { useLoad } from "../../lib/useLoad";
import { useBankGroupAccounts } from "../../lib/useBankGroupAccounts";
import type { Column } from "../../templates/parts/DataTable";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { RecordDialog, SetupList, bool, num, opt, str, type Form } from "./SetupList";
import { ReadOnlyCheck } from "../../templates/parts/Cells";

export function useAccounts(book: string) {
  const loaded = useLoad(() => glApi.accounts(book), [book]);
  const bankGroupAccounts = useBankGroupAccounts(book);
  const all = loaded.data ?? [];
  const options = accountOptions(all, { exclude: bankGroupAccounts });
  const byId = new Map(all.map((a) => [a.id, a]));
  return {
    all,
    options,
    for: (rule: AccountFilterRule) => accountOptions(all, { exclude: bankGroupAccounts, ...rule }),
    code: (id: number | null | undefined) => {
      if (id == null) return "";
      const a = byId.get(id);
      return a ? `${a.code} · ${a.name}` : "";
    },
    missing: (text: string) => {
      const a = all.find((x) => x.code.toLowerCase() === text.toLowerCase());
      if (!a) return `There is no G/L account ${text}. Choose an account from the list.`;
      if (bankGroupAccounts.has(a.id))
        return `G/L account ${a.code} ${a.name} is the account of a bank account posting group. Amounts reach it only through bank accounts, so it can't be used here.`;
      if (a.blocked) return `G/L account ${a.code} ${a.name} is blocked, so it can't be used here.`;
      if (a.kind !== "posting") return `G/L account ${a.code} ${a.name} is a heading or total account. Choose a posting account.`;
      return `G/L account ${a.code} ${a.name} can't be used in this field. Choose an account from the list.`;
    },
  };
}

const yes = (v: boolean, l: string) => <ReadOnlyCheck checked={v} label={l} />;

export function CurrenciesPage() {
  const { book = "" } = useParams();
  const navigate = useNavigate();
  const [n, setN] = useState(0);
  const [syncMsg, setSyncMsg] = useState<{ ok: boolean; text: string } | null>(null);
  const [syncing, setSyncing] = useState(false);
  const loaded = useLoad(() => Promise.all([setupApi.currencies(book), setupApi.rates(book)]), [book, n]);
  const accounts = useAccounts(book);
  const [cur, rates] = loaded.data ?? [null, null];
  const rows: ForeignCurrency[] = cur?.currencies ?? [];
  const rateOf = (c: string) => rates?.rates.find((r) => r.currency === c);
  const acct = (id: number | null | undefined) => accounts.code(id);
  const columns: Column<ForeignCurrency>[] = [
    { id: "code", header: "Code", width: 80, render: (r) => r.code },
    {
      id: "date",
      header: "Exchange Rate Date",
      width: 120,
      render: (r) => (rateOf(r.code) ? date(rateOf(r.code)!.valid_from) : ""),
    },
    {
      id: "rate",
      header: "Exchange Rate",
      width: 150,
      align: "end",
      render: (r) => {
        const x = rateOf(r.code);
        return x ? `${x.rate.units} = ${x.rate.base_units} ${cur?.base_currency ?? ""}` : "";
      },
    },
    { id: "rg", header: "Realized Gains Acc.", width: 170, render: (r) => acct(r.realized_gain_account_id) },
    { id: "rl", header: "Realized Losses Acc.", width: 170, render: (r) => acct(r.realized_loss_account_id) },
    { id: "ug", header: "Unrealized Gains Acc.", width: 170, render: (r) => acct(r.unrealized_gain_account_id) },
    { id: "ul", header: "Unrealized Losses Acc.", width: 170, render: (r) => acct(r.unrealized_loss_account_id) },
    {
      id: "appln",
      header: "Appln. Rounding Precision",
      width: 130,
      align: "end",
      render: (r) => r.appln_rounding_precision ?? "",
    },
    {
      id: "maxvat",
      header: "Max. VAT Difference Allowed",
      width: 130,
      align: "end",
      defaultHidden: true,
      render: (r) => r.max_vat_difference ?? "",
    },
    { id: "scale", header: "Amount Decimal Places", width: 110, align: "end", defaultHidden: true, render: (r) => String(r.scale) },
  ];
  const pnl = accounts.for({ classes: ACCT_CLASSES.pnl });
  const sync = async () => {
    setSyncing(true);
    try {
      const res = await glApi.syncRateServices(book);
      setSyncMsg({ ok: true, text: res.summary });
      setN((x) => x + 1);
    } catch (e) {
      setSyncMsg({ ok: false, text: e instanceof Error ? e.message : String(e) });
    } finally {
      setSyncing(false);
    }
  };
  return (
    <SetupList<ForeignCurrency>
      title="Currencies"
      rows={rows}
      rowKey={(r) => r.code}
      columns={columns}
      search={(r) => r.code}
      extra={
        syncMsg && (
          <MessageBar intent={syncMsg.ok ? "success" : "error"}>
            <MessageBarBody>{syncMsg.text}</MessageBarBody>
          </MessageBar>
        )
      }
      fields={[
        { key: "code", label: "Code", required: true, createOnly: true },
        { key: "scale", label: "Amount Decimal Places", kind: "integer", createOnly: true },
        { key: "valid_from", label: "Starting Date", kind: "date", newOnly: true },
        { key: "units", label: "Exchange Rate Amount", kind: "decimal", newOnly: true },
        {
          key: "base_units",
          label: `Relational Exch. Rate Amount (${cur?.base_currency ?? ""})`,
          kind: "decimal",
          newOnly: true,
        },
        { key: "realized_gain_account_id", label: "Realized Gains Acc.", kind: "lookup", options: pnl, required: true },
        { key: "realized_loss_account_id", label: "Realized Losses Acc.", kind: "lookup", options: pnl, required: true },
        { key: "unrealized_gain_account_id", label: "Unrealized Gains Acc.", kind: "lookup", options: pnl, required: true },
        { key: "unrealized_loss_account_id", label: "Unrealized Losses Acc.", kind: "lookup", options: pnl, required: true },
        { key: "appln_rounding_precision", label: "Appln. Rounding Precision", kind: "decimal" },
        {
          key: "max_vat_difference",
          label: "Max. VAT Difference Allowed",
          kind: "decimal",
          when: (f) => "max_vat_difference" in f,
        },
      ]}
      toForm={(r): Form =>
        r
          ? {
              code: r.code,
              scale: String(r.scale),
              realized_gain_account_id: r.realized_gain_account_id ?? null,
              realized_loss_account_id: r.realized_loss_account_id ?? null,
              unrealized_gain_account_id: r.unrealized_gain_account_id ?? null,
              unrealized_loss_account_id: r.unrealized_loss_account_id ?? null,
              appln_rounding_precision: r.appln_rounding_precision ?? "0",
              max_vat_difference: r.max_vat_difference ?? "0",
            }
          : {
              code: "",
              scale: "2",
              valid_from: today(),
              units: "",
              base_units: "1",
              realized_gain_account_id: null,
              realized_loss_account_id: null,
              unrealized_gain_account_id: null,
              unrealized_loss_account_id: null,
              appln_rounding_precision: "0",
            }
      }
      onCreate={(f: Form) =>
        setupApi.addCurrency(book, {
          code: str(f, "code").toUpperCase(),
          scale: num(f, "scale"),
          valid_from: opt(f, "units") ? opt(f, "valid_from") : null,
          units: opt(f, "units"),
          base_units: opt(f, "units") ? opt(f, "base_units") : null,
          realized_gain_account_id: num(f, "realized_gain_account_id"),
          realized_loss_account_id: num(f, "realized_loss_account_id"),
          unrealized_gain_account_id: num(f, "unrealized_gain_account_id"),
          unrealized_loss_account_id: num(f, "unrealized_loss_account_id"),
          appln_rounding_precision: opt(f, "appln_rounding_precision"),
        })
      }
      onUpdate={(r, f: Form) =>
        setupApi.updateCurrency(book, r.code, {
          realized_gain_account_id: num(f, "realized_gain_account_id") as number,
          realized_loss_account_id: num(f, "realized_loss_account_id") as number,
          unrealized_gain_account_id: num(f, "unrealized_gain_account_id") as number,
          unrealized_loss_account_id: num(f, "unrealized_loss_account_id") as number,
          appln_rounding_precision: opt(f, "appln_rounding_precision"),
          max_vat_difference: opt(f, "max_vat_difference"),
        })
      }
      onDelete={(r) => glApi.deleteCurrency(book, r.code)}
      deleteText={(r) => `Do you want to delete the currency ${r.code} and its exchange rates?`}
      reload={() => setN((x) => x + 1)}
      // BACKEND-GAP(field): Description, ISO codes, Symbol, rounding precisions, Residual and Conv. LCY Rndg. accounts, Payment Tolerance of page 5.
      groups={(c) => [
        {
          label: "Currency",
          actions: [
            {
              label: "Exch. Rates",
              icon: <ArrowTrendingRegular />,
              disabled: !c,
              onClick: () => c && navigate(`/b/${encodeURIComponent(book)}/settings/exchange-rates?currency=${c.code}`),
            },
            {
              label: "Update Exchange Rates",
              icon: <ArrowSyncRegular />,
              disabled: syncing,
              onClick: () => void sync(),
            },
            {
              label: "Adjust Exchange Rate",
              icon: <ArrowSwapRegular />,
              onClick: () => navigate(`/b/${encodeURIComponent(book)}/gl/rate-adjustments`),
            },
            {
              label: "Rate Services",
              icon: <CloudRegular />,
              onClick: () => navigate(`/b/${encodeURIComponent(book)}/settings/rate-services`),
            },
            {
              label: "Parallel Currencies",
              icon: <TableRegular />,
              onClick: () => navigate(`/b/${encodeURIComponent(book)}/settings/parallel-currencies`),
            },
          ],
        },
      ]}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    />
  );
}

export function ExchangeRatesPage() {
  const { book = "" } = useParams();
  const [params] = useSearchParams();
  const currency = params.get("currency") ?? "";
  const [n, setN] = useState(0);
  const loaded = useLoad(
    () =>
      setupApi.currencies(book).then(async (cur) => {
        const codes = currency ? [currency] : cur.currencies.map((c) => c.code);
        const lists = await Promise.all(codes.map((c) => setupApi.rateHistory(book, c)));
        return [cur, lists.flat()] as const;
      }),
    [book, currency, n],
  );
  const [cur, history] = loaded.data ?? [null, []];
  const rows = [...history].sort(
    (a, b) => a.currency.localeCompare(b.currency) || b.valid_from.localeCompare(a.valid_from),
  );
  const base = cur?.base_currency ?? "";
  const columns: Column<ExchangeRate>[] = [
    { id: "from", header: "Starting Date", width: 110, render: (r) => date(r.valid_from) },
    { id: "cur", header: "Currency Code", width: 100, render: (r) => r.currency },
    { id: "units", header: "Exchange Rate Amount", width: 140, align: "end", render: (r) => r.rate.units },
    {
      id: "base",
      header: `Relational Exch. Rate Amount (${base})`,
      width: 180,
      align: "end",
      render: (r) => r.rate.base_units,
    },
    { id: "src", header: "Source", width: 100, render: (r) => label(typeof r.source === "string" ? r.source : Object.keys(r.source)[0]) },
  ];
  return (
    <SetupList<ExchangeRate>
      caption={currency || undefined}
      title="Currency Exchange Rates"
      rows={rows}
      rowKey={(r) => `${r.currency}|${r.valid_from}`}
      columns={columns}
      search={(r) => `${r.currency} ${r.valid_from}`}
      fields={[
        {
          key: "currency",
          label: "Currency Code",
          kind: "choice",
          choices: (cur?.currencies ?? []).map((c) => ({ value: c.code, text: c.code })),
          required: true,
          createOnly: true,
        },
        { key: "valid_from", label: "Starting Date", kind: "date", required: true, createOnly: true },
        { key: "units", label: "Exchange Rate Amount", kind: "decimal", required: true },
        { key: "base_units", label: `Relational Exch. Rate Amount (${base})`, kind: "decimal", required: true },
      ]}
      toForm={(r) =>
        r
          ? { currency: r.currency, valid_from: r.valid_from, units: r.rate.units, base_units: r.rate.base_units }
          : { currency: currency || (cur?.currencies[0]?.code ?? ""), valid_from: today(), units: "", base_units: "1" }
      }
      onCreate={(f) =>
        setupApi.addRate(book, {
          currency: str(f, "currency"),
          valid_from: str(f, "valid_from"),
          units: str(f, "units"),
          base_units: str(f, "base_units"),
        })
      }
      onUpdate={(r, f) =>
        setupApi.putRate(book, r.currency, r.valid_from, { units: str(f, "units"), base_units: str(f, "base_units") })
      }
      onDelete={(r) => setupApi.deleteRate(book, r.currency, r.valid_from)}
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    />
  );
}

export function ParallelCurrenciesPage() {
  const { book = "" } = useParams();
  const [n, setN] = useState(0);
  const loaded = useLoad(() => Promise.all([setupApi.parallel(book), setupApi.currencies(book)]), [book, n]);
  const accounts = useAccounts(book);
  const [par, cur] = loaded.data ?? [null, null];
  const choices = (list: readonly string[]) => list.map((v) => ({ value: v, text: label(v) }));
  const columns: Column<ParallelCurrency>[] = [
    { id: "slot", header: "Slot", width: 60, align: "end", render: (r) => String(r.slot) },
    { id: "cur", header: "Currency Code", width: 100, render: (r) => r.currency },
    { id: "rep", header: "Reporting Currency", width: 110, render: (r) => yes(r.reporting, "Reporting Currency") },
    { id: "dec", header: "Decimal Places", width: 100, align: "end", render: (r) => String(r.decimals) },
    { id: "round", header: "Rounding", width: 140, render: (r) => label(r.rounding) },
    { id: "src", header: "Translate From", width: 140, render: (r) => label(r.source) },
    { id: "date", header: "Rate Date", width: 120, render: (r) => label(r.date) },
    {
      id: "gain",
      header: "Rounding Gain Account",
      width: 130,
      render: (r) => accounts.code(r.rounding_gain_account_id),
    },
    {
      id: "loss",
      header: "Rounding Loss Account",
      width: 130,
      render: (r) => accounts.code(r.rounding_loss_account_id),
    },
  ];
  return (
    <SetupList<ParallelCurrency>
      title="Parallel Currencies"
      rows={par?.parallel ?? []}
      rowKey={(r) => r.slot}
      columns={columns}
      search={(r) => r.currency}
      fields={[
        {
          key: "currency",
          label: "Currency Code",
          kind: "choice",
          required: true,
          choices: (cur?.currencies ?? []).map((c) => ({ value: c.code, text: c.code })),
        },
        { key: "decimals", label: "Decimal Places", kind: "integer" },
        { key: "rounding", label: "Rounding", kind: "choice", choices: choices(ROUNDING_MODES) },
        {
          key: "source",
          label: "Translate From",
          kind: "choice",
          choices: choices(["transaction_currency", "base_currency"]),
        },
        { key: "date", label: "Rate Date", kind: "choice", choices: choices(["posting_date", "document_date"]) },
        { key: "gain", label: "Rounding Gain Account", kind: "lookup", options: accounts.for({ classes: ACCT_CLASSES.pnl }) },
        { key: "loss", label: "Rounding Loss Account", kind: "lookup", options: accounts.for({ classes: ACCT_CLASSES.pnl }) },
      ]}
      toForm={() => ({
        currency: "",
        decimals: "",
        rounding: "half_even",
        source: "transaction_currency",
        date: "posting_date",
        gain: null,
        loss: null,
      })}
      onCreate={(f) =>
        setupApi.addParallel(book, {
          currency: str(f, "currency"),
          slot: null,
          decimals: num(f, "decimals"),
          rounding: opt(f, "rounding"),
          source: opt(f, "source"),
          date: opt(f, "date"),
          rounding_gain_account_id: num(f, "gain"),
          rounding_loss_account_id: num(f, "loss"),
        })
      }
      // BACKEND-GAP(missing): changing or removing a parallel currency once added.
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    />
  );
}

export function DimensionsPage() {
  const { book = "" } = useParams();
  const navigate = useNavigate();
  const [n, setN] = useState(0);
  const loaded = useLoad(() => setupApi.dimensions(book), [book, n]);
  const columns: Column<Dimension>[] = [
    { id: "code", header: "Code", width: 120, render: (r) => r.code },
    { id: "name", header: "Name", width: 220, render: (r) => r.name },
    { id: "values", header: "Values", width: 80, align: "end", render: (r) => String(Object.keys(r.values).length) },
    { id: "blocked", header: "Blocked", width: 70, render: (r) => yes(r.blocked, "Blocked") },
    { id: "used", header: "Used", width: 70, render: (r) => yes(r.used, "Used") },
  ];
  return (
    <SetupList<Dimension>
      title="Dimensions"
      deleteText={(r) =>
        r.used
          ? `${r.code} is already used on posted entries. Delete it anyway?`
          : `Do you want to delete the dimension ${r.code}?`
      }
      rows={loaded.data ?? []}
      rowKey={(r) => r.code}
      columns={columns}
      search={(r) => `${r.code} ${r.name}`}
      fields={[
        { key: "code", label: "Code", required: true, createOnly: true },
        { key: "name", label: "Name", required: true },
        { key: "blocked", label: "Blocked", kind: "bool" },
      ]}
      toForm={(r) => (r ? { code: r.code, name: r.name, blocked: r.blocked } : { code: "", name: "", blocked: false })}
      onCreate={(f) =>
        setupApi.upsertDimension(book, {
          code: str(f, "code").toUpperCase(),
          name: str(f, "name"),
          blocked: bool(f, "blocked"),
        })
      }
      onUpdate={(r, f) => setupApi.updateDimension(book, r.code, { name: str(f, "name"), blocked: bool(f, "blocked") })}
      onDelete={(r) => setupApi.deleteDimension(book, r.code)}
      reload={() => setN((x) => x + 1)}
      groups={(c) => [
        {
          label: "Dimension",
          actions: [
            {
              label: "Dimension Values",
              icon: <TableRegular />,
              disabled: !c,
              onClick: () =>
                c &&
                navigate(
                  `/b/${encodeURIComponent(book)}/settings/dimension-values?dimension=${encodeURIComponent(c.code)}`,
                ),
            },
            {
              label: "Default Dimensions",
              icon: <TableRegular />,
              onClick: () => navigate(`/b/${encodeURIComponent(book)}/settings/default-dimensions`),
            },
            {
              label: "Dimension Combinations",
              icon: <TableRegular />,
              onClick: () => navigate(`/b/${encodeURIComponent(book)}/settings/dimension-combinations`),
            },
          ],
        },
      ]}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    />
  );
}

export function DimensionValuesPage() {
  const { book = "" } = useParams();
  const [params] = useSearchParams();
  const dim = params.get("dimension") ?? "";
  const [n, setN] = useState(0);
  const loaded = useLoad(() => setupApi.dimensions(book), [book, n]);
  const d = (loaded.data ?? []).find((x) => x.code === dim);
  type Row = { dim: string; code: string; name: string; blocked: boolean; used: boolean };
  const shown = dim ? (d ? [d] : []) : (loaded.data ?? []);
  const rows: Row[] = shown.flatMap((x) => Object.entries(x.values).map(([code, v]) => ({ dim: x.code, code, ...v })));
  const columns: Column<Row>[] = [
    ...(dim ? [] : [{ id: "dim", header: "Dimension Code", width: 140, render: (r: Row) => r.dim }]),
    { id: "code", header: "Code", width: 120, render: (r) => r.code },
    { id: "name", header: "Name", width: 240, render: (r) => r.name },
    { id: "blocked", header: "Blocked", width: 70, render: (r) => yes(r.blocked, "Blocked") },
    { id: "used", header: "Used", width: 70, render: (r) => yes(r.used, "Used") },
  ];
  return (
    <SetupList<Row>
      caption={d ? `${d.code} · ${d.name}` : dim}
      deleteText={(r) =>
        r.used
          ? `${r.code} is already used on posted entries. Delete it anyway?`
          : `Do you want to delete the dimension value ${r.code}?`
      }
      title="Dimension Values"
      rows={rows}
      rowKey={(r) => `${r.dim}|${r.code}`}
      columns={columns}
      search={(r) => `${r.dim} ${r.code} ${r.name}`}
      fields={[
        ...(dim
          ? []
          : [
              {
                key: "dim",
                label: "Dimension Code",
                required: true,
                createOnly: true,
                choices: (loaded.data ?? []).map((x) => ({ value: x.code, text: `${x.code} · ${x.name}` })),
              },
            ]),
        { key: "code", label: "Code", required: true, createOnly: true },
        { key: "name", label: "Name", required: true },
        { key: "blocked", label: "Blocked", kind: "bool" },
      ]}
      toForm={(r) =>
        r
          ? { dim: r.dim, code: r.code, name: r.name, blocked: r.blocked }
          : { dim: dim, code: "", name: "", blocked: false }
      }
      onCreate={(f) =>
        setupApi.upsertDimensionValue(book, dim || str(f, "dim"), {
          value: str(f, "code").toUpperCase(),
          name: str(f, "name"),
          blocked: bool(f, "blocked"),
        })
      }
      onUpdate={(r, f) =>
        setupApi.updateDimensionValue(book, r.dim, r.code, { name: str(f, "name"), blocked: bool(f, "blocked") })
      }
      onDelete={(r) => setupApi.deleteDimensionValue(book, r.dim, r.code)}
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error ?? (loaded.data && dim && !d ? `Dimension ${dim} does not exist.` : null)}
    />
  );
}

export function GenPostingGroupsPage(props: { kind: "business" | "product" }) {
  const { book = "" } = useParams();
  const navigate = useNavigate();
  const [n, setN] = useState(0);
  const loaded = useLoad(() => setupApi.postingSetup(book), [book, n]);
  type Row = { code: string; description: string };
  const rows = (props.kind === "business" ? loaded.data?.business_groups : loaded.data?.product_groups) ?? [];
  const upsert = props.kind === "business" ? setupApi.upsertBusinessGroup : setupApi.upsertProductGroup;
  const remove = props.kind === "business" ? setupApi.deleteBusinessGroup : setupApi.deleteProductGroup;
  return (
    <SetupList<Row>
      title={props.kind === "business" ? "Gen. Business Posting Groups" : "General Product Posting Groups"}
      rows={rows}
      rowKey={(r) => r.code}
      columns={[
        { id: "code", header: "Code", width: 140, render: (r) => r.code },
        { id: "desc", header: "Description", width: 320, render: (r) => r.description },
      ]}
      search={(r) => `${r.code} ${r.description}`}
      fields={[
        { key: "code", label: "Code", required: true, createOnly: true },
        { key: "description", label: "Description", required: true },
      ]}
      toForm={(r) => (r ? { code: r.code, description: r.description } : { code: "", description: "" })}
      onCreate={(f) => upsert(book, str(f, "code").toUpperCase(), str(f, "description"))}
      onUpdate={(r, f) => upsert(book, r.code, str(f, "description"))}
      onDelete={(r) => remove(book, r.code)}
      // BACKEND-GAP(field): Def. VAT Bus. / Prod. Posting Group and Auto Insert Default of pages 312 and 313.
      groups={(c) => [
        {
          label: "Process",
          actions: [
            {
              label: "Setup",
              icon: <TableRegular />,
              disabled: !c,
              onClick: () =>
                c &&
                navigate(
                  `/b/${encodeURIComponent(book)}/settings/general-posting-setup?${props.kind === "business" ? "business_group" : "product_group"}=${encodeURIComponent(c.code)}`,
                ),
            },
          ],
        },
      ]}
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    />
  );
}

export function GeneralPostingSetupPage() {
  const { book = "" } = useParams();
  const [params] = useSearchParams();
  const busFilter = params.get("business_group");
  const prodFilter = params.get("product_group");
  const [n, setN] = useState(0);
  const [copying, setCopying] = useState<Row | null>(null);
  const loaded = useLoad(() => setupApi.postingSetup(book), [book, n]);
  const accounts = useAccounts(book);
  const setup = loaded.data;
  type Row = { business_group: string | null; product_group: string; accounts: Record<string, number> };
  const keyOf = (r: Row) => `${r.business_group ?? ""}/${r.product_group}`;
  const all: Row[] = setup?.rows ?? [];
  const rows = all.filter(
    (r) =>
      (busFilter === null || (r.business_group ?? "") === busFilter) &&
      (prodFilter === null || r.product_group === prodFilter),
  );
  const columns: Column<Row>[] = [
    { id: "bus", header: "Gen. Bus. Posting Group", width: 120, render: (r) => r.business_group ?? "" },
    { id: "prod", header: "Gen. Prod. Posting Group", width: 120, render: (r) => r.product_group },
    ...POSTING_ACCOUNTS.map((a) => ({
      id: a.key,
      header: a.text,
      width: 100,
      render: (r: Row) => accounts.code(r.accounts[a.key]),
    })),
  ];
  const save = async (bus: string | null, prod: string, before: Record<string, number>, f: Form) => {
    for (const a of POSTING_ACCOUNTS) {
      const next = num(f, a.key);
      if ((before[a.key] ?? null) !== next)
        await setupApi.setPostingAccount(book, {
          business_group: bus,
          product_group: prod,
          which: a.key,
          account_id: next,
        });
    }
  };
  const groupChoices = (list: { code: string }[] | undefined, blank: boolean) => [
    ...(blank ? [{ value: "", text: "" }] : []),
    ...(list ?? []).map((g) => ({ value: g.code, text: g.code })),
  ];
  const caption = [busFilter !== null ? busFilter || "(blank)" : null, prodFilter]
    .filter((x) => x !== null)
    .join(" · ");
  return (
    <SetupList<Row>
      title="General Posting Setup"
      caption={caption || undefined}
      rows={rows}
      rowKey={keyOf}
      columns={columns}
      search={(r) => `${r.business_group ?? ""} ${r.product_group}`}
      fields={[
        {
          key: "bus",
          label: "Gen. Bus. Posting Group",
          kind: "choice",
          choices: groupChoices(setup?.business_groups, true),
          createOnly: true,
        },
        {
          key: "prod",
          label: "Gen. Prod. Posting Group",
          kind: "choice",
          required: true,
          choices: groupChoices(setup?.product_groups, false),
          createOnly: true,
        },
        ...POSTING_ACCOUNTS.map((a) => ({
          key: a.key,
          label: a.text,
          kind: "lookup" as const,
          options: accounts.for({ classes: GENERAL_POSTING_SLOT_CLASSES[a.key] }),
        })),
      ]}
      toForm={(r) => ({
        bus: r?.business_group ?? busFilter ?? "",
        prod: r?.product_group ?? prodFilter ?? "",
        ...Object.fromEntries(POSTING_ACCOUNTS.map((a) => [a.key, r?.accounts[a.key] ?? null])),
      })}
      onCreate={(f) => save(opt(f, "bus"), str(f, "prod"), {}, f)}
      onUpdate={(r, f) => save(r.business_group, r.product_group, r.accounts, f)}
      onDelete={(r) => glApi.deletePostingSetupRow(book, r.business_group, r.product_group)}
      deleteText={(r) =>
        `Do you want to delete the setup for ${r.business_group ? `${r.business_group} / ` : ""}${r.product_group}?`
      }
      // BACKEND-GAP(field): Description, Blocked, View All Accounts on Lookup, Sales / Purch. Credit Memo Account, payment discount and tolerance accounts, Purch. FA Disc. Account of pages 314 / 395; Suggest Accounts.
      groups={(c) => [
        {
          label: "Process",
          actions: [
            { label: "Copy", icon: <CopyRegular />, disabled: !c, onClick: () => c && setCopying(c) },
          ],
        },
      ]}
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
      extra={
        <RecordDialog
          open={copying !== null}
          title={`Copy - General Posting Setup${copying ? ` - ${copying.business_group ? `${copying.business_group} / ` : ""}${copying.product_group}` : ""}`}
          editing={false}
          singleColumn
          initial={{ from: "" }}
          fields={[
            {
              key: "from",
              label: "Copy from Gen. Bus. / Prod. Posting Group",
              kind: "choice",
              required: true,
              choices: all
                .filter((r) => copying === null || keyOf(r) !== keyOf(copying))
                .map((r) => ({ value: keyOf(r), text: `${r.business_group ?? "(blank)"} / ${r.product_group}` })),
            },
          ]}
          onClose={() => setCopying(null)}
          onSave={async (f) => {
            const src = all.find((r) => keyOf(r) === str(f, "from"));
            if (!copying || !src) return;
            const form: Form = Object.fromEntries(POSTING_ACCOUNTS.map((a) => [a.key, src.accounts[a.key] ?? null]));
            await save(copying.business_group, copying.product_group, copying.accounts, form);
            setCopying(null);
            setN((x) => x + 1);
          }}
        />
      }
    />
  );
}

export function RateServicesPage() {
  const { book = "" } = useParams();
  const navigate = useNavigate();
  const [n, setN] = useState(0);
  const [syncing, setSyncing] = useState(false);
  const [asking, setAsking] = useState(false);
  const [resetting, setResetting] = useState(false);
  const [result, setResult] = useState<string | null>(null);
  const [syncError, setSyncError] = useState<string | null>(null);
  const loaded = useLoad(() => glApi.rateServices(book), [book, n]);
  const columns: Column<RateService>[] = [
    { id: "pub", header: "Code", width: 120, render: (r) => r.publisher.toUpperCase() },
    { id: "code", header: "Provider Code", width: 140, render: (r) => r.provider_code },
    { id: "enabled", header: "Enabled", width: 90, render: (r) => yes(r.enabled, "Enabled") },
    { id: "prio", header: "Priority", width: 90, align: "end", render: (r) => String(r.priority) },
    { id: "url", header: "Service URL", width: 320, render: (r) => r.url },
  ];
  return (
    <SetupList<RateService>
      title="Currency Exchange Rate Services"
      rows={loaded.data ?? []}
      rowKey={(r) => r.publisher}
      columns={columns}
      search={(r) => `${r.publisher} ${r.provider_code} ${r.url}`}
      fields={[
        { key: "publisher", label: "Code", createOnly: true },
        { key: "enabled", label: "Enabled", kind: "bool" },
        { key: "priority", label: "Priority", kind: "integer" },
        { key: "url", label: "Service URL" },
      ]}
      toForm={(r) =>
        r
          ? { publisher: r.publisher, enabled: r.enabled, priority: String(r.priority), url: r.url }
          : { publisher: "", enabled: true, priority: "1", url: "" }
      }
      onUpdate={(r, f) =>
        glApi.updateRateService(book, r.publisher, {
          enabled: bool(f, "enabled"),
          priority: num(f, "priority") ?? r.priority,
          url: str(f, "url") || r.url,
        })
      }
      groups={() => [
        {
          label: "Actions",
          actions: [
            {
              label: syncing ? "Syncing..." : "Update Exchange Rates",
              icon: <ArrowSyncRegular />,
              disabled: syncing,
              onClick: () => setAsking(true),
            },
            {
              label: "Reset to defaults",
              icon: <ArrowResetRegular />,
              onClick: () => setResetting(true),
            },
            {
              label: "Job Queue Entry",
              icon: <TaskListLtrRegular />,
              onClick: () => navigate(`/b/${encodeURIComponent(book)}/settings/jobs`),
            },
          ],
        },
      ]}
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error ?? syncError}
      notice={
        result && (
          <MessageBar intent="success">
            <MessageBarBody>{result}</MessageBarBody>
          </MessageBar>
        )
      }
      extra={
        <>
          <RecordDialog
            open={asking}
            title="Update Exchange Rates"
            editing={false}
            singleColumn
            initial={{ from: today(), to: today() }}
            fields={[
              { key: "from", label: "Starting Date", kind: "date", required: true },
              { key: "to", label: "Ending Date", kind: "date", required: true },
            ]}
            onClose={() => setAsking(false)}
            onSave={async (f) => {
              setSyncing(true);
              setSyncError(null);
              setResult(null);
              try {
                const r = await glApi.syncRateServices(book, { from: str(f, "from"), to: str(f, "to") });
                setResult(`${r.summary} (${date(r.from)} to ${date(r.to)}, rates as of ${date(r.as_of)})`);
                setAsking(false);
                setN((x) => x + 1);
              } finally {
                setSyncing(false);
              }
            }}
          />
          <ConfirmDialog
            open={resetting}
            title="Reset to defaults"
            onYes={async () => {
              setResetting(false);
              try {
                await glApi.resetRateServices(book);
                setResult("Exchange rate services were reset to the defaults.");
                setN((x) => x + 1);
              } catch (e) {
                setSyncError(e instanceof Error ? e.message : String(e));
              }
            }}
            onNo={() => setResetting(false)}
          >
            Do you want to reset the exchange rate services to the defaults? Your changes to them will be lost.
          </ConfirmDialog>
        </>
      }
    />
  );
}

interface FlatDefaultDimRow {
  key: string;
  owner: unknown;
  ownerType: string;
  ownerLabel: string;
  dimension: string;
  value: string;
  value_posting: ValuePosting;
}

const SOURCE_TYPES = [
  { value: "customer", text: "Customer" },
  { value: "vendor", text: "Vendor" },
  { value: "bank_account", text: "Bank Account" },
  { value: "item", text: "Item" },
  { value: "fixed_asset", text: "Fixed Asset" },
];

const OWNER_TYPES = [
  { value: "account", text: "G/L Account" },
  { value: "all_accounts", text: "All G/L Accounts" },
  { value: "source", text: "One Record" },
  { value: "all_of", text: "All Records of a Type" },
];

type SourceRec = { type: string; no: string; name: string };

const sourceTypeText = (t: unknown) => SOURCE_TYPES.find((x) => x.value === t)?.text ?? String(t);

function ownerKind(owner: unknown): string {
  if (typeof owner === "string") return owner;
  if (owner && typeof owner === "object") return Object.keys(owner)[0] ?? "";
  return "";
}

function ownerText(owner: unknown, accountById: Map<number, { code: string; name: string }>, sources: SourceRec[]): string {
  const kind = ownerKind(owner);
  const v = owner && typeof owner === "object" ? (owner as Record<string, unknown>)[kind] : null;
  if (kind === "all_accounts") return "All G/L Accounts";
  if (kind === "account" && typeof v === "number") {
    const a = accountById.get(v);
    return a ? `G/L Account ${a.code} · ${a.name}` : `G/L Account ${v}`;
  }
  if (kind === "all_of") return `All ${sourceTypeText(v)} records`;
  if (kind === "source" && v && typeof v === "object") {
    const src = v as { source_type: string; no: string };
    const rec = sources.find((x) => x.type === src.source_type && x.no === src.no);
    return `${sourceTypeText(src.source_type)} ${src.no}${rec ? ` · ${rec.name}` : ""}`;
  }
  return label(kind);
}

export function DefaultDimensionsPage() {
  const { book = "" } = useParams();
  const [params] = useSearchParams();
  const onlyAccount = params.get("account") === null ? null : Number(params.get("account"));
  const onlyItem = params.get("item");
  const [n, setN] = useState(0);
  const loaded = useLoad(
    () =>
      Promise.all([
        glApi.defaultDimensions(book),
        glApi.dimensions(book),
        glApi.accounts(book),
        arApApi.parties(book, "customer").catch(() => []),
        arApApi.parties(book, "vendor").catch(() => []),
        bankApi.accounts(book).catch(() => []),
        inventoryApi.items(book).catch(() => []),
        assetsApi.assets(book).catch(() => []),
      ]),
    [book, n],
  );
  const [entries = [], dims = [], accounts = [], customers = [], vendors = [], banks = [], items = [], assets = []] =
    loaded.data ?? [];
  const accountById = new Map(accounts.map((a) => [a.id, a]));
  const sources: SourceRec[] = [
    ...customers.map((p) => ({ type: "customer", no: p.document_no, name: p.name })),
    ...vendors.map((p) => ({ type: "vendor", no: p.document_no, name: p.name })),
    ...banks.map((b) => ({ type: "bank_account", no: b.code, name: b.name })),
    ...items.map((i) => ({ type: "item", no: i.code, name: i.name })),
    ...assets.map((a) => ({ type: "fixed_asset", no: a.document_no, name: a.name })),
  ];
  const dimByCode = new Map(dims.map((d) => [d.code, d]));
  const allRows: FlatDefaultDimRow[] = entries.flatMap((entry: DefaultDimensionEntry) =>
    entry.rules.map((r) => ({
      key: `${JSON.stringify(entry.owner)}::${r.dimension}`,
      owner: entry.owner,
      ownerType: ownerKind(entry.owner),
      ownerLabel: ownerText(entry.owner, accountById, sources),
      dimension: r.dimension,
      value: r.value ?? "",
      value_posting: r.value_posting,
    })),
  );
  const rows =
    onlyAccount !== null
      ? allRows.filter((r) => JSON.stringify(r.owner) === JSON.stringify({ account: onlyAccount }))
      : onlyItem !== null
        ? allRows.filter((r) => JSON.stringify(r.owner) === JSON.stringify({ source: { source_type: "item", no: onlyItem } }))
        : allRows;
  const onlyItemRec = onlyItem === null ? undefined : items.find((i) => i.code === onlyItem);
  const onlyAcct = onlyAccount === null ? undefined : accountById.get(onlyAccount);
  const dimChoices = dims.filter((d) => !d.blocked).map((d) => ({ value: d.code, text: `${d.code} · ${d.name}` }));
  const postingChoices: { value: ValuePosting; text: string }[] = [
    { value: "optional", text: "Optional" },
    { value: "code_mandatory", text: "Code Mandatory" },
    { value: "same_code", text: "Same Code" },
    { value: "no_code", text: "No Code" },
  ];
  const accountOptions = accounts
    .filter((a) => a.kind === "posting")
    .map((a) => ({ id: a.id, code: a.code, name: a.name }));
  const ownerOf = (f: Form): unknown => {
    const t = str(f, "owner_type");
    if (t === "all_accounts") return "all_accounts";
    if (t === "account") return { account: num(f, "account") };
    if (t === "all_of") return { all_of: str(f, "source_type") };
    return { source: { source_type: str(f, "source_type"), no: str(f, "source_no") } };
  };
  const rulesOf = (owner: unknown) =>
    (entries.find((e) => JSON.stringify(e.owner) === JSON.stringify(owner))?.rules ?? []).map((r) => ({
      dimension: r.dimension,
      value: r.value ?? null,
      value_posting: r.value_posting,
    }));
  const put = (owner: unknown, rules: ReturnType<typeof rulesOf>) =>
    glApi.setDefaultDimensions(book, owner as Record<string, unknown>, rules);
  const ruleFrom = (f: Form) => ({
    dimension: str(f, "dimension"),
    value: opt(f, "value"),
    value_posting: (str(f, "value_posting") || "optional") as ValuePosting,
  });

  const columns: Column<FlatDefaultDimRow>[] = [
    {
      id: "type",
      header: "Applies To",
      width: 150,
      render: (r) => OWNER_TYPES.find((o) => o.value === r.ownerType)?.text ?? label(r.ownerType),
    },
    { id: "owner", header: "No.", width: 260, render: (r) => r.ownerLabel },
    { id: "dim", header: "Dimension Code", width: 140, render: (r) => r.dimension },
    { id: "val", header: "Dimension Value Code", width: 150, render: (r) => r.value },
    {
      id: "valname",
      header: "Dimension Value Name",
      width: 180,
      render: (r) => (r.value ? (dimByCode.get(r.dimension)?.values[r.value]?.name ?? "") : ""),
    },
    { id: "post", header: "Value Posting", width: 150, render: (r) => label(r.value_posting) },
  ];

  return (
    <SetupList<FlatDefaultDimRow>
      title="Default Dimensions"
      caption={onlyAcct ? `${onlyAcct.code} · ${onlyAcct.name}` : onlyItem !== null ? `${onlyItem} · ${onlyItemRec?.name ?? ""}` : undefined}
      rows={rows}
      rowKey={(r) => r.key}
      columns={columns}
      search={(r) => `${r.ownerLabel} ${r.dimension} ${r.value}`}
      fields={[
        { key: "owner_type", label: "Applies To", kind: "choice", choices: OWNER_TYPES, required: true, createOnly: true },
        {
          key: "account",
          label: "G/L Account",
          kind: "lookup",
          options: accountOptions,
          required: true,
          createOnly: true,
          when: (f) => str(f, "owner_type") === "account",
        },
        {
          key: "source_type",
          label: "Source Type",
          kind: "choice",
          choices: SOURCE_TYPES,
          required: true,
          createOnly: true,
          when: (f) => str(f, "owner_type") === "source" || str(f, "owner_type") === "all_of",
          derive: (v, f) => ({ ...f, source_type: v, source_no: "" }),
        },
        {
          key: "source_no",
          label: "No.",
          kind: "lookup",
          options: (f) =>
            sources
              .filter((x) => x.type === str(f, "source_type"))
              .map((x) => ({ id: x.no, code: x.no, name: x.name })),
          required: true,
          createOnly: true,
          when: (f) => str(f, "owner_type") === "source",
        },
        {
          key: "dimension",
          label: "Dimension Code",
          kind: "choice",
          choices: dimChoices,
          required: true,
          createOnly: true,
          derive: (v, f) => ({ ...f, dimension: v, value: "" }),
        },
        {
          key: "value",
          label: "Dimension Value Code",
          kind: "lookup",
          options: (f) =>
            Object.entries(dimByCode.get(str(f, "dimension"))?.values ?? {})
              .filter(([, v]) => !v.blocked)
              .map(([code, v]) => ({ id: code, code, name: v.name })),
        },
        { key: "value_posting", label: "Value Posting", kind: "choice", choices: postingChoices, required: true },
      ]}
      toForm={(r) => {
        if (!r)
          return {
            owner_type: onlyItem !== null ? "source" : "account",
            account: onlyAccount,
            source_type: onlyItem !== null ? "item" : "customer",
            source_no: onlyItem ?? "",
            dimension: dimChoices[0]?.value ?? "",
            value: "",
            value_posting: "code_mandatory",
          };
        const o = r.owner && typeof r.owner === "object" ? (r.owner as Record<string, unknown>) : {};
        const src = (o.source ?? null) as { source_type: string; no: string } | null;
        return {
          owner_type: r.ownerType,
          account: typeof o.account === "number" ? o.account : null,
          source_type: src?.source_type ?? (typeof o.all_of === "string" ? o.all_of : "customer"),
          source_no: src?.no ?? "",
          dimension: r.dimension,
          value: r.value,
          value_posting: r.value_posting,
        };
      }}
      onCreate={async (f) => {
        const owner = ownerOf(f);
        const rule = ruleFrom(f);
        await put(owner, [...rulesOf(owner).filter((r) => r.dimension !== rule.dimension), rule]);
      }}
      onUpdate={async (row, f) => {
        const rule = { ...ruleFrom(f), dimension: row.dimension };
        await put(
          row.owner,
          rulesOf(row.owner).map((r) => (r.dimension === row.dimension ? rule : r)),
        );
      }}
      onDelete={async (r) => {
        await put(
          r.owner,
          rulesOf(r.owner).filter((x) => x.dimension !== r.dimension),
        );
      }}
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    />
  );
}

export function DimensionCombinationsPage() {
  const { book = "" } = useParams();
  const [n, setN] = useState(0);
  const loaded = useLoad(
    () => Promise.all([glApi.dimensionCombinations(book), glApi.dimensions(book)]),
    [book, n],
  );
  const [rules = [], dims = []] = loaded.data ?? [];
  const dimChoices = dims.map((d) => ({ value: d.code, text: `${d.code} · ${d.name}` }));
  const valueOptions = (dim: string) =>
    Object.entries(dims.find((d) => d.code === dim)?.values ?? {}).map(([code, v]) => ({ id: code, code, name: v.name }));
  const rowKey = (r: DimensionCombinationRule) =>
    `${r.dim_a}:${r.value_a ?? "*"}::${r.dim_b}:${r.value_b ?? "*"}`;

  const columns: Column<DimensionCombinationRule>[] = [
    { id: "dim_a", header: "Dimension 1", width: 150, render: (r) => r.dim_a },
    { id: "val_a", header: "Value 1 (blank = any)", width: 160, render: (r) => r.value_a ?? "(Any)" },
    { id: "dim_b", header: "Dimension 2", width: 150, render: (r) => r.dim_b },
    { id: "val_b", header: "Value 2 (blank = any)", width: 160, render: (r) => r.value_b ?? "(Any)" },
    { id: "blocked", header: "Blocked", width: 90, render: (r) => yes(r.blocked, "Blocked") },
  ];

  return (
    <SetupList<DimensionCombinationRule>
      title="Dimension Combinations"
      rows={rules}
      rowKey={rowKey}
      columns={columns}
      search={(r) => `${r.dim_a} ${r.value_a ?? ""} ${r.dim_b} ${r.value_b ?? ""}`}
      fields={[
        {
          key: "dim_a",
          label: "Dimension 1",
          kind: "choice",
          choices: dimChoices,
          required: true,
          derive: (v, f) => ({ ...f, dim_a: v, value_a: "" }),
        },
        { key: "value_a", label: "Value 1 (blank = any)", kind: "lookup", options: (f) => valueOptions(str(f, "dim_a")) },
        {
          key: "dim_b",
          label: "Dimension 2",
          kind: "choice",
          choices: (f) => dimChoices.filter((c) => c.value !== String(f.dim_a ?? "")),
          required: true,
          derive: (v, f) => ({ ...f, dim_b: v, value_b: "" }),
        },
        { key: "value_b", label: "Value 2 (blank = any)", kind: "lookup", options: (f) => valueOptions(str(f, "dim_b")) },
        { key: "blocked", label: "Blocked", kind: "bool" },
      ]}
      toForm={(r) =>
        r
          ? {
              dim_a: r.dim_a,
              value_a: r.value_a ?? "",
              dim_b: r.dim_b,
              value_b: r.value_b ?? "",
              blocked: r.blocked,
            }
          : {
              dim_a: dimChoices[0]?.value ?? "",
              value_a: "",
              dim_b: dimChoices[1]?.value ?? dimChoices[0]?.value ?? "",
              value_b: "",
              blocked: true,
            }
      }
      onCreate={async (f) => {
        const next: DimensionCombinationRule = {
          dim_a: str(f, "dim_a"),
          value_a: opt(f, "value_a"),
          dim_b: str(f, "dim_b"),
          value_b: opt(f, "value_b"),
          blocked: bool(f, "blocked"),
        };
        await glApi.setDimensionCombinations(book, [...rules, next]);
      }}
      onUpdate={async (r, f) => {
        const target = rowKey(r);
        const next: DimensionCombinationRule = {
          dim_a: str(f, "dim_a"),
          value_a: opt(f, "value_a"),
          dim_b: str(f, "dim_b"),
          value_b: opt(f, "value_b"),
          blocked: bool(f, "blocked"),
        };
        await glApi.setDimensionCombinations(
          book,
          rules.map((x) => (rowKey(x) === target ? next : x)),
        );
      }}
      onDelete={async (r) => {
        const target = rowKey(r);
        await glApi.setDimensionCombinations(
          book,
          rules.filter((x) => rowKey(x) !== target),
        );
      }}
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    />
  );
}
