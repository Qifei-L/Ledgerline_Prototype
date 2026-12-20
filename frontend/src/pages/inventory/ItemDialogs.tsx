import { useEffect, useRef, useState } from "react";
import {
  Button,
  Dialog,
  DialogActions,
  DialogBody,
  DialogContent,
  DialogSurface,
  DialogTitle,
  MessageBar,
  MessageBarBody,
  Text,
  makeStyles,
  tokens,
  useRestoreFocusTarget,
} from "@fluentui/react-components";
import { DeleteRegular } from "@fluentui/react-icons";
import {
  costingText,
  inventoryApi,
  type AttributeValue,
  type Item,
  type ItemAttribute,
  type ItemAttributeValue,
  type ItemJournalLineReq,
  type ItemTradeSettingsReq,
  type Location,
  type TrackingPolicy,
  type UpdateItemReq,
} from "../../api/inventory";
import { setupApi, type ItemTemplate } from "../../api/setup";
import { translationsApi } from "../../api/translations";
import { negateDecimal, subtractDecimals, isDecimal } from "../../lib/decimal";
import { amount, date } from "../../lib/format";
import { today, yearStart } from "../../lib/period";
import { useLoad } from "../../lib/useLoad";
import { CellChoice, CellText, StyledText } from "../../templates/parts/Cells";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FactRows, NothingToShow } from "../../templates/parts/FactBox";
import { FieldGrid, SwitchField, TextField } from "../../templates/parts/Field";

const useStyles = makeStyles({
  wide: { maxWidth: "900px", width: "92vw" },
  narrow: { maxWidth: "560px", width: "92vw" },
  body: { display: "grid", rowGap: tokens.spacingVerticalM },
  single: { display: "grid", rowGap: tokens.spacingVerticalS },
  section: {
    fontWeight: tokens.fontWeightSemibold,
    borderBottom: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
    paddingBottom: tokens.spacingVerticalXXS,
  },
  addRow: {
    display: "grid",
    gridTemplateColumns: "minmax(160px, 1fr) minmax(160px, 1fr) auto",
    columnGap: tokens.spacingHorizontalS,
    alignItems: "center",
  },
});

const isZero = (v: string) => /^-?0+(\.0+)?$/.test(v.trim());

export const tradeSettingsOf = (i: Item): ItemTradeSettingsReq => ({
  sales_blocked: i.sales_blocked ?? false,
  purchasing_blocked: i.purchasing_blocked ?? false,
  purch_uom: i.purch_uom ?? null,
  sales_uom: i.sales_uom ?? null,
  unit_price: i.unit_price ?? "0",
  prevent_negative_inventory: i.prevent_negative_inventory ?? "default",
  price_profit_calculation: i.price_profit_calculation ?? "profit_from_price",
  profit_pct: i.profit_pct ?? "0",
  price_includes_vat: i.price_includes_vat ?? false,
  vat_bus_group_price: i.vat_bus_group_price ?? null,
});

export const updateOf = (i: Item): UpdateItemReq => ({
  code: i.code,
  name: i.name,
  standard_cost: i.standard_cost,
  indirect_cost_pct: i.indirect_cost_pct,
  overhead_rate: i.overhead_rate,
  inventory_posting_group: i.inventory_posting_group,
  blocked: i.blocked,
  gross_weight: i.gross_weight ?? null,
  net_weight: i.net_weight ?? null,
  unit_volume: i.unit_volume ?? null,
});

const trackingText = (t: TrackingPolicy) => (typeof t === "string" ? (t === "serial" ? "Serial" : "") : "Lot");

const errText = (e: unknown) => (e instanceof Error ? e.message : String(e));

interface AdjustRow {
  location: Location;
  current: string;
}

