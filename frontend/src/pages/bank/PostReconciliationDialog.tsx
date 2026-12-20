import { useEffect, useState } from "react";
import { makeStyles, tokens } from "@fluentui/react-components";
import { bankApi, type ReconciliationDraft } from "../../api/bank";
import { ConfirmDialog, postQuestion } from "../../templates/parts/ConfirmDialog";
import { TextField } from "../../templates/parts/Field";

const useStyles = makeStyles({ body: { display: "grid", rowGap: tokens.spacingVerticalS, marginTop: tokens.spacingVerticalM } });

export function PostReconciliationDialog(props: {
  book: string;
  draft: ReconciliationDraft | null;
  onDone: (statementNo: number) => void;
  onFailed: (message: string) => void;
  onClose: () => void;
}) {
  const s = useStyles();
  const d = props.draft;
  const [prefix, setPrefix] = useState("");
  const [busy, setBusy] = useState(false);
  const adjusting = (d?.lines ?? []).some((l) => l.adjustment !== null);

  useEffect(() => {
    setPrefix(d ? `${d.document_no}-` : "");
  }, [d]);

  const yes = async () => {
    if (!d) return;
    setBusy(true);
    try {
      const r = await bankApi.postDraft(props.book, d.draft_no, { document_no_prefix: prefix.trim(), reason: null });
      props.onDone(r.statement.statement_no);
    } catch (e) {
      props.onFailed(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  return (
    <ConfirmDialog
      open={d !== null}
      title="Post"
      busy={busy}
      canConfirm={!adjusting || prefix.trim() !== ""}
      onYes={() => void yes()}
      onNo={props.onClose}
    >
      {postQuestion("Bank Acc. Reconciliation", d ? d.document_no : null)}
      <div className={s.body}>
        {adjusting && <TextField label="Document No. Prefix" value={prefix} onChange={setPrefix} />}
      </div>
    </ConfirmDialog>
  );
}
