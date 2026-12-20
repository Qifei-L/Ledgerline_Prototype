import { useEffect, useRef, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Link, MessageBar, MessageBarBody, makeStyles } from "@fluentui/react-components";
import {
  CopyRegular,
  DataBarVerticalRegular,
  DeleteRegular,
  DocumentCopyRegular,
  MoneyRegular,
  RulerRegular,
  TagMultipleRegular,
  TagRegular,
  TextBulletListSquareRegular,
  WrenchRegular,
} from "@fluentui/react-icons";
import { ApiError } from "../../api/client";
import {
  COSTING_METHODS,
  costingText,
  inventoryApi,
  type CostingMethod,
  type Item,
  type ItemTradeSettingsReq,
  type ItemType,
  type TrackingPolicy,
  type UpdateItemReq,
} from "../../api/inventory";
import {
  AdjustInventoryDialog,
  ApplyTemplateDialog,
  CopyItemDialog,
  ItemAttributesDialog,
  ItemAttributesFacts,
  ItemStatisticsDialog,
  loadItemAttributes,
  tradeSettingsOf,
  updateOf,
} from "./ItemDialogs";
import { ItemUomDialog } from "./ItemUomDialog";
import { taxApi } from "../../api/tax";
import { setupApi } from "../../api/setup";
import { translationsApi } from "../../api/translations";
import { amount, date, label } from "../../lib/format";
import { useBookLocalLanguage, useEntityTranslations } from "../../lib/localLanguage";
import { useLoad } from "../../lib/useLoad";
import { CardPage } from "../../templates/CardPage";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { FactBox, FactBoxPane, FactRows, NothingToShow } from "../../templates/parts/FactBox";
import { FastTab } from "../../templates/parts/FastTab";
import {
  ChoiceField,
  Field,
  FieldGrid,
  LocalLanguageSection,
  LocalTextField,
  SwitchField,
  TextField,
} from "../../templates/parts/Field";
import type { SaveState } from "../../templates/parts/PageHeader";
import { TranslationGlobe } from "../../templates/parts/TranslationGlobe";
import { isDecimal } from "../../lib/decimal";

type Tracking = "none" | "lot" | "serial";

interface Form {
  code: string;
  name: string;
  base_uom: string;
  category: string;
  costing_method: string;
  standard_cost: string;
  unit_price: string;
  product_group: string;
  indirect_cost_pct: string;
  overhead_rate: string;
  inventory_posting_group: string;
  tracking: Tracking;
  require_expiration: boolean;
  fefo: boolean;
  gross_weight: string;
  net_weight: string;
  unit_volume: string;
  profit_pct: string;
  item_type: ItemType;
}

const ITEM_TYPES = [
  { value: "inventory", text: "Inventory" },
  { value: "non_inventory", text: "Non-Inventory" },
  { value: "service", text: "Service" },
];

const NEGATIVE_CHOICES = [
  { value: "default", text: "Default" },
  { value: "no", text: "No" },
  { value: "yes", text: "Yes" },
];

const PRICE_PROFIT_CHOICES = [
  { value: "profit_from_price", text: "Profit=Price-Cost" },
  { value: "price_from_profit", text: "Price=Cost+Profit" },
  { value: "no_relationship", text: "No Relationship" },
];

const blank: Form = {
  code: "",
  name: "",
  base_uom: "PCS",
  category: "",
  costing_method: "",
  standard_cost: "0",
  unit_price: "0",
  product_group: "",
  indirect_cost_pct: "0",
  overhead_rate: "0",
  inventory_posting_group: "",
  tracking: "none",
  require_expiration: false,
  fefo: false,
  gross_weight: "0",
  net_weight: "0",
  unit_volume: "0",
  profit_pct: "0",
  item_type: "inventory",
};

const trackingOf = (t: TrackingPolicy): Pick<Form, "tracking" | "require_expiration" | "fefo"> =>
  typeof t === "string"
    ? { tracking: t === "serial" ? "serial" : "none", require_expiration: false, fefo: false }
    : { tracking: "lot", require_expiration: t.lot.require_expiration, fefo: t.lot.fefo };

