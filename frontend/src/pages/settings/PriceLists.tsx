import { useState } from "react";
import { Link, MessageBar, MessageBarBody, makeStyles } from "@fluentui/react-components";
import {
  AddRegular,
  ArrowUndoRegular,
  CheckmarkCircleRegular,
  DeleteRegular,
  DismissCircleRegular,
  EditRegular,
  OpenRegular,
} from "@fluentui/react-icons";
import { useNavigate, useParams, useSearchParams } from "react-router-dom";
import { arApApi, type Party } from "../../api/arAp";
import { inventoryApi, type Item } from "../../api/inventory";
import {
  setupApi,
  type PriceAmountType,
  type PriceAsset,
  type PriceListCard,
  type PriceListHeader,
  type PriceListHeaderInput,
  type PriceListLine,
  type PriceListLineInput,
  type PriceListStatus,
  type PriceSource,
  type TradeSide,
} from "../../api/setup";
import { amount, date, label } from "../../lib/format";
import { useLoad } from "../../lib/useLoad";
import { CardPage } from "../../templates/CardPage";
import { ActionBar } from "../../templates/parts/ActionBar";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FastTab } from "../../templates/parts/FastTab";
import { FieldGrid, SwitchField, TextField } from "../../templates/parts/Field";
import { RecordDialog, SetupList, bool, num, opt, str, type Form, type SetupField } from "./SetupList";

const useStyles = makeStyles({ link: { fontWeight: "inherit" } });

const yes = (v: boolean, l: string) => <SwitchField label={l} checked={v} />;

const SIDE = {
  sales: {
    party: "Customer",
    parties: "Customers",
    lists: "Sales Price Lists",
    list: "Sales Price List",
    route: "sales-price-lists",
    price: "Unit Price",
    prices: "Sales Prices",
    discounts: "Sales Line Discounts",
  },
  purchase: {
    party: "Vendor",
    parties: "Vendors",
    lists: "Purchase Price Lists",
    list: "Purchase Price List",
    route: "purchase-price-lists",
    price: "Direct Unit Cost",
    prices: "Purchase Prices",
    discounts: "Purchase Line Discounts",
  },
} as const;

const AMOUNT_TEXT: Record<PriceAmountType, string> = { any: "Price & Discount", price: "Price", discount: "Discount" };

