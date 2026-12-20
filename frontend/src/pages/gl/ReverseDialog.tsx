import { useEffect, useState } from "react";
import { makeStyles, tokens } from "@fluentui/react-components";
import { glApi, type GlTransactionId, type PostedVoucherSummary } from "../../api/gl";
import { txText } from "../../lib/voucher";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { TextField } from "../../templates/parts/Field";

const useStyles = makeStyles({ reverseDate: { marginTop: tokens.spacingVerticalM } });

export function ReverseDialog(props: {
  book: string;
  voucher: PostedVoucherSummary | null;
  onDone: (reversal: GlTransactionId) => void;
  onError: (message: string) => void;
  onClose: () => void;
}) {
  const s = useStyles();
  const [reversalDate, setReversalDate] = useState("");
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    if (props.voucher) setReversalDate(props.voucher.date.date);
  }, [props.voucher]);

  const reverse = async () => {
    if (!props.voucher) return;
    setBusy(true);
    try {
      const res = await glApi.reverseVoucher(props.book, txText(props.voucher.id), reversalDate);
      props.onClose();
      props.onDone(res.reversal);
    } catch (e) {
      props.onError(e instanceof Error ? e.message : String(e));
      props.onClose();
    } finally {
      setBusy(false);
    }
  };

  return (
    <ConfirmDialog
      open={props.voucher !== null}
      title="Reverse"
      busy={busy}
      canConfirm={reversalDate !== ""}
      onYes={() => void reverse()}
      onNo={props.onClose}
    >
      Do you want to reverse this voucher? A reversing voucher is posted on the date below.
      <div className={s.reverseDate}>
        <TextField label="Reversal Date" type="date" value={reversalDate} onChange={setReversalDate} />
      </div>
    </ConfirmDialog>
  );
}
