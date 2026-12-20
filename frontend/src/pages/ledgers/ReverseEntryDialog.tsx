import { useEffect, useState } from "react";
import { MessageBar, MessageBarBody, makeStyles, tokens } from "@fluentui/react-components";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { TextField } from "../../templates/parts/Field";
import { useNotify } from "../../lib/notify";

const useStyles = makeStyles({ body: { display: "grid", rowGap: tokens.spacingVerticalS, marginTop: tokens.spacingVerticalM } });

export function ReverseEntryDialog(props: {
  entry: { document_no: string; posting_date: string } | null;
  reverse: (reversalDate: string, memo: string) => Promise<void>;
  onClose: () => void;
}) {
  const s = useStyles();
  const [date, setDate] = useState("");
  const [memo, setMemo] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [shown, setShown] = useState(props.entry);

  useEffect(() => {
    setError(null);
    if (!props.entry) return;
    setShown(props.entry);
    setDate(props.entry.posting_date);
    setMemo(`Reversal of ${props.entry.document_no}`);
  }, [props.entry]);

  const notify = useNotify();
  const yes = async () => {
    setBusy(true);
    setError(null);
    const no = props.entry?.document_no;
    try {
      await props.reverse(date, memo.trim());
      notify.success(no ? `${no} has been reversed.` : "The entry has been reversed.");
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  return (
    <ConfirmDialog
      open={props.entry !== null}
      title="Reverse Transaction"
      busy={busy}
      canConfirm={date !== ""}
      onYes={() => void yes()}
      onNo={props.onClose}
    >
      {`Do you want to reverse the entries of ${shown?.document_no ?? ""}?`}
      <div className={s.body}>
        {error && (
          <MessageBar intent="error">
            <MessageBarBody>{error}</MessageBarBody>
          </MessageBar>
        )}
        <TextField label="Posting Date" type="date" value={date} onChange={setDate} />
        <TextField label="Description" value={memo} onChange={setMemo} />
      </div>
    </ConfirmDialog>
  );
}