function usePriceRefs(book: string, side: TradeSide) {
  const loaded = useLoad(
    () => Promise.all([arApApi.parties(book, side === "sales" ? "customer" : "vendor"), inventoryApi.items(book)]),
    [book, side],
  );
  const [parties, items]: [Party[], Item[]] = loaded.data ?? [[], []];
  const partyCode = new Map(parties.map((p) => [p.system_id, p.document_no]));
  const itemCode = new Map(items.map((i) => [i.id, i.code]));
  const itemName = new Map(items.map((i) => [i.id, i.name]));
  const t = SIDE[side];
  const sourceType = (s: PriceSource) =>
    s === "all"
      ? `All ${t.parties}`
      : "party" in s
        ? t.party
        : "price_group" in s
          ? `${t.party} Price Group`
          : `${t.party} Disc. Group`;
  const sourceNo = (s: PriceSource) =>
    s === "all" ? "" : "party" in s ? (partyCode.get(s.party) ?? "") : "price_group" in s ? s.price_group : s.disc_group;
  const assetType = (a: PriceAsset) => ("item" in a ? "Item" : "Item Discount Group");
  const assetNo = (a: PriceAsset) => ("item" in a ? (itemCode.get(a.item) ?? "") : a.item_disc_group);
  const assetName = (a: PriceAsset) => ("item" in a ? (itemName.get(a.item) ?? "") : "");
  const sourceChoices = [
    { value: "all", text: `All ${t.parties}` },
    { value: "party", text: t.party },
    ...(side === "sales"
      ? [
          { value: "price_group", text: `${t.party} Price Group` },
          { value: "disc_group", text: `${t.party} Disc. Group` },
        ]
      : []),
  ];
  const sourceFields = (prefix = ""): SetupField[] => [
    { key: `${prefix}stype`, label: "Assign-to Type", kind: "choice", choices: sourceChoices },
    {
      key: `${prefix}sparty`,
      label: "Assign-to No.",
      kind: "lookup",
      required: true,
      options: parties.map((p) => ({ id: p.system_id, code: p.document_no, name: p.name })),
      when: (f) => f[`${prefix}stype`] === "party",
    },
    {
      key: `${prefix}sgroup`,
      label: "Assign-to No.",
      required: true,
      when: (f) => f[`${prefix}stype`] === "price_group" || f[`${prefix}stype`] === "disc_group",
    },
  ];
  const sourceOf = (f: Form, prefix = ""): PriceSource => {
    const type = str(f, `${prefix}stype`);
    if (type === "party" && num(f, `${prefix}sparty`) !== null) return { party: num(f, `${prefix}sparty`) ?? 0 };
    if (type === "price_group") return { price_group: str(f, `${prefix}sgroup`).toUpperCase() };
    if (type === "disc_group") return { disc_group: str(f, `${prefix}sgroup`).toUpperCase() };
    return "all";
  };
  const sourceForm = (s: PriceSource, prefix = ""): Form =>
    s === "all"
      ? { [`${prefix}stype`]: "all", [`${prefix}sparty`]: null, [`${prefix}sgroup`]: "" }
      : "party" in s
        ? { [`${prefix}stype`]: "party", [`${prefix}sparty`]: s.party, [`${prefix}sgroup`]: "" }
        : "price_group" in s
          ? { [`${prefix}stype`]: "price_group", [`${prefix}sparty`]: null, [`${prefix}sgroup`]: s.price_group }
          : { [`${prefix}stype`]: "disc_group", [`${prefix}sparty`]: null, [`${prefix}sgroup`]: s.disc_group };
  const itemOptions = items.map((i) => ({ id: i.id, code: i.code, name: i.name }));
  return { loaded, t, sourceType, sourceNo, assetType, assetNo, assetName, sourceFields, sourceOf, sourceForm, itemOptions, partyCode };
}

const amountField: SetupField = {
  key: "amount",
  label: "Defines",
  kind: "choice",
  choices: [
    { value: "any", text: AMOUNT_TEXT.any },
    { value: "price", text: AMOUNT_TEXT.price },
    { value: "discount", text: AMOUNT_TEXT.discount },
  ],
};

function headerFields(refs: ReturnType<typeof usePriceRefs>): SetupField[] {
  return [
    { key: "code", label: "Code", required: true, createOnly: true },
    { key: "description", label: "Description" },
    ...refs.sourceFields(),
    amountField,
    { key: "currency", label: "Currency Code" },
    { key: "from", label: "Starting Date", kind: "date" },
    { key: "to", label: "Ending Date", kind: "date" },
    { key: "vat", label: "Price Includes VAT", kind: "bool" },
    { key: "ld", label: "Allow Line Disc.", kind: "bool" },
    { key: "id", label: "Allow Invoice Disc.", kind: "bool" },
    { key: "upd", label: "Allow Updating Defaults", kind: "bool" },
  ];
}

function headerForm(refs: ReturnType<typeof usePriceRefs>, h: PriceListHeader | null): Form {
  return {
    code: h?.code ?? "",
    description: h?.description ?? "",
    ...refs.sourceForm(h?.source ?? "all"),
    amount: h?.amount_type ?? "any",
    currency: h?.currency ?? "",
    from: h?.starting_date ?? "",
    to: h?.ending_date ?? "",
    vat: h?.price_includes_vat ?? false,
    ld: h?.allow_line_disc ?? true,
    id: h?.allow_invoice_disc ?? true,
    upd: h?.allow_updating_defaults ?? false,
  };
}

function headerInput(refs: ReturnType<typeof usePriceRefs>, side: TradeSide, f: Form, code?: string): PriceListHeaderInput {
  return {
    code: code ?? str(f, "code").toUpperCase(),
    description: str(f, "description"),
    price_type: side,
    source: refs.sourceOf(f),
    amount_type: (str(f, "amount") || "any") as PriceAmountType,
    currency: opt(f, "currency")?.toUpperCase() ?? null,
    starting_date: opt(f, "from"),
    ending_date: opt(f, "to"),
    price_includes_vat: bool(f, "vat"),
    allow_line_disc: bool(f, "ld"),
    allow_invoice_disc: bool(f, "id"),
    allow_updating_defaults: bool(f, "upd"),
  };
}

