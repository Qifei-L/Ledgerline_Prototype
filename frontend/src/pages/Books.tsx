import { useRef, useState } from "react";
import { useNavigate } from "react-router-dom";
import { Field as FluentField, Link, MessageBar, MessageBarBody, ProgressBar } from "@fluentui/react-components";
import { ReadOnlyCheck } from "../templates/parts/Cells";
import {
  ArchiveRegular,
  ArrowUploadRegular,
  CopyRegular,
  DatabaseArrowDownRegular,
  HistoryRegular,
  PeopleRegular,
} from "@fluentui/react-icons";
import { adminApi, RestoreUploadError, type CreatedBook, type RestoreProgress } from "../api/admin";
import type { BookSummary } from "../api/books";
import { CURRENCY_CHOICES } from "../lib/currencies";
import { label } from "../lib/format";
import { COUNTRY_CHOICES, LANGUAGE_CHOICES, TIMEZONE_CHOICES } from "../lib/localLanguage";
import { useLoad } from "../lib/useLoad";
import { ConfirmDialog } from "../templates/parts/ConfirmDialog";
import type { Column } from "../templates/parts/DataTable";
import { RecordDialog, SetupList, num, opt, str, type Form } from "./settings/SetupList";

const MONTHS = [
  "January",
  "February",
  "March",
  "April",
  "May",
  "June",
  "July",
  "August",
  "September",
  "October",
  "November",
  "December",
];


const reportingDefault = (country: unknown) => (country === "KH" ? "KHR" : "USD");

const REPORTING_INFO =
  "The second currency the book keeps every entry in, next to the base currency, for reports to head office or the tax office (Additional Reporting Currency). Exchange rates are downloaded automatically. It can't be changed once entries are posted.";

const SCALE_CHOICES = [
  { value: "", text: "Auto (from currency)" },
  { value: "0", text: "0" },
  { value: "2", text: "2" },
  { value: "3", text: "3" },
];

const BOOK_TIMEZONE_CHOICES = [{ value: "", text: "Auto (from country)" }, ...TIMEZONE_CHOICES];