export function AdjustInventoryDialog(props: {
  book: string;
  item: Item | null;
  open: boolean;
  onClose: () => void;
  onPosted: (summary: string) => void;
}) {
  const s = useStyles();
  const { book, item, open } = props;
  const loaded = useLoad(
    () =>
      open && item
        ? Promise.all([
            inventoryApi.locations(book),
            inventoryApi.valuation(book, { by_location: "true", item_filter: item.id }),
          ])
        : Promise.resolve(null),
    [book, item?.id, open],
  );
  const [newQty, setNewQty] = useState<Record<number, string>>({});
  const [asking, setAsking] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const restore = useRestoreFocusTarget();

  const rows: AdjustRow[] = loaded.data
    ? loaded.data[0]
        .filter((l) => !l.in_transit && !l.blocked)
        .map((l) => ({
          location: l,
          current: loaded.data?.[1].find((v) => v.location === l.id)?.ending_qty ?? "0",
        }))
    : [];

  useEffect(() => {
    if (!open) return;
    setError(null);
    setAsking(false);
    setNewQty({});
  }, [open, item?.id]);

  const valueOf = (r: AdjustRow) => newQty[r.location.id] ?? r.current;
  const diffOf = (r: AdjustRow) => {
    const v = valueOf(r).trim();
    return isDecimal(v) ? subtractDecimals(v, r.current, 0) : null;
  };
  const invalid = rows.some((r) => diffOf(r) === null);
  const changed = rows.filter((r) => {
    const d = diffOf(r);
    return d !== null && !isZero(d);
  });
  const uom = item?.base_uom ?? "";
  const signed = (d: string) => (d.startsWith("-") ? d : `+${d}`);

  const post = async () => {
    if (!item) return;
    setBusy(true);
    setError(null);
    try {
      const lines: ItemJournalLineReq[] = changed.map((r, n) => {
        const d = diffOf(r) ?? "0";
        const negative = d.startsWith("-");
        return {
          line_no: (n + 1) * 10000,
          posting_date: today(),
          document_no: item.code,
          kind: negative ? "negative_adjustment" : "positive_adjustment",
          item: item.id,
          variant_id: null,
          location: r.location.id,
          new_location: null,
          bin: null,
          new_bin: null,
          uom: item.base_uom,
          quantity: negative ? negateDecimal(d) : d,
          unit_cost: null,
          lot_no: null,
          new_lot_no: null,
          serial_no: null,
          new_serial_no: null,
          package_no: null,
          new_package_no: null,
          expiration_date: null,
          new_expiration_date: null,
          applies_to_entry: null,
          applies_from_entry: null,
          dimensions: [],
          new_dimensions: null,
          memo: item.name,
        };
      });
      await inventoryApi.postItemJournal(book, {
        batch: { batch_name: "DEFAULT", source_code: "item_journal", lines },
      });
      setAsking(false);
      props.onPosted(changed.map((r) => `${r.location.code} ${signed(diffOf(r) ?? "0")} ${uom}`).join(", "));
    } catch (e) {
      setAsking(false);
      setError(errText(e));
    } finally {
      setBusy(false);
    }
  };

  const look = (r: AdjustRow) => ((diffOf(r) ?? "0").startsWith("-") ? "unfavorable" : "strong");
  const columns: Column<AdjustRow>[] = [
    { id: "code", header: "Code", width: 90, render: (r) => r.location.code },
    { id: "name", header: "Name", width: 170, render: (r) => r.location.name },
    { id: "cur", header: "Current Inventory", width: 110, align: "end", render: (r) => r.current },
    {
      id: "new",
      header: "New Inventory",
      width: 120,
      align: "end",
      render: (r) => (
        <CellText
          label={`New Inventory ${r.location.code}`}
          value={valueOf(r)}
          number
          invalid={diffOf(r) === null}
          onChange={(v) => setNewQty({ ...newQty, [r.location.id]: v })}
        />
      ),
    },
    {
      id: "adj",
      header: "Qty. to Adjust",
      width: 100,
      align: "end",
      render: (r) => <StyledText look={look(r)}>{diffOf(r) ?? ""}</StyledText>,
    },
    { id: "uom", header: "Base Unit of Measure", width: 100, render: () => uom },
  ];

  const one = rows.length === 1 ? rows[0] : null;
  return (
    <>
      <Dialog open={open} onOpenChange={(_, d) => !d.open && !busy && props.onClose()}>
        <DialogSurface className={one ? s.narrow : s.wide}>
          <DialogBody>
            <DialogTitle>{`Adjust Inventory · ${item?.code ?? ""} - ${item?.name ?? ""}`}</DialogTitle>
            <DialogContent className={s.body}>
              {(error || loaded.error) && (
                <MessageBar intent="error">
                  <MessageBarBody>{error ?? loaded.error}</MessageBarBody>
                </MessageBar>
              )}
              {loaded.data && rows.length === 0 && (
                <MessageBar intent="warning">
                  <MessageBarBody>There is no location to adjust. Set up a location first.</MessageBarBody>
                </MessageBar>
              )}
              {one ? (
                <div className={s.single}>
                  <TextField label="Location" value={`${one.location.code} · ${one.location.name}`} readOnly />
                  <TextField label="Base Unit of Measure" value={uom} readOnly />
                  <TextField label="Current Inventory" value={one.current} readOnly number />
                  <TextField
                    label="New Inventory"
                    value={valueOf(one)}
                    number
                    invalid={diffOf(one) === null}
                    onChange={(v) => setNewQty({ ...newQty, [one.location.id]: v })}
                  />
                  <TextField label="Qty. to Adjust" value={diffOf(one) ?? ""} readOnly number strong />
                </div>
              ) : (
                rows.length > 1 && (
                  <DataTable
                    label="Locations"
                    rows={rows}
                    columns={columns}
                    rowKey={(r) => r.location.id}
                    selectedKey={null}
                    onSelect={() => undefined}
                  />
                )
              )}
            </DialogContent>
            <DialogActions>
              <Button
                {...restore}
                appearance="primary"
                disabled={busy || invalid || changed.length === 0}
                onClick={() => setAsking(true)}
              >
                OK
              </Button>
              <Button disabled={busy} onClick={props.onClose}>
                Cancel
              </Button>
            </DialogActions>
          </DialogBody>
        </DialogSurface>
      </Dialog>
      <ConfirmDialog
        open={asking}
        title="Post Inventory Adjustment"
        busy={busy}
        onYes={() => void post()}
        onNo={() => setAsking(false)}
      >
        {`Do you want to post the inventory adjustment for item ${item?.code ?? ""}?\n\n${changed
          .map((r) => `${r.location.code}: ${r.current} → ${valueOf(r).trim()} (${signed(diffOf(r) ?? "0")} ${uom})`)
          .join("\n")}`}
      </ConfirmDialog>
    </>
  );
}

