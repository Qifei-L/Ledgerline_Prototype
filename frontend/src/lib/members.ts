import { PERMISSIONS, type BookRole, type OrgMemberResp } from "../api/admin";
import { label } from "./format";


const BOOKKEEPER = [
  "gl_read",
  "gl_post",
  "ar_ap_read",
  "ar_ap_post",
  "bank_read",
  "bank_post",
  "tax_read",
  "tax_post",
  "inventory_read",
  "inventory_post",
  "trade_read",
  "trade_post",
  "assets_read",
  "assets_post",
  "mfg_read",
  "mfg_post",
  "service_read",
  "service_post",
  "approval_manage",
  "reports_read",
] as const;

const VIEWER = [
  "gl_read",
  "ar_ap_read",
  "bank_read",
  "tax_read",
  "inventory_read",
  "trade_read",
  "assets_read",
  "mfg_read",
  "service_read",
  "reports_read",
] as const;

export interface ModulePermissionRow {
  module: string;
  read: string | null;
  post: string | null;
  setup: string | null;
}

export interface AdminPermissionRow {
  label: string;
  permission: string;
}

export const MODULE_PERMISSION_ROWS: ModulePermissionRow[] = [
  { module: "General Ledger", read: "gl_read", post: "gl_post", setup: "gl_setup" },
  { module: "Receivables and Payables", read: "ar_ap_read", post: "ar_ap_post", setup: null },
  { module: "Bank", read: "bank_read", post: "bank_post", setup: null },
  { module: "Tax", read: "tax_read", post: "tax_post", setup: null },
  { module: "Inventory", read: "inventory_read", post: "inventory_post", setup: null },
  { module: "Sales and Purchases", read: "trade_read", post: "trade_post", setup: null },
  { module: "Fixed Assets", read: "assets_read", post: "assets_post", setup: null },
  { module: "Manufacturing", read: "mfg_read", post: "mfg_post", setup: null },
  { module: "Service", read: "service_read", post: "service_post", setup: null },
];

export const ADMIN_PERMISSION_ROWS: AdminPermissionRow[] = [
  { label: "Approvals", permission: "approval_manage" },
  { label: "Book Settings", permission: "book_settings" },
  { label: "Members", permission: "book_members" },
  { label: "Archive", permission: "book_archive" },
  { label: "Reports", permission: "reports_read" },
  { label: "Audit Log", permission: "audit_read" },
];

export function permissionDiffCount(role: BookRole, custom: readonly string[] | null): number {
  if (custom === null) return 0;
  const base = new Set(permissionsForRole(role));
  const cur = new Set(custom);
  let diff = 0;
  for (const p of PERMISSIONS) {
    if (base.has(p) !== cur.has(p)) diff += 1;
  }
  return diff;
}

export function permissionsForRole(role: BookRole): readonly string[] {
  if (role === "owner") return PERMISSIONS;
  if (role === "bookkeeper") return BOOKKEEPER;
  return VIEWER;
}

export function samePermissions(a: readonly string[], b: readonly string[]): boolean {
  if (a.length !== b.length) return false;
  const other = new Set(b);
  return a.every((p) => other.has(p));
}

export function effectivePermissions(role: BookRole, custom: readonly string[] | null): readonly string[] {
  return custom ?? permissionsForRole(role);
}

export function nextPermissions(
  role: BookRole,
  custom: readonly string[] | null,
  permission: string,
  on: boolean,
): string[] | null {
  const next = new Set(effectivePermissions(role, custom));
  if (on) next.add(permission);
  else next.delete(permission);
  const listed = PERMISSIONS.filter((p) => next.has(p));
  return samePermissions(listed, permissionsForRole(role)) ? null : listed;
}

export function permissionDiffers(role: BookRole, custom: readonly string[] | null, permission: string): boolean {
  if (custom === null) return false;
  return custom.includes(permission) !== permissionsForRole(role).includes(permission);
}

export interface Membership {
  bookCode: string;
  bookName: string;
  userId: string;
  name: string;
  email: string;
  active: boolean;
  role: BookRole;
  custom: string[] | null;
  organizationAdmin: boolean;
  version: number;
}

export interface MemberPerson {
  id: string;
  name: string;
  email: string;
  active: boolean;
  serviceAdmin: boolean;
  mustChangePassword: boolean;
}

export interface MemberRow {
  key: string;
  level: number;
  open: boolean | null;
  name: string;
  email: string;
  state: string;
  role: string;
  permissions: string;
  userId: string | null;
}

interface PeopleBook {
  book_code: string;
  book_name: string;
  organization_admins: { id: string; name: string; email: string; active: boolean }[];
  members: {
    user_id: string;
    name: string;
    email: string;
    active: boolean;
    role: BookRole;
    custom_permissions: string[] | null;
    version: number;
  }[];
}

export function toMemberships(books: PeopleBook[]): Membership[] {
  const out: Membership[] = [];
  for (const b of books) {
    const admins = new Set(b.organization_admins.map((a) => a.id));
    for (const a of b.organization_admins) {
      out.push({
        bookCode: b.book_code,
        bookName: b.book_name,
        userId: a.id,
        name: a.name,
        email: a.email,
        active: a.active,
        role: "owner",
        custom: null,
        organizationAdmin: true,
        version: 0,
      });
    }
    for (const m of b.members) {
      if (admins.has(m.user_id)) continue;
      out.push({
        bookCode: b.book_code,
        bookName: b.book_name,
        userId: m.user_id,
        name: m.name,
        email: m.email,
        active: m.active,
        role: m.role,
        custom: m.custom_permissions,
        organizationAdmin: false,
        version: m.version,
      });
    }
  }
  return out;
}