export function BooksPage() {
  const navigate = useNavigate();
  const [n, setN] = useState(0);
  const loaded = useLoad(() => adminApi.books(), [n]);
  const books = loaded.data ?? [];
  const [copying, setCopying] = useState<BookSummary | null>(null);
  const [restoring, setRestoring] = useState(false);
  const [file, setFile] = useState<File | null>(null);
  const [progress, setProgress] = useState<RestoreProgress | null>(null);
  const [resumeId, setResumeId] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const [created, setCreated] = useState<CreatedBook | null>(null);
  const picker = useRef<HTMLInputElement>(null);
  const reload = () => setN((x) => x + 1);
  const open = (b: BookSummary) => navigate(`/b/${encodeURIComponent(b.code)}`);
  const run = (f: () => Promise<unknown>) =>
    f().then(
      () => {
        setActionError(null);
        reload();
      },
      (e: unknown) => setActionError(e instanceof Error ? e.message : String(e)),
    );

  const columns: Column<BookSummary>[] = [
    { id: "code", header: "Code", width: 160, sortValue: (b) => b.code, render: (b) => <Link onClick={() => open(b)}>{b.code}</Link> },
    { id: "name", header: "Name", width: 360, sortValue: (b) => b.name, render: (b) => b.name },
    { id: "user", header: "Display Code", width: 140, sortValue: (b) => b.user_code, render: (b) => b.user_code },
    { id: "role", header: "Role", width: 120, sortValue: (b) => b.role, render: (b) => label(b.role) },
    {
      id: "archived",
      header: "Archived",
      width: 80,
      sortValue: (b) => (b.archived ? 1 : 0),
      render: (b) => <ReadOnlyCheck checked={b.archived} label="Archived" />,
    },
  ];

  return (
    <SetupList<BookSummary>
      title="Books"
      rows={books}
      rowKey={(b) => b.code}
      columns={columns}
      search={(b) => `${b.code} ${b.name}`}
      fields={[
        { key: "code", label: "Code", required: true, newOnly: true },
        { key: "name", label: "Company Name", required: true },
        {
          key: "country",
          label: "Country/Region",
          kind: "choice",
          choices: COUNTRY_CHOICES,
          newOnly: true,
          derive: (v) => ({ reporting_currency: reportingDefault(v) }),
        },
        {
          key: "base_currency",
          label: "Base Currency",
          kind: "choice",
          choices: CURRENCY_CHOICES,
          required: true,
          newOnly: true,
        },
        {
          key: "reporting_currency",
          label: "Reporting Currency",
          kind: "choice",
          choices: CURRENCY_CHOICES,
          required: true,
          newOnly: true,
          info: REPORTING_INFO,
        },
        {
          key: "base_scale",
          label: "Amount Decimal Places",
          kind: "choice",
          choices: SCALE_CHOICES,
          newOnly: true,
        },
        {
          key: "fiscal_start_month",
          label: "Fiscal Year Starts",
          kind: "choice",
          choices: MONTHS.map((m, i) => ({ value: String(i + 1), text: m })),
          newOnly: true,
        },
        {
          key: "language",
          label: "Language",
          kind: "choice",
          choices: LANGUAGE_CHOICES,
          newOnly: true,
        },
        {
          key: "time_zone",
          label: "Time Zone",
          kind: "choice",
          choices: BOOK_TIMEZONE_CHOICES,
          newOnly: true,
        },
        { key: "vat", label: "VAT Registration No.", newOnly: true },
        { key: "lock", label: "Lock Date", kind: "date", newOnly: true },
      ]}
      toForm={(b): Form =>
        b
          ? { code: b.code, name: b.name }
          : {
              code: "",
              name: "",
              country: "KH",
              base_currency: "USD",
              reporting_currency: reportingDefault("KH"),
              base_scale: "",
              fiscal_start_month: "1",
              language: "en",
              time_zone: "",
              vat: "",
              lock: "",
            }
      }
      onCreate={async (f) => {
        const scaleVal = opt(f, "base_scale");
        const made = await adminApi.createBook({
          code: str(f, "code").toUpperCase(),
          company_name: str(f, "name"),
          country: opt(f, "country"),
          base_currency: str(f, "base_currency").toUpperCase(),
          base_scale: scaleVal !== null ? Number(scaleVal) : null,
          fiscal_start_month: num(f, "fiscal_start_month") ?? 1,
          language: opt(f, "language"),
          time_zone: opt(f, "time_zone"),
          vat_registration_no: opt(f, "vat"),
          lock_date: opt(f, "lock"),
          reporting_currency: str(f, "reporting_currency").toUpperCase(),
        });
        setCreated(made);
        reload();
      }}
      onUpdate={(b, f) => adminApi.renameBook(b.code, { name: str(f, "name"), user_code: null })}
      onDelete={(b) => adminApi.deleteArchived(b.code)}
      groups={(current) => [
        {
          label: "Process",
          actions: [
            { label: "Copy...", icon: <CopyRegular />, disabled: !current, onClick: () => setCopying(current) },
            {
              label: current?.archived ? "Unarchive" : "Archive",
              icon: <ArchiveRegular />,
              disabled: !current,
              onClick: () => current && run(() => adminApi.setArchived(current.code, !current.archived)),
            },
            { label: "Restore from Backup...", icon: <ArrowUploadRegular />, onClick: () => setRestoring(true) },
          ],
        },
        {
          label: "Navigate",
          actions: [
            {
              label: "Users",
              icon: <PeopleRegular />,
              disabled: !current,
              onClick: () => current && navigate(`/members?book=${encodeURIComponent(current.code)}`),
            },
            {
              label: "Backups",
              icon: <DatabaseArrowDownRegular />,
              disabled: !current,
              onClick: () => current && navigate(`/books/${encodeURIComponent(current.code)}/backups`),
            },
            {
              label: "Audit Log",
              icon: <HistoryRegular />,
              disabled: !current,
              onClick: () => current && navigate(`/books/${encodeURIComponent(current.code)}/audit`),
            },
          ],
        },
      ]}
      reload={reload}
      singleColumn
      loading={loaded.loading && !loaded.data}
      error={loaded.error ?? actionError}
      extra={
        <>
          <ConfirmDialog
            open={created !== null}
            title={`Book ${created?.code ?? ""} Created`}
            yesLabel="Open Book"
            noLabel="Close"
            onYes={() => created && navigate(`/b/${encodeURIComponent(created.code)}`)}
            onNo={() => setCreated(null)}
          >
            {created && (
              <MessageBar intent={created.reporting_currency_active ? "success" : "warning"}>
                <MessageBarBody>
                  {created.reporting_currency_active
                    ? `Reporting Currency ${created.reporting_currency ?? ""} is active.`
                    : `Reporting Currency ${created.reporting_currency ?? ""} is not active yet. ${created.reporting_currency_problem ?? ""} You can try again in General Ledger Setup.`}
                </MessageBarBody>
              </MessageBar>
            )}
          </ConfirmDialog>
          <RecordDialog
            open={copying !== null}
            title={`Copy Book ${copying?.code ?? ""}`}
            editing={false}
            initial={{ code: "", name: copying ? `${copying.name} (copy)` : "" }}
            fields={[
              { key: "code", label: "New Book Code", required: true },
              { key: "name", label: "New Company Name", required: true },
            ]}
            onClose={() => setCopying(null)}
            onSave={async (f) => {
              if (copying)
                await adminApi.copyBook(copying.code, {
                  code: str(f, "code").toUpperCase(),
                  company_name: str(f, "name"),
                });
              setCopying(null);
              reload();
            }}
          />
          <input
            ref={picker}
            type="file"
            hidden
            onChange={(e) => {
              const next = e.target.files?.[0] ?? null;
              if (resumeId && (!next || !file || next.name !== file.name || next.size !== file.size)) {
                void adminApi.cancelRestoreUpload(resumeId).catch(() => undefined);
                setResumeId(null);
                setProgress(null);
              }
              setFile(next);
              e.target.value = "";
            }}
          />
          <RecordDialog
            open={restoring}
            title="Restore from Backup"
            editing={false}
            initial={{ file: "", code: "", name: "" }}
            fields={[
              { key: "code", label: "New Book Code", required: true },
              { key: "name", label: "New Company Name", required: true },
            ]}
            yesLabel={resumeId ? "Resume" : undefined}
            onClose={() => {
              if (resumeId) void adminApi.cancelRestoreUpload(resumeId).catch(() => undefined);
              setRestoring(false);
              setFile(null);
              setProgress(null);
              setResumeId(null);
            }}
            onSave={async (f) => {
              if (!file) {
                picker.current?.click();
                throw new Error("Choose the backup file first.");
              }
              try {
                const made = await adminApi.restore(
                  file,
                  str(f, "code").toUpperCase(),
                  str(f, "name"),
                  setProgress,
                  resumeId ?? undefined,
                );
                setRestoring(false);
                setFile(null);
                setProgress(null);
                setResumeId(null);
                navigate(`/b/${encodeURIComponent(made.code)}`);
              } catch (e) {
                if (e instanceof RestoreUploadError) {
                  setResumeId(e.uploadId);
                  throw new Error(`The upload stopped: ${e.message} Choose Resume to continue from where it stopped.`);
                }
                setResumeId(null);
                throw e;
              }
            }}
          >
            <Link onClick={() => picker.current?.click()}>{file ? file.name : "Choose backup file..."}</Link>
            {progress && progress.totalBytes > 0 && (
              <FluentField
                label="Upload"
                validationState="none"
                validationMessage={`${mb(progress.sentBytes)} of ${mb(progress.totalBytes)} MB${
                  progress.sentBytes >= progress.totalBytes ? " uploaded, restoring the book..." : ""
                }`}
              >
                <ProgressBar value={progress.sentBytes / progress.totalBytes} />
              </FluentField>
            )}
          </RecordDialog>
        </>
      }
    />
  );
}

function mb(bytes: number): string {
  return (bytes / 1048576).toFixed(1);
}
