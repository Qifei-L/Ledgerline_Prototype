import { book, buildUrl, getToken, request, requestFile, uploadFile, ApiError, type ApiFile, type Query } from "./client";
import type { BookSummary } from "./books";
import type { components } from "./schema";


export type BookRole = "owner" | "bookkeeper" | "viewer";

export const PERMISSIONS = [
  "gl_read",
  "gl_post",
  "gl_setup",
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
  "book_settings",
  "book_members",
  "book_archive",
  "audit_read",
] as const;

export interface BookMember {
  user_id: string;
  email: string;
  name: string;
  active: boolean;
  role: BookRole;
  custom_permissions: string[] | null;
  version: number;
}

export interface OrgUser {
  id: string;
  email: string;
  name: string;
  active: boolean;
  service_admin: boolean;
  must_change_password: boolean;
}

export type CreateBookReq = components["schemas"]["CreateBookReq"] & { reporting_currency?: string | null };
export type CreatedBook = components["schemas"]["CreateBookResp"] & {
  reporting_currency: string | null;
  reporting_currency_active: boolean;
  reporting_currency_problem: string | null;
};

export interface StoredBackup {
  sha256: string;
  taken_at: string;
  bytes: number;
}

export interface FullExport {
  id: string;
  book_code: string;
  status: string;
  done_blobs: number;
  total_blobs: number;
  missing_blobs: number;
  bytes_written: number;
  filename: string | null;
  error: string | null;
}

export type OrgMemberResp = components["schemas"]["OrgMemberResp"];
export type UpdateOrgReq = components["schemas"]["UpdateOrgReq"];

export interface OrganizationRecord {
  id: string;
  name: string;
  active: boolean;
  password_min_length: number;
  session_hours: number;
  created_at: string;
}

export interface OrgSummaryResp {
  organization: OrganizationRecord;
  admin_count: number;
  admins: OrgUser[];
  book_count: number;
}

export interface AuditQuery {
  book?: string;
  from?: string;
  to?: string;
  event?: string;
  actor?: string;
  target?: string;
  cursor?: string;
  limit?: number;
  offset?: number;
}

export interface AuditPage {
  items: AuditEvent[];
  total: number;
  next_cursor: string | null;
}

export interface RestoreProgress {
  sentBytes: number;
  totalBytes: number;
}

export interface UploadStatus {
  upload_id: string;
  next_part: number;
  received_bytes: number;
  max_part_bytes: number;
  max_total_bytes: number;
}

export class RestoreUploadError extends Error {
  constructor(
    message: string,
    public uploadId: string,
  ) {
    super(message);
  }
}

const DIRECT_RESTORE_MAX_BYTES = 8 * 1024 * 1024;

const PART_RETRIES = 3;

async function putPart(uploadId: string, partNo: number, chunk: Blob): Promise<void> {
  const token = getToken();
  const headers: Record<string, string> = { "Content-Type": "application/octet-stream", Accept: "application/json" };
  if (token) headers.Authorization = `Bearer ${token}`;
  const res = await fetch(buildUrl(`books/restore/uploads/${encodeURIComponent(uploadId)}/${partNo}`), {
    method: "PUT",
    headers,
    credentials: "same-origin",
    body: chunk,
  });
  if (!res.ok) {
    let message = res.statusText || `HTTP ${res.status}`;
    if ((res.headers.get("content-type") ?? "").includes("application/json")) {
      const err = (await res.json().catch(() => ({}))) as { message?: string };
      message = err.message ?? message;
    }
    throw new ApiError(res.status, "http", message);
  }
}

async function restoreChunked(
  file: Blob,
  code: string,
  company_name: string,
  onProgress?: (p: RestoreProgress) => void,
  resumeUploadId?: string,
): Promise<CreatedBook> {
  let uploadId: string;
  let maxPart: number;
  let partNo = 0;
  if (resumeUploadId) {
    const st = await request<UploadStatus>(`books/restore/uploads/${encodeURIComponent(resumeUploadId)}`);
    uploadId = st.upload_id;
    maxPart = st.max_part_bytes;
    partNo = st.next_part;
  } else {
    const init = await request<{ upload_id: string; max_part_bytes: number; max_total_bytes: number }>(
      "books/restore/uploads",
      { method: "POST" },
    );
    if (file.size > init.max_total_bytes) {
      throw new Error(`The backup file is larger than the ${Math.floor(init.max_total_bytes / 1048576)} MB the server accepts.`);
    }
    uploadId = init.upload_id;
    maxPart = init.max_part_bytes;
  }
  const partSize = Math.max(1024 * 1024, Math.min(maxPart || 4 * 1024 * 1024, 8 * 1024 * 1024));
  onProgress?.({ sentBytes: Math.min(file.size, partNo * partSize), totalBytes: file.size });
  for (let offset = partNo * partSize; offset < file.size; offset += partSize) {
    const chunk = file.slice(offset, Math.min(file.size, offset + partSize));
    let attempt = 0;
    for (;;) {
      try {
        await putPart(uploadId, partNo, chunk);
        break;
      } catch (e) {
        attempt += 1;
        const st = await request<UploadStatus>(`books/restore/uploads/${encodeURIComponent(uploadId)}`).catch(() => null);
        if (st && st.next_part > partNo) break;
        if (attempt >= PART_RETRIES || !st) {
          throw new RestoreUploadError(e instanceof Error ? e.message : String(e), uploadId);
        }
      }
    }
    partNo += 1;
    onProgress?.({ sentBytes: Math.min(file.size, offset + partSize), totalBytes: file.size });
  }
  return request<CreatedBook>(`books/restore/uploads/${encodeURIComponent(uploadId)}/complete`, {
    method: "POST",
    query: { code, company_name },
  });
}

