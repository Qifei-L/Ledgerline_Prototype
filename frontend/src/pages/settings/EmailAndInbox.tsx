import { useEffect, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Badge, MessageBar, MessageBarBody, Text } from "@fluentui/react-components";
import {
  ArrowDownloadRegular,
  DeleteRegular,
  MailRegular,
  SaveRegular,
  ShieldTaskRegular,
} from "@fluentui/react-icons";
import { adminApi } from "../../api/admin";
import { ApiError } from "../../api/client";
import { mailApi, type MailSettings, type SentEmailRow } from "../../api/mail";
import { reportsApi, type ReportInboxEntry } from "../../api/reports";
import { saveFile } from "../../lib/download";
import { label } from "../../lib/format";
import { DATE_TIME_COLUMN, bookDateTime } from "../../lib/period";
import { useLoad } from "../../lib/useLoad";
import { CardPage } from "../../templates/CardPage";
import { ListPage } from "../../templates/ListPage";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FastTab } from "../../templates/parts/FastTab";
import { ChoiceField, FieldGrid, SwitchField, TextField } from "../../templates/parts/Field";
import type { SaveState } from "../../templates/parts/PageHeader";


function useUserNames(book: string) {
  const loaded = useLoad(() => adminApi.members(book).catch(() => []), [book]);
  const byId = new Map((loaded.data ?? []).map((m) => [m.user_id, m.name]));
  return (id: string) => byId.get(id) ?? id;
}

type SmtpAccess = { settings: MailSettings } | { forbidden: true };

