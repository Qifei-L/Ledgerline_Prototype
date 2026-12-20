import { useEffect, useState } from "react";
import { useNavigate, useSearchParams } from "react-router-dom";
import { MessageBar, MessageBarBody, Link } from "@fluentui/react-components";
import { AddRegular, BookOpenRegular, EditRegular, KeyRegular, PersonDeleteRegular, PersonProhibitedRegular } from "@fluentui/react-icons";
import { adminApi, type OrgUser } from "../../api/admin";
import type { BookSummary } from "../../api/books";
import { ApiError } from "../../api/client";
import {
  bookPeopleRows,
  bookRows,
  peopleFrom,
  toMemberships,
  toMembershipsFromOrg,
  userRows,
  type MemberPerson,
  type MemberRow,
  type Membership,
} from "../../lib/members";
import { useLoad } from "../../lib/useLoad";
import { useSession } from "../../session";
import { ListPage } from "../../templates/ListPage";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { RecordDialog, bool, str, type Form } from "../settings/SetupList";

/**
 * Members and permissions (owner 12-12). The app launcher opens both views. A book's Navigate › Users
 * opens this page with `?book=`, listing only that book's people. Organization users are created here.
 * `/users` and `/books/:book/users` redirect here.
 * BACKEND-GAP(no-api): roles across books are joined from GET books/{book}/people. An organization-level
 * GET members does not exist yet.
 */

interface Loaded {
  users: OrgUser[];
  books: BookSummary[];
  seats: Membership[];
}

const load = async (): Promise<Loaded> => {
  const [users, books] = await Promise.all([adminApi.users(), adminApi.books()]);
  let seats: Membership[];
  try {
    const orgMembers = await adminApi.orgMembers();
    seats = toMembershipsFromOrg(orgMembers, books);
  } catch (e) {
    if (!(e instanceof ApiError && (e.status === 403 || e.status === 404))) throw e;
    const settled = await Promise.all(
      books.map(async (b) => {
        try {
          return await adminApi.people(b.code);
        } catch (err) {
          if (err instanceof ApiError && (err.status === 403 || err.status === 404)) return null;
          throw err;
        }
      }),
    );
    seats = toMemberships(settled.filter((p) => p !== null));
  }
  return { users, books, seats };
};

const toPerson = (u: OrgUser): MemberPerson => ({
  id: u.id,
  name: u.name,
  email: u.email,
  active: u.active,
  serviceAdmin: u.service_admin,
  mustChangePassword: u.must_change_password,
});