async function attributeValueOf(book: string, attributeId: number, valueId: number): Promise<AttributeValue | null> {
  const values = await inventoryApi.attributeValues(book, attributeId);
  return values.find((v) => v.system_id === valueId)?.value ?? null;
}

export function CopyItemDialog(props: {
  book: string;
  item: Item | null;
  open: boolean;
  onClose: () => void;
  onCopied: (made: Item) => void;
}) {
  const s = useStyles();
  const { book, item, open } = props;
  const [target, setTarget] = useState("");
  const [opts, setOpts] = useState({ uom: true, attributes: true, translations: true });
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const key = useRef(crypto.randomUUID());

  useEffect(() => {
    if (!open) return;
    setTarget("");
    setError(null);
    key.current = crypto.randomUUID();
  }, [open, item?.id]);

  const copy = async () => {
    if (!item) return;
    setBusy(true);
    setError(null);
    try {
      let made = await inventoryApi.createItem(
        book,
        {
          code: target.trim(),
          name: item.name,
          base_uom: item.base_uom,
          product_group: item.product_group,
          unit_price: item.unit_price ?? null,
          category: item.category,
          costing_method: item.costing_method,
          standard_cost: item.standard_cost,
          indirect_cost_pct: item.indirect_cost_pct,
          overhead_rate: item.overhead_rate,
          inventory_posting_group: item.inventory_posting_group,
          tracking: item.tracking,
          uom_conversions: opts.uom ? item.uom_conversions : {},
          gross_weight: item.gross_weight ?? null,
          net_weight: item.net_weight ?? null,
          unit_volume: item.unit_volume ?? null,
          item_type: item.item_type,
        },
        key.current,
      );
      const trade = tradeSettingsOf(item);
      made = await inventoryApi.setItemTradeSettings(book, made.id, {
        ...trade,
        purch_uom: opts.uom ? trade.purch_uom : null,
        sales_uom: opts.uom ? trade.sales_uom : null,
      });
      if (item.vat_prod_group) made = await inventoryApi.setItemVatProdGroup(book, made.id, item.vat_prod_group);
      if (item.allow_invoice_disc === false)
        made = await inventoryApi.updateItem(book, made.id, {
          ...updateOf(made),
          allow_invoice_disc: false,
          expected_version: made.version,
        });
      if (opts.attributes) {
        const map = await inventoryApi.itemAttributes(book, item.id);
        for (const [attr, valueId] of Object.entries(map)) {
          const value = await attributeValueOf(book, Number(attr), valueId);
          if (value) await inventoryApi.setItemAttribute(book, made.id, Number(attr), value);
        }
      }
      if (opts.translations) {
        const list = await translationsApi.list(book, { entity_kind: "item", entity_id: String(item.id) });
        if (list.length > 0)
          await translationsApi.put(
            book,
            list.map((t) => ({ ...t, entity_id: String(made.id) })),
          );
      }
      props.onCopied(made);
    } catch (e) {
      setError(errText(e));
    } finally {
      setBusy(false);
    }
  };

  return (
    <Dialog open={open} onOpenChange={(_, d) => !d.open && !busy && props.onClose()}>
      <DialogSurface className={s.narrow}>
        <DialogBody>
          <DialogTitle>Copy Item</DialogTitle>
          <DialogContent className={s.body}>
            {error && (
              <MessageBar intent="error">
                <MessageBarBody>{error}</MessageBarBody>
              </MessageBar>
            )}
            <Text className={s.section}>Options</Text>
            <div className={s.single}>
              <TextField label="Source Item No." value={item?.code ?? ""} readOnly />
              <TextField label="Target Item No." value={target} required onChange={setTarget} />
            </div>
            <Text className={s.section}>General</Text>
            {/* BACKEND-GAP(missing): Copy Item options Item Variants, Dimensions, Picture, Comments, Extended Texts, Item Vendors, BOM Components, Sales and Purchase Prices (page 729): no per-item endpoints for them. */}
            <FieldGrid
              left={
                <>
                  <SwitchField label="General Item Information" checked />
                  <SwitchField label="Units of Measure" checked={opts.uom} onChange={(v) => setOpts({ ...opts, uom: v })} />
                </>
              }
              right={
                <>
                  <SwitchField
                    label="Attributes"
                    checked={opts.attributes}
                    onChange={(v) => setOpts({ ...opts, attributes: v })}
                  />
                  <SwitchField
                    label="Translations"
                    checked={opts.translations}
                    onChange={(v) => setOpts({ ...opts, translations: v })}
                  />
                </>
              }
            />
          </DialogContent>
          <DialogActions>
            <Button appearance="primary" disabled={busy || !item || target.trim() === ""} onClick={() => void copy()}>
              OK
            </Button>
            <Button disabled={busy} onClick={props.onClose}>
              Cancel
            </Button>
          </DialogActions>
        </DialogBody>
      </DialogSurface>
    </Dialog>
  );
}

