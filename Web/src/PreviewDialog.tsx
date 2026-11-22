// What a posting would write (POST run with preview: true): one table per ledger; 「确认过账」 when it may post.
import Decimal from "decimal.js";
import {
  Button, Dialog as FDialog, DialogActions, DialogBody, DialogContent, DialogSurface, DialogTitle, makeStyles, Spinner, Table,
  TableBody, TableCell, TableHeader, TableHeaderCell, TableRow, Text, tokens,
} from "@fluentui/react-components";
import { text, type Row } from "./api";
import { cellText, isMoney, isNumeric, fmtMoney, type Column } from "./desc";

export interface Dialog {
  title: string;
  message: string;
  busy: boolean;
  tables: { title: string; columns: Column[]; rows: Row[] }[];
  confirm?: () => void;
}

const useStyles = makeStyles({
  surface: { maxWidth: "92vw", width: "fit-content", minWidth: "420px" },
  content: { maxHeight: "65vh", overflow: "auto" },
  h: { display: "block", marginTop: tokens.spacingVerticalL, marginBottom: tokens.spacingVerticalXS },
  table: { width: "auto", tableLayout: "auto" },
  cell: { whiteSpace: "nowrap", paddingLeft: "6px", paddingRight: "6px" },
  num: { textAlign: "right", "& .fui-TableHeaderCell__button": { justifyContent: "flex-end" } },
  total: { fontWeight: tokens.fontWeightSemibold },
});

export function PreviewDialog({ dialog, onClose }: { dialog: Dialog; onClose: () => void }) {
  const s = useStyles();
  const cls = (c: Column) => s.cell + (isNumeric(c) ? " " + s.num : "");
  return (
    <FDialog open modalType={dialog.busy ? "alert" : "modal"} onOpenChange={(_, d) => { if (!d.open && !dialog.busy) onClose(); }}>
      <DialogSurface className={s.surface} aria-label={dialog.title}>
        <DialogBody>
          <DialogTitle>{dialog.title}</DialogTitle>
          <DialogContent className={s.content}>
            <Text>{dialog.busy && <Spinner size="extra-tiny" style={{ display: "inline-flex", marginRight: 6 }} />}{dialog.message}</Text>
            {dialog.tables.map((t) => (
              <section key={t.title}>
                <Text weight="semibold" size={400} className={s.h}>{t.title}</Text>
                <Table size="extra-small" className={s.table}>
                  <TableHeader>
                    <TableRow>{t.columns.map((c) => <TableHeaderCell key={c.key} className={cls(c)}>{c.title}</TableHeaderCell>)}</TableRow>
                  </TableHeader>
                  <TableBody>
                    {t.rows.map((r, i) => (
                      <TableRow key={i}>{t.columns.map((c) => <TableCell key={c.key} className={cls(c)}>{cellText({ ...c, blankZero: true }, r)}</TableCell>)}</TableRow>
                    ))}
                    {t.columns.some(isMoney) && (
                      <TableRow className={s.total}>
                        {t.columns.map((c, j) => (
                          <TableCell key={c.key} className={cls(c)}>
                            {isMoney(c) ? fmtMoney(t.rows.reduce((a, r) => a.plus(text(r[c.key]) || 0), new Decimal(0))) : j === 0 ? "合计" : ""}
                          </TableCell>
                        ))}
                      </TableRow>
                    )}
                  </TableBody>
                </Table>
              </section>
            ))}
          </DialogContent>
          <DialogActions>
            {dialog.confirm && <Button appearance="primary" size="small" disabled={dialog.busy} onClick={dialog.confirm}>确认过账</Button>}
            <Button size="small" disabled={dialog.busy} onClick={onClose}>{dialog.confirm ? "取消" : "关闭"}</Button>
          </DialogActions>
        </DialogBody>
      </DialogSurface>
    </FDialog>
  );
}
