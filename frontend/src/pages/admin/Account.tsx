import { useRef, useState } from "react";
import { useNavigate } from "react-router-dom";
import {
  Badge,
  Button,
  Dialog,
  DialogActions,
  DialogBody,
  DialogContent,
  DialogSurface,
  DialogTitle,
  Input,
  MessageBar,
  MessageBarBody,
  Text,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import { AddRegular, CopyRegular, DeleteRegular, KeyRegular, SignOutRegular } from "@fluentui/react-icons";
import { authApi, type ApiTokenRecord, type AuthSessionRow, type OAuthGrantView } from "../../api/auth";
import { booksApi } from "../../api/books";
import { DATE_TIME_COLUMN, bookDateTime } from "../../lib/period";
import { TIMEZONE_CHOICES } from "../../lib/localLanguage";
import { useLoad } from "../../lib/useLoad";
import { useSession } from "../../session";
import { CardPage } from "../../templates/CardPage";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FastTab } from "../../templates/parts/FastTab";
import { ChoiceField, FieldGrid, TextField } from "../../templates/parts/Field";
import type { SaveState } from "../../templates/parts/PageHeader";
import { RecordDialog, bool, num, str, type Form } from "../settings/SetupList";

const useStyles = makeStyles({
  bar: { display: "flex", justifyContent: "flex-end", marginBottom: tokens.spacingVerticalS },
  secretRow: { display: "flex", columnGap: tokens.spacingHorizontalS, alignItems: "center", marginTop: tokens.spacingVerticalS },
});

const DATE_FORMATS = [
  { value: "", text: "System Default (YYYY-MM-DD)" },
  { value: "YYYY-MM-DD", text: "YYYY-MM-DD" },
  { value: "DD/MM/YYYY", text: "DD/MM/YYYY" },
  { value: "MM/DD/YYYY", text: "MM/DD/YYYY" },
];

const NUMBER_FORMATS = [
  { value: "", text: "System Default (1,234.56)" },
  { value: "1,234.56", text: "1,234.56" },
  { value: "1.234,56", text: "1.234,56" },
];

