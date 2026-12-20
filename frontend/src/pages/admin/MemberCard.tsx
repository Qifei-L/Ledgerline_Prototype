import { useMemo, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import {
  Button,
  Checkbox,
  Dialog,
  DialogActions,
  DialogBody,
  DialogContent,
  DialogSurface,
  DialogTitle,
  Dropdown,
  Input,
  Link,
  MessageBar,
  MessageBarBody,
  Option,
  Text,
  makeStyles,
  mergeClasses,
  tokens,
} from "@fluentui/react-components";
import {
  AddRegular,
  ArrowResetRegular,
  BookOpenRegular,
  DismissRegular,
  PersonDeleteRegular,
  SearchRegular,
} from "@fluentui/react-icons";
import { PERMISSIONS, adminApi, type BookRole, type OrgUser } from "../../api/admin";
import type { BookSummary } from "../../api/books";
import { ApiError } from "../../api/client";
import { label } from "../../lib/format";
import {
  ADMIN_PERMISSION_ROWS,
  MODULE_PERMISSION_ROWS,
  effectivePermissions,
  nextPermissions,
  permissionDiffCount,
  permissionDiffers,
  seatsOf,
  toMemberships,
  toMembershipsFromOrg,
  type Membership,
} from "../../lib/members";
import { useNotify } from "../../lib/notify";
import { useLoad } from "../../lib/useLoad";
import { useSession } from "../../session";
import { CardPage } from "../../templates/CardPage";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FastTab } from "../../templates/parts/FastTab";
import { TextField } from "../../templates/parts/Field";
import { EmptyState, ErrorBanner, StatusBadge } from "../../templates/parts/UiStates";
import { RecordDialog, str, type Form } from "../settings/SetupList";


