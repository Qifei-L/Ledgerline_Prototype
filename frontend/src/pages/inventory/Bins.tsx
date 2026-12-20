import { useState } from "react";
import { useParams, useSearchParams } from "react-router-dom";
import { MessageBar, MessageBarBody, makeStyles, tokens } from "@fluentui/react-components";
import { AddRegular, EditRegular } from "@fluentui/react-icons";
import { inventoryApi, type Bin } from "../../api/inventory";
import { useLoad } from "../../lib/useLoad";
import { ListPage } from "../../templates/ListPage";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { ChoiceField, TextField } from "../../templates/parts/Field";

const useStyles = makeStyles({ body: { display: "grid", rowGap: tokens.spacingVerticalS, marginTop: tokens.spacingVerticalM } });

export function BinsPage() {
  const s = useStyles();
  const { book = "" } = useParams();
  const [params] = useSearchParams();
  const only = params.get("location");
  const [reload, setReload] = useState(0);
  const loaded = useLoad(() => Promise.all([inventoryApi.bins(book), inventoryApi.locations(book)]), [book, reload]);
  const [selected, setSelected] = useState<string | null>(null);
  const [dialog, setDialog] = useState<"new" | "edit" | null>(null);
  const [form, setForm] = useState({ location: "", bin_code: "", description: "", bin_ranking: "0" });
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const [bins, locations] = loaded.data ?? [[], []];
  const locCode = new Map(locations.map((l) => [l.id, l.code]));
  const key = (b: Bin) => `${b.location}/${b.bin_code}`;
  const rows = bins
    .filter((b) => only === null || String(b.location) === only)
    .sort((a, b) => (locCode.get(a.location) ?? "").localeCompare(locCode.get(b.location) ?? "") || a.bin_code.localeCompare(b.bin_code));
  const current = rows.find((b) => key(b) === selected) ?? rows[0] ?? null;
  const ok =
    form.location !== "" && form.bin_code.trim() !== "" && /^-?\d+$/.test(form.bin_ranking.trim());

  const columns: Column<Bin>[] = [
    { id: "loc", header: "Location Code", width: 110, render: (b) => locCode.get(b.location) ?? "" },
    { id: "code", header: "Code", width: 120, render: (b) => b.bin_code },
    { id: "desc", header: "Description", width: 240, render: (b) => b.description },
    { id: "rank", header: "Bin Ranking", width: 90, align: "end", render: (b) => String(b.bin_ranking) },
  ];

  return (
    <>
      <ListPage
        caption="Bins"
        title="Bins"
        quick={[
          {
            label: "New",
            icon: <AddRegular />,
            disabled: locations.length === 0,
            onClick: () => {
              setForm({ location: only ?? String(locations[0]?.id ?? ""), bin_code: "", description: "", bin_ranking: "0" });
              setDialog("new");
            },
          },
          {
            label: "Edit",
            icon: <EditRegular />,
            disabled: !current,
            onClick: () => {
              if (!current) return;
              setForm({
                location: String(current.location),
                bin_code: current.bin_code,
                description: current.description,
                bin_ranking: String(current.bin_ranking),
              });
              setDialog("edit");
            },
          },
        ]}
        // BACKEND-GAP(missing): deleting a bin, Zone Code, Bin Type, Block Movement, Contents
        // (page 7302): advanced warehouse, not built here.
        loading={loaded.loading && !loaded.data}
        error={loaded.error}
      >
        {error && (
          <MessageBar intent="error">
            <MessageBarBody>{error}</MessageBarBody>
          </MessageBar>
        )}
        <DataTable
          label="Bins"
          rows={rows}
          columns={columns}
          rowKey={key}
          selectedKey={current ? key(current) : null}
          onSelect={(b) => setSelected(key(b))}
        />
      </ListPage>
      <ConfirmDialog
        open={dialog !== null}
        title="Bin"
        busy={busy}
        canConfirm={ok}
        onYes={async () => {
          setBusy(true);
          setError(null);
          try {
            await inventoryApi.upsertBin(book, {
              location: Number(form.location),
              bin_code: form.bin_code.trim(),
              description: form.description.trim(),
              bin_ranking: Number(form.bin_ranking.trim()),
            });
            setSelected(`${form.location}/${form.bin_code.trim()}`);
            setReload((n) => n + 1);
          } catch (e) {
            setError(e instanceof Error ? e.message : String(e));
          } finally {
            setBusy(false);
            setDialog(null);
          }
        }}
        onNo={() => setDialog(null)}
      >
        <div className={s.body}>
          {dialog === "new" ? (
            <>
              <ChoiceField
                label="Location Code"
                value={form.location}
                choices={locations.map((l) => ({ value: String(l.id), text: l.code }))}
                onChange={(v) => setForm({ ...form, location: v })}
              />
              <TextField label="Code" value={form.bin_code} onChange={(v) => setForm({ ...form, bin_code: v })} />
            </>
          ) : (
            <>
              <TextField label="Location Code" value={locCode.get(Number(form.location)) ?? ""} readOnly />
              <TextField label="Code" value={form.bin_code} readOnly />
            </>
          )}
          <TextField label="Description" value={form.description} onChange={(v) => setForm({ ...form, description: v })} />
          <TextField
            label="Bin Ranking"
            value={form.bin_ranking}
            onChange={(v) => setForm({ ...form, bin_ranking: v })}
            number
          />
        </div>
      </ConfirmDialog>
    </>
  );
}
