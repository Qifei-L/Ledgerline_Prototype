// What a posting would write (POST run with preview: true): one table per ledger; 「确认过账」 when it may post. A refusal
// shows the server's errors as a list, each with 「跳到第 N 行」 when it names a line.
import Decimal from "decimal.js";
import {
  Button, Dialog as FDialog, DialogActions, DialogBody, DialogContent, DialogSurface, DialogTitle, Link, makeStyles, MessageBar,
  MessageBarBody, MessageBarTitle, Spinner, Table, TableBody, TableCell, TableHeader, TableHeaderCell, TableRow, Text, tokens,
} from "@fluentui/react-components";
import { text, type Row } from "./api";
import { cellText, isMoney, isNumeric, fmtMoney, type Column } from "./desc";

export interface Dialog {
  title: string;
  message: string;
  busy: boolean;
  tables: { title: string; columns: Column[]; rows: Row[] }[];
  confirm?: () => void;
  /** A refusal: the title and one entry per error the server named. */
  errorTitle?: string;
  errors?: DialogError[];
}

export interface DialogError {
  text: string;
  /** The grid line it names (1-based) and how to get there (the dialog closes first). */
  row?: number;
  go?: () => void;
}

const useStyles = makeStyles({
  surface: { maxWidth: "92vw", width: "fit-content", minWidth: "420px" },
  content: { maxHeight: "65vh", overflow: "auto" },
  h: { display: "block", marginTop: tokens.spacingVerticalL, marginBottom: tokens.spacingVerticalXS },
  table: { width: "auto", tableLayout: "auto" },
  cell: { whiteSpace: "nowrap", paddingLeft: "6px", paddingRight: "6px" },
  num: { textAlign: "right", "& .fui-TableHeaderCell__button": { justifyContent: "flex-end" } },
  total: { fontWeight: tokens.fontWeightSemibold },
  errs: { margin: `${tokens.spacingVerticalXS} 0 0`, paddingLeft: "18px" },
  err: { marginBottom: "2px" },
  jump: { marginLeft: tokens.spacingHorizontalS, whiteSpace: "nowrap" },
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
            {(dialog.busy || dialog.message) && (
              <Text>{dialog.busy && <Spinner size="extra-tiny" style={{ display: "inline-flex", marginRight: 6 }} />}{dialog.message}</Text>
            )}
            {!!dialog.errors?.length && (
              <MessageBar intent="error" layout="multiline">
                <MessageBarBody>
                  <MessageBarTitle>{dialog.errorTitle}</MessageBarTitle>
                  <ul className={s.errs}>
                    {dialog.errors.map((e, i) => (
                      <li key={i} className={s.err}>
                        {e.text}
                        {e.go && <Link as="button" className={s.jump} onClick={() => { onClose(); e.go!(); }}>跳到第 {e.row} 行</Link>}
                      </li>
                    ))}
                  </ul>
                </MessageBarBody>
              </MessageBar>
            )}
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
