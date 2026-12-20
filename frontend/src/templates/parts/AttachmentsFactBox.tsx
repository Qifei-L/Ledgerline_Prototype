import { useCallback, useEffect, useRef, useState } from "react";
import {
  Button,
  Dialog,
  DialogActions,
  DialogBody,
  DialogContent,
  DialogSurface,
  DialogTitle,
  Input,
  Link,
  MessageBar,
  MessageBarBody,
  Spinner,
  Text,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import {
  ArrowDownloadRegular,
  ArrowUploadRegular,
  AttachRegular,
  DeleteRegular,
  DocumentPdfRegular,
  ImageRegular,
  LinkRegular,
  SendRegular,
} from "@fluentui/react-icons";
import { filesApi, type DocumentAttachment, type RecordKey } from "../../api/files";
import { notificationsApi, type RecordNote } from "../../api/notifications";
import { saveFile } from "../../lib/download";
import { FactBox } from "./FactBox";

const useStyles = makeStyles({
  root: { display: "flex", flexDirection: "column", rowGap: tokens.spacingVerticalL },
  section: { display: "flex", flexDirection: "column", rowGap: tokens.spacingVerticalXS },
  sectionHead: { display: "flex", alignItems: "center", justifyContent: "space-between" },
  title: { fontSize: tokens.fontSizeBase300, fontWeight: tokens.fontWeightSemibold },
  drop: {
    border: `${tokens.strokeWidthThin} dashed ${tokens.colorNeutralStroke1}`,
    padding: tokens.spacingVerticalS,
    textAlign: "center",
    cursor: "pointer",
    backgroundColor: tokens.colorNeutralBackground2,
    ":hover": { border: `${tokens.strokeWidthThin} dashed ${tokens.colorBrandStroke1}` },
  },
  row: {
    display: "grid",
    gridTemplateColumns: "auto 1fr auto auto",
    alignItems: "center",
    columnGap: tokens.spacingHorizontalXS,
    paddingTop: tokens.spacingVerticalXXS,
    paddingBottom: tokens.spacingVerticalXXS,
    borderBottom: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
  },
  name: { overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap", fontSize: tokens.fontSizeBase200 },
  meta: { fontSize: tokens.fontSizeBase100, color: tokens.colorNeutralForeground3 },
  noteRow: {
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalXXS,
    paddingTop: tokens.spacingVerticalXS,
    paddingBottom: tokens.spacingVerticalXS,
    borderBottom: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
  },
  noteTop: { display: "flex", justifyContent: "space-between", alignItems: "center" },
  noteForm: { display: "flex", columnGap: tokens.spacingHorizontalXS },
  fileInput: { display: "none" },
  linkButton: { alignSelf: "flex-start" },
  previewSurface: { maxWidth: "860px", width: "90vw" },
  previewFrame: { width: "100%", height: "70vh", border: "none" },
  previewImg: { maxWidth: "100%", maxHeight: "70vh", display: "block", margin: "0 auto" },
});

function formatBytes(n: number): string {
  if (n < 1024) return `${n} B`;
  if (n < 1024 * 1024) return `${(n / 1024).toFixed(1)} KB`;
  return `${(n / (1024 * 1024)).toFixed(1)} MB`;
}

export function AttachmentsFactBox(props: {
  book: string;
  recordKey: RecordKey;
  onCountChange?: (count: number) => void;
}) {
  const s = useStyles();
  const fileRef = useRef<HTMLInputElement>(null);
  const [items, setItems] = useState<DocumentAttachment[]>([]);
  const [notes, setNotes] = useState<RecordNote[]>([]);
  const [loading, setLoading] = useState(true);
  const [uploading, setUploading] = useState(false);
  const [noteText, setNoteText] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [preview, setPreview] = useState<{ name: string; url: string; isPdf: boolean } | null>(null);
  const recordJson = JSON.stringify(props.recordKey);

  const load = useCallback(() => {
    if (!props.book) return;
    setLoading(true);
    Promise.all([
      filesApi.attachments(props.book, { record: props.recordKey }).catch(() => [] as DocumentAttachment[]),
      notificationsApi.notes(props.book, { record: recordJson }).catch(() => [] as RecordNote[]),
    ])
      .then(([atts, ns]) => {
        setItems(atts);
        setNotes(ns);
        props.onCountChange?.(atts.length);
        setError(null);
      })
      .catch((e) => setError(e instanceof Error ? e.message : String(e)))
      .finally(() => setLoading(false));
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [props.book, recordJson]);

  useEffect(() => {
    load();
  }, [load]);

  useEffect(() => {
    return () => {
      if (preview?.url) URL.revokeObjectURL(preview.url);
    };
  }, [preview]);

  const handleFiles = async (fileList: FileList | null) => {
    if (!fileList || fileList.length === 0) return;
    setUploading(true);
    setError(null);
    try {
      for (const file of Array.from(fileList)) {
        await filesApi.uploadAttachment(props.book, props.recordKey, file);
      }
      load();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setUploading(false);
    }
  };

  const openPreview = async (att: DocumentAttachment) => {
    try {
      const f = await filesApi.downloadAttachment(props.book, att.id, true);
      const url = URL.createObjectURL(f.blob);
      setPreview({ name: `${att.file_name}.${att.file_extension}`, url, isPdf: att.content_type === "pdf" });
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    }
  };

  const download = async (att: DocumentAttachment) => {
    try {
      const f = await filesApi.downloadAttachment(props.book, att.id, false);
      saveFile(f);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    }
  };

  const remove = async (att: DocumentAttachment) => {
    try {
      await filesApi.removeAttachment(props.book, att.id);
      load();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    }
  };

  const submitNote = async () => {
    const body = noteText.trim();
    if (!body) return;
    try {
      await notificationsApi.addNote(props.book, { record: props.recordKey as unknown as Record<string, unknown>, body });
      setNoteText("");
      load();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    }
  };

  const deleteNote = async (id: number) => {
    try {
      await notificationsApi.deleteNote(props.book, id);
      load();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    }
  };

  return (
    <div className={s.root}>
      {error && (
        <MessageBar intent="error">
          <MessageBarBody>{error}</MessageBarBody>
        </MessageBar>
      )}
      <FactBox title={`Documents (${items.length})`}>
      <div className={s.section}>
        <div className={s.sectionHead}>
          <Text className={s.meta}>Attach files to this record</Text>
          <Button
            size="small"
            appearance="subtle"
            icon={<ArrowUploadRegular />}
            disabled={uploading}
            onClick={() => fileRef.current?.click()}
          >
            Attach
          </Button>
          <input
            ref={fileRef}
            className={s.fileInput}
            type="file"
            multiple
            accept=".pdf,.png,.jpg,.jpeg,.gif,.webp"
            onChange={(e) => {
              void handleFiles(e.target.files);
              e.target.value = "";
            }}
          />
        </div>

        <div
          className={s.drop}
          onClick={() => fileRef.current?.click()}
          onDragOver={(e) => e.preventDefault()}
          onDrop={(e) => {
            e.preventDefault();
            void handleFiles(e.dataTransfer.files);
          }}
        >
          {uploading ? <Spinner size="extra-tiny" /> : <Text size={200}>Drop PDF or image here, or click Attach</Text>}
        </div>

        {loading && items.length === 0 ? (
          <Spinner size="tiny" />
        ) : items.length === 0 ? (
          <Text className={s.meta}>(No documents attached)</Text>
        ) : (
          items.map((att) => (
            <div key={att.id} className={s.row}>
              {att.content_type === "pdf" ? (
                <DocumentPdfRegular fontSize={16} />
              ) : att.content_type ? (
                <ImageRegular fontSize={16} />
              ) : (
                <AttachRegular fontSize={16} />
              )}
              <div style={{ minWidth: 0 }}>
                <Link className={s.name} onClick={() => void openPreview(att)} title={`${att.file_name}.${att.file_extension}`}>
                  {att.file_name}.{att.file_extension}
                </Link>
                <div className={s.meta}>{formatBytes(att.file_size)}</div>
              </div>
              <Button
                appearance="subtle"
                size="small"
                icon={<ArrowDownloadRegular fontSize={14} />}
                aria-label="Download"
                onClick={() => void download(att)}
              />
              <Button
                appearance="subtle"
                size="small"
                icon={<DeleteRegular fontSize={14} />}
                aria-label="Delete"
                onClick={() => void remove(att)}
              />
            </div>
          ))
        )}
      </div>
      </FactBox>

      <FactBox title="Links (0)">
        {/* BACKEND-GAP(missing): record links (URL attachments, BC Links FactBox): no endpoint to add, list or delete links. */}
        <div className={s.section}>
          <Button size="small" appearance="subtle" icon={<LinkRegular />} disabled className={s.linkButton}>
            Add link
          </Button>
          <Text className={s.meta}>(Links are not available yet)</Text>
        </div>
      </FactBox>

      <FactBox title={`Notes (${notes.length})`}>
      <div className={s.section}>
        <div className={s.noteForm}>
          <Input
            size="small"
            style={{ flexGrow: 1, minWidth: 0 }}
            placeholder="Add note..."
            value={noteText}
            onChange={(_, d) => setNoteText(d.value)}
            onKeyDown={(e) => e.key === "Enter" && void submitNote()}
          />
          <Button
            size="small"
            appearance="subtle"
            icon={<SendRegular />}
            aria-label="Post note"
            disabled={!noteText.trim()}
            onClick={() => void submitNote()}
          />
        </div>
        {notes.map((n) => (
          <div key={n.id} className={s.noteRow}>
            <div className={s.noteTop}>
              <Text className={s.meta}>{n.created_at.slice(0, 16).replace("T", " ")}</Text>
              <Button
                appearance="transparent"
                size="small"
                icon={<DeleteRegular fontSize={12} />}
                aria-label="Delete note"
                onClick={() => void deleteNote(n.id)}
              />
            </div>
            <Text size={200}>{n.body}</Text>
          </div>
        ))}
      </div>
      </FactBox>

      <Dialog open={preview !== null} onOpenChange={(_, d) => !d.open && setPreview(null)}>
        <DialogSurface className={s.previewSurface}>
          <DialogBody>
            <DialogTitle>{preview?.name}</DialogTitle>
            <DialogContent>
              {preview?.isPdf ? (
                <iframe className={s.previewFrame} src={preview.url} title={preview.name} />
              ) : preview ? (
                <img className={s.previewImg} src={preview.url} alt={preview.name} />
              ) : null}
            </DialogContent>
            <DialogActions>
              <Button appearance="secondary" onClick={() => setPreview(null)}>
                Close
              </Button>
            </DialogActions>
          </DialogBody>
        </DialogSurface>
      </Dialog>
    </div>
  );
}
