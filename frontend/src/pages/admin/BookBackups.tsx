import { useEffect, useState } from "react";
import { useParams } from "react-router-dom";
import { Link } from "@fluentui/react-components";
import { ArrowDownloadRegular, DatabaseArrowDownRegular, DocumentArrowDownRegular } from "@fluentui/react-icons";
import { adminApi, type FullExport, type StoredBackup } from "../../api/admin";
import { saveFile } from "../../lib/download";
import { label } from "../../lib/format";
import { DATE_TIME_COLUMN, bookDateTime } from "../../lib/period";
import { FactBox, FactBoxPane, FactRows, NothingToShow } from "../../templates/parts/FactBox";
import { useLoad } from "../../lib/useLoad";
import type { Column } from "../../templates/parts/DataTable";
import { SetupList } from "../settings/SetupList";

const size = (bytes: number) =>
  bytes >= 1048576 ? `${(bytes / 1048576).toFixed(1)} MB` : `${Math.max(1, Math.round(bytes / 1024))} KB`;

export function BookBackupsPage() {
  const { book = "" } = useParams();
  const [n, setN] = useState(0);
  const loaded = useLoad(() => adminApi.backups(book), [book, n]);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [exp, setExp] = useState<FullExport | null>(null);

  useEffect(() => {
    if (!exp || exp.status === "done" || exp.status === "failed" || exp.error) return;
    const t = window.setTimeout(() => {
      adminApi
        .fullExport(book, exp.id)
        .then(setExp, (e: unknown) => setError(e instanceof Error ? e.message : String(e)));
    }, 2000);
    return () => window.clearTimeout(t);
  }, [book, exp]);

  const act = async (f: () => Promise<unknown>) => {
    setBusy(true);
    try {
      await f();
      setError(null);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  const columns: Column<StoredBackup>[] = [
    { id: "at", header: "Taken At", ...DATE_TIME_COLUMN, render: (b) => bookDateTime(b.taken_at, book) },
    { id: "size", header: "Size", width: 100, align: "end", render: (b) => size(b.bytes) },
    { id: "sha", header: "Checksum", width: 520, render: (b) => b.sha256 },
  ];
  return (
    <SetupList<StoredBackup>
      title={`Backups - ${book}`}
      rows={loaded.data ?? []}
      rowKey={(b) => b.sha256}
      columns={columns}
      search={(b) => b.taken_at}
      fields={[]}
      toForm={() => ({})}
      onDelete={(b) => adminApi.deleteBackup(book, b.sha256)}
      groups={(current) => [
        {
          label: "Backup",
          actions: [
            {
              label: "Back Up Now",
              icon: <DatabaseArrowDownRegular />,
              disabled: busy,
              onClick: () =>
                act(async () => {
                  saveFile(await adminApi.backupNow(book));
                  setN((x) => x + 1);
                }),
            },
            {
              label: "Download",
              icon: <ArrowDownloadRegular />,
              disabled: !current || busy,
              onClick: () => current && act(async () => saveFile(await adminApi.downloadBackup(book, current.sha256))),
            },
            {
              label: "Full Export with Files",
              icon: <DocumentArrowDownRegular />,
              disabled: busy || (exp !== null && exp.status !== "done" && !exp.error),
              onClick: () => act(async () => setExp(await adminApi.startFullExport(book))),
            },
          ],
        },
      ]}
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error ?? error}
      factbox={() => (
        <FactBoxPane>
          <FactBox title="Full Export">
            {exp ? (
              <>
                <FactRows
                  rows={[
                    ["Status", exp.error ? "Failed" : label(exp.status)],
                    ["Files", `${exp.done_blobs} of ${exp.total_blobs}`],
                    ["Missing Files", String(exp.missing_blobs)],
                    ["Size", size(exp.bytes_written)],
                    ...(exp.error ? ([["Error", exp.error]] as [string, string][]) : []),
                  ]}
                />
                {exp.status === "done" && !exp.error && (
                  <Link onClick={() => void act(async () => saveFile(await adminApi.downloadFullExport(book, exp.id)))}>
                    Download
                  </Link>
                )}
              </>
            ) : (
              <NothingToShow />
            )}
          </FactBox>
        </FactBoxPane>
      )}
    />
  );
}