export function ApplyTemplateDialog(props: {
  book: string;
  item: Item | null;
  open: boolean;
  onClose: () => void;
  onApplied: (note: string | null) => void;
}) {
  const s = useStyles();
  const { book, item, open } = props;
  const loaded = useLoad(() => (open ? setupApi.itemTemplates(book) : Promise.resolve([] as ItemTemplate[])), [book, open]);
  const [picked, setPicked] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const templates = loaded.data ?? [];
  const current = templates.find((t) => t.code === picked) ?? templates[0] ?? null;

  useEffect(() => {
    if (!open) return;
    setPicked(null);
    setError(null);
  }, [open]);

  const apply = async (tpl: ItemTemplate) => {
    if (!item) return;
    setBusy(true);
    setError(null);
    try {
      let rec = await inventoryApi.item(book, item.id);
      if ((tpl.product_group ?? null) !== (rec.product_group ?? null) && tpl.product_group) {
        rec = await inventoryApi.updateItem(book, rec.id, {
          ...updateOf(rec),
          product_group: { set: tpl.product_group },
          expected_version: rec.version,
        });
      }
      if (tpl.category && tpl.category !== rec.category) {
        await inventoryApi.assignCategory(book, rec.id, tpl.category);
        rec = await inventoryApi.item(book, rec.id);
      }
      if (
        (tpl.base_uom && tpl.base_uom !== rec.base_uom) ||
        (tpl.costing_method && tpl.costing_method !== rec.costing_method)
      ) {
        rec = await inventoryApi.changeItemCosting(book, rec.id, {
          base_uom: tpl.base_uom || rec.base_uom,
          costing_method: tpl.costing_method || rec.costing_method,
        });
      }
      const note =
        JSON.stringify(tpl.tracking) !== JSON.stringify(rec.tracking)
          ? `Item Tracking Code ${trackingText(tpl.tracking) || "(none)"} from the template was not applied: the item tracking of an existing item cannot be changed.`
          : null;
      props.onApplied(note);
    } catch (e) {
      setError(errText(e));
    } finally {
      setBusy(false);
    }
  };

  const columns: Column<ItemTemplate>[] = [
    { id: "code", header: "Code", width: 100, render: (t) => t.code },
    { id: "name", header: "Description", width: 200, render: (t) => t.name },
    { id: "uom", header: "Base Unit of Measure", width: 100, render: (t) => t.base_uom },
    { id: "cat", header: "Item Category Code", width: 110, render: (t) => t.category ?? "" },
    { id: "pg", header: "Gen. Prod. Posting Group", width: 120, render: (t) => t.product_group ?? "" },
    { id: "cost", header: "Costing Method", width: 90, render: (t) => costingText(t.costing_method) },
    { id: "trk", header: "Item Tracking Code", width: 90, render: (t) => trackingText(t.tracking) },
  ];

  return (
    <Dialog open={open} onOpenChange={(_, d) => !d.open && !busy && props.onClose()}>
      <DialogSurface className={s.wide}>
        <DialogBody>
          <DialogTitle>Select a template</DialogTitle>
          <DialogContent className={s.body}>
            {(error || loaded.error) && (
              <MessageBar intent="error">
                <MessageBarBody>{error ?? loaded.error}</MessageBarBody>
              </MessageBar>
            )}
            {/* BACKEND-GAP(no-api): Item Tracking Code cannot be changed on an existing item, so Apply Template skips it (page 1383). */}
            <DataTable
              label="Item Templates"
              rows={templates}
              columns={columns}
              rowKey={(t) => t.code}
              selectedKey={current?.code ?? null}
              onSelect={(t) => setPicked(t.code)}
              onOpen={(t) => void apply(t)}
              emptyTitle="There are no item templates. Set them up in Item Templates."
            />
          </DialogContent>
          <DialogActions>
            <Button appearance="primary" disabled={busy || !current || !item} onClick={() => current && void apply(current)}>
              OK
            </Button>
            <Button disabled={busy} onClick={props.onClose}>
              Cancel
            </Button>
          </DialogActions>
        </DialogBody>
      </DialogSurface>
    </Dialog>
  );
}

