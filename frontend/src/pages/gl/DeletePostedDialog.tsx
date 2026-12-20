import { useEffect, useState } from "react";
import { MessageBar, MessageBarBody, Spinner, Text, makeStyles, tokens } from "@fluentui/react-components";
import { DeleteRegular } from "@fluentui/react-icons";
import { glApi, type DeletePostedPreview, type GlTransactionId, type UnappliedApplication } from "../../api/gl";
import { inventoryApi, type PostedTransferMove } from "../../api/inventory";
import { notifyDataChanged } from "../../lib/dataChanged";
import { amount, date, formatDecimal, parseDecimal } from "../../lib/format";
import { previewRows, txText, type PreviewRow } from "../../lib/voucher";
import type { Action } from "../../templates/parts/ActionBar";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable } from "../../templates/parts/DataTable";
import { FactRows } from "../../templates/parts/FactBox";

const useStyles = makeStyles({
  body: { display: "flex", flexDirection: "column", rowGap: tokens.spacingVerticalM },
  part: { display: "flex", flexDirection: "column", rowGap: tokens.spacingVerticalXS },
  partTitle: { fontSize: tokens.fontSizeBase400, fontWeight: tokens.fontWeightSemibold },
});

function sentence(text: string): string {
  return text.charAt(0).toUpperCase() + text.slice(1);
}

export interface DeleteTarget {
  tx?: string;
  transferDoc?: string;
  inventoryDoc?: string;
  documentNo?: string;
}

export interface DeleteDone {
  original_document_no: string;
  reversal_document_no: string;
  reversal_date: string;
}

type View = DeletePostedPreview & { moves: PostedTransferMove[] };

async function loadView(book: string, target: DeleteTarget): Promise<View> {
  if (target.tx) return { ...(await glApi.deletePostedPreview(book, target.tx)), moves: [] };
  if (target.inventoryDoc) {
    const p = await inventoryApi.noGlDocDeletePreview(book, target.inventoryDoc);
    return {
      original: { kernel: 0 },
      document_no: p.document_no,
      original_date: p.original_date,
      effective_date: p.effective_date,
      default_date: p.effective_date,
      suggested_document_no: p.suggested_document_no,
      blockers: p.blockers,
      gl_effects: null,
      vat_entry_count: 0,
      error: null,
      unapplied: [],
      moves: p.moves,
    };
  }
  const p = await inventoryApi.postedTransferDeletePreview(book, target.transferDoc ?? "");
  const gl = p.gl;
  return {
    original: gl?.original ?? { kernel: 0 },
    document_no: p.document_no,
    original_date: p.original_date,
    effective_date: p.effective_date,
    default_date: p.effective_date,
    suggested_document_no: p.suggested_document_no,
    blockers: p.blockers,
    gl_effects: gl?.gl_effects ?? null,
    vat_entry_count: gl?.vat_entry_count ?? 0,
    error: gl?.error ?? null,
    unapplied: gl?.unapplied ?? [],
    moves: p.moves,
  };
}

async function runDelete(book: string, target: DeleteTarget): Promise<DeleteDone> {
  if (target.tx) return glApi.deletePosted(book, target.tx);
  if (target.inventoryDoc) return inventoryApi.deleteNoGlDoc(book, target.inventoryDoc);
  return inventoryApi.deletePostedTransfer(book, target.transferDoc ?? "");
}

