import { useEffect, useState } from "react";
import { MessageBar, MessageBarBody, makeStyles, tokens } from "@fluentui/react-components";
import { arApApi } from "../../api/arAp";
import { setupApi } from "../../api/setup";
import { tradeApi, type CopySource, type DocKind } from "../../api/trade";
import { useLoad } from "../../lib/useLoad";
import type { DocType } from "../../lib/trade";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { ChoiceField, LookupField, SwitchField, TextField } from "../../templates/parts/Field";

const useStyles = makeStyles({
  body: { display: "grid", rowGap: tokens.spacingVerticalS, marginTop: tokens.spacingVerticalM },
});

const SOURCES: { value: string; text: string; kind: DocKind; posted: boolean }[] = [
  { value: "quote", text: "Quote", kind: "quote", posted: false },
  { value: "order", text: "Order", kind: "order", posted: false },
  { value: "invoice", text: "Invoice", kind: "invoice", posted: false },
  { value: "credit_memo", text: "Credit Memo", kind: "credit_memo", posted: false },
  { value: "posted_invoice", text: "Posted Invoice", kind: "invoice", posted: true },
  { value: "posted_credit_memo", text: "Posted Credit Memo", kind: "credit_memo", posted: true },
];

export function CopyDocumentDialog(props: {
  book: string;
  open: boolean;
  type: DocType;
  target: { draft_no: number | null; document_no: string; posting_date: string; due_date: string; party: number | null };
  onDone: (draftNo: number) => void;
  onClose: () => void;
}) {
  const s = useStyles();
  const t = props.type;
  const [source, setSource] = useState("posted_invoice");
  const [docNo, setDocNo] = useState<number | null>(null);
  const [includeHeader, setIncludeHeader] = useState(true);
  const [recalculate, setRecalculate] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const from = SOURCES.find((x) => x.value === source)!;

  useEffect(() => {
    if (!props.open) return;
    setError(null);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [props.open]);

  const loaded = useLoad(
    () =>
      props.open
        ? Promise.all([
            from.posted
              ? tradeApi
                  .posted(props.book, t.side, from.kind)
                  .then((d) => d.map((p) => ({ id: p.posted_no, document_no: p.document_no, party: p.party })))
              : tradeApi
                  .drafts(props.book, t.side, from.kind)
                  .then((d) =>
                    d.map((r) => ({ id: r.draft_no, document_no: r.document.document_no, party: r.document.party })),
                  ),
            arApApi.parties(props.book, t.side === "sales" ? "customer" : "vendor"),
            setupApi.tradeSetup(props.book, t.side),
          ])
        : Promise.resolve(null),
    [props.book, props.open, source, t.side],
  );
  const [docs = [], parties = [], setup] = loaded.data ?? [];
  const chosen = docs.find((d) => d.id === docNo);
  const party = parties.find((p) => p.system_id === chosen?.party);

  const copy = async () => {
    if (!chosen) return;
    if (!includeHeader && props.target.party === null)
      return setError(`${t.party} No. must have a value in ${t.card}.`);
    setBusy(true);
    setError(null);
    try {
      const src: CopySource = from.posted ? { posted_doc: chosen.id } : { draft: chosen.id };
      const row = await tradeApi.copyDocument(props.book, t.side, src, {
        include_header: includeHeader,
        recalculate_lines: recalculate,
        reverse_sign_for_credit_memo:
          from.posted && from.kind === "invoice" && t.kind === "credit_memo" && !!setup?.exact_cost_reversing_mandatory,
        new_document_no: props.target.draft_no === null && props.target.document_no.trim() !== "" ? props.target.document_no.trim() : null,
        target_draft: props.target.draft_no,
        new_posting_date: props.target.posting_date || null,
        new_due_date: includeHeader ? null : props.target.due_date || null,
        target_kind: t.kind,
        target_party: includeHeader ? null : props.target.party,
        target_user: null,
      });
      props.onDone(row.draft_no);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  return (
    <ConfirmDialog
      open={props.open}
      title={t.side === "sales" ? "Copy Sales Document" : "Copy Purchase Document"}
      busy={busy}
      canConfirm={chosen !== undefined}
      onYes={() => void copy()}
      onNo={props.onClose}
      yesLabel="OK"
      noLabel="Cancel"
    >
      <div className={s.body}>
        {(error || loaded.error) && (
          <MessageBar intent="error">
            <MessageBarBody>{error ?? loaded.error}</MessageBarBody>
          </MessageBar>
        )}
        <ChoiceField
          label="Document Type"
          value={source}
          choices={SOURCES}
          onChange={(v) => {
            setSource(v);
            setDocNo(null);
          }}
        />
        <LookupField
          label="Document No."
          options={docs.map((d) => ({
            id: d.id,
            code: d.document_no,
            name: parties.find((p) => p.system_id === d.party)?.name ?? "",
          }))}
          value={docNo}
          onPick={(id) => setDocNo(Number(id))}
          onClear={() => setDocNo(null)}
        />
        <TextField label={`${t.party} No.`} value={party?.document_no ?? ""} readOnly />
        <TextField label={`${t.party} Name`} value={party?.name ?? ""} readOnly />
        <SwitchField
          label="Include Header"
          checked={includeHeader}
          onChange={(v) => {
            setIncludeHeader(v);
            setRecalculate(!v);
          }}
        />
        <SwitchField label="Recalculate Lines" checked={recalculate} onChange={setRecalculate} />
      </div>
    </ConfirmDialog>
  );
}