export const attributeText = (v: AttributeValue | null | undefined): string => {
  if (!v) return "";
  if ("date" in v) return date(v.date);
  if ("integer" in v) return String(v.integer);
  if ("decimal" in v) return v.decimal;
  if ("option" in v) return v.option;
  return v.text;
};

export interface ItemAttributeRow {
  attribute: ItemAttribute;
  valueId: number;
  value: AttributeValue | null;
}

export interface ItemAttributesData {
  all: ItemAttribute[];
  values: Map<number, ItemAttributeValue[]>;
  rows: ItemAttributeRow[];
}

export async function loadItemAttributes(book: string, itemId: number): Promise<ItemAttributesData> {
  const [all, map] = await Promise.all([inventoryApi.attributes(book), inventoryApi.itemAttributes(book, itemId)]);
  const lists = await Promise.all(all.map((a) => inventoryApi.attributeValues(book, a.system_id)));
  const values = new Map(all.map((a, n) => [a.system_id, lists[n]]));
  const rows = Object.entries(map).flatMap(([attr, valueId]) => {
    const attribute = all.find((a) => a.system_id === Number(attr));
    if (!attribute) return [];
    const value = values.get(attribute.system_id)?.find((v) => v.system_id === valueId)?.value ?? null;
    return [{ attribute, valueId, value }];
  });
  rows.sort((a, b) => a.attribute.name.localeCompare(b.attribute.name));
  return { all, values, rows };
}

export function ItemAttributesFacts(props: { data: ItemAttributesData | null }) {
  const rows = props.data?.rows ?? [];
  if (rows.length === 0) return <NothingToShow />;
  return (
    <FactRows
      rows={rows.map((r) => [
        r.attribute.name,
        `${attributeText(r.value)}${r.attribute.unit_of_measure ? ` ${r.attribute.unit_of_measure}` : ""}`,
      ])}
    />
  );
}

const valueFromText = (attr: ItemAttribute, raw: string): AttributeValue | null => {
  const t = raw.trim();
  if (t === "") return null;
  switch (attr.attribute_type) {
    case "option":
      return { option: t };
    case "text":
      return { text: t };
    case "integer":
      return /^-?\d+$/.test(t) ? { integer: Number(t) } : null;
    case "decimal":
      return isDecimal(t) ? { decimal: t } : null;
    case "date":
      return /^\d{4}-\d{2}-\d{2}$/.test(t) ? { date: t } : null;
  }
};

