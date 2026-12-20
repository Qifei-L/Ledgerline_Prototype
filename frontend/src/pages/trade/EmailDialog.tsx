import { useEffect, useState } from "react";
import {
  Button,
  Checkbox,
  Dialog,
  DialogActions,
  DialogBody,
  DialogContent,
  DialogSurface,
  DialogTitle,
  Field,
  Input,
  MessageBar,
  MessageBarBody,
  Textarea,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import { mailApi } from "../../api/mail";

const useStyles = makeStyles({
  surface: { maxWidth: "640px", width: "92vw" },
  body: { display: "grid", rowGap: tokens.spacingVerticalM },
});

const splitList = (v: string) =>
  v
    .split(/[;,]/)
    .map((x) => x.trim())
    .filter(Boolean);

async function toBase64(blob: Blob): Promise<string> {
  const buf = new Uint8Array(await blob.arrayBuffer());
  let bin = "";
  for (let i = 0; i < buf.length; i += 0x8000) bin += String.fromCharCode(...buf.subarray(i, i + 0x8000));
  return btoa(bin);
}

export function EmailDialog(props: {
  book: string;
  open: boolean;
  to: string;
  subject: string;
  body: string;
  attachmentName: string;
  loadAttachment: () => Promise<Blob>;
  recordKind: string;
  recordId: string;
  onClose: () => void;
  onSent: () => void;
}) {
  const s = useStyles();
  const [to, setTo] = useState("");
  const [cc, setCc] = useState("");
  const [subject, setSubject] = useState("");
  const [body, setBody] = useState("");
  const [attach, setAttach] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!props.open) return;
    setTo(props.to);
    setCc("");
    setSubject(props.subject);
    setBody(props.body);
    setAttach(true);
    setError(null);
  }, [props.open, props.to, props.subject, props.body]);

  const send = async () => {
    setBusy(true);
    setError(null);
    try {
      const attachments = attach
        ? [{ fileName: props.attachmentName, contentType: "application/pdf", dataBase64: await toBase64(await props.loadAttachment()) }]
        : [];
      await mailApi.send(props.book, {
        to: splitList(to),
        cc: splitList(cc),
        subject,
        body,
        attachments,
        recordKind: props.recordKind,
        recordId: props.recordId,
      });
      props.onSent();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  return (
    <Dialog open={props.open} onOpenChange={(_, d) => !d.open && !busy && props.onClose()}>
      <DialogSurface className={s.surface}>
        <DialogBody>
          <DialogTitle>Send Email</DialogTitle>
          <DialogContent className={s.body}>
            {error && (
              <MessageBar intent="error">
                <MessageBarBody>{error}</MessageBarBody>
              </MessageBar>
            )}
            <Field label="To" required hint="Separate several addresses with ;">
              <Input value={to} onChange={(_, d) => setTo(d.value)} />
            </Field>
            <Field label="Cc">
              <Input value={cc} onChange={(_, d) => setCc(d.value)} />
            </Field>
            <Field label="Subject" required>
              <Input value={subject} onChange={(_, d) => setSubject(d.value)} />
            </Field>
            <Field label="Message">
              <Textarea rows={6} value={body} onChange={(_, d) => setBody(d.value)} />
            </Field>
            <Checkbox
              checked={attach}
              onChange={(_, d) => setAttach(Boolean(d.checked))}
              label={`Attach ${props.attachmentName}`}
            />
          </DialogContent>
          <DialogActions>
            <Button
              appearance="primary"
              disabled={busy || splitList(to).length === 0 || subject.trim() === ""}
              onClick={() => void send()}
            >
              {busy ? "Sending..." : "Send"}
            </Button>
            <Button disabled={busy} onClick={props.onClose}>
              Cancel
            </Button>
          </DialogActions>
        </DialogBody>
      </DialogSurface>
    </Dialog>
  );
}
