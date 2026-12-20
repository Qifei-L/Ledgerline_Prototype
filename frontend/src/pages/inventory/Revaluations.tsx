import { useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Link, MessageBar, MessageBarBody, Text, makeStyles, tokens } from "@fluentui/react-components";
import {
  ArchiveRegular,
  ArrowUndoRegular,
  CalculatorRegular,
  EditRegular,
  TextBulletListSquareRegular,
} from "@fluentui/react-icons";
import { inventoryApi, type RevalDraft } from "../../api/inventory";
import { date } from "../../lib/format";
import { today } from "../../lib/period";
import { useSelectAfterPost } from "../../lib/selectAfterPost";
import { useLoad } from "../../lib/useLoad";
import { ListPage } from "../../templates/ListPage";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { SeriesNoField } from "../../templates/parts/SeriesNoField";
import { ChoiceField, LookupField, SwitchField, TextField } from "../../templates/parts/Field";
import { useWithdrawn } from "../../templates/parts/Withdrawn";
import { txText } from "../../lib/voucher";
import { useDeletePosted } from "../gl/DeletePostedDialog";
import { itemFilterIds } from "./CountSheets";

const useStyles = makeStyles({
  link: { fontWeight: "inherit" },
  body: { display: "grid", rowGap: tokens.spacingVerticalS, marginTop: tokens.spacingVerticalM },
});

export const SCOPE_TEXT: Record<string, string> = {
  per_item_entry: "Item Ledger Entry",
  per_item: "Item",
  per_item_location: "Item, by Location",
  per_item_variant: "Item, by Variant",
  per_item_location_variant: "Item, by Location and Variant",
};

const CALC_BASES = [
  { value: "calculated", text: "" },
  { value: "last_direct_cost", text: "Last Direct Unit Cost" },
];