export function PriceListsPage(props: { side: TradeSide }) {
  const s = useStyles();
  const { book = "" } = useParams();
  const navigate = useNavigate();
  const [n, setN] = useState(0);
  const loaded = useLoad(() => setupApi.priceLists(book, props.side), [book, props.side, n]);
  const refs = usePriceRefs(book, props.side);
  const t = SIDE[props.side];
  const open = (code: string) => navigate(`/b/${encodeURIComponent(book)}/settings/${t.route}/${encodeURIComponent(code)}`);
  const columns: Column<PriceListHeader>[] = [
    {
      id: "code",
      header: "Code",
      width: 120,
      render: (h) => (
        <Link className={s.link} onClick={() => open(h.code)}>
          {h.code}
        </Link>
      ),
    },
    { id: "desc", header: "Description", width: 240, render: (h) => h.description },
    { id: "status", header: "Status", width: 80, render: (h) => label(h.status) },
    { id: "stype", header: "Assign-to Type", width: 140, render: (h) => refs.sourceType(h.source) },
    { id: "sno", header: "Assign-to No.", width: 110, render: (h) => refs.sourceNo(h.source) },
    { id: "amount", header: "Defines", width: 120, render: (h) => AMOUNT_TEXT[h.amount_type] },
    { id: "cur", header: "Currency Code", width: 80, render: (h) => h.currency ?? "" },
    { id: "from", header: "Starting Date", width: 95, render: (h) => date(h.starting_date) },
    { id: "to", header: "Ending Date", width: 95, render: (h) => date(h.ending_date) },
  ];
  return (
    <SetupList<PriceListHeader>
      title={t.lists}
      rows={loaded.data ?? []}
      rowKey={(h) => h.code}
      columns={columns}
      search={(h) => `${h.code} ${h.description} ${refs.sourceNo(h.source)}`}
      fields={headerFields(refs)}
      toForm={(h) => headerForm(refs, h)}
      onCreate={async (f) => {
        const made = await setupApi.createPriceList(book, headerInput(refs, props.side, f));
        open(made.code);
      }}
      onDelete={(h) => setupApi.deletePriceList(book, h.code)}
      deleteText={(h) => `Delete price list ${h.code} and all its lines?`}
      groups={(c) => [
        {
          label: "Price List",
          actions: [{ label: "Open", icon: <OpenRegular />, disabled: !c, onClick: () => c && open(c.code) }],
        },
      ]}
      reload={() => setN((x) => x + 1)}
      loading={(loaded.loading && !loaded.data) || (refs.loaded.loading && !refs.loaded.data)}
      error={loaded.error ?? refs.loaded.error}
    />
  );
}

function lineFields(refs: ReturnType<typeof usePriceRefs>, h: PriceListHeader): SetupField[] {
  const price = (f: Form) => f.ptype !== "group" && f.amount !== "discount";
  const disc = (f: Form) => f.amount !== "price";
  const product: SetupField[] = [
    {
      key: "ptype",
      label: "Product Type",
      kind: "choice",
      choices: [
        { value: "item", text: "Item" },
        { value: "group", text: "Item Discount Group" },
      ],
      derive: (v): Form => (v === "group" ? { amount: "discount" } : {}),
    },
    { key: "item", label: "Product No.", kind: "lookup", options: refs.itemOptions, required: true, when: (f) => f.ptype !== "group" },
    { key: "dgroup", label: "Product No.", required: true, when: (f) => f.ptype === "group" },
    { key: "uom", label: "Unit of Measure Code", when: (f) => f.ptype !== "group" },
    { key: "min", label: "Minimum Quantity", kind: "decimal" },
  ];
  const defines: SetupField[] = h.amount_type === "any" ? [{ ...amountField, when: (f) => f.ptype !== "group" }] : [];
  const amounts: SetupField[] = [
    { key: "price", label: refs.t.price, kind: "decimal", required: true, when: price },
    { key: "pct", label: "Line Discount %", kind: "decimal", required: true, when: disc },
  ];
  const own: SetupField[] = h.allow_updating_defaults
    ? [
        ...refs.sourceFields("l"),
        { key: "currency", label: "Currency Code" },
        { key: "from", label: "Starting Date", kind: "date" },
        { key: "to", label: "Ending Date", kind: "date" },
        { key: "vat", label: "Price Includes VAT", kind: "bool" },
        { key: "ld", label: "Allow Line Disc.", kind: "bool" },
        { key: "id", label: "Allow Invoice Disc.", kind: "bool" },
      ]
    : [];
  return [...product, ...defines, ...amounts, ...own];
}

