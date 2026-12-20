import { useState } from "react";
import { useNavigate, useParams, useSearchParams } from "react-router-dom";
import { ArrowSyncRegular, BoxMultipleRegular, CalendarLtrRegular, SettingsRegular, TextBulletListSquareRegular } from "@fluentui/react-icons";
import { COSTING_METHODS, costingText, inventoryApi } from "../../api/inventory";
import { ACCT_CLASSES } from "../../lib/accountFilter";
import {
  AVG_CALC_TYPES,
  AVG_PERIODS,
  setupApi,
  type ChargeTypeRec,
  type InventoryPostingSetupRow,
  type InventorySetup,
  type ItemTemplate,
  type Tracking,
} from "../../api/setup";
import { useLoad } from "../../lib/useLoad";
import type { Column } from "../../templates/parts/DataTable";
import { useAccounts } from "./GlSetup";
import { SetupCard } from "./SetupCard";
import { NumberSeriesTab } from "./NumberSeriesTab";
import { SetupList, bool, num, opt, str, type Form } from "./SetupList";
import { ReadOnlyCheck } from "../../templates/parts/Cells";

const yes = (v: boolean, l: string) => <ReadOnlyCheck checked={v} label={l} />;

export function InventorySetupPage() {
  const { book = "" } = useParams();
  const navigate = useNavigate();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const loaded = useLoad(() => setupApi.inventorySetup(book), [book]);
  const save = async (next: InventorySetup) => {
    const now = await setupApi.inventorySetup(book);
    return setupApi.setInventorySetup(book, {
      ...next,
      posting_groups: now.posting_groups,
      posting_setup: now.posting_setup,
    });
  };
  const costTexts = Object.fromEntries(COSTING_METHODS.map((c) => [c.value, c.text]));
  return (
    <SetupCard<InventorySetup>
      caption="Inventory Setup"
      loaded={loaded}
      save={save}
      extra={<NumberSeriesTab area="inventory" />}
      groups={[
        {
          label: "Process",
          actions: [
            {
              label: "Adjust Cost - Item Entries...",
              icon: <ArrowSyncRegular />,
              onClick: () => navigate(`${bookPath}/inventory/periods?run=adjust`),
            },
          ],
        },
        {
          label: "Related",
          actions: [
            {
              label: "Inventory Periods",
              icon: <CalendarLtrRegular />,
              onClick: () => navigate(`${bookPath}/inventory/periods`),
            },
            {
              label: "Inventory Posting Setup",
              icon: <SettingsRegular />,
              onClick: () => navigate(`${bookPath}/settings/inventory-posting-setup`),
            },
            {
              label: "Inventory Posting Groups",
              icon: <BoxMultipleRegular />,
              onClick: () => navigate(`${bookPath}/settings/inventory-posting-groups`),
            },
          ],
        },
      ]}
      tabs={[
        {
          title: "General",
          left: [
            { key: "automatic_cost_posting", label: "Automatic Cost Posting" },
            { key: "expected_cost_posting", label: "Expected Cost Posting to G/L" },
          ],
          right: [
            {
              key: "default_costing_method",
              label: "Default Costing Method",
              choices: COSTING_METHODS.map((c) => c.value),
              texts: costTexts,
            },
            {
              key: "average_cost_calc_type",
              label: "Average Cost Calc. Type",
              choices: AVG_CALC_TYPES,
              texts: { item: "Item", item_location: "Item & Location & Variant" },
            },
            { key: "average_cost_period", label: "Average Cost Period", choices: AVG_PERIODS },
            { key: "prevent_negative_inventory", label: "Prevent Negative Inventory" },
            { key: "variant_mandatory_if_exists", label: "Variant Mandatory if Exists" },
          ],
        },
        {
          title: "Location",
          left: [{ key: "location_mandatory", label: "Location Mandatory" }],
          right: [
            {
              key: "direct_transfer_posting",
              label: "Direct Transfer Posting",
              choices: ["receipt_and_shipment", "direct_transfer"],
              texts: { receipt_and_shipment: "Receipt and Shipment", direct_transfer: "Direct Transfer" },
            },
          ],
        },
      ]}
    />
  );
}

