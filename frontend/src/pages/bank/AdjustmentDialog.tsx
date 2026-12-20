import { useEffect, useState } from "react";
import { makeStyles, tokens } from "@fluentui/react-components";
import type { DraftAdjustment, DraftLine } from "../../api/bank";
import type { GlAccount } from "../../api/gl";
import { accountOptions } from "../../lib/accountFilter";
import { useBankGroupAccounts } from "../../lib/useBankGroupAccounts";
import { amount } from "../../lib/format";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { LookupField, TextField } from "../../templates/parts/Field";

const useStyles = makeStyles({ body: { display: "grid", rowGap: tokens.spacingVerticalS, marginTop: tokens.spacingVerticalM } });

export function AdjustmentDialog(props: {
  book: string;
  line: DraftLine | null;
  accounts: GlAccount[];
  onSave: (body: DraftAdjustment) => void;
  onClose: () => void;
}) {
  const s = useStyles();
  const l = props.line;
  const [account, setAccount] = useState<number | null>(null);
  const [docNo, setDocNo] = useState("");
  const [memo, setMemo] = useState("");

  useEffect(() => {
    setAccount(l?.adjustment?.offset_account ?? null);
    setDocNo(l?.adjustment?.document_no ?? l?.reference ?? "");
    setMemo(l?.adjustment?.memo ?? l?.description ?? "");
  }, [l]);

  const bankGroupAccounts = useBankGroupAccounts(props.book);
  const options = accountOptions(props.accounts, { directOnly: true, includeId: account, exclude: bankGroupAccounts });

  return (
    <ConfirmDialog
      open={l !== null}
      title="Transfer Difference to Account"
      canConfirm={account !== null}
      onYes={() =>
        account !== null &&
        props.onSave({ offset_account: account, document_no: docNo.trim() || null, base: "translate", dimensions: [], memo: memo.trim() })
      }
      onNo={props.onClose}
    >
      {`Statement line ${l?.description ?? ""}, ${amount(l?.signed_amount)}`}
      <div className={s.body}>
        <LookupField label="Account No." options={options} value={account} onPick={(v) => setAccount(Number(v))} />
        <TextField label="Document No." value={docNo} onChange={setDocNo} />
        <TextField label="Description" value={memo} onChange={setMemo} />
      </div>
    </ConfirmDialog>
  );
}