function lineForm(refs: ReturnType<typeof usePriceRefs>, h: PriceListHeader, l: PriceListLine | null): Form {
  return {
    ptype: l && "item_disc_group" in l.asset ? "group" : "item",
    item: l && "item" in l.asset ? l.asset.item : null,
    dgroup: l && "item_disc_group" in l.asset ? l.asset.item_disc_group : "",
    uom: l?.uom ?? "",
    min: l?.min_quantity ?? "0",
    amount: l?.amount_type ?? (h.amount_type === "any" ? "price" : h.amount_type),
    price: l?.unit_price ?? "",
    pct: l?.line_discount_pct ?? "0",
    ...refs.sourceForm(l?.source ?? h.source, "l"),
    currency: l?.currency ?? h.currency ?? "",
    from: l?.starting_date ?? h.starting_date ?? "",
    to: l?.ending_date ?? h.ending_date ?? "",
    vat: l?.price_includes_vat ?? h.price_includes_vat,
    ld: l?.allow_line_disc ?? h.allow_line_disc,
    id: l?.allow_invoice_disc ?? h.allow_invoice_disc,
  };
}

function lineInput(refs: ReturnType<typeof usePriceRefs>, h: PriceListHeader, f: Form): PriceListLineInput {
  const group = str(f, "ptype") === "group";
  const amountType = (group ? "discount" : h.amount_type === "any" ? str(f, "amount") || "any" : h.amount_type) as PriceAmountType;
  const own = h.allow_updating_defaults;
  return {
    asset: group ? { item_disc_group: str(f, "dgroup").toUpperCase() } : { item: num(f, "item") ?? 0 },
    uom: group ? null : (opt(f, "uom")?.toUpperCase() ?? null),
    min_quantity: str(f, "min") || "0",
    amount_type: amountType,
    unit_price: amountType === "discount" ? "0" : str(f, "price") || "0",
    line_discount_pct: amountType === "price" ? "0" : str(f, "pct") || "0",
    source: own ? refs.sourceOf(f, "l") : null,
    currency: own ? (opt(f, "currency")?.toUpperCase() ?? null) : null,
    starting_date: own ? opt(f, "from") : null,
    ending_date: own ? opt(f, "to") : null,
    allow_line_disc: own ? bool(f, "ld") : null,
    allow_invoice_disc: own ? bool(f, "id") : null,
    price_includes_vat: own ? bool(f, "vat") : null,
  };
}