const fileSize = (bytes: number | null | undefined) => {
  if (bytes == null) return "";
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / 1024 / 1024).toFixed(1)} MB`;
};

export function EmailSettingsPage() {
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const [tick, setTick] = useState(0);
  const smtp = useLoad<SmtpAccess>(
    () =>
      mailApi.settings().then(
        (settings) => ({ settings }),
        (e: unknown) => {
          if (e instanceof ApiError && e.status === 403) return { forbidden: true };
          throw e;
        },
      ),
    [tick],
  );
  const [status, setStatus] = useState("");
  const [kind, setKind] = useState("");
  const [recordId, setRecordId] = useState("");
  const [recordQuery, setRecordQuery] = useState("");
  const sent = useLoad(
    () =>
      mailApi.sentEmails(book, {
        status: status || undefined,
        record_kind: kind || undefined,
        record_id: recordQuery || undefined,
        limit: 200,
      }),
    [book, tick, status, kind, recordQuery],
  );
  const [kinds, setKinds] = useState<string[]>([]);
  const userName = useUserNames(book);
  const [host, setHost] = useState("");
  const [port, setPort] = useState("587");
  const [security, setSecurity] = useState("starttls");
  const [user, setUser] = useState("");
  const [password, setPassword] = useState("");
  const [from, setFrom] = useState("");
  const [fromName, setFromName] = useState("");
  const [testTo, setTestTo] = useState("");
  const [save, setSave] = useState<SaveState>("saved");
  const [error, setError] = useState<string | null>(null);
  const [info, setInfo] = useState<string | null>(null);

  const cfg = smtp.data && "settings" in smtp.data ? smtp.data.settings : null;
  const forbidden = smtp.data !== null && smtp.data !== undefined && "forbidden" in smtp.data;

  useEffect(() => {
    if (!cfg) return;
    setHost(cfg.host);
    setPort(String(cfg.port || 587));
    setSecurity(cfg.security || "starttls");
    setUser(cfg.user);
    setFrom(cfg.from);
    setFromName(cfg.fromName);
  }, [cfg]);

  useEffect(() => {
    const found = (sent.data ?? []).map((r) => r.record_kind).filter((k): k is string => !!k);
    if (found.some((k) => !kinds.includes(k))) setKinds((prev) => [...new Set([...prev, ...found])].sort());
  }, [sent.data, kinds]);

  const persist = async () => {
    setSave("saving");
    setError(null);
    setInfo(null);
    try {
      await mailApi.updateSettings({
        host: host.trim(),
        port: Number(port) || 587,
        security,
        user: user.trim(),
        password: password || null,
        from: from.trim(),
        fromName: fromName.trim(),
      });
      setPassword("");
      setSave("saved");
      setInfo("SMTP settings saved.");
      setTick((t) => t + 1);
    } catch (e) {
      setSave("error");
      setError(e instanceof Error ? e.message : String(e));
    }
  };

  const sendTest = async () => {
    setError(null);
    setInfo(null);
    try {
      const r = await mailApi.testMail(testTo.trim() || undefined);
      setInfo(r.response ? `Test email sent. The server replied: ${r.response}` : "Test email sent.");
      setTick((t) => t + 1);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    }
  };

  const sentCols: Column<SentEmailRow>[] = [
    { id: "at", header: "Sent At", ...DATE_TIME_COLUMN, render: (r) => bookDateTime(r.sent_at) },
    { id: "to", header: "To", width: 200, render: (r) => r.to_addrs },
    { id: "subj", header: "Subject", width: 240, render: (r) => r.subject },
    {
      id: "status",
      header: "Status",
      width: 90,
      render: (r) => (
        <Badge appearance="tint" color={r.status === "sent" ? "success" : "danger"}>
          {label(r.status)}
        </Badge>
      ),
    },
    { id: "by", header: "Sent By", width: 130, render: (r) => userName(r.actor_id) },
    {
      id: "record",
      header: "Related Record",
      width: 180,
      render: (r) => [label(r.record_kind), r.record_id].filter(Boolean).join(" "),
    },
    { id: "err", header: "Error", width: 200, render: (r) => r.error_message ?? "" },
  ];

  return (
    <CardPage
      caption="Email Setup"
      title="Email Accounts & SMTP"
      save={forbidden ? undefined : save}
      groups={[
        {
          label: "Actions",
          actions: [
            ...(forbidden
              ? []
              : [
                  {
                    label: "Save",
                    icon: <SaveRegular />,
                    disabled: save === "saving" || !cfg,
                    onClick: () => void persist(),
                  },
                  { label: "Send Test Email", icon: <MailRegular />, disabled: !cfg, onClick: () => void sendTest() },
                ]),
            {
              label: "Retention Policy",
              icon: <ShieldTaskRegular />,
              onClick: () => navigate(`/b/${encodeURIComponent(book)}/settings/retention-policies`),
            },
          ],
        },
      ]}
      loading={smtp.loading && !smtp.data}
      error={smtp.error}
    >
      {error && (
        <MessageBar intent="error">
          <MessageBarBody>{error}</MessageBarBody>
        </MessageBar>
      )}
      {info && (
        <MessageBar intent="success">
          <MessageBarBody>{info}</MessageBarBody>
        </MessageBar>
      )}
      {forbidden && (
        <FastTab title="SMTP Configuration">
          <Text block>
            The email account is shared by the whole service, so only a service administrator can see or change it.
            Ask your administrator if emails are not being sent. The emails sent from this book are listed below.
          </Text>
        </FastTab>
      )}
      {cfg && (
        <FastTab title="SMTP Configuration" summary={[host, from]}>
          <FieldGrid
            left={
              <>
                <TextField label="Email Address" value={from} onChange={setFrom} />
                <TextField label="From Name" value={fromName} onChange={setFromName} />
                <TextField label="SMTP Host" value={host} onChange={setHost} />
                <TextField label="Port" number value={port} onChange={setPort} />
                <ChoiceField
                  label="Security"
                  value={security}
                  choices={[
                    { value: "starttls", text: "STARTTLS" },
                    { value: "tls", text: "TLS / SSL" },
                    { value: "none", text: "None" },
                  ]}
                  onChange={setSecurity}
                />
              </>
            }
            right={
              <>
                <TextField label="Username" value={user} onChange={setUser} />
                <TextField
                  label="Password"
                  type="password"
                  value={password}
                  placeholder={cfg.hasPassword ? "Password is set; leave blank to keep it" : "No password set"}
                  onChange={setPassword}
                />
                <SwitchField label="Password Set" checked={cfg.hasPassword} />
                <SwitchField label="Password Stored Encrypted" checked={cfg.sealed} />
                <SwitchField label="Ready to Send" checked={cfg.configured} />
                <TextField label="Test Recipient" value={testTo} onChange={setTestTo} />
              </>
            }
          />
        </FastTab>
      )}
      <FastTab title="Sent Emails">
        <FieldGrid
          left={
            <>
              <ChoiceField
                label="Status"
                value={status}
                choices={[
                  { value: "", text: "All" },
                  { value: "sent", text: "Sent" },
                  { value: "failed", text: "Failed" },
                ]}
                onChange={setStatus}
              />
              <ChoiceField
                label="Related Record Type"
                value={kind}
                choices={[{ value: "", text: "All" }, ...kinds.map((k) => ({ value: k, text: label(k) }))]}
                onChange={setKind}
              />
            </>
          }
          right={
            <TextField
              label="Related Record No."
              value={recordId}
              onChange={setRecordId}
              onCommit={() => setRecordQuery(recordId.trim())}
            />
          }
        />
        {sent.error && (
          <MessageBar intent="error">
            <MessageBarBody>{sent.error}</MessageBarBody>
          </MessageBar>
        )}
        <DataTable columns={sentCols} rows={sent.data ?? []} rowKey={(r) => r.id} label="Sent emails" />
      </FastTab>
    </CardPage>
  );
}

export function ReportInboxPage() {
  const { book = "" } = useParams();
  const [tick, setTick] = useState(0);
  const [selected, setSelected] = useState<number | null>(null);
  const [search, setSearch] = useState("");
  const [error, setError] = useState<string | null>(null);
  const loaded = useLoad(() => reportsApi.inbox(book), [book, tick]);
  const userName = useUserNames(book);
  const q = search.trim().toLowerCase();
  const rows = (loaded.data ?? []).filter(
    (r) => !q || `${r.title} ${r.template_id}`.toLowerCase().includes(q),
  );
  const active = rows.find((r) => r.id === selected) ?? null;
  const download = (r: ReportInboxEntry) =>
    reportsApi.downloadInbox(book, r.id).then(
      (f) => {
        setError(null);
        saveFile(f);
      },
      (e: unknown) => setError(e instanceof Error ? e.message : String(e)),
    );

  const columns: Column<ReportInboxEntry>[] = [
    { id: "title", header: "Report Name", width: 240, render: (r) => r.title },
    { id: "id", header: "Report ID", width: 150, render: (r) => r.template_id },
    { id: "at", header: "Created", ...DATE_TIME_COLUMN, render: (r) => bookDateTime(r.created_at) },
    { id: "by", header: "User ID", width: 130, render: (r) => userName(r.requested_by) },
    { id: "fmt", header: "Format", width: 70, render: (r) => r.format.toUpperCase() },
    {
      id: "status",
      header: "Status",
      width: 100,
      render: (r) => (
        <Badge appearance="tint" color={r.status === "ready" ? "success" : r.status === "failed" ? "danger" : "warning"}>
          {label(r.status)}
        </Badge>
      ),
    },
    { id: "size", header: "File Size", width: 90, align: "end", render: (r) => fileSize(r.byte_size) },
    { id: "done", header: "Finished At", ...DATE_TIME_COLUMN, defaultHidden: true, render: (r) => bookDateTime(r.finished_at) },
    { id: "err", header: "Error", width: 200, render: (r) => r.error_message ?? "" },
  ];

  return (
    <ListPage
      caption="Report Inbox"
      title="Report Inbox"
      search={{ value: search, onChange: setSearch }}
      quick={[
        {
          label: "Download",
          icon: <ArrowDownloadRegular />,
          disabled: !active || active.status !== "ready",
          onClick: () => active && void download(active),
        },
        {
          label: "Delete",
          icon: <DeleteRegular />,
          disabled: !active,
          onClick: () =>
            active &&
            void reportsApi.deleteInbox(book, active.id).then(
              () => {
                setSelected(null);
                setError(null);
                setTick((t) => t + 1);
              },
              (e: unknown) => setError(e instanceof Error ? e.message : String(e)),
            ),
        },
      ]}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    >
      {error && (
        <MessageBar intent="error">
          <MessageBarBody>{error}</MessageBarBody>
        </MessageBar>
      )}
      {/* BACKEND-GAP(missing): a Description per report, and showing only the current user's reports. */}
      <DataTable
        columns={columns}
        rows={rows}
        rowKey={(r) => r.id}
        selectedKey={selected}
        onSelect={(r) => setSelected(r.id)}
        onOpen={(r) => {
          setSelected(r.id);
          if (r.status === "ready") void download(r);
        }}
        label="Report inbox"
      />
    </ListPage>
  );
}
