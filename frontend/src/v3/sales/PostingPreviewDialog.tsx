import {
  Button,
  Dialog,
  DialogActions,
  DialogBody,
  DialogContent,
  DialogSurface,
  DialogTitle,
  Spinner,
  Table,
  TableBody,
  TableCell,
  TableHeader,
  TableHeaderCell,
  TableRow,
  makeStyles,
  mergeClasses,
  tokens,
} from "@fluentui/react-components";
import type { TradePreview } from "../../api/trade";
import { amount } from "../../lib/format";

const useStyles = makeStyles({
  surface: { maxWidth: "760px", width: "100%" },
  num: { textAlign: "right", fontVariantNumeric: "tabular-nums" },
  code: { width: "110px" },
  money: { width: "140px", "& .fui-TableHeaderCell__button": { justifyContent: "flex-end" } },
  total: { fontWeight: tokens.fontWeightSemibold },
  totalRow: { borderTop: `${tokens.strokeWidthThick} solid ${tokens.colorNeutralStroke1}` },
  question: { marginTop: tokens.spacingVerticalL },
});

export function PostingPreviewDialog(props: {
  preview: TradePreview | null;
  mode: "preview" | "post";
  documentNo: string;
  posting: boolean;
  onPost: () => void;
  onClose: () => void;
}) {
  const s = useStyles();
  const p = props.preview;
  const lines = p?.gl_effects.lines ?? [];
  return (
    <Dialog open={p !== null} onOpenChange={(_, d) => !d.open && !props.posting && props.onClose()}>
      <DialogSurface className={s.surface}>
        <DialogBody>
          <DialogTitle>{props.mode === "post" ? `Post Sales Invoice ${props.documentNo}` : "Posting Preview"}</DialogTitle>
          <DialogContent>
            <Table size="small" aria-label="G/L entries">
              <TableHeader>
                <TableRow>
                  <TableHeaderCell className={s.code}>G/L Account No.</TableHeaderCell>
                  <TableHeaderCell>Name</TableHeaderCell>
                  <TableHeaderCell className={s.money}>
                    Debit
                  </TableHeaderCell>
                  <TableHeaderCell className={s.money}>
                    Credit
                  </TableHeaderCell>
                </TableRow>
              </TableHeader>
              <TableBody>
                {lines.map((l, i) => (
                  <TableRow key={`${l.account}-${i}`}>
                    <TableCell>{l.account_code}</TableCell>
                    <TableCell>{l.account_name}</TableCell>
                    <TableCell className={s.num}>{isZero(l.debit) ? "" : amount(l.debit)}</TableCell>
                    <TableCell className={s.num}>{isZero(l.credit) ? "" : amount(l.credit)}</TableCell>
                  </TableRow>
                ))}
                <TableRow className={s.totalRow}>
                  <TableCell />
                  <TableCell className={s.total}>Total</TableCell>
                  <TableCell className={mergeClasses(s.num, s.total)}>{amount(p?.gl_effects.total_debit)}</TableCell>
                  <TableCell className={mergeClasses(s.num, s.total)}>{amount(p?.gl_effects.total_credit)}</TableCell>
                </TableRow>
              </TableBody>
            </Table>
            {props.mode === "post" && <div className={s.question}>Post this invoice?</div>}
          </DialogContent>
          <DialogActions>
            {props.mode === "post" ? (
              <>
                <Button appearance="primary" disabled={props.posting} onClick={props.onPost}>
                  {props.posting ? <Spinner size="tiny" /> : "Confirm"}
                </Button>
                <Button disabled={props.posting} onClick={props.onClose}>
                  Cancel
                </Button>
              </>
            ) : (
              <Button appearance="primary" onClick={props.onClose}>
                Close
              </Button>
            )}
          </DialogActions>
        </DialogBody>
      </DialogSurface>
    </Dialog>
  );
}

function isZero(v: string): boolean {
  return /^-?0*(\.0*)?$/.test(v.trim());
}
