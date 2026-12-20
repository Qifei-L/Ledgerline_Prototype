import { useEffect, useState } from "react";
import { MessageBar, MessageBarBody, makeStyles, tokens } from "@fluentui/react-components";
import { tradeApi, type PostedTradeDoc } from "../../api/trade";
import { today } from "../../lib/period";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";

const useStyles = makeStyles({
  body: { display: "grid", rowGap: tokens.spacingVerticalS, marginTop: tokens.spacingVerticalM },
});

export function CorrectiveCreditMemoDialog(props: {
  book: string;
  doc: PostedTradeDoc | null;
  onDone: (draftNo: number) => void;
  onClose: () => void;
}) {
  const s = useStyles();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    setError(null);
  }, [props.doc]);

  const create = async () => {
    if (!props.doc) return;
    setBusy(true);
    setError(null);
    try {
      const row = await tradeApi.copyDocument(
        props.book, props.doc.side,
        { posted_doc: props.doc.posted_no },
        {
          include_header: true,
          recalculate_lines: false,
          reverse_sign_for_credit_memo: true,
          new_document_no: null,
          target_draft: null,
          new_posting_date: today(),
          new_due_date: null,
          target_kind: "credit_memo",
          target_party: null,
          target_user: null,
        },
      );
      props.onDone(row.draft_no);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  return (
    <ConfirmDialog
      open={props.doc !== null}
      title="Create Corrective Credit Memo"
      busy={busy}
      onYes={() => void create()}
      onNo={props.onClose}
    >
      {`Do you want to create a corrective credit memo for ${props.doc?.document_no ?? ""}?`}
      <div className={s.body}>
        {error && (
          <MessageBar intent="error">
            <MessageBarBody>{error}</MessageBarBody>
          </MessageBar>
        )}
      </div>
    </ConfirmDialog>
  );
}