export function toMembershipsFromOrg(
  orgMembers: OrgMemberResp[],
  allBooks?: { code: string; name: string }[],
): Membership[] {
  const out: Membership[] = [];
  for (const m of orgMembers) {
    const seen = new Set<string>();
    for (const b of m.books) {
      seen.add(b.book_code);
      const isAdmin = Boolean(m.is_org_admin || b.is_org_admin);
      out.push({
        bookCode: b.book_code,
        bookName: b.book_name,
        userId: m.user.id,
        name: m.user.name,
        email: m.user.email,
        active: m.user.active,
        role: isAdmin ? "owner" : ((b.role as BookRole) || "viewer"),
        custom: isAdmin ? null : (b.custom_permissions ?? null),
        organizationAdmin: isAdmin,
        version: (b as typeof b & { version?: number }).version ?? 0,
      });
    }
    if (m.is_org_admin && allBooks) {
      for (const b of allBooks) {
        if (seen.has(b.code)) continue;
        out.push({
          bookCode: b.code,
          bookName: b.name,
          userId: m.user.id,
          name: m.user.name,
          email: m.user.email,
          active: m.user.active,
          role: "owner",
          custom: null,
          organizationAdmin: true,
          version: 0,
        });
      }
    }
  }
  return out;
}

export function peopleFrom(users: MemberPerson[], seats: Membership[]): MemberPerson[] {
  const seen = new Set(users.map((u) => u.id));
  const extra: MemberPerson[] = [];
  for (const s of seats) {
    if (seen.has(s.userId)) continue;
    seen.add(s.userId);
    extra.push({
      id: s.userId,
      name: s.name,
      email: s.email,
      active: s.active,
      serviceAdmin: false,
      mustChangePassword: false,
    });
  }
  return [...users, ...extra].sort((a, b) => a.name.localeCompare(b.name) || a.email.localeCompare(b.email));
}

export function seatsOf(seats: Membership[], userId: string): Membership[] {
  return seats.filter((s) => s.userId === userId).sort((a, b) => a.bookCode.localeCompare(b.bookCode));
}

const enabled = (active: boolean) => (active ? "Enabled" : "Disabled");

function access(s: Membership): string {
  if (s.organizationAdmin) return "Organization";
  return s.custom === null ? "(role)" : "Custom";
}

export function userRows(people: MemberPerson[], seats: Membership[], open: ReadonlySet<string>): MemberRow[] {
  const rows: MemberRow[] = [];
  for (const p of people) {
    const mine = seats.filter((s) => s.userId === p.id).sort((a, b) => a.bookCode.localeCompare(b.bookCode));
    const key = `user:${p.id}`;
    const expanded = open.has(key);
    rows.push({
      key,
      level: 0,
      open: mine.length === 0 ? null : expanded,
      name: p.name,
      email: p.email,
      state: enabled(p.active),
      role: String(mine.length),
      permissions: "",
      userId: p.id,
    });
    if (!expanded) continue;
    for (const s of mine) {
      rows.push({
        key: `${key}:${s.bookCode}`,
        level: 1,
        open: null,
        name: s.bookName,
        email: s.bookCode,
        state: "",
        role: s.organizationAdmin ? "Owner" : label(s.role),
        permissions: access(s),
        userId: null,
      });
    }
  }
  return rows;
}

export function bookPeopleRows(seats: Membership[], bookCode: string): MemberRow[] {
  return seats
    .filter((s) => s.bookCode === bookCode)
    .sort((a, b) => Number(b.organizationAdmin) - Number(a.organizationAdmin) || a.name.localeCompare(b.name))
    .map((s) => ({
      key: s.userId,
      level: 0,
      open: null,
      name: s.name,
      email: s.email,
      state: enabled(s.active),
      role: s.organizationAdmin ? "Owner" : label(s.role),
      permissions: access(s),
      userId: s.userId,
    }));
}

export function bookRows(
  books: { code: string; name: string }[],
  seats: Membership[],
  open: ReadonlySet<string>,
): MemberRow[] {
  const rows: MemberRow[] = [];
  for (const b of [...books].sort((a, c) => a.code.localeCompare(c.code))) {
    const mine = seats
      .filter((s) => s.bookCode === b.code)
      .sort((a, c) => Number(c.organizationAdmin) - Number(a.organizationAdmin) || a.name.localeCompare(c.name));
    const key = `book:${b.code}`;
    const expanded = open.has(key);
    rows.push({
      key,
      level: 0,
      open: mine.length === 0 ? null : expanded,
      name: b.code,
      email: b.name,
      state: "",
      role: String(mine.length),
      permissions: "",
      userId: null,
    });
    if (!expanded) continue;
    for (const s of mine) {
      rows.push({
        key: `${key}:${s.userId}`,
        level: 1,
        open: null,
        name: s.name,
        email: s.email,
        state: enabled(s.active),
        role: s.organizationAdmin ? "Owner" : label(s.role),
        permissions: access(s),
        userId: s.userId,
      });
    }
  }
  return rows;
}