const rawOf = (v: AttributeValue | null) => {
  if (!v) return "";
  if ("integer" in v) return String(v.integer);
  return Object.values(v)[0] as string;
};

export function ItemAttributesDialog(props: {
  book: string;
  item: Item | null;
  open: boolean;
  onClose: () => void;
  onChanged: () => void;
}) {
  const s = useStyles();
  const { book, item, open } = props;
  const [n, setN] = useState(0);
  const loaded = useLoad(
    () => (open && item ? loadItemAttributes(book, item.id) : Promise.resolve(null)),
    [book, item?.id, open, n],
  );
  const [edits, setEdits] = useState<Record<number, string>>({});
  const [newAttr, setNewAttr] = useState("");
  const [newValue, setNewValue] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const data = loaded.data;

  useEffect(() => {
    if (!open) return;
    setEdits({});
    setNewAttr("");
    setNewValue("");
    setError(null);
  }, [open, item?.id]);

  const run = async (f: () => Promise<unknown>) => {
    setBusy(true);
    setError(null);
    try {
      await f();
      setN((x) => x + 1);
      props.onChanged();
    } catch (e) {
      setError(errText(e));
    } finally {
      setBusy(false);
    }
  };

  const optionChoices = (a: ItemAttribute) =>
    (data?.values.get(a.system_id) ?? [])
      .filter((v) => !v.blocked && "option" in v.value)
      .map((v) => ({ value: rawOf(v.value), text: rawOf(v.value) }));

  const save = (a: ItemAttribute, raw: string) => {
    if (!item) return;
    const value = valueFromText(a, raw);
    if (!value) {
      setError(`Enter a valid ${a.attribute_type} value for ${a.name}.`);
      return;
    }
    void run(() => inventoryApi.setItemAttribute(book, item.id, a.system_id, value));
  };

  const editor = (a: ItemAttribute, value: string, onChange: (v: string) => void, onCommit?: () => void, label = a.name) =>
    a.attribute_type === "option" ? (
      <CellChoice label={label} value={value} choices={optionChoices(a)} onChange={onChange} />
    ) : (
      <CellText
        label={label}
        value={value}
        date={a.attribute_type === "date"}
        number={a.attribute_type === "integer" || a.attribute_type === "decimal"}
        invalid={value.trim() !== "" && !valueFromText(a, value)}
        onChange={onChange}
        onCommit={onCommit}
      />
    );

  const columns: Column<ItemAttributeRow>[] = [
    { id: "attr", header: "Attribute", width: 180, render: (r) => r.attribute.name },
    {
      id: "value",
      header: "Value",
      width: 220,
      render: (r) => {
        const v = edits[r.attribute.system_id] ?? rawOf(r.value);
        return editor(
          r.attribute,
          v,
          (next) => {
            setEdits({ ...edits, [r.attribute.system_id]: next });
            if (r.attribute.attribute_type === "option") save(r.attribute, next);
          },
          () => {
            if (v !== rawOf(r.value)) save(r.attribute, v);
          },
        );
      },
    },
    { id: "uom", header: "Unit of Measure", width: 110, render: (r) => r.attribute.unit_of_measure },
    {
      id: "del",
      header: "",
      width: 50,
      render: (r) => (
        <Button
          appearance="subtle"
          size="small"
          icon={<DeleteRegular />}
          aria-label={`Remove ${r.attribute.name}`}
          disabled={busy}
          onClick={() => item && void run(() => inventoryApi.removeItemAttribute(book, item.id, r.attribute.system_id))}
        />
      ),
    },
  ];

  const assigned = new Set((data?.rows ?? []).map((r) => r.attribute.system_id));
  const free = (data?.all ?? []).filter((a) => !a.blocked && !assigned.has(a.system_id));
  const adding = free.find((a) => String(a.system_id) === newAttr) ?? null;

  return (
    <Dialog open={open} onOpenChange={(_, d) => !d.open && !busy && props.onClose()}>
      <DialogSurface className={s.wide}>
        <DialogBody>
          <DialogTitle>{`Item Attribute Values · ${item?.code ?? ""} - ${item?.name ?? ""}`}</DialogTitle>
          <DialogContent className={s.body}>
            {(error || loaded.error) && (
              <MessageBar intent="error">
                <MessageBarBody>{error ?? loaded.error}</MessageBarBody>
              </MessageBar>
            )}
            {data && data.all.length === 0 && (
              <MessageBar intent="info">
                <MessageBarBody>No item attributes are set up yet.</MessageBarBody>
              </MessageBar>
            )}
            <DataTable
              label="Item Attribute Values"
              rows={data?.rows ?? []}
              columns={columns}
              rowKey={(r) => r.attribute.system_id}
              selectedKey={null}
              onSelect={() => undefined}
              emptyTitle="This item has no attributes."
            />
            {free.length > 0 && (
              <div className={s.addRow}>
                <CellChoice
                  label="New attribute"
                  value={newAttr}
                  choices={free.map((a) => ({ value: String(a.system_id), text: a.name }))}
                  onChange={(v) => {
                    setNewAttr(v);
                    setNewValue("");
                  }}
                />
                {adding ? editor(adding, newValue, setNewValue, undefined, "New attribute value") : <span />}
                <Button
                  disabled={busy || !adding || !valueFromText(adding, newValue)}
                  onClick={() => {
                    if (!adding || !item) return;
                    const value = valueFromText(adding, newValue);
                    if (!value) return;
                    void run(async () => {
                      await inventoryApi.setItemAttribute(book, item.id, adding.system_id, value);
                      setNewAttr("");
                      setNewValue("");
                    });
                  }}
                >
                  Add
                </Button>
              </div>
            )}
          </DialogContent>
          <DialogActions>
            <Button appearance="primary" disabled={busy} onClick={props.onClose}>
              Close
            </Button>
          </DialogActions>
        </DialogBody>
      </DialogSurface>
    </Dialog>
  );
}

