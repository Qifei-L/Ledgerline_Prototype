import { useEffect, useRef, useState } from "react";
import { MessageBar, MessageBarBody, makeStyles, tokens } from "@fluentui/react-components";
import { tradeApi, type PostedTradeDoc, type ReversalOutcome } from "../../api/trade";
import { date as showDate, money } from "../../lib/format";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { TextField } from "../../templates/parts/Field";

const useStyles = makeStyles({
  body: {
    display: "grid",
    rowGap: tokens.spacingVerticalS,
    marginTop: tokens.spacingVerticalM,
  },
});

export function TradeReverseDialog(props: {
  book: string;
  doc: PostedTradeDoc | null;
  onDone: (outcome: ReversalOutcome) => void;
  onClose: () => void;
}) {
  const s = useStyles();
  const [date, setDate] = useState("");
  const [no, setNo] = useState("");
  const [blockers, setBlockers] = useState<string[]>([]);
  const [unapplies, setUnapplies] = useState<string[]>([]);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const doc = props.doc;
  const lastDoc = useRef<PostedTradeDoc | null>(null);
  if (doc) lastDoc.current = doc;
  const shownNo = (doc ?? lastDoc.current)?.document_no ?? "";
  const sending = useRef(false);
  const openedAt = useRef(0);

  useEffect(() => {
    setError(null);
    setBlockers([]);
    setUnapplies([]);
    setNo("");
    if (!doc) return;
    openedAt.current = Date.now();
    tradeApi
      .reversePreview(props.book, doc.side, doc.posted_no)
      .then((p) => {
        setDate(p.default_date);
        setNo(p.suggested_document_no);
        setBlockers(p.blockers);
        setUnapplies(
          p.unapplied.map((a) => {
            const other = a.target_document_no === doc.document_no ? a.applying_document_no : a.target_document_no;
            return `${other} (${money(a.amount, a.currency)}, applied ${showDate(a.applied_on)})`;
          }),
        );
      })
      .catch((e: unknown) => setError(e instanceof Error ? e.message : String(e)));
  }, [doc, props.book]);

  const reverse = async () => {
    if (!doc || sending.current) return;
    sending.current = true;
    setBusy(true);
    setError(null);
    try {
      props.onDone(
        await tradeApi.reverse(props.book, doc.side, doc.posted_no, {
          reversal_date: date,
          reason: null,
        }),
      );
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      sending.current = false;
      setBusy(false);
    }
  };

  return (
    <ConfirmDialog
      open={doc !== null}
      title="Cancel"
      busy={busy}
      canConfirm={blockers.length === 0 && date !== ""}
      okOnly={blockers.length > 0 || error !== null}
      onYes={() => void reverse()}
      onNo={() => Date.now() - openedAt.current > 500 && props.onClose()}
    >
      {blockers.length > 0 ? `${shownNo} can't be cancelled.` : `Cancel ${shownNo}? A credit memo will be posted that reverses it.`}
      <div className={s.body}>
        {unapplies.length > 0 && blockers.length === 0 && (
          <MessageBar intent="info" layout="multiline">
            <MessageBarBody>
              {`${shownNo} is applied to ${unapplies.join(", ")}. Cancelling unapplies ${unapplies.length === 1 ? "it" : "them"} first; ${unapplies.length === 1 ? "the payment is not cancelled and becomes" : "the payments are not cancelled and become"} open again.`}
            </MessageBarBody>
          </MessageBar>
        )}
        {blockers.map((b) => (
          <MessageBar key={b} intent="warning">
            <MessageBarBody>{b}</MessageBarBody>
          </MessageBar>
        ))}
        {error && (
          <MessageBar intent="error">
            <MessageBarBody>{error}</MessageBarBody>
          </MessageBar>
        )}
        {blockers.length === 0 && (
          <>
            <TextField label="Posting Date" type="date" value={date} onChange={setDate} />
            <TextField label="No." value={no} readOnly />
          </>
        )}
      </div>
    </ConfirmDialog>
  );
}