export function PriceListCardPage(props: { side: TradeSide }) {
  const { book = "", code = "" } = useParams();
  const navigate = useNavigate();
  const [n, setN] = useState(0);
  const loaded = useLoad(() => setupApi.priceList(book, code), [book, code, n]);
  const refs = usePriceRefs(book, props.side);
  const t = SIDE[props.side];
  const [rec, setRec] = useState<PriceListCard | null>(null);
  const shown = rec ?? loaded.data;
  const [selected, setSelected] = useState<number | null>(null);
  const [editing, setEditing] = useState(false);
  const [lineDialog, setLineDialog] = useState<{ line: PriceListLine | null } | null>(null);
  const [deleting, setDeleting] = useState<"list" | "line" | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const run = async (work: () => Promise<PriceListCard | null>) => {
    setBusy(true);
    setError(null);
    try {
      const next = await work();
      if (next) setRec(next);
      else {
        setRec(null);
        setN((x) => x + 1);
      }
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };
  const status = (s: PriceListStatus) => run(() => setupApi.setPriceListStatus(book, code, s));
  const draft = shown?.status === "draft";
  const current = shown?.lines.find((l) => l.line_no === selected) ?? shown?.lines[0] ?? null;

  const columns: Column<PriceListLine>[] = shown
    ? [
        { id: "ptype", header: "Product Type", width: 130, render: (l) => refs.assetType(l.asset) },
        { id: "pno", header: "Product No.", width: 110, render: (l) => refs.assetNo(l.asset) },
        { id: "desc", header: "Description", width: 200, render: (l) => refs.assetName(l.asset) },
        ...(shown.allow_updating_defaults
          ? [
              { id: "stype", header: "Assign-to Type", width: 130, render: (l: PriceListLine) => refs.sourceType(l.source) },
              { id: "sno", header: "Assign-to No.", width: 100, render: (l: PriceListLine) => refs.sourceNo(l.source) },
              { id: "cur", header: "Currency Code", width: 80, render: (l: PriceListLine) => l.currency ?? "" },
              { id: "from", header: "Starting Date", width: 95, render: (l: PriceListLine) => date(l.starting_date) },
              { id: "to", header: "Ending Date", width: 95, render: (l: PriceListLine) => date(l.ending_date) },
            ]
          : []),
        { id: "uom", header: "Unit of Measure Code", width: 90, render: (l) => l.uom ?? "" },
        { id: "min", header: "Minimum Quantity", width: 90, align: "end", render: (l) => l.min_quantity },
        ...(shown.amount_type === "any"
          ? [{ id: "amount", header: "Defines", width: 120, render: (l: PriceListLine) => AMOUNT_TEXT[l.amount_type] }]
          : []),
        ...(shown.amount_type !== "discount"
          ? [
              {
                id: "price",
                header: t.price,
                width: 100,
                align: "end" as const,
                render: (l: PriceListLine) => (l.amount_type === "discount" ? "" : amount(l.unit_price)),
              },
            ]
          : []),
        ...(shown.amount_type !== "price"
          ? [
              {
                id: "pct",
                header: "Line Discount %",
                width: 90,
                align: "end" as const,
                render: (l: PriceListLine) => (l.amount_type === "price" ? "" : l.line_discount_pct),
              },
            ]
          : []),
        { id: "ld", header: "Allow Line Disc.", width: 70, render: (l) => yes(l.allow_line_disc, "Allow Line Disc.") },
        { id: "id", header: "Allow Invoice Disc.", width: 70, render: (l) => yes(l.allow_invoice_disc, "Allow Invoice Disc.") },
      ]
    : [];

  return (
    <CardPage
      caption={t.list}
      title={shown ? `${shown.code} · ${shown.description}` : t.list}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
      onRetry={() => setN((x) => x + 1)}
      groups={
        shown
          ? [
              {
                label: "Process",
                actions: [
                  {
                    label: "Activate",
                    icon: <CheckmarkCircleRegular />,
                    disabled: busy || shown.status === "active",
                    onClick: () => void status("active"),
                  },
                  {
                    label: "Set to Draft",
                    icon: <ArrowUndoRegular />,
                    disabled: busy || shown.status === "draft",
                    onClick: () => void status("draft"),
                  },
                  {
                    label: "Deactivate",
                    icon: <DismissCircleRegular />,
                    disabled: busy || shown.status !== "active",
                    onClick: () => void status("inactive"),
                  },
                ],
              },
              {
                label: "Manage",
                actions: [
                  { label: "Edit", icon: <EditRegular />, disabled: busy || !draft, onClick: () => setEditing(true) },
                  {
                    label: "Delete",
                    icon: <DeleteRegular />,
                    disabled: busy || shown.status === "active",
                    onClick: () => setDeleting("list"),
                  },
                ],
              },
            ]
          : undefined
      }
    >
      {error && (
        <MessageBar intent="error">
          <MessageBarBody>{error}</MessageBarBody>
        </MessageBar>
      )}
      {shown && !draft && (
        <MessageBar intent="info">
          <MessageBarBody>
            {shown.status === "active"
              ? "This price list is active and used on documents. Set it to draft to change it."
              : "This price list is inactive and not used. Set it to draft to change it."}
          </MessageBarBody>
        </MessageBar>
      )}
      {shown && (
        <>
          <FastTab title="General">
            <FieldGrid
              left={
                <>
                  <TextField label="Code" value={shown.code} readOnly />
                  <TextField label="Description" value={shown.description} readOnly />
                  <TextField label="Assign-to Type" value={refs.sourceType(shown.source)} readOnly />
                  <TextField label="Assign-to No." value={refs.sourceNo(shown.source)} readOnly />
                  <TextField label="Currency Code" value={shown.currency ?? ""} readOnly />
                  <TextField label="Starting Date" value={date(shown.starting_date)} readOnly />
                  <TextField label="Ending Date" value={date(shown.ending_date)} readOnly />
                </>
              }
              right={
                <>
                  <TextField label="Status" value={label(shown.status)} readOnly />
                  <TextField label="Defines" value={AMOUNT_TEXT[shown.amount_type]} readOnly />
                  {yes(shown.price_includes_vat, "Price Includes VAT")}
                  {yes(shown.allow_line_disc, "Allow Line Disc.")}
                  {yes(shown.allow_invoice_disc, "Allow Invoice Disc.")}
                  {yes(shown.allow_updating_defaults, "Allow Updating Defaults")}
                </>
              }
            />
          </FastTab>
          <FastTab title="Lines">
            <ActionBar
              part
              groups={[
                {
                  label: "Line",
                  actions: [
                    { label: "New Line", icon: <AddRegular />, disabled: busy || !draft, onClick: () => setLineDialog({ line: null }) },
                    {
                      label: "Edit Line",
                      icon: <EditRegular />,
                      disabled: busy || !draft || !current,
                      onClick: () => current && setLineDialog({ line: current }),
                    },
                    {
                      label: "Delete Line",
                      icon: <DeleteRegular />,
                      disabled: busy || !draft || !current,
                      onClick: () => setDeleting("line"),
                    },
                  ],
                },
              ]}
            />
            <DataTable
              label="Lines"
              rows={shown.lines}
              columns={columns}
              rowKey={(l) => l.line_no}
              selectedKey={current?.line_no ?? null}
              onSelect={(l) => setSelected(l.line_no)}
            />
          </FastTab>
          <RecordDialog
            open={editing}
            title={`Edit ${t.list} ${shown.code}`}
            fields={headerFields(refs)}
            initial={headerForm(refs, shown)}
            editing
            onSave={async (f) => {
              const next = await setupApi.updatePriceList(book, code, headerInput(refs, props.side, f, shown.code));
              setRec(next);
              setEditing(false);
            }}
            onClose={() => setEditing(false)}
          />
          <RecordDialog
            open={lineDialog !== null}
            title={lineDialog?.line ? `Edit line ${lineDialog.line.line_no}` : "New Line"}
            fields={lineFields(refs, shown)}
            initial={lineForm(refs, shown, lineDialog?.line ?? null)}
            editing={lineDialog?.line != null}
            onSave={async (f) => {
              const body = lineInput(refs, shown, f);
              const saved = lineDialog?.line
                ? await setupApi.updatePriceListLine(book, code, lineDialog.line.line_no, body)
                : await setupApi.addPriceListLine(book, code, body);
              setLineDialog(null);
              setSelected(saved.line_no);
              setRec(await setupApi.priceList(book, code));
            }}
            onClose={() => setLineDialog(null)}
          />
          <ConfirmDialog
            open={deleting !== null}
            title={deleting === "list" ? `Delete ${t.list}` : "Delete Line"}
            busy={busy}
            yesLabel="Delete"
            noLabel="Cancel"
            onYes={() => {
              const what = deleting;
              setDeleting(null);
              if (what === "list")
                void run(async () => {
                  await setupApi.deletePriceList(book, code);
                  navigate(`/b/${encodeURIComponent(book)}/settings/${t.route}`);
                  return shown;
                });
              else if (current)
                void run(async () => {
                  await setupApi.deletePriceListLine(book, code, current.line_no);
                  setSelected(null);
                  return setupApi.priceList(book, code);
                });
            }}
            onNo={() => setDeleting(null)}
          >
            {deleting === "list"
              ? `Delete price list ${shown.code} and all its lines?`
              : current
                ? `Delete the line for ${refs.assetNo(current.asset)}?`
                : ""}
          </ConfirmDialog>
        </>
      )}
    </CardPage>
  );
}

export function PriceLinesPage(props: { side: TradeSide; defines: "price" | "discount" }) {
  const s = useStyles();
  const { book = "" } = useParams();
  const navigate = useNavigate();
  const [params] = useSearchParams();
  const only = params.get("party") ? Number(params.get("party")) : null;
  const loaded = useLoad(() => setupApi.priceListLines(book, props.side), [book, props.side]);
  const refs = usePriceRefs(book, props.side);
  const t = SIDE[props.side];
  const open = (l: PriceListLine) =>
    navigate(`/b/${encodeURIComponent(book)}/settings/${t.route}/${encodeURIComponent(l.list_code)}`);
  const price = props.defines === "price";
  const rows = (loaded.data ?? []).filter(
    (l) =>
      (price ? l.amount_type !== "discount" : l.amount_type !== "price") &&
      (only === null || (l.source !== "all" && "party" in l.source && l.source.party === only)),
  );
  const columns: Column<PriceListLine>[] = [
    {
      id: "list",
      header: "Price List Code",
      width: 110,
      render: (l) => (
        <Link className={s.link} onClick={() => open(l)}>
          {l.list_code}
        </Link>
      ),
    },
    { id: "status", header: "Status", width: 80, render: (l) => label(l.status) },
    { id: "stype", header: "Assign-to Type", width: 130, render: (l) => refs.sourceType(l.source) },
    { id: "sno", header: "Assign-to No.", width: 100, render: (l) => refs.sourceNo(l.source) },
    { id: "ptype", header: "Product Type", width: 130, render: (l) => refs.assetType(l.asset) },
    { id: "pno", header: "Product No.", width: 110, render: (l) => refs.assetNo(l.asset) },
    { id: "uom", header: "Unit of Measure Code", width: 90, render: (l) => l.uom ?? "" },
    { id: "min", header: "Minimum Quantity", width: 90, align: "end", render: (l) => l.min_quantity },
    price
      ? { id: "price", header: t.price, width: 100, align: "end", render: (l) => amount(l.unit_price) }
      : { id: "pct", header: "Line Discount %", width: 90, align: "end", render: (l) => l.line_discount_pct },
    { id: "cur", header: "Currency Code", width: 80, render: (l) => l.currency ?? "" },
    { id: "from", header: "Starting Date", width: 95, render: (l) => date(l.starting_date) },
    { id: "to", header: "Ending Date", width: 95, render: (l) => date(l.ending_date) },
  ];
  return (
    <SetupList<PriceListLine>
      caption={only !== null ? (refs.partyCode.get(only) ?? "") : undefined}
      title={price ? t.prices : t.discounts}
      rows={rows}
      rowKey={(l) => `${l.list_code}/${l.line_no}`}
      columns={columns}
      search={(l) => `${l.list_code} ${refs.assetNo(l.asset)} ${refs.sourceNo(l.source)}`}
      fields={[]}
      toForm={() => ({})}
      groups={(c) => [
        {
          label: "Price List",
          actions: [
            { label: "Open Price List", icon: <OpenRegular />, disabled: !c, onClick: () => c && open(c) },
            {
              label: t.lists,
              icon: <OpenRegular />,
              onClick: () => navigate(`/b/${encodeURIComponent(book)}/settings/${t.route}`),
            },
          ],
        },
      ]}
      reload={() => undefined}
      loading={(loaded.loading && !loaded.data) || (refs.loaded.loading && !refs.loaded.data)}
      error={loaded.error ?? refs.loaded.error}
    />
  );
}
