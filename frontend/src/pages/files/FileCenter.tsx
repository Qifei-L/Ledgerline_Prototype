import { useEffect, useRef, useState } from "react";
import { useParams } from "react-router-dom";
import {
  Button,
  Input,
  MessageBar,
  MessageBarBody,
  Text,
  makeStyles,
  mergeClasses,
  tokens,
} from "@fluentui/react-components";
import {
  ArrowDownloadRegular,
  ArrowUploadRegular,
  DeleteRegular,
  DocumentRegular,
  FolderAddRegular,
  FolderRegular,
} from "@fluentui/react-icons";
import { filesApi, type CenterFileItem, type FileFolder } from "../../api/files";
import { saveFile } from "../../lib/download";
import { useLoad } from "../../lib/useLoad";
import { CardPage } from "../../templates/CardPage";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";

const useStyles = makeStyles({
  grid: {
    display: "grid",
    gridTemplateColumns: "220px minmax(280px, 1fr) minmax(320px, 38%)",
    columnGap: tokens.spacingHorizontalL,
    rowGap: tokens.spacingVerticalL,
    minHeight: "65vh",
    marginTop: tokens.spacingVerticalM,
    "@media (max-width: 1100px)": {
      gridTemplateColumns: "200px minmax(0, 1fr)",
    },
  },
  pane: {
    border: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
    backgroundColor: tokens.colorNeutralBackground1,
    padding: tokens.spacingVerticalM,
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalS,
    minWidth: 0,
  },
  previewPane: {
    "@media (max-width: 1100px)": {
      gridColumn: "1 / -1",
    },
  },
  folderBtn: { justifyContent: "flex-start", width: "100%" },
  folderActive: {
    backgroundColor: tokens.colorBrandBackground2,
    color: tokens.colorBrandForeground1,
    fontWeight: tokens.fontWeightSemibold,
  },
  fileRow: {
    display: "flex",
    alignItems: "center",
    justifyContent: "space-between",
    columnGap: tokens.spacingHorizontalS,
    padding: tokens.spacingVerticalS,
    borderBottom: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
    cursor: "pointer",
    ":hover": { backgroundColor: tokens.colorNeutralBackground2 },
  },
  fileSelected: { backgroundColor: tokens.colorBrandBackground2 },
  fileMeta: { fontSize: tokens.fontSizeBase100, color: tokens.colorNeutralForeground3 },
  previewFrame: { width: "100%", height: "320px", border: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}` },
  previewImg: { maxWidth: "100%", maxHeight: "320px", objectFit: "contain" },
  previewText: {
    margin: 0,
    padding: tokens.spacingVerticalS,
    backgroundColor: tokens.colorNeutralBackground2,
    border: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
    fontSize: tokens.fontSizeBase200,
    whiteSpace: "pre-wrap",
    wordBreak: "break-word",
    maxHeight: "320px",
    overflow: "auto",
  },
  hidden: { display: "none" },
  newFolderRow: { display: "flex", columnGap: tokens.spacingHorizontalXS },
});

function formatBytes(n: number): string {
  if (n < 1024) return `${n} B`;
  if (n < 1024 * 1024) return `${(n / 1024).toFixed(1)} KB`;
  return `${(n / (1024 * 1024)).toFixed(1)} MB`;
}

export function FileCenterPage() {
  const s = useStyles();
  const { book = "" } = useParams();
  const [tick, setTick] = useState(0);
  const [activeFolder, setActiveFolder] = useState<number | null>(null);
  const [selectedId, setSelectedId] = useState<number | null>(null);
  const [newFolderName, setNewFolderName] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [confirmDelete, setConfirmDelete] = useState<CenterFileItem | null>(null);
  const [preview, setPreview] = useState<{ kind: "pdf" | "image" | "text" | "other"; url?: string; text?: string; mime: string } | null>(null);
  const fileInputRef = useRef<HTMLInputElement>(null);

  const loaded = useLoad(
    () => Promise.all([filesApi.folders(book), filesApi.items(book, activeFolder !== null ? { folder_id: activeFolder } : undefined)]),
    [book, activeFolder, tick],
  );
  const [folders = [], items = []] = loaded.data ?? [];
  const selected = items.find((i) => i.id === selectedId) ?? items[0] ?? null;
  const itemVersion = (it: CenterFileItem) =>
    it.current_version ?? it.versions?.[it.versions.length - 1]?.version ?? 1;
  const itemSize = (it: CenterFileItem) => {
    const ver = itemVersion(it);
    return it.versions?.find((v) => v.version === ver)?.file_size ?? it.versions?.[it.versions.length - 1]?.file_size ?? 0;
  };
  const displayName = (it: CenterFileItem) => {
    const ext = (it.extension ?? "").replace(/^\./, "");
    if (!ext || it.name.toLowerCase().endsWith(`.${ext.toLowerCase()}`)) return it.name;
    return `${it.name}.${ext}`;
  };
  const displayType = (it: CenterFileItem) =>
    (it.file_type || it.extension || preview?.mime || "file").toUpperCase();

  useEffect(() => {
    if (!selected) {
      setPreview(null);
      return;
    }
    let alive = true;
    let url: string | null = null;
    filesApi
      .downloadItem(book, selected.id)
      .then(async (res) => {
        if (!alive) return;
        const mime = (res.blob.type || "").toLowerCase();
        const ext = (selected.extension || selected.file_type || "").toLowerCase().replace(/^\./, "");
        if (mime.includes("pdf") || ext === "pdf") {
          url = URL.createObjectURL(res.blob);
          setPreview({ kind: "pdf", url, mime: mime || "application/pdf" });
        } else if (mime.startsWith("image/") || ["png", "jpg", "jpeg", "gif", "webp", "svg"].includes(ext)) {
          url = URL.createObjectURL(res.blob);
          setPreview({ kind: "image", url, mime: mime || `image/${ext}` });
        } else if (mime.startsWith("text/") || ["txt", "csv", "json", "md", "xml", "log"].includes(ext)) {
          const text = await res.blob.text();
          if (!alive) return;
          setPreview({ kind: "text", text: text.slice(0, 20000), mime: mime || "text/plain" });
        } else {
          setPreview({ kind: "other", mime: mime || ext || "application/octet-stream" });
        }
      })
      .catch(() => {
        if (alive) setPreview(null);
      });
    return () => {
      alive = false;
      if (url) URL.revokeObjectURL(url);
    };
  }, [book, selected?.id]);

  const createFolder = async () => {
    if (!newFolderName.trim()) return;
    setBusy(true);
    setError(null);
    try {
      const f: FileFolder = await filesApi.createFolder(book, { name: newFolderName.trim(), parent: activeFolder });
      setNewFolderName("");
      setActiveFolder(f.id);
      setTick((t) => t + 1);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  const upload = async (file: File) => {
    const folderId = activeFolder ?? folders[0]?.id;
    if (!folderId) {
      setError("Create a folder first before uploading files.");
      return;
    }
    setBusy(true);
    setError(null);
    try {
      const uploaded = await filesApi.uploadItem(book, folderId, file);
      setSelectedId(uploaded.id);
      setTick((t) => t + 1);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  const removeFile = async () => {
    if (!confirmDelete) return;
    setBusy(true);
    setError(null);
    try {
      await filesApi.deleteItem(book, confirmDelete.id);
      setConfirmDelete(null);
      setSelectedId(null);
      setTick((t) => t + 1);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
      setConfirmDelete(null);
    } finally {
      setBusy(false);
    }
  };

  return (
    <CardPage
      caption="File Center"
      title="File Center"
      groups={[
        {
          label: "Actions",
          actions: [
            {
              label: "Upload File",
              icon: <ArrowUploadRegular />,
              disabled: busy,
              onClick: () => fileInputRef.current?.click(),
            },
          ],
        },
      ]}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    >
      <input
        ref={fileInputRef}
        className={s.hidden}
        type="file"
        onChange={(e) => {
          const f = e.target.files?.[0];
          e.target.value = "";
          if (f) void upload(f);
        }}
      />
      {error && (
        <MessageBar intent="error">
          <MessageBarBody>{error}</MessageBarBody>
        </MessageBar>
      )}
      <div className={s.grid}>
        <div className={s.pane}>
          <Text weight="semibold">Folders</Text>
          <Button
            appearance="subtle"
            icon={<FolderRegular />}
            className={mergeClasses(s.folderBtn, activeFolder === null && s.folderActive)}
            onClick={() => setActiveFolder(null)}
          >
            All Files
          </Button>
          {folders.map((f) => (
            <Button
              key={f.id}
              appearance="subtle"
              icon={<FolderRegular />}
              className={mergeClasses(s.folderBtn, activeFolder === f.id && s.folderActive)}
              onClick={() => setActiveFolder(f.id)}
            >
              {f.name}
            </Button>
          ))}
          <div className={s.newFolderRow}>
            <Input
              size="small"
              placeholder="New folder..."
              value={newFolderName}
              onChange={(_, d) => setNewFolderName(d.value)}
            />
            <Button
              size="small"
              aria-label="Create folder"
              icon={<FolderAddRegular />}
              disabled={busy || !newFolderName.trim()}
              onClick={() => void createFolder()}
            />
          </div>
        </div>

        <div className={s.pane}>
          <Text weight="semibold">Files ({items.length})</Text>
          {items.length === 0 ? (
            <Text size={200}>No files in this folder yet. Click Upload File above.</Text>
          ) : (
            items.map((item) => (
              <div
                key={item.id}
                className={mergeClasses(s.fileRow, selected?.id === item.id && s.fileSelected)}
                onClick={() => setSelectedId(item.id)}
              >
                <div style={{ display: "flex", alignItems: "center", gap: 8, minWidth: 0 }}>
                  <DocumentRegular />
                  <div style={{ minWidth: 0 }}>
                    <Text block truncate wrap={false}>
                      {displayName(item)}
                    </Text>
                    <Text className={s.fileMeta}>
                      v{itemVersion(item)} · {formatBytes(itemSize(item))}
                    </Text>
                  </div>
                </div>
                <div style={{ display: "flex", gap: 4 }}>
                  <Button
                    size="small"
                    appearance="subtle"
                    aria-label="Download file"
                    icon={<ArrowDownloadRegular />}
                    onClick={(e) => {
                      e.stopPropagation();
                      void filesApi.downloadItem(book, item.id).then(saveFile).catch(() => undefined);
                    }}
                  />
                  <Button
                    size="small"
                    appearance="subtle"
                    aria-label="Delete file"
                    icon={<DeleteRegular />}
                    onClick={(e) => {
                      e.stopPropagation();
                      setConfirmDelete(item);
                    }}
                  />
                </div>
              </div>
            ))
          )}
        </div>

        <div className={mergeClasses(s.pane, s.previewPane)}>
          <Text weight="semibold">Preview</Text>
          {selected ? (
            <>
              <Text weight="semibold">{displayName(selected)}</Text>
              <Text className={s.fileMeta}>
                Type: {displayType(selected)} · Size: {formatBytes(itemSize(selected))} · Version {itemVersion(selected)}
              </Text>
              {preview?.kind === "pdf" && preview.url && (
                <iframe className={s.previewFrame} src={preview.url} title={displayName(selected)} />
              )}
              {preview?.kind === "image" && preview.url && (
                <img className={s.previewImg} src={preview.url} alt={displayName(selected)} />
              )}
              {preview?.kind === "text" && (
                <pre className={s.previewText}>{preview.text || "(empty file)"}</pre>
              )}
              {preview?.kind === "other" && (
                <Button
                  appearance="secondary"
                  icon={<ArrowDownloadRegular />}
                  onClick={() => void filesApi.downloadItem(book, selected.id).then(saveFile).catch(() => undefined)}
                >
                  Download {displayName(selected)}
                </Button>
              )}
            </>
          ) : (
            <Text size={200}>Select a file to preview.</Text>
          )}
        </div>
      </div>
      <ConfirmDialog
        open={confirmDelete !== null}
        title="Delete File"
        busy={busy}
        onNo={() => setConfirmDelete(null)}
        onYes={() => void removeFile()}
      >
        Delete file "{confirmDelete?.name}"?
      </ConfirmDialog>
    </CardPage>
  );
}