const useStyles = makeStyles({ drill: { justifySelf: "end" } });

type ItemDialog = "adjust" | "copy" | "template" | "attributes" | "stats" | "uom" | null;

export function ItemCardPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "", id = "new" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const isNew = id === "new";
  const [reload, setReload] = useState(0);
  const loaded = useLoad(
    () =>
      Promise.all([
        isNew ? Promise.resolve(null) : inventoryApi.item(book, Number(id)),
        isNew ? Promise.resolve(null) : inventoryApi.itemStats(book, Number(id)),
        inventoryApi.categories(book),
        inventoryApi.postingGroups(book),
        inventoryApi.setup(book),
        setupApi.postingSetup(book).catch(() => null),
        taxApi.vatGroups(book, "prod").catch(() => []),
      ]),
    [book, id, reload],
  );
  const [rec, setRec] = useState<Item | null>(null);
  const [form, setForm] = useState<Form>(blank);
  const [draftLocalName, setDraftLocalName] = useState("");
  const draftLocalNameRef = useRef("");
  const [save, setSave] = useState<SaveState>("saved");
  const [error, setError] = useState<string | null>(null);
  const [deleting, setDeleting] = useState(false);
  const [blockFallback, setBlockFallback] = useState<string | null>(null);
  const { localLang } = useBookLocalLanguage(book);
  const tr = useEntityTranslations(book, "item", rec ? String(rec.id) : undefined);
  const latest = useRef<Item | null>(null);
  const queue = useRef<Promise<void>>(Promise.resolve());
  const createKey = useRef(crypto.randomUUID());
  const [dialog, setDialog] = useState<ItemDialog>(null);
  const [info, setInfo] = useState<string | null>(null);
  const [attrN, setAttrN] = useState(0);
  const attrs = useLoad(
    () => (isNew ? Promise.resolve(null) : loadItemAttributes(book, Number(id))),
    [book, id, attrN],
  );

  const show = (i: Item) => {
    latest.current = i;
    setRec(i);
    setForm({
      code: i.code,
      name: i.name,
      base_uom: i.base_uom,
      category: i.category ?? "",
      costing_method: i.costing_method,
      standard_cost: i.standard_cost,
      unit_price: i.unit_price ?? "0",
      product_group: i.product_group ?? "",
      indirect_cost_pct: i.indirect_cost_pct,
      overhead_rate: i.overhead_rate,
      inventory_posting_group: i.inventory_posting_group,
      ...trackingOf(i.tracking),
      gross_weight: i.gross_weight ?? "0",
      net_weight: i.net_weight ?? "0",
      unit_volume: i.unit_volume ?? "0",
      profit_pct: i.profit_pct ?? "0",
      item_type: i.item_type ?? "inventory",
    });
  };
  useEffect(() => {
    const d = loaded.data;
    if (!d) return;
    if (d[0]) show(d[0]);
    else
      setForm((f) => ({
        ...f,
        costing_method: f.costing_method || d[4].default_costing_method,
        inventory_posting_group: f.inventory_posting_group || (d[3][0]?.code ?? ""),
      }));
  }, [loaded.data]);

  const fail = (e: unknown) => {
    setSave("error");
    setError(e instanceof Error ? e.message : String(e));
  };
  const commit = (patch: Partial<UpdateItemReq>) => {
    queue.current = queue.current.then(async () => {
      const current = latest.current;
      if (!current) return;
      const before = updateOf(current);
      const body = { ...before, ...patch };
      if (JSON.stringify(body) === JSON.stringify(before)) return;
      setSave("saving");
      try {
        show(await inventoryApi.updateItem(book, current.id, { ...body, expected_version: current.version }));
        setSave("saved");
        setError(null);
      } catch (e) {
        fail(e);
      }
    });
  };
  const runSide = (f: (current: Item) => Promise<unknown>) => {
    queue.current = queue.current.then(async () => {
      const current = latest.current;
      if (!current) return;
      setSave("saving");
      try {
        await f(current);
        show(await inventoryApi.item(book, current.id));
        setSave("saved");
        setError(null);
      } catch (e) {
        fail(e);
      }
    });
  };
  const commitTrade = (patch: Partial<ItemTradeSettingsReq>) =>
    runSide((current) => inventoryApi.setItemTradeSettings(book, current.id, { ...tradeSettingsOf(current), ...patch }));
  const commitCategory = (category: string) => {
    setForm((f) => ({ ...f, category }));
    queue.current = queue.current.then(async () => {
      const current = latest.current;
      if (!current) return;
      setSave("saving");
      try {
        await inventoryApi.assignCategory(book, current.id, category || null);
        show(await inventoryApi.item(book, current.id));
        setSave("saved");
        setError(null);
      } catch (e) {
        fail(e);
      }
    });
  };
  const commitNew = (next: Form) => {
    setForm(next);
    const numbers = [
      next.standard_cost,
      next.unit_price,
      next.indirect_cost_pct,
      next.overhead_rate,
      next.gross_weight,
      next.net_weight,
      next.unit_volume,
    ];
    if (!next.code.trim() || !next.name.trim() || !next.base_uom.trim() || !numbers.every(isDecimal)) return;
    const tracking: TrackingPolicy =
      next.tracking === "lot"
        ? { lot: { require_expiration: next.require_expiration, fefo: next.fefo } }
        : next.tracking;
    queue.current = queue.current.then(async () => {
      setSave("saving");
      try {
        const made = await inventoryApi.createItem(
          book,
          {
            code: next.code.trim(),
            name: next.name.trim(),
            base_uom: next.base_uom.trim(),
            product_group: next.product_group || null,
            unit_price: next.unit_price.trim(),
            category: next.category || null,
            costing_method: (next.costing_method || null) as CostingMethod | null,
            standard_cost: next.standard_cost.trim(),
            indirect_cost_pct: next.indirect_cost_pct.trim(),
            overhead_rate: next.overhead_rate.trim(),
            inventory_posting_group: next.inventory_posting_group || null,
            tracking,
            uom_conversions: {},
            gross_weight: next.gross_weight.trim(),
            net_weight: next.net_weight.trim(),
            unit_volume: next.unit_volume.trim(),
            item_type: next.item_type,
          },
          createKey.current,
        );
        if (localLang && draftLocalNameRef.current.trim()) {
          await translationsApi
            .put(book, [
              {
                entity_kind: "item",
                entity_id: String(made.id),
                field_name: "name",
                lang_tag: localLang.tag,
                text: draftLocalNameRef.current.trim(),
              },
            ])
            .catch(() => undefined);
        }
        navigate(`${bookPath}/inventory/items/${made.id}`, { replace: true });
      } catch (e) {
        fail(e);
      }
    });
  };
  const field = (
    k:
      | "code"
      | "name"
      | "standard_cost"
      | "unit_price"
      | "indirect_cost_pct"
      | "overhead_rate"
      | "gross_weight"
      | "net_weight"
      | "unit_volume"
      | "profit_pct",
  ) => ({
    value: form[k],
    onChange: (v: string) => setForm({ ...form, [k]: v }),
    onCommit: () => {
      if (!rec) return commitNew(form);
      const v = form[k].trim();
      if (k !== "code" && k !== "name" && !isDecimal(v)) return;
      if (k === "profit_pct") return commitTrade({ profit_pct: v });
      commit({ [k]: v });
    },
    invalid: k !== "code" && k !== "name" && form[k].trim() !== "" && !isDecimal(form[k]),
  });

  const [, stats = null, categories = [], groups = [], , postingSetup = null, vatSetups = []] = loaded.data ?? [];
  const vatProdChoices = [
    { value: "", text: "" },
    ...vatSetups
      .filter((g) => !g.blocked || g.code === rec?.vat_prod_group)
      .map((g) => ({ value: g.code, text: g.description ? `${g.code} · ${g.description}` : g.code })),
  ];
  const uomChoices = rec
    ? [
        { value: "", text: "" },
        ...[rec.base_uom, ...Object.keys(rec.uom_conversions ?? {}).filter((u) => u !== rec.base_uom)].map((u) => ({
          value: u,
          text: u,
        })),
      ]
    : [];
  const productGroupChoices = [
    { value: "", text: "" },
    ...(postingSetup?.product_groups ?? []).map((g) => ({ value: g.code, text: g.description ? `${g.code} · ${g.description}` : g.code })),
  ];
  const categoryChoices = [{ value: "", text: "" }, ...categories.map((c) => ({ value: c.code, text: `${c.code} ${c.name}` }))];
  const groupChoices = [
    ...(form.item_type === "inventory" ? [] : [{ value: "", text: "" }]),
    ...groups.map((g) => ({ value: g.code, text: g.code })),
  ];

  return (
    <>
      <CardPage
        caption="Item Card"
        title={rec ? `${rec.code} · ${rec.name}` : "Item Card (new)"}
        save={rec || save !== "saved" ? save : undefined}
        icons={[{ label: "Delete", icon: <DeleteRegular />, disabled: !rec, onClick: () => setDeleting(true) }]}
        groups={[
          {
            label: "Home",
            actions: [
              { label: "Copy Item", icon: <CopyRegular />, disabled: !rec, onClick: () => setDialog("copy") },
              {
                label: "Adjust Inventory",
                icon: <WrenchRegular />,
                disabled: !rec || form.item_type !== "inventory",
                onClick: () => setDialog("adjust"),
              },
              { label: "Apply Template", icon: <DocumentCopyRegular />, disabled: !rec, onClick: () => setDialog("template") },
            ],
          },
          {
            label: "Item",
            actions: [
              { label: "Attributes", icon: <TagMultipleRegular />, disabled: !rec, onClick: () => setDialog("attributes") },
              { label: "Statistics", icon: <DataBarVerticalRegular />, disabled: !rec, onClick: () => setDialog("stats") },
              { label: "Units of Measure", icon: <RulerRegular />, disabled: !rec, onClick: () => setDialog("uom") },
              {
                label: "Dimensions",
                icon: <TagRegular />,
                disabled: !rec,
                onClick: () => rec && navigate(`${bookPath}/settings/default-dimensions?item=${encodeURIComponent(rec.code)}`),
              },
              {
                label: "Ledger Entries",
                icon: <TextBulletListSquareRegular />,
                disabled: !rec,
                onClick: () => rec && navigate(`${bookPath}/inventory/item-entries?item=${rec.id}`),
              },
              {
                label: "Value Entries",
                icon: <MoneyRegular />,
                disabled: !rec,
                onClick: () => rec && navigate(`${bookPath}/inventory/value-entries?item=${rec.id}`),
              },
            ],
          },
        ]}
        loading={loaded.loading && !loaded.data}
        error={loaded.error}
        factbox={
          <FactBoxPane book={book} recordKey={rec ? { inventory: { item: rec.id } } : undefined}>
            <FactBox title="Item Attributes">
              <ItemAttributesFacts data={attrs.data} />
            </FactBox>
            <FactBox title="Item Statistics">
              {stats ? (
                <FactRows
                  rows={[
                    ["Period", `${date(stats.from)} .. ${date(stats.to)}`],
                    ["Quantity Purchased", stats.quantity_purchased],
                    ["Purchase Cost", amount(stats.purchase_cost)],
                    ["Quantity Sold", stats.quantity_sold],
                    ["Sales (LCY)", amount(stats.revenue)],
                    ["COGS (LCY)", amount(stats.cost_of_sales)],
                    ["Profit (LCY)", amount(stats.margin)],
                    ["Profit %", stats.margin_pct],
                    ["Quantity Adjusted", stats.quantity_adjusted],
                  ]}
                />
              ) : (
                <NothingToShow />
              )}
            </FactBox>
          </FactBoxPane>
        }
      >
        {error && (
          <MessageBar intent="error">
            <MessageBarBody>{error}</MessageBarBody>
          </MessageBar>
        )}
        {info && (
          <MessageBar intent="info">
            <MessageBarBody>{info}</MessageBarBody>
          </MessageBar>
        )}
        {/* BACKEND-GAP(field): GTIN, Automatic Ext. Texts, Common Item No., Purchasing Code, Shelf No., Search Description, Vendor No., Vendor Item No., Lead Time Calculation and the Planning FastTab (page 30). */}
        <FastTab title="Item">
          <FieldGrid
            left={
              <>
                <TextField label="No." {...field("code")} />
                <TextField
                  label="Description"
                  {...field("name")}
                  contentAfter={
                    rec ? (
                      <TranslationGlobe
                        label="Description"
                        entries={tr.allFor(rec.id, "name")}
                        excludeLangTag={localLang?.tag}
                        onChange={(langTag, text, immediate) => tr.set(rec.id, "name", langTag, text, immediate)}
                      />
                    ) : undefined
                  }
                />
                <SwitchField
                  label="Blocked"
                  checked={rec?.blocked ?? false}
                  onChange={rec ? (v) => commit({ blocked: v }) : undefined}
                />
                <ChoiceField
                  label="Type"
                  value={form.item_type}
                  choices={ITEM_TYPES}
                  onChange={(v) => {
                    const t = v as ItemType;
                    if (!rec)
                      return commitNew({
                        ...form,
                        item_type: t,
                        ...(t === "inventory" ? {} : { inventory_posting_group: "", costing_method: "fifo" as const }),
                      });
                    setForm({ ...form, item_type: t });
                    runSide((current) => inventoryApi.setItemType(book, current.id, t));
                  }}
                />
                {rec ? (
                  <TextField label="Base Unit of Measure" value={rec.base_uom} readOnly />
                ) : (
                  <TextField
                    label="Base Unit of Measure"
                    value={form.base_uom}
                    onChange={(v) => setForm({ ...form, base_uom: v })}
                    onCommit={() => commitNew(form)}
                  />
                )}
              </>
            }
            right={
              <>
                <ChoiceField
                  label="Item Category Code"
                  value={form.category}
                  choices={categoryChoices}
                  onChange={(v) => (rec ? commitCategory(v) : commitNew({ ...form, category: v }))}
                />
              </>
            }
          />
        </FastTab>
        {localLang && (
          <LocalLanguageSection
            lang={localLang}
            summary={[rec ? tr.get(rec.id, "name", localLang.tag) : draftLocalName]}
          >
            <FieldGrid
              left={
                <LocalTextField
                  label="Description"
                  lang={localLang}
                  value={rec ? tr.get(rec.id, "name", localLang.tag) : draftLocalName}
                  onChange={(v) => {
                    if (rec) tr.set(rec.id, "name", localLang.tag, v);
                    else {
                      draftLocalNameRef.current = v;
                      setDraftLocalName(v);
                    }
                  }}
                  onCommit={() => rec && void tr.flush()}
                />
              }
              right={null}
            />
          </LocalLanguageSection>
        )}
        <FastTab title="Inventory" summary={stats ? [stats.on_hand] : []}>
          <FieldGrid
            left={
              <>
                <Field label="Inventory">
                  {(fid) => (
                    <Link
                      id={fid}
                      className={s.drill}
                      disabled={!rec}
                      onClick={() => rec && navigate(`${bookPath}/inventory/item-entries?item=${rec.id}`)}
                    >
                      {stats?.on_hand ?? "0"}
                    </Link>
                  )}
                </Field>
                <TextField label="Inventory Value" value={stats ? amount(stats.inventory_value) : ""} readOnly number />
                {rec && (
                  <ChoiceField
                    label="Prevent Negative Inventory"
                    value={rec.prevent_negative_inventory ?? "default"}
                    choices={NEGATIVE_CHOICES}
                    info="Default follows Inventory Setup."
                    onChange={(v) => commitTrade({ prevent_negative_inventory: v as ItemTradeSettingsReq["prevent_negative_inventory"] })}
                  />
                )}
              </>
            }
            right={
              <>
                <TextField label="Net Weight" {...field("net_weight")} number />
                <TextField label="Gross Weight" {...field("gross_weight")} number />
                <TextField label="Unit Volume" {...field("unit_volume")} number />
              </>
            }
          />
        </FastTab>
        <FastTab
          title="Costs & Posting"
          summary={[costingText(form.costing_method), amount(form.standard_cost), form.inventory_posting_group]}
        >
          <FieldGrid
            left={
              <>
                {rec ? (
                  <TextField label="Costing Method" value={costingText(rec.costing_method)} readOnly />
                ) : (
                  <ChoiceField
                    label="Costing Method"
                    value={form.costing_method}
                    choices={COSTING_METHODS}
                    onChange={(v) => commitNew({ ...form, costing_method: v })}
                  />
                )}
                <TextField label="Standard Cost" {...field("standard_cost")} number />
                <TextField
                  label="Unit Cost"
                  value={rec?.unit_cost !== undefined ? amount(rec.unit_cost) : stats ? amount(stats.unit_cost) : ""}
                  readOnly
                  number
                />
                <TextField label="Indirect Cost %" {...field("indirect_cost_pct")} number />
                <TextField label="Overhead Rate" {...field("overhead_rate")} number />
                <TextField
                  label="Last Direct Cost"
                  value={
                    rec?.last_direct_cost !== undefined ? amount(rec.last_direct_cost) : stats ? amount(stats.last_direct_cost) : ""
                  }
                  readOnly
                  number
                />
                {rec && <SwitchField label="Cost is Adjusted" checked={rec.cost_is_adjusted ?? true} />}
              </>
            }
            right={
              <>
              <ChoiceField
                label="Gen. Prod. Posting Group"
                value={form.product_group}
                choices={productGroupChoices}
                onChange={(v) => {
                  if (!rec) return commitNew({ ...form, product_group: v });
                  setForm({ ...form, product_group: v });
                  commit({ product_group: v ? { set: v } : "clear" });
                }}
              />
              {rec && (
                <ChoiceField
                  label="VAT Prod. Posting Group"
                  value={rec.vat_prod_group ?? ""}
                  choices={vatProdChoices}
                  onChange={(v) => runSide((current) => inventoryApi.setItemVatProdGroup(book, current.id, v || null))}
                />
              )}
              <ChoiceField
                label="Inventory Posting Group"
                value={form.inventory_posting_group}
                choices={groupChoices}
                onChange={(v) =>
                  rec ? commit({ inventory_posting_group: v }) : commitNew({ ...form, inventory_posting_group: v })
                }
              />
              </>
            }
          />
        </FastTab>
        <FastTab title="Prices & Sales" summary={[amount(form.unit_price)]}>
          <FieldGrid
            left={
              <>
                <TextField label="Unit Price" {...field("unit_price")} number />
                {rec && (
                  <>
                    <ChoiceField
                      label="Price/Profit Calculation"
                      value={rec.price_profit_calculation ?? "profit_from_price"}
                      choices={PRICE_PROFIT_CHOICES}
                      onChange={(v) =>
                        commitTrade({ price_profit_calculation: v as ItemTradeSettingsReq["price_profit_calculation"] })
                      }
                    />
                    <TextField label="Profit %" {...field("profit_pct")} number />
                  </>
                )}
              </>
            }
            right={
              rec ? (
                <>
                  <SwitchField
                    label="Price Includes VAT"
                    checked={rec.price_includes_vat ?? false}
                    onChange={(v) => commitTrade({ price_includes_vat: v })}
                  />
                  <SwitchField
                    label="Allow Invoice Disc."
                    checked={rec.allow_invoice_disc ?? true}
                    onChange={(v) => commit({ allow_invoice_disc: v })}
                  />
                  <ChoiceField
                    label="Sales Unit of Measure"
                    value={rec.sales_uom ?? ""}
                    choices={uomChoices}
                    onChange={(v) => commitTrade({ sales_uom: v || null })}
                  />
                  <SwitchField
                    label="Sales Blocked"
                    checked={rec.sales_blocked ?? false}
                    onChange={(v) => commitTrade({ sales_blocked: v })}
                  />
                </>
              ) : (
                <></>
              )
            }
          />
        </FastTab>
        {rec && (
          <FastTab title="Replenishment" summary={[rec.purch_uom ?? ""]}>
            <FieldGrid
              left={
                <>
                  <ChoiceField
                    label="Purch. Unit of Measure"
                    value={rec.purch_uom ?? ""}
                    choices={uomChoices}
                    onChange={(v) => commitTrade({ purch_uom: v || null })}
                  />
                  <SwitchField
                    label="Purchasing Blocked"
                    checked={rec.purchasing_blocked ?? false}
                    onChange={(v) => commitTrade({ purchasing_blocked: v })}
                  />
                </>
              }
              right={<></>}
            />
          </FastTab>
        )}
        <FastTab title="Item Tracking" summary={[label(form.tracking)]}>
          <FieldGrid
            left={
              rec ? (
                <TextField label="Item Tracking Code" value={label(form.tracking)} readOnly />
              ) : (
                <ChoiceField
                  label="Item Tracking Code"
                  value={form.tracking}
                  choices={[
                    { value: "none", text: "" },
                    { value: "lot", text: "Lot" },
                    { value: "serial", text: "Serial" },
                  ]}
                  onChange={(v) => commitNew({ ...form, tracking: v as Tracking })}
                />
              )
            }
            right={
              form.tracking === "lot" ? (
                <>
                  <SwitchField
                    label="Man. Expir. Date Entry Reqd."
                    checked={form.require_expiration}
                    onChange={rec ? undefined : (v) => commitNew({ ...form, require_expiration: v })}
                  />
                  <SwitchField
                    label="FEFO"
                    checked={form.fefo}
                    onChange={rec ? undefined : (v) => commitNew({ ...form, fefo: v })}
                  />
                </>
              ) : (
                <></>
              )
            }
          />
        </FastTab>
      </CardPage>
      <ConfirmDialog
        open={deleting}
        title="Delete"
        onYes={async () => {
          if (!rec) return;
          try {
            await inventoryApi.deleteItem(book, rec.id);
            navigate(`${bookPath}/inventory/items`, { replace: true });
          } catch (e) {
            setDeleting(false);
            if (e instanceof ApiError && (e.status === 409 || e.code === "Book.RecordInUse")) {
              setBlockFallback(e.message);
            } else {
              setReload((n) => n + 1);
              fail(e);
            }
          }
        }}
        onNo={() => setDeleting(false)}
      >
        {`Delete item ${rec?.code ?? ""} ${rec?.name ?? ""}?`}
      </ConfirmDialog>
      <ConfirmDialog
        open={blockFallback !== null}
        title="Cannot Delete Item — Block Instead?"
        yesLabel="Block"
        noLabel="Cancel"
        onYes={() => {
          setBlockFallback(null);
          commit({ blocked: true });
        }}
        onNo={() => setBlockFallback(null)}
      >
        {blockFallback || "This item has posted entries and cannot be deleted. Block it instead?"}
      </ConfirmDialog>
      <AdjustInventoryDialog
        book={book}
        item={rec}
        open={dialog === "adjust"}
        onClose={() => setDialog(null)}
        onPosted={(summary) => {
          setDialog(null);
          setInfo(`Inventory adjusted: ${summary}.`);
          setReload((n) => n + 1);
        }}
      />
      <CopyItemDialog
        book={book}
        item={rec}
        open={dialog === "copy"}
        onClose={() => setDialog(null)}
        onCopied={(made) => {
          setDialog(null);
          navigate(`${bookPath}/inventory/items/${made.id}`);
        }}
      />
      <ApplyTemplateDialog
        book={book}
        item={rec}
        open={dialog === "template"}
        onClose={() => setDialog(null)}
        onApplied={(note) => {
          setDialog(null);
          setInfo(note);
          setReload((n) => n + 1);
        }}
      />
      <ItemAttributesDialog
        book={book}
        item={rec}
        open={dialog === "attributes"}
        onClose={() => setDialog(null)}
        onChanged={() => setAttrN((n) => n + 1)}
      />
      <ItemStatisticsDialog book={book} item={rec} open={dialog === "stats"} onClose={() => setDialog(null)} />
      <ItemUomDialog book={book} item={rec} open={dialog === "uom"} onClose={() => setDialog(null)} onChanged={() => setReload((n) => n + 1)} />
    </>
  );
}