export function ItemStatisticsDialog(props: { book: string; item: Item | null; open: boolean; onClose: () => void }) {
  const s = useStyles();
  const { book, item, open } = props;
  const [range, setRange] = useState({ from: yearStart(today()), to: today() });
  const stats = useLoad(
    () =>
      open && item && range.from && range.to
        ? inventoryApi.itemStats(book, item.id, { from: range.from, to: range.to })
        : Promise.resolve(null),
    [book, item?.id, open, range.from, range.to],
  );
  const st = stats.data;
  return (
    <Dialog open={open} onOpenChange={(_, d) => !d.open && props.onClose()}>
      <DialogSurface className={s.narrow}>
        <DialogBody>
          <DialogTitle>{`Item Statistics · ${item?.code ?? ""} - ${item?.name ?? ""}`}</DialogTitle>
          <DialogContent className={s.body}>
            {stats.error && (
              <MessageBar intent="error">
                <MessageBarBody>{stats.error}</MessageBarBody>
              </MessageBar>
            )}
            <FieldGrid
              left={
                <>
                  <TextField label="From" type="date" value={range.from} onChange={(v) => setRange({ ...range, from: v })} />
                  <TextField label="To" type="date" value={range.to} onChange={(v) => setRange({ ...range, to: v })} />
                </>
              }
            />
            <Text className={s.section}>Sales</Text>
            {st ? (
              <FactRows
                rows={[
                  ["Quantity Sold", st.quantity_sold],
                  ["Sales (LCY)", amount(st.revenue)],
                  ["COGS (LCY)", amount(st.cost_of_sales)],
                  ["Profit (LCY)", amount(st.margin)],
                  ["Profit %", st.margin_pct],
                ]}
              />
            ) : (
              <NothingToShow />
            )}
            <Text className={s.section}>Purchases and Inventory</Text>
            {st ? (
              <FactRows
                rows={[
                  ["Quantity Purchased", st.quantity_purchased],
                  ["Purchase Cost", amount(st.purchase_cost)],
                  ["Quantity Adjusted", st.quantity_adjusted],
                  ["Inventory", st.on_hand],
                  ["Inventory Value", amount(st.inventory_value)],
                  ["Unit Cost", amount(st.unit_cost)],
                  ["Last Direct Cost", amount(st.last_direct_cost)],
                ]}
              />
            ) : (
              <NothingToShow />
            )}
          </DialogContent>
          <DialogActions>
            <Button appearance="primary" onClick={props.onClose}>
              Close
            </Button>
          </DialogActions>
        </DialogBody>
      </DialogSurface>
    </Dialog>
  );
}
