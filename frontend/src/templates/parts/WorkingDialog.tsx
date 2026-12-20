import { useEffect } from "react";
import { Dialog, DialogBody, DialogContent, DialogSurface, DialogTitle, Spinner, Text, makeStyles, tokens } from "@fluentui/react-components";

const useStyles = makeStyles({
  surface: { maxWidth: "420px" },
  body: { display: "grid", rowGap: tokens.spacingVerticalXS },
  row: { display: "flex", alignItems: "center", columnGap: tokens.spacingHorizontalS },
});

export function WorkingDialog(props: { open: boolean; lines: string[] }) {
  const s = useStyles();
  useEffect(() => {
    if (!props.open) return;
    const warn = (e: BeforeUnloadEvent) => {
      e.preventDefault();
      e.returnValue = "";
    };
    window.addEventListener("beforeunload", warn);
    return () => window.removeEventListener("beforeunload", warn);
  }, [props.open]);
  return (
    <Dialog open={props.open} modalType="alert">
      <DialogSurface className={s.surface}>
        <DialogBody>
          <DialogTitle>Working on it...</DialogTitle>
          <DialogContent className={s.body}>
            {props.lines.map((l, i) => (
              <span key={l} className={s.row}>
                {i === props.lines.length - 1 && <Spinner size="extra-tiny" />}
                <Text>{l}</Text>
              </span>
            ))}
          </DialogContent>
        </DialogBody>
      </DialogSurface>
    </Dialog>
  );
}
