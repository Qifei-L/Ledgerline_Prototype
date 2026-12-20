import {
  Button,
  Dialog,
  DialogActions,
  DialogBody,
  DialogContent,
  DialogSurface,
  DialogTitle,
  MessageBar,
  MessageBarBody,
  Spinner,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import { bankApi, type OutstandingItem } from "../../api/bank";
import { amount, date } from "../../lib/format";
import { useLoad } from "../../lib/useLoad";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FieldGrid, TextField } from "../../templates/parts/Field";

const useStyles = makeStyles({
  surface: { maxWidth: "900px", width: "90vw" },
  body: { display: "grid", rowGap: tokens.spacingVerticalM },
});

export function TestReportDialog(props: { book: string; draftNo: number | null; onClose: () => void }) {
  const s = useStyles();
  const loaded = useLoad(
    () => (props.draftNo === null ? Promise.resolve(null) : bankApi.testDraft(props.book, props.draftNo)),
    [props.book, props.draftNo],
  );
  const r = loaded.data;
  const columns: Column<OutstandingItem>[] = [
    { id: "date", header: "Posting Date", width: 100, render: (o) => date(o.posting_date) },
    { id: "doc", header: "Document No.", width: 120, render: (o) => o.document_no },
    { id: "desc", header: "Description", width: 260, render: (o) => o.memo },
    { id: "amount", header: "Amount", width: 120, align: "end", render: (o) => amount(o.signed_amount) },
  ];
  const f = (label: string, value: string | undefined) => <TextField label={label} value={amount(value)} readOnly number />;

  return (
    <Dialog open={props.draftNo !== null} onOpenChange={(_, v) => !v.open && props.onClose()}>
      <DialogSurface className={s.surface}>
        <DialogBody>
          <DialogTitle>Bank Acc. Recon. - Test</DialogTitle>
          <DialogContent className={s.body}>
            {loaded.loading && !r && <Spinner />}
            {loaded.error && (
              <MessageBar intent="error">
                <MessageBarBody>{loaded.error}</MessageBarBody>
              </MessageBar>
            )}
            {r?.errors.map((e) => (
              <MessageBar key={e} intent="error">
                <MessageBarBody>{e}</MessageBarBody>
              </MessageBar>
            ))}
            {r?.warnings.map((w) => (
              <MessageBar key={w} intent="warning">
                <MessageBarBody>{w}</MessageBarBody>
              </MessageBar>
            ))}
            {r && (
              <>
                <FieldGrid
                  left={
                    <>
                      {f("Balance Last Statement", r.draft_opening_balance)}
                      {f("Total Statement Lines", r.total_statement_lines)}
                      {f("Computed Ending Balance", r.computed_ending_balance)}
                      {f("Statement Ending Balance", r.statement_ending_balance)}
                      {f("Difference", r.statement_balance_difference)}
                      {f("Total Applied Amount", r.total_matched_amount)}
                      {f("Total Adjustments", r.total_adjustment_amount)}
                    </>
                  }
                  right={
                    <>
                      {f("G/L Balance", r.gl_base_balance_as_of_date)}
                      {f("Bank Account Balance", r.book_balance_as_of_date)}
                      {f("Outstanding Deposits", r.outstanding_deposits_in_transit)}
                      {f("Outstanding Payments", r.outstanding_checks_and_withdrawals)}
                      {f("Total Outstanding", r.net_outstanding)}
                      {f("Reconciled Balance", r.reconciled_balance)}
                    </>
                  }
                />
                <DataTable label="Outstanding entries" rows={r.outstanding_entries} columns={columns} rowKey={(o) => o.entry_no} />
              </>
            )}
          </DialogContent>
          <DialogActions>
            <Button onClick={props.onClose}>Close</Button>
          </DialogActions>
        </DialogBody>
      </DialogSurface>
    </Dialog>
  );
}