export function InventoryPostingGroupsPage() {
  const { book = "" } = useParams();
  const navigate = useNavigate();
  const [n, setN] = useState(0);
  const loaded = useLoad(() => setupApi.inventorySetup(book), [book, n]);
  type Row = { code: string; description: string };
  return (
    <SetupList<Row>
      title="Inventory Posting Groups"
      rows={loaded.data?.posting_groups ?? []}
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
      onCreate={(f) =>
        setupApi.addInvPostingGroup(book, { code: str(f, "code").toUpperCase(), description: str(f, "description") })
      }
      onUpdate={(r, f) => setupApi.updateInvPostingGroup(book, r.code, str(f, "description"))}
      onDelete={(r) => setupApi.deleteInvPostingGroup(book, r.code)}
      groups={(r) => [
        {
          label: "Posting Group",
          actions: [
            {
              label: "Setup",
              icon: <SettingsRegular />,
              disabled: !r,
              onClick: () =>
                r &&
                navigate(
                  `/b/${encodeURIComponent(book)}/settings/inventory-posting-setup?group=${encodeURIComponent(r.code)}`,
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

export function InventoryPostingSetupPage() {
  const { book = "" } = useParams();
  const [n, setN] = useState(0);
  const loaded = useLoad(
    () => Promise.all([setupApi.invPostingSetup(book), setupApi.inventorySetup(book), inventoryApi.locations(book)]),
    [book, n],
  );
  const accounts = useAccounts(book);
  const [params] = useSearchParams();
  const only = params.get("group");
  const onlyLocation = params.get("location") ? Number(params.get("location")) : null;
  const [all, setup, locations] = loaded.data ?? [[], null, []];
  const rows = all.filter(
    (r) => (only === null || r.group === only) && (onlyLocation === null || r.location === onlyLocation),
  );
  const locCode = new Map(locations.map((l) => [l.id, l.code]));
  const accs = [
    { key: "inventory_account", text: "Inventory Account" },
    { key: "inventory_interim_account", text: "Inventory Account (Interim)" },
    { key: "wip_account", text: "WIP Account" },
    { key: "material_variance_account", text: "Material Variance Account" },
  ] as const;
  const columns: Column<InventoryPostingSetupRow>[] = [
    {
      id: "loc",
      header: "Location Code",
      width: 110,
      render: (r) => (r.location === null ? "" : (locCode.get(r.location) ?? "")),
    },
    { id: "group", header: "Invt. Posting Group Code", width: 140, render: (r) => r.group },
    ...accs.map((a) => ({
      id: a.key,
      header: a.text,
      width: 140,
      render: (r: InventoryPostingSetupRow) => accounts.code(r[a.key]),
    })),
  ];
  const toRow = (f: Form): InventoryPostingSetupRow => ({
    location: num(f, "location"),
    group: str(f, "group"),
    inventory_account: num(f, "inventory_account") ?? 0,
    inventory_interim_account: num(f, "inventory_interim_account"),
    wip_account: num(f, "wip_account"),
    material_variance_account: num(f, "material_variance_account"),
  });
  return (
    <SetupList<InventoryPostingSetupRow>
      title="Inventory Posting Setup"
      caption={
        only ?? (onlyLocation !== null ? `Inventory Posting Setup · ${locations.find((l) => l.id === onlyLocation)?.code ?? ""}` : undefined)
      }
      rows={rows}
      rowKey={(r) => `${r.location ?? ""}|${r.group}`}
      columns={columns}
      search={(r) => `${r.group} ${r.location === null ? "" : (locCode.get(r.location) ?? "")}`}
      fields={[
        {
          key: "location",
          label: "Location Code",
          kind: "lookup",
          options: locations
            .filter((l) => !l.blocked && !l.in_transit)
            .map((l) => ({ id: l.id, code: l.code, name: l.name })),
          createOnly: true,
        },
        {
          key: "group",
          label: "Invt. Posting Group Code",
          kind: "choice",
          choices: (setup?.posting_groups ?? []).map((g) => ({ value: g.code, text: g.code })),
          required: true,
          createOnly: true,
        },
        ...accs.map((a, i) => ({
          key: a.key,
          label: a.text,
          kind: "lookup" as const,
          options: accounts.for({
            classes: a.key === "material_variance_account" ? ACCT_CLASSES.expense : ACCT_CLASSES.asset,
          }),
          required: i === 0,
        })),
      ]}
      toForm={(r) =>
        r
          ? { ...r }
          : {
              location: onlyLocation,
              group: setup?.posting_groups[0]?.code ?? "",
              inventory_account: null,
              inventory_interim_account: null,
              wip_account: null,
              material_variance_account: null,
            }
      }
      onCreate={(f) => setupApi.saveInvPostingSetup(book, toRow(f))}
      onUpdate={(r, f) => setupApi.saveInvPostingSetup(book, { ...toRow(f), location: r.location, group: r.group })}
      onDelete={(r) => setupApi.deleteInvPostingSetup(book, r.group, r.location)}
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    />
  );
}

const TRACKING = [
  { value: "none", text: "" },
  { value: "lot", text: "Lot" },
  { value: "lot_exp", text: "Lot, Expiration Date Required" },
  { value: "lot_fefo", text: "Lot, Expiration Date Required, FEFO" },
  { value: "serial", text: "Serial No." },
];
const trackingValue = (t: Tracking) =>
  typeof t === "string" ? t : t.lot.fefo ? "lot_fefo" : t.lot.require_expiration ? "lot_exp" : "lot";
const tracking = (v: string, strict: boolean): Tracking =>
  v === "serial"
    ? "serial"
    : v === "lot" || v === "lot_exp" || v === "lot_fefo"
      ? { lot: { require_expiration: v !== "lot", fefo: v === "lot_fefo", strict_expiration: v !== "lot" && strict } }
      : "none";

export function ItemTemplatesPage() {
  const { book = "" } = useParams();
  const [n, setN] = useState(0);
  const loaded = useLoad(
    () =>
      Promise.all([
        setupApi.itemTemplates(book),
        inventoryApi.categories(book),
        setupApi.postingSetup(book),
        setupApi.inventorySetup(book),
      ]),
    [book, n],
  );
  const [rows, categories, gl, inv] = loaded.data ?? [[], [], null, null];
  const columns: Column<ItemTemplate>[] = [
    { id: "code", header: "Code", width: 110, render: (r) => r.code },
    { id: "name", header: "Description", width: 220, render: (r) => r.name },
    { id: "uom", header: "Base Unit of Measure", width: 110, render: (r) => r.base_uom },
    { id: "cat", header: "Item Category Code", width: 120, render: (r) => r.category ?? "" },
    { id: "pg", header: "Gen. Prod. Posting Group", width: 130, render: (r) => r.product_group ?? "" },
    { id: "cost", header: "Costing Method", width: 100, render: (r) => costingText(r.costing_method) },
    {
      id: "trk",
      header: "Item Tracking Code",
      width: 200,
      render: (r) => TRACKING.find((t) => t.value === trackingValue(r.tracking))?.text ?? "",
    },
  ];
  const toTemplate = (f: Form, version: number): ItemTemplate => ({
    code: str(f, "code").toUpperCase(),
    name: str(f, "name"),
    base_uom: str(f, "uom").toUpperCase(),
    product_group: opt(f, "pg"),
    category: opt(f, "cat"),
    costing_method: str(f, "cost"),
    tracking: tracking(str(f, "trk"), bool(f, "strict")),
    version,
  });
  return (
    <SetupList<ItemTemplate>
      title="Item Templates"
      rows={rows}
      rowKey={(r) => r.code}
      columns={columns}
      search={(r) => `${r.code} ${r.name}`}
      fields={[
        { key: "code", label: "Code", required: true, createOnly: true },
        { key: "name", label: "Description", required: true },
        { key: "uom", label: "Base Unit of Measure", required: true },
        {
          key: "cat",
          label: "Item Category Code",
          kind: "choice",
          choices: [{ value: "", text: "" }, ...categories.map((c) => ({ value: c.code, text: c.code }))],
        },
        {
          key: "pg",
          label: "Gen. Prod. Posting Group",
          kind: "choice",
          choices: [
            { value: "", text: "" },
            ...(gl?.product_groups ?? []).map((g) => ({ value: g.code, text: g.code })),
          ],
        },
        { key: "cost", label: "Costing Method", kind: "choice", choices: COSTING_METHODS },
        { key: "trk", label: "Item Tracking Code", kind: "choice", choices: TRACKING },
        {
          key: "strict",
          label: "Strict Expiration Posting",
          kind: "bool",
          when: (f) => f.trk === "lot_exp" || f.trk === "lot_fefo",
        },
      ]}
      toForm={(r) =>
        r
          ? {
              code: r.code,
              name: r.name,
              uom: r.base_uom,
              cat: r.category ?? "",
              pg: r.product_group ?? "",
              cost: r.costing_method,
              trk: trackingValue(r.tracking),
              strict: typeof r.tracking === "object" && r.tracking.lot.strict_expiration === true,
            }
          : {
              code: "",
              name: "",
              uom: "",
              cat: "",
              pg: "",
              cost: inv?.default_costing_method ?? "fifo",
              trk: "none",
              strict: false,
            }
      }
      onCreate={(f) => setupApi.createItemTemplate(book, toTemplate(f, 0))}
      onUpdate={(r, f) => setupApi.updateItemTemplate(book, { ...toTemplate(f, r.version), code: r.code })}
      onDelete={(r) => setupApi.deleteItemTemplate(book, r.code)}
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    />
  );
}

export function ChargeTypesPage() {
  const { book = "" } = useParams();
  const [n, setN] = useState(0);
  const loaded = useLoad(() => Promise.all([setupApi.chargeTypes(book), setupApi.postingSetup(book)]), [book, n]);
  const [rows, gl] = loaded.data ?? [[], null];
  const toCharge = (f: Form, version: number): ChargeTypeRec => ({
    code: str(f, "code").toUpperCase(),
    name: str(f, "name"),
    product_group: opt(f, "pg"),
    blocked: bool(f, "blocked"),
    version,
  });
  return (
    <SetupList<ChargeTypeRec>
      title="Item Charges"
      rows={rows}
      rowKey={(r) => r.code}
      columns={[
        { id: "code", header: "No.", width: 120, render: (r) => r.code },
        { id: "name", header: "Description", width: 260, render: (r) => r.name },
        { id: "pg", header: "Gen. Prod. Posting Group", width: 150, render: (r) => r.product_group ?? "" },
        { id: "blocked", header: "Blocked", width: 70, render: (r) => yes(r.blocked, "Blocked") },
      ]}
      search={(r) => `${r.code} ${r.name}`}
      fields={[
        { key: "code", label: "No.", required: true, createOnly: true },
        { key: "name", label: "Description", required: true },
        {
          key: "pg",
          label: "Gen. Prod. Posting Group",
          kind: "choice",
          choices: [
            { value: "", text: "" },
            ...(gl?.product_groups ?? []).map((g) => ({ value: g.code, text: g.code })),
          ],
        },
        { key: "blocked", label: "Blocked", kind: "bool" },
      ]}
      toForm={(r) =>
        r
          ? { code: r.code, name: r.name, pg: r.product_group ?? "", blocked: r.blocked }
          : { code: "", name: "", pg: "", blocked: false }
      }
      onCreate={(f) => setupApi.createChargeType(book, toCharge(f, 0))}
      onUpdate={(r, f) => setupApi.updateChargeType(book, { ...toCharge(f, r.version), code: r.code })}
      onDelete={(r) => setupApi.deleteChargeType(book, r.code)}
      groups={() => [
        {
          label: "Item Charge",
          actions: [
            // BACKEND-GAP(api): value entries carry no item charge no. and GET inventory/value-entries cannot filter by it.
            {
              label: "Value Entries",
              icon: <TextBulletListSquareRegular />,
              disabled: true,
              hint: "The value entries list cannot be filtered by item charge yet.",
              onClick: () => undefined,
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