export function RevaluationsPage(props: { posted: boolean }) {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const [reload, setReload] = useState(0);
  const withdrawn = useWithdrawn("inventory.revaluations.posted");
  const del = useDeletePosted(book);
  const loaded = useLoad(
    () =>
      Promise.all([
        inventoryApi.revaluations(book, withdrawn.query),
        inventoryApi.locations(book),
        inventoryApi.items(book),
      ]),
    [book, reload, withdrawn.show],
  );
  const [selected, setSelected] = useState<string | null>(useSelectAfterPost());
  const [dialog, setDialog] = useState<"new" | "reverse" | null>(null);
  const blank = {
    no: "",
    posting_date: today(),
    per: "entry" as "entry" | "item",
    byLocation: false,
    byVariant: false,
    calcBase: "calculated" as "calculated" | "last_direct_cost",
    filter: "",
    location: null as number | null,
    memo: "",
  };
  const [form, setForm] = useState(blank);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const [all, locations, items] = loaded.data ?? [[], [], []];
  const filtered = itemFilterIds(form.filter, items);
  const scope =
    form.per === "entry"
      ? "per_item_entry"
      : form.byLocation && form.byVariant
        ? "per_item_location_variant"
        : form.byLocation
          ? "per_item_location"
          : form.byVariant
            ? "per_item_variant"
            : "per_item";
  const locCode = new Map(locations.map((l) => [l.id, l.code]));
  const rows = all
    .filter((r) => (props.posted ? r.status === "posted" : r.status === "open"))
    .sort((a, b) => b.no.localeCompare(a.no));
  const current = rows.find((r) => r.no === selected) ?? rows[0] ?? null;
  const base = props.posted ? "inventory/revaluations/posted" : "inventory/revaluations";
  const open = (r: RevalDraft) => navigate(`${bookPath}/${base}/${encodeURIComponent(r.no)}`);
  const title = props.posted ? "Posted Revaluations" : "Revaluation Journals";
  const reversed = new Set(all.map((r) => r.reverses).filter((n) => n !== null));

  const columns: Column<RevalDraft>[] = [
    {
      id: "no",
      header: "Document No.",
      width: 120,
      render: (r) => (
        <Link className={s.link} onClick={() => open(r)}>
          {r.no}
        </Link>
      ),
    },
    { id: "date", header: "Posting Date", width: 110, render: (r) => date(r.posting_date) },
    {
      id: "scope",
      header: "Calculate Per",
      width: 120,
      render: (r) => SCOPE_TEXT[r.scope] ?? r.scope,
    },
    { id: "loc", header: "Location Code", width: 100, render: (r) => (r.location === null ? "" : (locCode.get(r.location) ?? "")) },
    { id: "lines", header: "Lines", width: 70, align: "end", render: (r) => String(r.line_count ?? r.lines.length) },
    { id: "reverses", header: "Reverses", width: 100, render: (r) => r.reverses ?? "" },
    { id: "memo", header: "Description", width: 240, render: (r) => r.memo },
  ];

  const run = async (what: () => Promise<void>) => {
    setBusy(true);
    try {
      await what();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
      setDialog(null);
      setReload((n) => n + 1);
    } finally {
      setBusy(false);
    }
  };

  return (
    <>
      <ListPage
        caption={title}
        title={title}
        quick={
          props.posted
            ? [
                { label: "View", icon: <EditRegular />, disabled: !current, onClick: () => current && open(current) },
                {
                  label: "Reverse...",
                  icon: <ArrowUndoRegular />,
                  disabled: !current || current.reverses !== null || reversed.has(current.no),
                  onClick: () => {
                    setForm({ ...form, no: "", posting_date: today(), memo: current ? `Reversal of ${current.no}` : "" });
                    setDialog("reverse");
                  },
                },
                del.action(
                  current?.gl_tx ? txText(current.gl_tx) : null,
                  current?.no,
                  current && (current.reverses !== null || reversed.has(current.no))
                    ? "This revaluation has been reversed or is itself a reversal."
                    : null,
                ),
                withdrawn.action,
              ]
            : [
                {
                  label: "Calculate Inventory Value...",
                  icon: <CalculatorRegular />,
                  onClick: () => {
                    setForm({ ...blank, no: "" });
                    setDialog("new");
                  },
                },
                { label: "Edit", icon: <EditRegular />, disabled: !current, onClick: () => current && open(current) },
              ]
        }
        groups={[
          {
            label: "Related",
            actions: props.posted
              ? [
                  {
                    label: "Find entries",
                    icon: <TextBulletListSquareRegular />,
                    disabled: !current,
                    onClick: () =>
                      current && navigate(`${bookPath}/gl/entries?document_no=${encodeURIComponent(current.no)}`),
                  },
                ]
              : [
                  {
                    label: "Posted Revaluations",
                    icon: <ArchiveRegular />,
                    onClick: () => navigate(`${bookPath}/inventory/revaluations/posted`),
                  },
                ],
          },
        ]}
        loading={loaded.loading && !loaded.data}
        error={loaded.error}
      >
        {error && (
          <MessageBar intent="error">
            <MessageBarBody>{error}</MessageBarBody>
          </MessageBar>
        )}
        <DataTable
          label={title}
          rows={rows}
          columns={columns}
          rowKey={(r) => r.no}
          selectedKey={current?.no ?? null}
          onSelect={(r) => setSelected(r.no)}
          rowMuted={(r) => r.reverses !== null || reversed.has(r.no)}
        />
      </ListPage>
      {del.dialog}
      <ConfirmDialog
        open={dialog === "new"}
        title="Calculate Inventory Value"
        busy={busy}
        yesLabel="OK"
        noLabel="Cancel"
        canConfirm={form.posting_date !== "" && (filtered === null || filtered.length > 0)}
        onYes={() =>
          void run(async () => {
            const made = await inventoryApi.calculateInventoryValue(book, {
              no: form.no.trim(),
              posting_date: form.posting_date,
              scope,
              calc_base: form.per === "item" ? form.calcBase : "calculated",
              items: filtered,
              location: form.location,
              variant: null,
              memo: form.memo.trim(),
            });
            navigate(`${bookPath}/inventory/revaluations/${encodeURIComponent(made.no)}`);
          })
        }
        onNo={() => setDialog(null)}
      >
        {/* BACKEND-GAP(field): Update Standard Cost and the Standard Cost calculation bases (report 5899): the
            backend calculates from the calculated cost or the last direct cost only. */}
        <div className={s.body}>
          <TextField
            label="Posting Date"
            type="date"
            value={form.posting_date}
            onChange={(v) => setForm({ ...form, posting_date: v })}
          />
          <SeriesNoField label="Document No." usage="inventory_revaluation" date={form.posting_date} value={form.no} onChange={(v) => setForm({ ...form, no: v })} />
          <ChoiceField
            label="Calculate Per"
            value={form.per}
            choices={[
              { value: "entry", text: "Item Ledger Entry" },
              { value: "item", text: "Item" },
            ]}
            onChange={(v) => setForm({ ...form, per: v as "entry" | "item" })}
          />
          <SwitchField
            label="By Location"
            checked={form.per === "item" && form.byLocation}
            onChange={form.per === "item" ? (v) => setForm({ ...form, byLocation: v }) : undefined}
          />
          <SwitchField
            label="By Variant"
            checked={form.per === "item" && form.byVariant}
            onChange={form.per === "item" ? (v) => setForm({ ...form, byVariant: v }) : undefined}
          />
          {form.per === "item" ? (
            <ChoiceField
              label="Calculation Base"
              value={form.calcBase}
              choices={CALC_BASES}
              onChange={(v) => setForm({ ...form, calcBase: v as "calculated" | "last_direct_cost" })}
            />
          ) : (
            <TextField label="Calculation Base" value="" readOnly />
          )}
          <TextField label="Description" value={form.memo} onChange={(v) => setForm({ ...form, memo: v })} />
          <Text weight="semibold">Filter: Item</Text>
          <TextField
            label="No."
            value={form.filter}
            placeholder="e.g. BEER-01|GEN-*"
            onChange={(v) => setForm({ ...form, filter: v })}
          />
          {filtered !== null && (
            <Text size={200}>
              {filtered.length === 0 ? "No items match the filter." : `${filtered.length} items match the filter.`}
            </Text>
          )}
          <LookupField
            label="Location Filter"
            options={locations.map((l) => ({ id: l.id, code: l.code, name: l.name }))}
            value={form.location}
            onPick={(v) => setForm({ ...form, location: Number(v) })}
            onClear={() => setForm({ ...form, location: null })}
          />
        </div>
      </ConfirmDialog>
      <ConfirmDialog
        open={dialog === "reverse"}
        title="Reverse"
        busy={busy}
        canConfirm={!!current && form.posting_date !== ""}
        onYes={() =>
          void run(async () => {
            if (!current) return;
            const r = await inventoryApi.reverseRevaluation(book, current.no, {
              no: form.no.trim(),
              posting_date: form.posting_date,
              memo: form.memo.trim(),
              dimensions: [],
              description: form.memo.trim(),
            });
            setDialog(null);
            setSelected(r.no);
            setReload((n) => n + 1);
          })
        }
        onNo={() => setDialog(null)}
      >
        {`Reverse revaluation ${current?.no ?? ""}?`}
        <div className={s.body}>
          <SeriesNoField label="Document No." usage="inventory_revaluation" date={form.posting_date} value={form.no} onChange={(v) => setForm({ ...form, no: v })} />
          <TextField
            label="Posting Date"
            type="date"
            value={form.posting_date}
            onChange={(v) => setForm({ ...form, posting_date: v })}
          />
          <TextField label="Description" value={form.memo} onChange={(v) => setForm({ ...form, memo: v })} />
        </div>
      </ConfirmDialog>
    </>
  );
}