const useStyles = makeStyles({
  toolbar: {
    display: "flex",
    flexWrap: "wrap",
    alignItems: "center",
    justifyContent: "space-between",
    columnGap: tokens.spacingHorizontalM,
    rowGap: tokens.spacingVerticalS,
    marginBottom: tokens.spacingVerticalM,
  },
  toolbarLeft: {
    display: "flex",
    flexWrap: "wrap",
    alignItems: "center",
    columnGap: tokens.spacingHorizontalS,
    rowGap: tokens.spacingVerticalXS,
  },
  toolbarRight: {
    display: "flex",
    alignItems: "center",
    columnGap: tokens.spacingHorizontalS,
  },
  searchInput: {
    width: "280px",
    maxWidth: "100%",
  },
  filterSelect: {
    minWidth: "140px",
  },
  countText: {
    fontSize: tokens.fontSizeBase200,
    color: tokens.colorNeutralForeground3,
    fontVariantNumeric: "tabular-nums",
  },
  booksScroll: {
    maxHeight: "300px",
    overflowY: "auto",
    borderTop: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
    borderBottom: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
  },
  codeText: {
    fontFamily: tokens.fontFamilyMonospace,
    fontSize: tokens.fontSizeBase200,
    fontWeight: tokens.fontWeightSemibold,
  },
  inlineRoleSelect: {
    minWidth: "126px",
    width: "136px",
  },
  permHead: {
    display: "flex",
    flexWrap: "wrap",
    alignItems: "center",
    justifyContent: "space-between",
    columnGap: tokens.spacingHorizontalM,
    rowGap: tokens.spacingVerticalS,
    marginBottom: tokens.spacingVerticalM,
    paddingBottom: tokens.spacingVerticalS,
    borderBottom: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
  },
  permMeta: {
    display: "flex",
    flexWrap: "wrap",
    alignItems: "center",
    columnGap: tokens.spacingHorizontalS,
    rowGap: tokens.spacingVerticalXS,
  },
  permBookTitle: {
    fontSize: tokens.fontSizeBase300,
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground1,
  },
  permActions: {
    display: "flex",
    flexWrap: "wrap",
    alignItems: "center",
    columnGap: tokens.spacingHorizontalS,
  },
  permPanels: {
    display: "grid",
    gridTemplateColumns: "minmax(400px, 1.45fr) minmax(260px, 1fr)",
    columnGap: tokens.spacingHorizontalXXL,
    rowGap: tokens.spacingVerticalL,
    alignItems: "start",
    "@media (max-width: 960px)": {
      gridTemplateColumns: "1fr",
    },
  },
  panel: {
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalS,
    minWidth: 0,
  },
  panelTitle: {
    fontSize: tokens.fontSizeBase200,
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground2,
    textTransform: "uppercase",
    letterSpacing: "0.03em",
  },
  centerCell: {
    display: "inline-flex",
    alignItems: "center",
    marginLeft: "-6px",
  },
  dialogSurface: {
    maxWidth: "640px",
    width: "92vw",
  },
  dialogControls: {
    display: "flex",
    flexWrap: "wrap",
    alignItems: "center",
    gap: tokens.spacingHorizontalS,
    marginBottom: tokens.spacingVerticalS,
  },
  dialogSearch: {
    flex: "1 1 240px",
    minWidth: "200px",
  },
  dialogRole: {
    minWidth: "150px",
  },
  dialogBulkBar: {
    display: "flex",
    alignItems: "center",
    justifyContent: "space-between",
    columnGap: tokens.spacingHorizontalS,
    marginBottom: tokens.spacingVerticalXS,
  },
  dialogBulkBtns: {
    display: "flex",
    alignItems: "center",
    columnGap: tokens.spacingHorizontalXS,
  },
  dialogList: {
    maxHeight: "320px",
    overflowY: "auto",
    border: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
    borderRadius: tokens.borderRadiusSmall,
  },
  dialogRow: {
    display: "grid",
    gridTemplateColumns: "32px 110px minmax(0, 1fr) auto",
    alignItems: "center",
    columnGap: tokens.spacingHorizontalS,
    paddingTop: "6px",
    paddingBottom: "6px",
    paddingLeft: tokens.spacingHorizontalS,
    paddingRight: tokens.spacingHorizontalM,
    borderBottom: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke3}`,
    cursor: "pointer",
    ":hover": {
      backgroundColor: tokens.colorNeutralBackground1Hover,
    },
    ":last-child": {
      borderBottom: "none",
    },
  },
  dialogRowSelected: {
    backgroundColor: tokens.colorBrandBackground2,
    ":hover": {
      backgroundColor: tokens.colorBrandBackground2Hover,
    },
  },
  dialogBookName: {
    overflow: "hidden",
    textOverflow: "ellipsis",
    whiteSpace: "nowrap",
    fontSize: tokens.fontSizeBase300,
    color: tokens.colorNeutralForeground1,
  },
});

const ROLES: { value: BookRole; text: string }[] = [
  { value: "owner", text: "Owner" },
  { value: "bookkeeper", text: "Bookkeeper" },
  { value: "viewer", text: "Viewer" },
];

type RoleFilter = "all" | BookRole | "custom";

interface Loaded {
  user: OrgUser | null;
  books: BookSummary[];
  seats: Membership[];
}

async function load(id: string): Promise<Loaded> {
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
  return {
    user: users.find((u) => u.id === id) ?? null,
    books,
    seats,
  };
}

export function MemberCardPage() {
  const styles = useStyles();
  const navigate = useNavigate();
  const { id = "" } = useParams();
  const { user: currentUser } = useSession();
  const notify = useNotify();
  const [n, setN] = useState(0);
  const [editing, setEditing] = useState(false);
  const [resetting, setResetting] = useState(false);
  const [adding, setAdding] = useState(false);
  const [removing, setRemoving] = useState<Membership | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [bookQuery, setBookQuery] = useState("");
  const [roleFilter, setRoleFilter] = useState<RoleFilter>("all");
  const [pickedBook, setPickedBook] = useState<string | null>(null);
  const loaded = useLoad(() => load(id), [id, n]);
  const reload = () => setN((x) => x + 1);

  const person = loaded.data?.user ?? null;
  const seats = useMemo(
    () => (person ? seatsOf(loaded.data?.seats ?? [], person.id) : []),
    [person, loaded.data?.seats],
  );
  const freeBooks = useMemo(
    () =>
      (loaded.data?.books ?? [])
        .filter((b) => !seats.some((s) => s.bookCode === b.code))
        .sort((a, b) => a.code.localeCompare(b.code)),
    [loaded.data?.books, seats],
  );

  const filteredSeats = useMemo(() => {
    const q = bookQuery.trim().toLowerCase();
    return seats.filter((s) => {
      if (roleFilter === "custom" && s.custom === null) return false;
      if (roleFilter !== "all" && roleFilter !== "custom" && s.role !== roleFilter) return false;
      if (!q) return true;
      return `${s.bookCode} ${s.bookName} ${s.role}`.toLowerCase().includes(q);
    });
  }, [seats, bookQuery, roleFilter]);

  const selectedBookCode =
    filteredSeats.some((s) => s.bookCode === pickedBook)
      ? pickedBook
      : (filteredSeats[0]?.bookCode ?? seats[0]?.bookCode ?? null);
  const selectedSeat = seats.find((s) => s.bookCode === selectedBookCode) ?? null;

  const isSelf = Boolean(person && currentUser && person.id === currentUser.id);
  const isOrgAdmin = seats.some((s) => s.organizationAdmin);
  const activeAdminIds = new Set(
    (loaded.data?.seats ?? []).filter((s) => s.organizationAdmin && s.active).map((s) => s.userId),
  );
  const cannotDisable = Boolean(person?.active && (isSelf || (isOrgAdmin && activeAdminIds.size <= 1)));
  const isFiltered = bookQuery.trim() !== "" || roleFilter !== "all";

  const run = async (f: () => Promise<unknown>, successMessage?: string) => {
    setBusy(true);
    try {
      await f();
      setError(null);
      if (successMessage) notify.success(successMessage);
      reload();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  const missing = loaded.data !== null && person === null ? "User not found." : null;

  const bookColumns: Column<Membership>[] = [
    {
      id: "code",
      header: "Book Code",
      width: 120,
      sortValue: (s) => s.bookCode,
      render: (s) => <span className={styles.codeText}>{s.bookCode}</span>,
    },
    {
      id: "name",
      header: "Book Name",
      width: 240,
      sortValue: (s) => s.bookName,
      render: (s) => s.bookName,
    },
    {
      id: "role",
      header: "Role",
      width: 155,
      sortValue: (s) => s.role,
      render: (s) =>
        s.organizationAdmin ? (
          <Text size={300}>Owner</Text>
        ) : (
          <Dropdown
            size="small"
            className={styles.inlineRoleSelect}
            aria-label={`Role for ${s.bookCode}`}
            value={ROLES.find((r) => r.value === s.role)?.text ?? label(s.role)}
            selectedOptions={[s.role]}
            disabled={busy}
            onClick={(e) => e.stopPropagation()}
            onOptionSelect={(_, d) => {
              if (!person || !d.optionValue) return;
              const nextRole = d.optionValue as BookRole;
              if (nextRole === s.role) return;
              setPickedBook(s.bookCode);
              void run(
                () => adminApi.putMember(s.bookCode, { user_id: person.id, role: nextRole }),
                `Updated ${s.bookCode} role to ${label(nextRole)}.`,
              );
            }}
          >
            {ROLES.map((r) => (
              <Option key={r.value} value={r.value}>
                {r.text}
              </Option>
            ))}
          </Dropdown>
        ),
    },
    {
      id: "access",
      header: "Permissions",
      width: 150,
      sortValue: (s) => (s.organizationAdmin ? "Organization" : s.custom === null ? "Role Default" : "Custom"),
      render: (s) => {
        if (s.organizationAdmin) return <StatusBadge status="open" label="Organization" />;
        if (s.custom === null) return <StatusBadge status="draft" label="Role Default" />;
        const diffs = permissionDiffCount(s.role, s.custom);
        return <StatusBadge status="pending" label={`Custom (${diffs})`} />;
      },
    },
    {
      id: "enabled",
      header: "Enabled",
      width: 96,
      align: "end",
      sortValue: (s) => effectivePermissions(s.role, s.custom).length,
      render: (s) => {
        const count = s.organizationAdmin ? PERMISSIONS.length : effectivePermissions(s.role, s.custom).length;
        return `${count} / ${PERMISSIONS.length}`;
      },
    },
  ];

  return (
    <CardPage
      caption="User"
      title={person ? person.name : "User"}
      loading={loaded.loading && !loaded.data}
      error={loaded.error ?? missing}
      groups={[
        {
          label: "User",
          actions: [
            { label: "Edit", disabled: !person || busy, onClick: () => setEditing(true) },
            {
              label: person?.active ? "Disable" : "Enable",
              disabled: !person || busy || cannotDisable,
              onClick: () =>
                person &&
                void run(
                  () => adminApi.updateUser(person.id, { active: !person.active }),
                  person.active ? "User disabled." : "User enabled.",
                ),
            },
            { label: "Reset Password...", disabled: !person || busy, onClick: () => setResetting(true) },
          ],
        },
      ]}
    >
      {person && (
        <>
          <ErrorBanner message={error} onDismiss={() => setError(null)} />

          <FastTab
            title="General"
            summary={[person.email, person.active ? "Enabled" : "Disabled", `${seats.length} books`]}
          >
            <TextField label="Authentication Email" value={person.email} readOnly />
            <TextField label="State" value={person.active ? "Enabled" : "Disabled"} readOnly />
            <TextField label="Must Change Password" value={person.must_change_password ? "Yes" : "No"} readOnly />
            {isOrgAdmin && <TextField label="Organization Scope" value="Organization Administrator" readOnly />}
          </FastTab>

          <FastTab
            title="Book Access"
            badge={String(seats.length)}
            summary={[`${seats.length} books`, selectedSeat ? `${selectedSeat.bookCode} · ${selectedSeat.bookName}` : ""]}
          >
            <div className={styles.toolbar}>
              <div className={styles.toolbarLeft}>
                <Input
                  size="small"
                  className={styles.searchInput}
                  contentBefore={<SearchRegular />}
                  contentAfter={
                    bookQuery ? (
                      <Button
                        size="small"
                        appearance="transparent"
                        aria-label="Clear search"
                        icon={<DismissRegular />}
                        onClick={() => setBookQuery("")}
                      />
                    ) : undefined
                  }
                  placeholder="Filter books by code, name, or role..."
                  value={bookQuery}
                  onChange={(_, d) => setBookQuery(d.value)}
                />
                {seats.length > 1 && (
                  <Dropdown
                    size="small"
                    className={styles.filterSelect}
                    aria-label="Filter by role"
                    value={
                      roleFilter === "all"
                        ? "All Roles"
                        : roleFilter === "custom"
                          ? "Custom Permissions"
                          : label(roleFilter)
                    }
                    selectedOptions={[roleFilter]}
                    onOptionSelect={(_, d) => d.optionValue && setRoleFilter(d.optionValue as RoleFilter)}
                  >
                    <Option value="all">All Roles</Option>
                    <Option value="owner">Owner</Option>
                    <Option value="bookkeeper">Bookkeeper</Option>
                    <Option value="viewer">Viewer</Option>
                    <Option value="custom">Custom Permissions</Option>
                  </Dropdown>
                )}
                <Text className={styles.countText}>
                  {isFiltered ? `Showing ${filteredSeats.length} of ${seats.length}` : `${seats.length} ${seats.length === 1 ? "book" : "books"}`}
                </Text>
              </div>
              <div className={styles.toolbarRight}>
                <Button
                  size="small"
                  appearance="primary"
                  icon={<AddRegular />}
                  disabled={busy || freeBooks.length === 0}
                  onClick={() => setAdding(true)}
                >
                  Add to Books...
                </Button>
              </div>
            </div>

            {filteredSeats.length === 0 ? (
              <EmptyState
                compact
                filtered={isFiltered}
                title={isFiltered ? "No matching books" : "No book access assigned"}
                onClearFilter={
                  isFiltered
                    ? () => {
                        setBookQuery("");
                        setRoleFilter("all");
                      }
                    : undefined
                }
                actionLabel={!isFiltered && freeBooks.length > 0 ? "Add to Books..." : undefined}
                onAction={!isFiltered && freeBooks.length > 0 ? () => setAdding(true) : undefined}
              />
            ) : (
              <div className={styles.booksScroll}>
                <DataTable
                  rows={filteredSeats}
                  columns={bookColumns}
                  rowKey={(s) => s.bookCode}
                  selectedKey={selectedBookCode}
                  onSelect={(s) => setPickedBook(s.bookCode)}
                  rowActions={(s) => [
                    {
                      label: "Open Book",
                      icon: <BookOpenRegular />,
                      onClick: () => void navigate(`/b/${encodeURIComponent(s.bookCode)}`),
                    },
                    ...(s.organizationAdmin
                      ? []
                      : [
                          {
                            label: "Restore Role Defaults",
                            icon: <ArrowResetRegular />,
                            disabled: busy || s.custom === null,
                            onClick: () =>
                              void run(
                                () => adminApi.setMemberPermissions(s.bookCode, person.id, null, s.version),
                                `Restored role defaults on ${s.bookCode}.`,
                              ),
                          },
                          {
                            label: "Remove from Book",
                            icon: <PersonDeleteRegular />,
                            disabled: busy,
                            onClick: () => setRemoving(s),
                          },
                        ]),
                  ]}
                  label="Book Access"
                />
              </div>
            )}
          </FastTab>

          {selectedSeat && (
            <FastTab
              title={`Permissions — ${selectedSeat.bookCode} · ${selectedSeat.bookName}`}
              summary={[
                selectedSeat.organizationAdmin ? "Owner" : label(selectedSeat.role),
                selectedSeat.organizationAdmin ? "Organization" : selectedSeat.custom === null ? "Role Default" : "Custom",
              ]}
            >
              <div className={styles.permHead}>
                <div className={styles.permMeta}>
                  <Text className={styles.permBookTitle}>
                    {selectedSeat.bookCode} · {selectedSeat.bookName}
                  </Text>
                  <StatusBadge
                    status={selectedSeat.organizationAdmin ? "open" : selectedSeat.custom === null ? "draft" : "pending"}
                    label={
                      selectedSeat.organizationAdmin
                        ? "Organization Admin"
                        : selectedSeat.custom === null
                          ? `${label(selectedSeat.role)} (Default)`
                          : `${label(selectedSeat.role)} · Custom (${permissionDiffCount(selectedSeat.role, selectedSeat.custom)})`
                    }
                  />
                  <Text className={styles.countText}>
                    {selectedSeat.organizationAdmin
                      ? PERMISSIONS.length
                      : effectivePermissions(selectedSeat.role, selectedSeat.custom).length}{" "}
                    / {PERMISSIONS.length} enabled
                  </Text>
                </div>
                {!selectedSeat.organizationAdmin && (
                  <div className={styles.permActions}>
                    <Button
                      size="small"
                      appearance="secondary"
                      icon={<ArrowResetRegular />}
                      disabled={busy || selectedSeat.custom === null}
                      onClick={() =>
                        void run(
                          () => adminApi.setMemberPermissions(selectedSeat.bookCode, person.id, null, selectedSeat.version),
                          `Restored role defaults on ${selectedSeat.bookCode}.`,
                        )
                      }
                    >
                      Restore Role Defaults
                    </Button>
                    <Button
                      size="small"
                      appearance="secondary"
                      icon={<PersonDeleteRegular />}
                      disabled={busy}
                      onClick={() => setRemoving(selectedSeat)}
                    >
                      Remove from Book
                    </Button>
                  </div>
                )}
              </div>

              {selectedSeat.organizationAdmin ? (
                <MessageBar intent="info">
                  <MessageBarBody>
                    Organization administrators automatically hold all permissions across every book.
                  </MessageBarBody>
                </MessageBar>
              ) : (
                <PermissionPanels
                  seat={selectedSeat}
                  disabled={busy}
                  onToggle={(permission, on) =>
                    void run(() =>
                      adminApi.setMemberPermissions(
                        selectedSeat.bookCode,
                        person.id,
                        nextPermissions(selectedSeat.role, selectedSeat.custom, permission, on),
                        selectedSeat.version,
                      ),
                    )
                  }
                />
              )}
            </FastTab>
          )}
        </>
      )}

      <RecordDialog
        open={editing && person !== null}
        title="Edit User"
        editing
        initial={{ name: person?.name ?? "" }}
        fields={[{ key: "name", label: "User Name", required: true }]}
        onClose={() => setEditing(false)}
        onSave={async (f: Form) => {
          if (person) await adminApi.updateUser(person.id, { name: str(f, "name") });
          setEditing(false);
          notify.success("User updated.");
          reload();
        }}
      />
      <RecordDialog
        open={resetting && person !== null}
        title="Reset Password"
        editing={false}
        initial={{ password: "" }}
        fields={[{ key: "password", label: "Temporary Password", kind: "password", required: true }]}
        onClose={() => setResetting(false)}
        onSave={async (f: Form) => {
          if (person) await adminApi.resetPassword(person.id, str(f, "password"));
          setResetting(false);
          notify.success("Temporary password set.");
          reload();
        }}
      />
      <AddToBooksDialog
        open={adding && person !== null}
        books={freeBooks}
        onClose={() => setAdding(false)}
        onSave={async (codes, role) => {
          if (!person || codes.length === 0) return;
          const BATCH = 10;
          for (let i = 0; i < codes.length; i += BATCH) {
            await Promise.all(
              codes.slice(i, i + BATCH).map((code) => adminApi.putMember(code, { user_id: person.id, role })),
            );
          }
          setAdding(false);
          setPickedBook(codes[0] ?? null);
          notify.success(
            codes.length === 1 ? `Added to ${codes[0]}.` : `Added to ${codes.length} books as ${label(role)}.`,
          );
          reload();
        }}
      />
      <ConfirmDialog
        open={removing !== null}
        title="Remove from Book"
        busy={busy}
        onNo={() => setRemoving(null)}
        onYes={() => {
          const seat = removing;
          setRemoving(null);
          if (person && seat) {
            void run(() => adminApi.removeMember(seat.bookCode, person.id, seat.version), `Removed from ${seat.bookCode}.`);
          }
        }}
      >
        Remove {person?.name} from {removing?.bookCode} · {removing?.bookName}?
      </ConfirmDialog>
    </CardPage>
  );
}

function PermissionPanels(props: {
  seat: Membership;
  disabled: boolean;
  onToggle: (permission: string, on: boolean) => void;
}) {
  const styles = useStyles();
  const held = new Set(effectivePermissions(props.seat.role, props.seat.custom));
  const box = (permission: string | null, name: string) => {
    if (!permission) return null;
    return (
      <span className={styles.centerCell}>
        <Checkbox
          checked={held.has(permission)}
          disabled={props.disabled}
          aria-label={name}
          onChange={(_, d) => props.onToggle(permission, d.checked === true)}
        />
      </span>
    );
  };

  const moduleColumns: Column<(typeof MODULE_PERMISSION_ROWS)[number]>[] = [
    { id: "module", header: "Module", width: 210, render: (r) => r.module },
    { id: "read", header: "Read", width: 72, render: (r) => box(r.read, `${r.module} read`) },
    { id: "post", header: "Post", width: 72, render: (r) => box(r.post, `${r.module} post`) },
    { id: "setup", header: "Setup", width: 72, render: (r) => box(r.setup, `${r.module} setup`) },
  ];

  const adminColumns: Column<(typeof ADMIN_PERMISSION_ROWS)[number]>[] = [
    { id: "permission", header: "Permission", width: 180, render: (r) => r.label },
    { id: "allowed", header: "Allowed", width: 84, render: (r) => box(r.permission, r.label) },
  ];

  return (
    <div className={styles.permPanels}>
      <div className={styles.panel}>
        <Text className={styles.panelTitle}>Module Permissions</Text>
        <DataTable
          rows={MODULE_PERMISSION_ROWS}
          columns={moduleColumns}
          rowKey={(r) => r.module}
          rowStrong={(r) =>
            [r.read, r.post, r.setup].some((p) => p !== null && permissionDiffers(props.seat.role, props.seat.custom, p))
          }
          label="Module Permissions"
        />
      </div>
      <div className={styles.panel}>
        <Text className={styles.panelTitle}>Administration & Reports</Text>
        <DataTable
          rows={ADMIN_PERMISSION_ROWS}
          columns={adminColumns}
          rowKey={(r) => r.permission}
          rowStrong={(r) => permissionDiffers(props.seat.role, props.seat.custom, r.permission)}
          label="Administration and Reports Permissions"
        />
      </div>
    </div>
  );
}

function AddToBooksDialog(props: {
  open: boolean;
  books: BookSummary[];
  onClose: () => void;
  onSave: (bookCodes: string[], role: BookRole) => Promise<void>;
}) {
  const styles = useStyles();
  const [query, setQuery] = useState("");
  const [role, setRole] = useState<BookRole>("bookkeeper");
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return props.books;
    return props.books.filter((b) => `${b.code} ${b.user_code} ${b.name}`.toLowerCase().includes(q));
  }, [props.books, query]);

  const toggleCode = (code: string) => {
    setSelected((prev) => {
      const next = new Set(prev);
      if (next.has(code)) next.delete(code);
      else next.add(code);
      return next;
    });
  };

  const selectAllFiltered = () => {
    setSelected((prev) => {
      const next = new Set(prev);
      for (const b of filtered) next.add(b.code);
      return next;
    });
  };

  const clearSelection = () => setSelected(new Set());

  const handleClose = () => {
    if (saving) return;
    setQuery("");
    setSelected(new Set());
    setError(null);
    props.onClose();
  };

  const submit = async () => {
    const codes = props.books.filter((b) => selected.has(b.code)).map((b) => b.code);
    if (codes.length === 0) return;
    setSaving(true);
    setError(null);
    try {
      await props.onSave(codes, role);
      setQuery("");
      setSelected(new Set());
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setSaving(false);
    }
  };

  return (
    <Dialog open={props.open} onOpenChange={(_, d) => !d.open && handleClose()}>
      <DialogSurface className={styles.dialogSurface}>
        <DialogBody>
          <DialogTitle>Add to Books</DialogTitle>
          <DialogContent>
            <ErrorBanner message={error} onDismiss={() => setError(null)} />
            <div className={styles.dialogControls}>
              <Input
                size="small"
                className={styles.dialogSearch}
                contentBefore={<SearchRegular />}
                contentAfter={
                  query ? (
                    <Button
                      size="small"
                      appearance="transparent"
                      aria-label="Clear search"
                      icon={<DismissRegular />}
                      onClick={() => setQuery("")}
                    />
                  ) : undefined
                }
                placeholder="Search books by code or name..."
                value={query}
                onChange={(_, d) => setQuery(d.value)}
              />
              <Dropdown
                size="small"
                className={styles.dialogRole}
                aria-label="Role for selected books"
                value={`Role: ${ROLES.find((r) => r.value === role)?.text ?? label(role)}`}
                selectedOptions={[role]}
                disabled={saving}
                onOptionSelect={(_, d) => d.optionValue && setRole(d.optionValue as BookRole)}
              >
                {ROLES.map((r) => (
                  <Option key={r.value} value={r.value} text={`Role: ${r.text}`}>
                    {r.text}
                  </Option>
                ))}
              </Dropdown>
            </div>

            <div className={styles.dialogBulkBar}>
              <Text className={styles.countText}>
                {selected.size} selected · {filtered.length} of {props.books.length} available
              </Text>
              <div className={styles.dialogBulkBtns}>
                <Link as="button" disabled={saving || filtered.length === 0} onClick={selectAllFiltered}>
                  Select all shown ({filtered.length})
                </Link>
                {selected.size > 0 && (
                  <>
                    <Text className={styles.countText}>·</Text>
                    <Link as="button" disabled={saving} onClick={clearSelection}>
                      Clear
                    </Link>
                  </>
                )}
              </div>
            </div>

            {filtered.length === 0 ? (
              <EmptyState
                compact
                filtered={query.trim() !== ""}
                title={query.trim() ? "No matching books" : "All books already assigned"}
                onClearFilter={query.trim() ? () => setQuery("") : undefined}
              />
            ) : (
              <div className={styles.dialogList} role="listbox" aria-label="Available books" aria-multiselectable="true">
                {filtered.map((b) => {
                  const checked = selected.has(b.code);
                  return (
                    <div
                      key={b.code}
                      role="option"
                      aria-selected={checked}
                      className={mergeClasses(styles.dialogRow, checked && styles.dialogRowSelected)}
                      onClick={() => !saving && toggleCode(b.code)}
                    >
                      <Checkbox
                        checked={checked}
                        disabled={saving}
                        aria-label={`Select ${b.code} ${b.name}`}
                        onClick={(e) => e.stopPropagation()}
                        onChange={() => toggleCode(b.code)}
                      />
                      <span className={styles.codeText}>{b.code}</span>
                      <span className={styles.dialogBookName} title={b.name}>
                        {b.name}
                      </span>
                      {b.archived ? <StatusBadge status="archived" label="Archived" /> : <span />}
                    </div>
                  );
                })}
              </div>
            )}
          </DialogContent>
          <DialogActions>
            <Button appearance="secondary" disabled={saving} onClick={handleClose}>
              Cancel
            </Button>
            <Button appearance="primary" disabled={saving || selected.size === 0} onClick={() => void submit()}>
              {saving ? "Adding..." : selected.size > 1 ? `Add (${selected.size})` : "Add"}
            </Button>
          </DialogActions>
        </DialogBody>
      </DialogSurface>
    </Dialog>
  );
}