export function MembersPage() {
  const navigate = useNavigate();
  const { user } = useSession();
  const [params, setParams] = useSearchParams();
  const focus = params.get("book");
  const [n, setN] = useState(0);
  const [creating, setCreating] = useState(() => params.get("new") === "1");
  useEffect(() => {
    if (params.get("new") !== "1") return;
    const next = new URLSearchParams(params);
    next.delete("new");
    setParams(next, { replace: true });
  }, [params, setParams]);
  const [resetting, setResetting] = useState(false);
  const [removing, setRemoving] = useState(false);
  const [busy, setBusy] = useState(false);
  const [actionError, setActionError] = useState<string | null>(null);
  const [query, setQuery] = useState("");
  const [view, setView] = useState<"user" | "book">("user");
  const [open, setOpen] = useState<Set<string>>(new Set());
  const [picked, setPicked] = useState<string | null>(null);
  const loaded = useLoad(load, [n]);
  const reload = () => setN((x) => x + 1);

  const data = loaded.data;
  const seats = data?.seats ?? [];
  const people = peopleFrom((data?.users ?? []).map(toPerson), seats);
  const q = query.trim().toLowerCase();
  const shownPeople = q
    ? people.filter(
        (p) =>
          `${p.name} ${p.email}`.toLowerCase().includes(q) ||
          seats.some((s) => s.userId === p.id && `${s.bookCode} ${s.bookName}`.toLowerCase().includes(q)),
      )
    : people;
  const shownBooks = (data?.books ?? []).filter((b) => {
    if (!q) return true;
    if (`${b.code} ${b.name}`.toLowerCase().includes(q)) return true;
    return seats.some((s) => s.bookCode === b.code && `${s.name} ${s.email}`.toLowerCase().includes(q));
  });
  const scoped = focus
    ? bookPeopleRows(seats, focus).filter((r) => !q || `${r.name} ${r.email} ${r.role}`.toLowerCase().includes(q))
    : [];
  const rows = focus ? scoped : view === "user" ? userRows(shownPeople, seats, open) : bookRows(shownBooks, seats, open);
  const selected = rows.some((r) => r.key === picked) ? picked : (rows[0]?.key ?? null);
  const current = rows.find((r) => r.key === selected) ?? null;
  const orgAdmin = current?.permissions === "Organization";
  const activeAdminCount = new Set(seats.filter((s) => s.organizationAdmin && s.active).map((s) => s.userId)).size;
  const cannotDisableCurrent =
    current?.state === "Enabled" &&
    (current.userId === user?.id || (orgAdmin && activeAdminCount <= 1));

  const openUser = (id: string) => {
    void navigate(`/members/${encodeURIComponent(id)}`);
  };
  const run = async (f: () => Promise<unknown>) => {
    setBusy(true);
    try {
      await f();
      setActionError(null);
      reload();
    } catch (e) {
      setActionError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };
  const bookColumns: Column<MemberRow>[] = [
    {
      id: "name",
      header: "Name",
      width: 220,
      render: (r) => (r.userId ? <Link onClick={() => openUser(r.userId!)}>{r.name}</Link> : r.name),
    },
    { id: "email", header: "Authentication Email", width: 260, render: (r) => r.email },
    { id: "state", header: "State", width: 100, render: (r) => r.state },
    { id: "role", header: "Role", width: 140, render: (r) => r.role },
    { id: "perm", header: "Permissions", width: 160, render: (r) => r.permissions },
  ];
  const columns: Column<MemberRow>[] = focus
    ? bookColumns
    : view === "user"
      ? [
          {
            id: "name",
            header: "Name",
            width: 220,
            indented: true,
            render: (r) => (r.userId ? <Link onClick={() => openUser(r.userId!)}>{r.name}</Link> : r.name),
          },
          { id: "email", header: "Authentication Email", width: 240, render: (r) => r.email },
          { id: "state", header: "State", width: 100, render: (r) => r.state },
          { id: "role", header: "Books", width: 140, render: (r) => r.role },
          { id: "perm", header: "Permissions", width: 140, render: (r) => r.permissions },
        ]
      : [
          {
            id: "name",
            header: "Code",
            width: 180,
            indented: true,
            render: (r) => (r.userId ? <Link onClick={() => openUser(r.userId!)}>{r.name}</Link> : r.name),
          },
          { id: "email", header: "Name", width: 240, render: (r) => r.email },
          { id: "state", header: "State", width: 100, render: (r) => r.state },
          { id: "role", header: "Members", width: 140, render: (r) => r.role },
          { id: "perm", header: "Permissions", width: 140, render: (r) => r.permissions },
        ];

  return (
    <ListPage
      caption={focus ? `Members - ${focus}` : "Members"}
      title="Members"
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
      search={{ value: query, onChange: setQuery }}
      quick={[{ label: "New", icon: <AddRegular />, onClick: () => setCreating(true) }]}
      groups={
        focus
          ? [
              {
                label: "Process",
                actions: [
                  { label: "Edit", icon: <EditRegular />, disabled: !current || busy, onClick: () => current?.userId && openUser(current.userId) },
                  {
                    label: current?.state === "Enabled" ? "Disable" : "Enable",
                    icon: <PersonProhibitedRegular />,
                    disabled: !current?.userId || busy || cannotDisableCurrent,
                    onClick: () =>
                      current?.userId &&
                      void run(() => adminApi.updateUser(current.userId!, { active: current.state !== "Enabled" })),
                  },
                  {
                    label: "Reset Password...",
                    icon: <KeyRegular />,
                    disabled: !current || busy,
                    onClick: () => setResetting(true),
                  },
                  {
                    label: "Remove from Book",
                    icon: <PersonDeleteRegular />,
                    disabled: !current || orgAdmin || busy,
                    onClick: () => setRemoving(true),
                  },
                ],
              },
              {
                label: "Navigate",
                actions: [
                  {
                    label: "Book",
                    icon: <BookOpenRegular />,
                    disabled: !focus,
                    onClick: () => void navigate(`/b/${encodeURIComponent(focus ?? "")}`),
                  },
                ],
              },
            ]
          : [
              {
                label: "View",
                actions: [
                  { label: "By User", onClick: () => setView("user") },
                  { label: "By Book", onClick: () => setView("book") },
                ],
              },
            ]
      }
    >
      {actionError && (
        <MessageBar intent="error">
          <MessageBarBody>{actionError}</MessageBarBody>
        </MessageBar>
      )}
      <DataTable
        rows={rows}
        columns={columns}
        rowKey={(r) => r.key}
        selectedKey={selected}
        onSelect={(r) => setPicked(r.key)}
        level={(r) => r.level}
        tree={focus ? undefined : { expanded: (r) => r.open, onToggle: (r) => setOpen((s) => toggle(s, r.key)) }}
        label="Members"
      />
      <RecordDialog
        open={creating}
        title="New User"
        editing={false}
        initial={{ email: "", name: "", password: "", admin: false }}
        fields={[
          { key: "email", label: "Authentication Email", required: true },
          { key: "name", label: "User Name", required: true },
          { key: "password", label: "First Password", kind: "password", required: true },
          ...(user?.service_admin
            ? [{ key: "admin", label: "Service Administrator", kind: "bool" as const }]
            : []),
        ]}
        onClose={() => setCreating(false)}
        onSave={async (f: Form) => {
          const made = await adminApi.createUser({
            email: str(f, "email"),
            name: str(f, "name"),
            password: str(f, "password"),
            service_admin: bool(f, "admin"),
          });
          setCreating(false);
          navigate(`/members/${encodeURIComponent(made.id)}`);
        }}
      />
      <RecordDialog
        open={resetting && current !== null}
        title="Reset Password"
        editing={false}
        initial={{ password: "" }}
        fields={[{ key: "password", label: "Temporary Password", kind: "password", required: true }]}
        onClose={() => setResetting(false)}
        onSave={async (f: Form) => {
          if (current?.userId) await adminApi.resetPassword(current.userId, str(f, "password"));
          setResetting(false);
          reload();
        }}
      />
      <ConfirmDialog
        open={removing && current !== null}
        title="Remove from Book"
        busy={busy}
        onNo={() => setRemoving(false)}
        onYes={() => {
          const id = current?.userId;
          setRemoving(false);
          const seat = seats.find((m) => m.bookCode === focus && m.userId === id);
          if (focus && id && seat) void run(() => adminApi.removeMember(focus, id, seat.version));
        }}
      >
        Remove {current?.name} from {focus}?
      </ConfirmDialog>
    </ListPage>
  );
}

function toggle(open: Set<string>, key: string): Set<string> {
  const next = new Set(open);
  if (next.has(key)) next.delete(key);
  else next.add(key);
  return next;
}
