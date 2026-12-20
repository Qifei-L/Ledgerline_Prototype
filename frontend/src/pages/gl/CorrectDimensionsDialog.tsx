import { useEffect, useState } from "react";
import {
  glApi,
  type DimChange,
  type DimCorrection,
  type DimCorrectionDetail,
  type DimCorrectionPreview,
  type Dimension,
} from "../../api/gl";
import { date } from "../../lib/format";
import { DATE_TIME_COLUMN, bookDateTime } from "../../lib/period";
import { CellChoice } from "../../templates/parts/Cells";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable } from "../../templates/parts/DataTable";
import { ChoiceField, FieldGrid, TextField } from "../../templates/parts/Field";
import { ErrorBanner } from "../../templates/parts/UiStates";

const KEEP = "";
const REMOVE = "\u0000remove";

export interface CorrectScope {
  value: string;
  text: string;
  entryNos: number[];
}

const dimsText = (pairs: [string, string][]) => pairs.map(([d, v]) => `${d}: ${v}`).join(", ");

export function CorrectDimensionsDialog(props: {
  book: string;
  open: boolean;
  scopes: CorrectScope[];
  dimensions: Dimension[];
  accountText: (id: number) => string;
  onDone: (message: string) => void;
  onClose: () => void;
}) {
  const [scope, setScope] = useState(props.scopes[0]?.value ?? "");
  const [picked, setPicked] = useState<Record<string, string>>({});
  const [description, setDescription] = useState("");
  const [preview, setPreview] = useState<DimCorrectionPreview | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    if (props.open) {
      setScope(props.scopes[0]?.value ?? "");
      setPicked({});
      setDescription("");
      setPreview(null);
      setError(null);
    }
  }, [props.open]); // eslint-disable-line react-hooks/exhaustive-deps

  const entryNos = props.scopes.find((s) => s.value === scope)?.entryNos ?? [];
  const changes: DimChange[] = Object.entries(picked)
    .filter(([, v]) => v !== KEEP)
    .map(([dimension, v]) => ({ dimension, value: v === REMOVE ? null : v }));
  const body = { entry_nos: entryNos, changes, description };
  const changesKey = JSON.stringify(body);

  useEffect(() => {
    if (!props.open || changes.length === 0 || entryNos.length === 0) {
      setPreview(null);
      return;
    }
    let live = true;
    glApi
      .previewDimCorrection(props.book, body)
      .then((p) => live && (setPreview(p), setError(null)))
      .catch((e) => live && setError(e instanceof Error ? e.message : String(e)));
    return () => {
      live = false;
    };
  }, [changesKey, props.open]); // eslint-disable-line react-hooks/exhaustive-deps

  const run = async () => {
    setBusy(true);
    setError(null);
    try {
      const done = await glApi.correctDimensions(props.book, body);
      props.onDone(`Dimension correction ${done.correction_id} changed ${done.entry_count} G/L entries.`);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  const canRun = !busy && changes.length > 0 && preview !== null && preview.errors === 0 && preview.entries.length > 0;

  return (
    <ConfirmDialog
      open={props.open}
      wide
      title="Correct Dimensions"
      yesLabel="Run"
      noLabel="Cancel"
      busy={busy}
      canConfirm={canRun}
      onYes={() => void run()}
      onNo={props.onClose}
    >
      <ErrorBanner message={error} onDismiss={() => setError(null)} />
      <FieldGrid
        left={
          <ChoiceField
            label="Entries"
            value={scope}
            choices={props.scopes.map((s) => ({ value: s.value, text: `${s.text} (${s.entryNos.length})` }))}
            onChange={setScope}
          />
        }
        right={<TextField label="Description" value={description} onChange={setDescription} />}
      />
      <DataTable
        label="Dimension Correction Changes"
        rows={props.dimensions.filter((d) => !d.blocked)}
        rowKey={(d) => d.code}
        columns={[
          { id: "code", header: "Dimension Code", width: 150, render: (d) => d.code },
          { id: "name", header: "Dimension Name", width: 200, render: (d) => d.name },
          {
            id: "new",
            header: "New Value",
            width: 280,
            render: (d) => (
              <CellChoice
                label={`${d.code} New Value`}
                value={picked[d.code] ?? KEEP}
                choices={[
                  { value: KEEP, text: "" },
                  { value: REMOVE, text: "(Remove)" },
                  ...Object.entries(d.values)
                    .filter(([, v]) => !v.blocked)
                    .map(([code, v]) => ({ value: code, text: `${code} · ${v.name}` })),
                ]}
                onChange={(v) => setPicked({ ...picked, [d.code]: v })}
              />
            ),
          },
        ]}
      />
      {preview && (
        <DataTable
          label="Selected Ledger Entries"
          rows={preview.entries}
          rowKey={(r) => r.entry_no}
          columns={[
            { id: "no", header: "Entry No.", width: 90, render: (r) => String(r.entry_no) },
            { id: "date", header: "Posting Date", width: 110, render: (r) => date(r.posting_date) },
            { id: "doc", header: "Document No.", width: 130, render: (r) => r.document_no },
            { id: "acc", header: "G/L Account", width: 200, render: (r) => props.accountText(r.account_id) },
            { id: "before", header: "Current Dimensions", width: 220, render: (r) => dimsText(r.before) },
            { id: "after", header: "New Dimensions", width: 220, render: (r) => dimsText(r.after) },
            { id: "err", header: "Validation", width: 260, render: (r) => r.error ?? "" },
          ]}
        />
      )}
    </ConfirmDialog>
  );
}

export function DimCorrectionHistoryDialog(props: { book: string; open: boolean; onClose: () => void }) {
  const [rows, setRows] = useState<DimCorrection[]>([]);
  const [selected, setSelected] = useState<number | null>(null);
  const [detail, setDetail] = useState<DimCorrectionDetail | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!props.open) return;
    setSelected(null);
    setDetail(null);
    glApi
      .dimCorrections(props.book)
      .then(setRows)
      .catch((e) => setError(e instanceof Error ? e.message : String(e)));
  }, [props.open, props.book]);

  useEffect(() => {
    if (selected === null) return;
    glApi
      .dimCorrection(props.book, selected)
      .then(setDetail)
      .catch((e) => setError(e instanceof Error ? e.message : String(e)));
  }, [selected, props.book]);

  const changeText = (c: DimChange[]) => c.map((x) => `${x.dimension} → ${x.value ?? "(Remove)"}`).join(", ");

  return (
    <ConfirmDialog open={props.open} wide title="Dimension Corrections" yesLabel="Close" noLabel="Cancel" onYes={props.onClose} onNo={props.onClose}>
      <ErrorBanner message={error} onDismiss={() => setError(null)} />
      <DataTable
        label="Dimension Corrections"
        rows={rows}
        rowKey={(r) => r.correction_id}
        selectedKey={selected}
        onSelect={(r) => setSelected(r.correction_id)}
        columns={[
          { id: "no", header: "Entry No.", width: 80, render: (r) => String(r.correction_id) },
          { id: "desc", header: "Description", width: 200, render: (r) => r.description },
          { id: "chg", header: "Changes", width: 260, render: (r) => changeText(r.changes) },
          { id: "cnt", header: "Entries", width: 80, align: "end", render: (r) => String(r.entry_count) },
          { id: "user", header: "User ID", width: 160, render: (r) => r.user_id },
          { id: "at", header: "Completed On", ...DATE_TIME_COLUMN, render: (r) => bookDateTime(r.corrected_at, props.book) },
        ]}
      />
      {detail && (
        <DataTable
          label="Changed Ledger Entries"
          rows={detail.entries}
          rowKey={(r) => `${r.entry_no}:${r.dimension}`}
          columns={[
            { id: "no", header: "Entry No.", width: 90, render: (r) => String(r.entry_no) },
            { id: "dim", header: "Dimension Code", width: 140, render: (r) => r.dimension },
            { id: "old", header: "Old Value", width: 140, render: (r) => r.old_value ?? "" },
            { id: "new", header: "New Value", width: 140, render: (r) => r.new_value ?? "" },
          ]}
        />
      )}
    </ConfirmDialog>
  );
}