export function DeletePostedDialog(props: {
  book: string;
  target: DeleteTarget | null;
  onDone: (res: DeleteDone) => void;
  onClose: () => void;
}) {
  const s = useStyles();
  const [preview, setPreview] = useState<View | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const tx = props.target?.tx ?? null;
  const transferDoc = props.target?.transferDoc ?? null;
  const inventoryDoc = props.target?.inventoryDoc ?? null;
  const target = props.target;

  useEffect(() => {
    setPreview(null);
    setError(null);
    if (!tx && !transferDoc && !inventoryDoc) return;
    let live = true;
    setLoading(true);
    loadView(props.book, { tx: tx ?? undefined, transferDoc: transferDoc ?? undefined, inventoryDoc: inventoryDoc ?? undefined })
      .then((p) => live && setPreview(p))
      .catch((e: unknown) => live && setError(e instanceof Error ? e.message : String(e)))
      .finally(() => live && setLoading(false));
    return () => {
      live = false;
    };
  }, [props.book, tx, transferDoc, inventoryDoc]);

  const run = async () => {
    if (!target) return;
    setBusy(true);
    setError(null);
    try {
      const res = await runDelete(props.book, target);
      notifyDataChanged();
      props.onDone(res);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  const docNo = preview?.document_no ?? props.target?.documentNo ?? "";
  const blockers = (preview?.blockers ?? []).map(sentence);
  const raw = error ?? preview?.error ?? null;
  const problem = raw === null ? null : sentence(raw);
  const glRows: PreviewRow[] = preview?.gl_effects ? previewRows(preview.gl_effects.lines, false) : [];

  return (
    <ConfirmDialog
      open={props.target !== null}
      wide
      title="Delete"
      yesLabel="Delete"
      noLabel="Cancel"
      busy={busy}
      canConfirm={!loading && preview !== null && blockers.length === 0 && !preview.error}
      onYes={() => void run()}
      onNo={props.onClose}
    >
      <div className={s.body}>
        {loading && <Spinner size="small" />}
        {problem && (
          <MessageBar intent="error">
            <MessageBarBody>{problem}</MessageBarBody>
          </MessageBar>
        )}
        {blockers.map((b) => (
          <MessageBar key={b} intent="warning">
            <MessageBarBody>{b}</MessageBarBody>
          </MessageBar>
        ))}
        {preview && (
          <>
            <Text>
              {`Do you want to delete ${docNo}? The document will be reversed on its posting date ${date(preview.effective_date)} with an automatically numbered reversal, so the balance on that date and in every later period is as if it had never been posted.`}
            </Text>
            <FactRows
              rows={[
                ["Document No.", docNo],
                ...(tx ? ([["Transaction No.", tx]] as [string, string][]) : []),
                ["Posting Date", date(preview.original_date)],
                ["Reversal Date", date(preview.effective_date)],
                ["Reversal Document No.", preview.suggested_document_no],
                ...(preview.vat_entry_count > 0 ? ([["VAT Entries Reversed", String(preview.vat_entry_count)]] as [string, string][]) : []),
              ]}
            />
            {preview.unapplied.length > 0 && (
              <section className={s.part} aria-label="Applications to Unapply">
                <Text className={s.partTitle}>Applications to Unapply</Text>
                <DataTable<UnappliedApplication>
                  label="Applications to Unapply"
                  rows={preview.unapplied}
                  rowKey={(a) => a.application_id}
                  columns={[
                    { id: "applied", header: "Applied On", width: 100, render: (a) => date(a.applied_on) },
                    { id: "unapply", header: "Unapply Date", width: 100, render: (a) => date(a.unapply_date) },
                    { id: "doc", header: "Document No.", width: 150, render: (a) => a.target_document_no },
                    { id: "applying", header: "Applying Document No.", width: 170, render: (a) => a.applying_document_no },
                    { id: "cur", header: "Currency Code", width: 90, render: (a) => a.currency },
                    { id: "amount", header: "Amount", width: 130, align: "end", render: (a) => amount(a.amount) },
                  ]}
                />
              </section>
            )}
            {preview.moves.length > 0 && (
              <section className={s.part} aria-label="Item Entries">
                <Text className={s.partTitle}>Item Entries</Text>
                <DataTable<PostedTransferMove>
                  label="Item Entries"
                  rows={preview.moves}
                  rowKey={(m) => m.line_no}
                  columns={[
                    { id: "item", header: "Item No.", width: 110, render: (m) => m.item_no },
                    { id: "desc", header: "Description", width: 220, render: (m) => m.description },
                    { id: "from", header: "From Location", width: 110, render: (m) => m.from_location },
                    { id: "to", header: "To Location", width: 110, render: (m) => m.to_location },
                    { id: "qty", header: "Quantity", width: 100, align: "end", render: (m) => formatDecimal(parseDecimal(m.quantity), 0) },
                    { id: "uom", header: "Unit of Measure Code", width: 110, render: (m) => m.uom },
                  ]}
                />
              </section>
            )}
            {preview.gl_effects && (
              <section className={s.part} aria-label="G/L Entries">
                <Text className={s.partTitle}>G/L Entries</Text>
                <DataTable<PreviewRow>
                  label="G/L Entries"
                  rows={glRows}
                  rowKey={(r) => r.key}
                  columns={[
                    { id: "acc", header: "G/L Account No.", width: 100, render: (r) => r.accountNo },
                    { id: "name", header: "G/L Account Name", width: 200, render: (r) => r.accountName },
                    { id: "doc", header: "Document No.", width: 120, render: (r) => r.documentNo },
                    { id: "debit", header: "Debit Amount", width: 120, align: "end", render: (r) => r.debit },
                    { id: "credit", header: "Credit Amount", width: 120, align: "end", render: (r) => r.credit },
                    { id: "cur", header: "Source Currency Code", width: 90, render: (r) => r.currency },
                    {
                      id: "src",
                      header: "Source Currency Amount",
                      width: 130,
                      align: "end",
                      render: (r) => amount(r.sourceAmount),
                    },
                  ]}
                />
                <FactRows
                  rows={[
                    ["Total Debit", amount(preview.gl_effects.total_debit)],
                    ["Total Credit", amount(preview.gl_effects.total_credit)],
                  ]}
                />
              </section>
            )}
          </>
        )}
      </div>
    </ConfirmDialog>
  );
}

export function useDeletePosted(book: string, onDone?: (res: DeleteDone) => void) {
  const [target, setTarget] = useState<DeleteTarget | null>(null);
  const dialog = (
    <DeletePostedDialog
      book={book}
      target={target}
      onClose={() => setTarget(null)}
      onDone={(res) => {
        setTarget(null);
        onDone?.(res);
      }}
    />
  );
  const action = (tx: string | null | undefined, documentNo?: string, hint?: string | null): Action => ({
    label: "Delete",
    icon: <DeleteRegular />,
    disabled: !tx || Boolean(hint),
    hint: hint ?? (tx ? undefined : documentNo ? "This entry has no G/L transaction." : undefined),
    onClick: () => tx && setTarget({ tx, documentNo }),
  });
  const transferAction = (documentNo: string | null | undefined, hint?: string | null): Action => ({
    label: "Delete",
    icon: <DeleteRegular />,
    disabled: !documentNo || Boolean(hint),
    hint: hint ?? undefined,
    onClick: () => documentNo && setTarget({ transferDoc: documentNo, documentNo }),
  });
  const inventoryAction = (documentNo: string | null | undefined, hint?: string | null): Action => ({
    label: "Delete",
    icon: <DeleteRegular />,
    disabled: !documentNo || Boolean(hint),
    hint: hint ?? undefined,
    onClick: () => documentNo && setTarget({ inventoryDoc: documentNo, documentNo }),
  });
  const documentAction = (doc: { no: string; gl_tx?: GlTransactionId | null; withdrawn?: boolean } | null | undefined): Action =>
    doc?.withdrawn
      ? inventoryAction(doc.no, "This document has already been withdrawn.")
      : doc && !doc.gl_tx
        ? inventoryAction(doc.no)
        : action(doc?.gl_tx ? txText(doc.gl_tx) : null, doc?.no);
  return { dialog, action, transferAction, inventoryAction, documentAction, start: setTarget };
}
