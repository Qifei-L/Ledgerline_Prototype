import { useRef, useState } from "react";
import {
  Button,
  Dialog,
  DialogActions,
  DialogBody,
  DialogContent,
  DialogSurface,
  DialogTitle,
  Divider,
  Link,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import { ErrorCircleRegular } from "@fluentui/react-icons";
import { ApiError } from "../../api/client";

const useStyles = makeStyles({
  surface: { maxWidth: "480px" },
  title: { display: "flex", alignItems: "flex-start", columnGap: tokens.spacingHorizontalS },
  icon: { flexShrink: 0, fontSize: "24px", marginTop: "2px", color: tokens.colorBrandForeground1 },
  content: { display: "flex", flexDirection: "column", rowGap: tokens.spacingVerticalM },
  body: { whiteSpace: "pre-line" },
  actions: { paddingTop: tokens.spacingVerticalS },
});

export interface ErrorInfo {
  title: string;
  message: string;
  details: string;
  conflict?: boolean;
}

export function errorInfo(e: unknown, title: string): ErrorInfo {
  const raw = e instanceof Error ? e.message : String(e);
  const message = raw.charAt(0).toUpperCase() + raw.slice(1);
  const details =
    e instanceof ApiError ? [message, `Status: ${e.status}`, e.code ? `Code: ${e.code}` : ""].filter(Boolean).join("\n") : message;
  const conflict = e instanceof ApiError && e.code === "Book.VersionConflict";
  return { title: conflict ? "Someone else changed this record" : title, message, details, conflict };
}

export function ErrorDialog(props: { error: ErrorInfo | null; onClose: () => void }) {
  const s = useStyles();
  const [copied, setCopied] = useState(false);
  const last = useRef<ErrorInfo | null>(null);
  if (props.error) last.current = props.error;
  const e = props.error ?? last.current;
  return (
    <Dialog
      open={props.error !== null}
      onOpenChange={(_, d) => {
        if (!d.open) {
          setCopied(false);
          props.onClose();
        }
      }}
    >
      <DialogSurface className={s.surface}>
        <DialogBody>
          <DialogTitle>
            <span className={s.title}>
              <ErrorCircleRegular className={s.icon} />
              <span>{e?.title}</span>
            </span>
          </DialogTitle>
          <DialogContent className={s.content}>
            <span className={s.body}>{e?.message}</span>
            <Link
              onClick={() => {
                if (e) void navigator.clipboard?.writeText(e.details).then(() => setCopied(true));
              }}
            >
              {copied ? "Details copied" : "Copy details"}
            </Link>
            <Divider />
          </DialogContent>
          <DialogActions className={s.actions}>
            {e?.conflict && (
              <Button appearance="primary" onClick={() => window.location.reload()}>
                Reload
              </Button>
            )}
            <Button
              appearance={e?.conflict ? "secondary" : "primary"}
              onClick={() => {
                setCopied(false);
                props.onClose();
              }}
            >
              OK
            </Button>
          </DialogActions>
        </DialogBody>
      </DialogSurface>
    </Dialog>
  );
}

export function useRunAction() {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<ErrorInfo | null>(null);
  const run = async (what: () => Promise<void>, failTitle = "Something went wrong") => {
    setBusy(true);
    try {
      await what();
    } catch (e) {
      setError(errorInfo(e, failTitle));
    } finally {
      setBusy(false);
    }
  };
  const dialog = <ErrorDialog error={error} onClose={() => setError(null)} />;
  return { busy, run, dialog };
}