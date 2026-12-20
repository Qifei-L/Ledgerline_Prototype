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
  Table,
  TableBody,
  TableCell,
  TableHeader,
  TableHeaderCell,
  TableRow,
  makeStyles,
} from "@fluentui/react-components";
import { approvalsApi, type ApprovalDocKind } from "../../api/approvals";
import { useLoad } from "../../lib/useLoad";
import { amount, date } from "../../lib/format";

const useStyles = makeStyles({
  surface: { maxWidth: "900px", width: "92vw" },
  num: { textAlign: "right" },
});

const STATUS: Record<string, string> = {
  created: "Created",
  open: "Open",
  approved: "Approved",
  rejected: "Rejected",
  canceled: "Canceled",
};

export function ApprovalsDialog(props: {
  book: string;
  open: boolean;
  docType: ApprovalDocKind;
  docNo: string;
  onClose: () => void;
}) {
  const s = useStyles();
  const rows = useLoad(
    () => (props.open ? approvalsApi.entries(props.book, { doc_type: props.docType, doc_no: props.docNo }) : Promise.resolve([])),
    [props.book, props.open, props.docType, props.docNo],
  );
  return (
    <Dialog open={props.open} onOpenChange={(_, d) => !d.open && props.onClose()}>
      <DialogSurface className={s.surface}>
        <DialogBody>
          <DialogTitle>{`Approval Entries - ${props.docNo}`}</DialogTitle>
          <DialogContent>
            {rows.loading && <Spinner size="small" />}
            {rows.error && (
              <MessageBar intent="error">
                <MessageBarBody>{rows.error}</MessageBarBody>
              </MessageBar>
            )}
            {!rows.loading && !rows.error && (rows.data ?? []).length === 0 && (
              <MessageBar intent="info">
                <MessageBarBody>No approval requests have been sent for this document.</MessageBarBody>
              </MessageBar>
            )}
            {(rows.data ?? []).length > 0 && (
              <Table size="small" aria-label="Approval entries">
                <TableHeader>
                  <TableRow>
                    <TableHeaderCell>Seq.</TableHeaderCell>
                    <TableHeaderCell>Status</TableHeaderCell>
                    <TableHeaderCell>Sender</TableHeaderCell>
                    <TableHeaderCell>Approver</TableHeaderCell>
                    <TableHeaderCell className={s.num}>Amount</TableHeaderCell>
                    <TableHeaderCell>Date Sent</TableHeaderCell>
                    <TableHeaderCell>Due Date</TableHeaderCell>
                    <TableHeaderCell>Comment</TableHeaderCell>
                  </TableRow>
                </TableHeader>
                <TableBody>
                  {(rows.data ?? []).map((e) => (
                    <TableRow key={e.system_id}>
                      <TableCell>{e.sequence_no}</TableCell>
                      <TableCell>{STATUS[e.status] ?? e.status}</TableCell>
                      <TableCell>{e.sender_id}</TableCell>
                      <TableCell>{e.approver_id}</TableCell>
                      <TableCell className={s.num}>{amount(e.amount)}</TableCell>
                      <TableCell>{date(e.date_sent)}</TableCell>
                      <TableCell>{e.due_date ? date(e.due_date) : ""}</TableCell>
                      <TableCell>{e.comment ?? ""}</TableCell>
                    </TableRow>
                  ))}
                </TableBody>
              </Table>
            )}
          </DialogContent>
          <DialogActions>
            <Button appearance="primary" onClick={props.onClose}>
              Close
            </Button>
          </DialogActions>
        </DialogBody>
      </DialogSurface>
    </Dialog>
  );
}
