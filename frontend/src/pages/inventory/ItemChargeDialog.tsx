import { isDecimal } from "../../lib/decimal";
import { useState } from "react";
import {
  Button,
  Checkbox,
  Dialog,
  DialogActions,
  DialogBody,
  DialogContent,
  DialogSurface,
  DialogTitle,
  MessageBar,
  MessageBarBody,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import {
  inventoryApi,
  type AllocationMethod,
  type Item,
  type ItemEntry,
  type Location,
  type PostedItemCharge,
} from "../../api/inventory";
import { amount, date } from "../../lib/format";
import { today, yearStart } from "../../lib/period";
import { useLoad } from "../../lib/useLoad";
import { CellText } from "../../templates/parts/Cells";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { ChoiceField, FieldGrid, SwitchField, TextField } from "../../templates/parts/Field";

const useStyles = makeStyles({
  surface: { maxWidth: "1100px", width: "92vw" },
  body: { display: "grid", rowGap: tokens.spacingVerticalM },
});

const METHODS: { value: AllocationMethod; text: string }[] = [
  { value: "equally", text: "Equally" },
  { value: "by_amount", text: "By Amount" },
  { value: "by_quantity", text: "By Quantity" },
  { value: "by_weight", text: "By Weight" },
  { value: "by_volume", text: "By Volume" },
];

interface Pick {
  on: boolean;
  weight: string;
  volume: string;
}

export function ItemChargeDialog(props: {
  book: string;
  open: boolean;
  items: Item[];
  locations: Location[];
  onPosted: (posted: PostedItemCharge) => void;
  onClose: () => void;
}) {
  const s = useStyles();
  const [from, setFrom] = useState(yearStart(today()));
  const entries = useLoad(
    () =>
      props.open && from
        ? inventoryApi.entries(props.book, { kind: "purchase_receipt", from })
        : Promise.resolve([] as ItemEntry[]),
    [props.book, props.open, from],
  );
  const [form, setForm] = useState({
    charge_document_no: "",
    posting_date: today(),
    total: "",
    method: "by_amount" as AllocationMethod,
    adjust: true,
    memo: "",
  });
  const [picks, setPicks] = useState<Map<number, Pick>>(new Map());
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const itemById = new Map(props.items.map((i) => [i.id, i]));
  const locLabel = new Map(props.locations.map((l) => [l.id, `${l.code} · ${l.name}`]));
  const rows = (entries.data ?? [])
    .filter((e) => !e.quantity.startsWith("-"))
    .sort((a, b) => b.entry_no - a.entry_no);
  const pick = (no: number) => picks.get(no) ?? { on: false, weight: "", volume: "" };
  const setPick = (no: number, patch: Partial<Pick>) => setPicks(new Map(picks).set(no, { ...pick(no), ...patch }));
  const chosen = rows.filter((e) => pick(e.entry_no).on);
  const basisField = form.method === "by_weight" ? "weight" : form.method === "by_volume" ? "volume" : null;
  const ok =
    form.charge_document_no.trim() !== "" &&
    form.posting_date !== "" &&
    isDecimal(form.total) &&
    !form.total.trim().startsWith("-") &&
    chosen.length > 0 &&
    (basisField === null || chosen.every((e) => isDecimal(pick(e.entry_no)[basisField])));

  const columns: Column<ItemEntry>[] = [
    {
      id: "on",
      header: "Assign",
      width: 60,
      render: (e) => (
        <Checkbox
          checked={pick(e.entry_no).on}
          aria-label="Assign"
          onChange={(_, d) => setPick(e.entry_no, { on: d.checked === true })}
        />
      ),
    },
    { id: "doc", header: "Applies-to Doc. No.", width: 120, render: (e) => e.document_no },
    { id: "date", header: "Posting Date", width: 100, render: (e) => date(e.posting_date) },
    { id: "item", header: "Item No.", width: 100, render: (e) => itemById.get(e.item)?.code ?? "" },
    { id: "desc", header: "Description", width: 180, render: (e) => itemById.get(e.item)?.name ?? "" },
    { id: "loc", header: "Location", width: 150, render: (e) => locLabel.get(e.location) ?? "" },
    { id: "qty", header: "Quantity", width: 80, align: "end", render: (e) => e.quantity },
    { id: "cost", header: "Cost Amount (Actual)", width: 120, align: "end", render: (e) => amount(e.cost_actual) },
    {
      id: "weight",
      header: "Gross Weight",
      width: 110,
      align: "end",
      render: (e) =>
        form.method === "by_weight" && pick(e.entry_no).on ? (
          <CellText label="Gross Weight" value={pick(e.entry_no).weight} number onChange={(v) => setPick(e.entry_no, { weight: v })} />
        ) : (
          ""
        ),
    },
    {
      id: "volume",
      header: "Unit Volume",
      width: 110,
      align: "end",
      render: (e) =>
        form.method === "by_volume" && pick(e.entry_no).on ? (
          <CellText label="Unit Volume" value={pick(e.entry_no).volume} number onChange={(v) => setPick(e.entry_no, { volume: v })} />
        ) : (
          ""
        ),
    },
  ];

  const post = async () => {
    setBusy(true);
    setError(null);
    try {
      const posted = await inventoryApi.postItemCharge(props.book, {
        charge_document_no: form.charge_document_no.trim(),
        posting_date: form.posting_date,
        allocation_method: form.method,
        total_charge_base: form.total.trim(),
        targets: chosen.map((e) => ({
          inbound_entry: e.entry_no,
          amount_basis: null,
          weight_basis: form.method === "by_weight" ? pick(e.entry_no).weight.trim() : null,
          volume_basis: form.method === "by_volume" ? pick(e.entry_no).volume.trim() : null,
        })),
        run_adjust_cost: form.adjust,
        reason: null,
        dimensions: [],
        memo: form.memo.trim(),
      });
      setPicks(new Map());
      props.onPosted(posted);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  return (
    <Dialog open={props.open} onOpenChange={(_, d) => !d.open && !busy && props.onClose()}>
      <DialogSurface className={s.surface}>
        <DialogBody>
          <DialogTitle>Item Charge Assignment</DialogTitle>
          <DialogContent className={s.body}>
            {error && (
              <MessageBar intent="error">
                <MessageBarBody>{error}</MessageBarBody>
              </MessageBar>
            )}
            {/* BACKEND-GAP(field): Item Charge No., Vendor, Qty. to Assign per line, Amount to Assign
                typed per line (page 5805): the backend spreads one total by the chosen method. */}
            <FieldGrid
              left={
                <>
                  <TextField
                    label="Document No."
                    value={form.charge_document_no}
                    onChange={(v) => setForm({ ...form, charge_document_no: v })}
                  />
                  <TextField
                    label="Posting Date"
                    type="date"
                    value={form.posting_date}
                    onChange={(v) => setForm({ ...form, posting_date: v })}
                  />
                  <TextField
                    label="Amount (LCY)"
                    value={form.total}
                    number
                    invalid={form.total.trim() !== "" && !isDecimal(form.total)}
                    onChange={(v) => setForm({ ...form, total: v })}
                  />
                </>
              }
              right={
                <>
                  <ChoiceField
                    label="Suggest Item Charge Assignment"
                    value={form.method}
                    choices={METHODS}
                    onChange={(v) => setForm({ ...form, method: v as AllocationMethod })}
                  />
                  <SwitchField label="Adjust Cost" checked={form.adjust} onChange={(v) => setForm({ ...form, adjust: v })} />
                  <TextField label="Description" value={form.memo} onChange={(v) => setForm({ ...form, memo: v })} />
                  <TextField label="Receipts From" type="date" value={from} onChange={setFrom} />
                </>
              }
            />
            <DataTable
              label="Receipt Lines"
              rows={rows}
              columns={columns}
              rowKey={(e) => e.entry_no}
              selectedKey={null}
              onSelect={() => undefined}
            />
          </DialogContent>
          <DialogActions>
            <Button appearance="primary" disabled={busy || !ok} onClick={() => void post()}>
              Post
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