export function AccountPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { user, organization, preferences, refreshMe, patchPreferences } = useSession();
  const [tick, setTick] = useState(0);
  const reload = () => setTick((n) => n + 1);

  const loaded = useLoad(
    () =>
      Promise.all([
        booksApi.list().catch(() => []),
        authApi.sessions().catch(() => [] as AuthSessionRow[]),
        authApi.tokens().catch(() => [] as ApiTokenRecord[]),
        authApi.oauthGrants().catch(() => [] as OAuthGrantView[]),
      ]),
    [tick],
  );

  const [books, sessions, tokensList, grants] = loaded.data ?? [[], [], [], []];
  const [nameInput, setNameInput] = useState<string | null>(null);
  const [save, setSave] = useState<SaveState>("saved");
  const [error, setError] = useState<string | null>(null);
  const [newTokenOpen, setNewTokenOpen] = useState(false);
  const [createdSecret, setCreatedSecret] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const nameTimer = useRef<number | undefined>(undefined);

  const displayName = nameInput ?? user?.name ?? "";

  const updateName = (next: string) => {
    setNameInput(next);
    setSave("saving");
    window.clearTimeout(nameTimer.current);
    nameTimer.current = window.setTimeout(async () => {
      if (!next.trim()) return;
      try {
        await authApi.patchMe({ name: next.trim() });
        await refreshMe();
        setSave("saved");
        setError(null);
      } catch (e) {
        setSave("error");
        setError(e instanceof Error ? e.message : String(e));
      }
    }, 500);
  };

  const updatePref = async (patch: Parameters<typeof patchPreferences>[0]) => {
    setSave("saving");
    try {
      await patchPreferences(patch);
      setSave("saved");
      setError(null);
    } catch (e) {
      setSave("error");
      setError(e instanceof Error ? e.message : String(e));
    }
  };

  const runAction = async (fn: () => Promise<unknown>) => {
    setBusy(true);
    setError(null);
    try {
      await fn();
      reload();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  const bookChoices = [
    { value: "", text: "(None)" },
    ...books.filter((b) => !b.archived).map((b) => ({ value: b.code, text: `${b.code} · ${b.name}` })),
  ];
  const tzVal = preferences?.timezone ?? "";
  const tzChoices =
    tzVal && !TIMEZONE_CHOICES.some((c) => c.value === tzVal)
      ? [{ value: "", text: "(System Default)" }, ...TIMEZONE_CHOICES, { value: tzVal, text: tzVal }]
      : [{ value: "", text: "(System Default)" }, ...TIMEZONE_CHOICES];

  const sessionCols: Column<AuthSessionRow>[] = [
    {
      id: "status",
      header: "Session",
      width: 120,
      render: (r) =>
        r.current ? (
          <Badge appearance="tint" color="brand">
            Current
          </Badge>
        ) : (
          "Active"
        ),
    },
    { id: "created", header: "Signed In", ...DATE_TIME_COLUMN, render: (r) => bookDateTime(r.created_at) },
    { id: "used", header: "Last Active", ...DATE_TIME_COLUMN, render: (r) => bookDateTime(r.last_used_at) },
    { id: "expires", header: "Expires", ...DATE_TIME_COLUMN, render: (r) => bookDateTime(r.expires_at) },
    { id: "ip", header: "Source IP", width: 140, render: (r) => r.source_ip ?? "—" },
    {
      id: "act",
      header: "",
      width: 100,
      align: "end",
      render: (r) =>
        !r.current ? (
          <Button
            size="small"
            appearance="subtle"
            disabled={busy}
            onClick={() => void runAction(() => authApi.revokeSession(r.id))}
          >
            Revoke
          </Button>
        ) : null,
    },
  ];

  const tokenCols: Column<ApiTokenRecord>[] = [
    { id: "name", header: "Name", width: 200, render: (t) => t.name },
    { id: "scope", header: "Access", width: 120, render: (t) => (t.read_only ? "Read-only" : "Read & Write") },
    { id: "created", header: "Created", ...DATE_TIME_COLUMN, render: (t) => bookDateTime(t.created_at) },
    { id: "used", header: "Last Used", ...DATE_TIME_COLUMN, render: (t) => (t.last_used_at ? bookDateTime(t.last_used_at) : "Never") },
    { id: "exp", header: "Expires", ...DATE_TIME_COLUMN, render: (t) => bookDateTime(t.expires_at) },
    {
      id: "state",
      header: "Status",
      width: 100,
      render: (t) =>
        t.revoked_at ? (
          <Badge appearance="tint" color="danger">
            Revoked
          </Badge>
        ) : (
          <Badge appearance="tint" color="success">
            Active
          </Badge>
        ),
    },
    {
      id: "act",
      header: "",
      width: 100,
      align: "end",
      render: (t) =>
        !t.revoked_at ? (
          <Button
            size="small"
            appearance="subtle"
            icon={<DeleteRegular fontSize={14} />}
            disabled={busy}
            onClick={() => void runAction(() => authApi.revokeToken(t.id))}
          >
            Revoke
          </Button>
        ) : null,
    },
  ];

  const grantCols: Column<OAuthGrantView>[] = [
    { id: "app", header: "Application", width: 220, render: (g) => g.client?.name || g.grant.client_id },
    { id: "scope", header: "Scope", width: 180, render: (g) => g.grant.scope || (g.grant.read_only ? "Read-only" : "Full") },
    { id: "used", header: "Last Used", ...DATE_TIME_COLUMN, render: (g) => (g.grant.last_used_at ? bookDateTime(g.grant.last_used_at) : "Never") },
    {
      id: "act",
      header: "",
      width: 100,
      align: "end",
      render: (g) => (
        <Button
          size="small"
          appearance="subtle"
          disabled={busy}
          onClick={() => void runAction(() => authApi.revokeOAuthGrant(g.grant.id))}
        >
          Revoke
        </Button>
      ),
    },
  ];

  return (
    <CardPage
      caption="My Account"
      title={user?.name || user?.email || "My Account"}
      save={save}
      groups={[
        {
          label: "Security",
          actions: [
            {
              label: "Change Password",
              icon: <KeyRegular />,
              onClick: () => navigate("/change-password"),
            },
            {
              label: "Sign Out Other Sessions",
              icon: <SignOutRegular />,
              disabled: busy || sessions.filter((x) => !x.current).length === 0,
              onClick: () => void runAction(() => authApi.revokeOtherSessions()),
            },
          ],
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

      <FastTab title="General" summary={[user?.email ?? "", organization?.name ?? ""]}>
        <FieldGrid
          left={
            <>
              <TextField label="Name" required value={displayName} onChange={updateName} />
              <TextField label="Email" value={user?.email ?? ""} readOnly />
            </>
          }
          right={
            <>
              <TextField label="Organization" value={organization?.name ?? "—"} readOnly />
              <TextField
                label="Role"
                value={
                  user?.service_admin
                    ? "Service Administrator"
                    : organization?.is_admin
                      ? "Organization Administrator"
                      : "Member"
                }
                readOnly
              />
            </>
          }
        />
      </FastTab>

      <FastTab title="Preferences" summary={[preferences?.default_book_code ?? "", preferences?.timezone ?? ""]}>
        <FieldGrid
          left={
            <>
              <ChoiceField
                label="Default Company"
                value={preferences?.default_book_code ?? ""}
                choices={bookChoices}
                onChange={(v) => void updatePref({ default_book_code: v || null })}
              />
              <ChoiceField
                label="Time Zone"
                value={tzVal}
                choices={tzChoices}
                onChange={(v) => void updatePref({ timezone: v || null })}
              />
            </>
          }
          right={
            <>
              <ChoiceField
                label="Date Format"
                value={preferences?.date_format ?? ""}
                choices={DATE_FORMATS}
                onChange={(v) => void updatePref({ date_format: v || null })}
              />
              <ChoiceField
                label="Number Format"
                value={preferences?.number_format ?? ""}
                choices={NUMBER_FORMATS}
                onChange={(v) => void updatePref({ number_format: v || null })}
              />
            </>
          }
        />
      </FastTab>

      <FastTab title="Active Sessions" summary={[`${sessions.length}`]}>
        <DataTable rows={sessions} columns={sessionCols} rowKey={(r) => r.id} label="Active Sessions" />
      </FastTab>

      <FastTab title="API Tokens" summary={[`${tokensList.filter((t) => !t.revoked_at).length} active`]}>
        <div className={s.bar}>
          <Button appearance="primary" size="small" icon={<AddRegular />} onClick={() => setNewTokenOpen(true)}>
            New Token
          </Button>
        </div>
        <DataTable rows={tokensList} columns={tokenCols} rowKey={(t) => t.id} label="API Tokens" />
      </FastTab>

      <FastTab title="Authorized Apps" summary={[`${grants.length}`]}>
        <DataTable rows={grants} columns={grantCols} rowKey={(g) => g.grant.id} label="Authorized Apps" />
      </FastTab>

      <RecordDialog
        open={newTokenOpen}
        title="New API Token"
        editing={false}
        initial={{ name: "", read_only: true, expires_in_days: "90" }}
        fields={[
          { key: "name", label: "Token Name", required: true },
          { key: "read_only", label: "Read-only", kind: "bool" },
          { key: "expires_in_days", label: "Expires In (Days)", kind: "integer", required: true },
        ]}
        formExtra={(f) =>
          bool(f, "read_only") ? (
            <MessageBar intent="info" layout="multiline">
              <MessageBarBody>
                With read access the token can see the data in your books, as far as you can see it. It cannot change anything.
              </MessageBarBody>
            </MessageBar>
          ) : (
            <MessageBar intent="warning" layout="multiline">
              <MessageBarBody>
                With write access the token can create, change, delete and post data in your books on your behalf, possibly
                without asking you each time. It can do everything you can do, and you are responsible for what you allow it
                to do.
              </MessageBarBody>
            </MessageBar>
          )
        }
        onClose={() => setNewTokenOpen(false)}
        onSave={async (f: Form) => {
          const days = Math.max(1, Math.min(365, num(f, "expires_in_days") ?? 90));
          const created = await authApi.createToken({
            name: str(f, "name"),
            read_only: bool(f, "read_only"),
            expires_in_days: days,
          });
          setNewTokenOpen(false);
          setCreatedSecret(created.token);
          reload();
        }}
      />

      <Dialog open={createdSecret !== null} onOpenChange={(_, d) => !d.open && setCreatedSecret(null)}>
        <DialogSurface>
          <DialogBody>
            <DialogTitle>Copy Your API Token</DialogTitle>
            <DialogContent>
              <Text>This token is shown once and cannot be retrieved again.</Text>
              <div className={s.secretRow}>
                <Input style={{ flexGrow: 1 }} readOnly value={createdSecret ?? ""} />
                <Button
                  appearance="primary"
                  icon={<CopyRegular />}
                  onClick={() => createdSecret && void navigator.clipboard.writeText(createdSecret)}
                >
                  Copy
                </Button>
              </div>
            </DialogContent>
            <DialogActions>
              <Button appearance="secondary" onClick={() => setCreatedSecret(null)}>
                Done
              </Button>
            </DialogActions>
          </DialogBody>
        </DialogSurface>
      </Dialog>
    </CardPage>
  );
}
