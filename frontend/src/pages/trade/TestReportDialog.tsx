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
  Table,
  TableBody,
  TableCell,
  TableHeader,
  TableHeaderCell,
  TableRow,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import type { PrePostTestReport } from "../../api/trade";

const useStyles = makeStyles({
  surface: { maxWidth: "760px", width: "90vw" },
  body: { display: "grid", rowGap: tokens.spacingVerticalM },
  error: { color: tokens.colorPaletteRedForeground1, fontWeight: tokens.fontWeightSemibold },
  warning: { color: tokens.colorPaletteMarigoldForeground1, fontWeight: tokens.fontWeightSemibold },
});

export function TestReportDialog(props: { title: string; report: PrePostTestReport | null; onClose: () => void }) {
  const s = useStyles();
  const r = props.report;
  const errors = r?.issues.filter((i) => i.severity === "error").length ?? 0;
  const warnings = (r?.issues.length ?? 0) - errors;
  return (
    <Dialog open={r !== null} onOpenChange={(_, d) => !d.open && props.onClose()}>
      <DialogSurface className={s.surface}>
        <DialogBody>
          <DialogTitle>{`${props.title} - Test Report`}</DialogTitle>
          <DialogContent className={s.body}>
            {r && r.issues.length === 0 && (
              <MessageBar intent="success">
                <MessageBarBody>{`${r.document_no}: no problems found. The document can be posted.`}</MessageBarBody>
              </MessageBar>
            )}
            {r && r.issues.length > 0 && (
              <>
                <MessageBar intent={errors ? "error" : "warning"}>
                  <MessageBarBody>
                    {`${r.document_no}: ${errors} error${errors === 1 ? "" : "s"}, ${warnings} warning${warnings === 1 ? "" : "s"}.`}
                    {errors ? " Fix the errors before posting." : ""}
                  </MessageBarBody>
                </MessageBar>
                <Table size="small" aria-label="Test report">
                  <TableHeader>
                    <TableRow>
                      <TableHeaderCell style={{ width: "90px" }}>Severity</TableHeaderCell>
                      <TableHeaderCell style={{ width: "70px" }}>Line</TableHeaderCell>
                      <TableHeaderCell>Message</TableHeaderCell>
                    </TableRow>
                  </TableHeader>
                  <TableBody>
                    {r.issues.map((i, n) => (
                      <TableRow key={n}>
                        <TableCell className={i.severity === "error" ? s.error : s.warning}>
                          {i.severity === "error" ? "Error" : "Warning"}
                        </TableCell>
                        <TableCell>{i.line_no ?? ""}</TableCell>
                        <TableCell>{i.message}</TableCell>
                      </TableRow>
                    ))}
                  </TableBody>
                </Table>
              </>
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
