import { useEffect, useState } from "react";
import { MessageBar, MessageBarBody, makeStyles, tokens } from "@fluentui/react-components";
import { tradeApi, type PostedTradeDoc } from "../../api/trade";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";

const useStyles = makeStyles({ body: { display: "grid", rowGap: tokens.spacingVerticalS, marginTop: tokens.spacingVerticalM } });

export function CorrectDialog(props: {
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

  const correct = async () => {
    if (!props.doc) return;
    setBusy(true);
    setError(null);
    try {
      const row = await tradeApi.correct(props.book, props.doc.side, props.doc.posted_no);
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
      title="Correct"
      busy={busy}
      onYes={() => void correct()}
      onNo={props.onClose}
    >
      {correctQuestion(props.doc)}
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

function correctQuestion(doc: PostedTradeDoc | null): string {
  const noun = doc?.side === "purchase" ? "purchase invoice" : "sales invoice";
  return `The posted ${noun} ${doc?.document_no ?? ""} will be canceled, and a new version of the ${noun} will be created so that you can make the correction. Do you want to continue?`;
}