const once = () => crypto.randomUUID();

export const adminApi = {
  books: () => request<BookSummary[]>("books"),
  createBook: (body: CreateBookReq) => request<CreatedBook>("books", { method: "POST", body, idempotencyKey: once() }),
  renameBook: (code: string, body: { name: string | null; user_code: string | null }) =>
    request<BookSummary>(book(code), { method: "PATCH", body }),
  setArchived: (code: string, archived: boolean) =>
    request<unknown>(`${book(code)}/archive`, { method: "POST", body: { archived } }),
  deleteArchived: (code: string) => request<unknown>(book(code), { method: "DELETE" }),
  copyBook: (code: string, body: { code: string; company_name: string }) =>
    request<CreatedBook>(`${book(code)}/copy`, { method: "POST", body, idempotencyKey: once() }),
  backupNow: (code: string): Promise<ApiFile> => requestFile(`${book(code)}/backup`),
  backups: (code: string) => request<StoredBackup[]>(`${book(code)}/backups`),
  downloadBackup: (code: string, sha: string): Promise<ApiFile> => requestFile(`${book(code)}/backups/${sha}`),
  deleteBackup: (code: string, sha: string) => request<unknown>(`${book(code)}/backups/${sha}`, { method: "DELETE" }),
  startFullExport: (code: string) => request<FullExport>(`${book(code)}/backup/full`, { method: "POST" }),
  fullExport: (code: string, id: string) => request<FullExport>(`${book(code)}/backup/full/${id}`),
  downloadFullExport: (code: string, id: string): Promise<ApiFile> =>
    requestFile(`${book(code)}/backup/full/${id}/download`),
  restore: (
    file: Blob,
    code: string,
    company_name: string,
    onProgress?: (p: RestoreProgress) => void,
    resumeUploadId?: string,
  ) =>
    file.size > DIRECT_RESTORE_MAX_BYTES || resumeUploadId
      ? restoreChunked(file, code, company_name, onProgress, resumeUploadId)
      : uploadFile<CreatedBook>("books/restore", file, { code, company_name }),
  cancelRestoreUpload: (uploadId: string) =>
    request<unknown>(`books/restore/uploads/${encodeURIComponent(uploadId)}`, { method: "DELETE" }),
  orgCurrent: () => request<OrgSummaryResp>("org"),
  updateOrg: (id: string, body: UpdateOrgReq) =>
    request<OrganizationRecord>(`orgs/${encodeURIComponent(id)}`, { method: "PATCH", body }),
  orgMembers: () => request<OrgMemberResp[]>("members"),
  members: (code: string) => request<BookMember[]>(`${book(code)}/members`),
  putMember: (code: string, body: { user_id: string; role: BookRole }) =>
    request<unknown>(`${book(code)}/members`, { method: "PUT", body }),
  setMemberPermissions: (code: string, user: string, permissions: string[] | null, version: number) =>
    request<unknown>(`${book(code)}/members/${user}/permissions`, {
      method: "PUT",
      body: { permissions, expected_version: version },
    }),
  removeMember: (code: string, user: string, version: number) =>
    request<unknown>(`${book(code)}/members/${user}`, { method: "DELETE", query: { expected_version: version } }),
  users: () => request<OrgUser[]>("users"),
  createUser: (body: { email: string; name: string; password: string; service_admin: boolean }) =>
    request<OrgUser>("users", { method: "POST", body }),
  updateUser: (id: string, body: { name?: string; active?: boolean; service_admin?: boolean }) =>
    request<OrgUser>(`users/${id}`, { method: "PATCH", body }),
  resetPassword: (id: string, newPassword: string) =>
    request<OrgUser>(`users/${id}/reset-password`, { method: "POST", body: { new_password: newPassword } }),
  people: (code: string) => request<BookPeople>(`${book(code)}/people`),
  audit: (q: AuditQuery | string = {}) => {
    const query: Query = typeof q === "string" ? { book: q || undefined, limit: 100 } : { ...q };
    return request<AuditEvent[]>("audit", { query });
  },
  auditPage: (q: AuditQuery = {}) => request<AuditPage>("audit/page", { query: { ...q } }),
  auditEventTypes: (bookCode?: string) => request<string[]>("audit/event-types", { query: { book: bookCode } }),
  auditCsv: (q: AuditQuery = {}): Promise<ApiFile> => requestFile("audit/export.csv", { ...q, cursor: undefined, limit: undefined, offset: undefined }),
};

export interface BookPeople {
  book_code: string;
  book_name: string;
  organization_admins: OrgUser[];
  members: BookMember[];
  candidates: OrgUser[];
}

export interface AuditEvent {
  id: string;
  occurred_at: string | null;
  event: string;
  actor_id: string | null;
  actor_name: string | null;
  via: string | null;
  book_code: string | null;
  target_id: string | null;
  target_name: string | null;
  email: string | null;
  old_value: string | null;
  new_value: string | null;
  role: string | null;
  outcome: string | null;
  source_ip: string | null;
  confirmed_by: "user" | "write_mode" | null;
  write_mode_since: string | null;
}
