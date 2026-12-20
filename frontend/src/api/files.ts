import { book, request, requestFile, uploadMultipart } from "./client";

export type RecordKey =
  | { gl: { account: number } | { voucher: number } | { transaction: { kernel: number } | { parallel_only: number } } }
  | { ar_ap: { party: number } | { payment_voucher: number } }
  | { bank: { account: number } | { statement: number } | { reconciliation: number } }
  | { inventory: { item: number } | { location: number } | { transfer_order: number } }
  | { trade: { draft: number } | { posted: number } | { shipment: number } }
  | { assets: { asset: number } | { insurance: number } }
  | { tax: { settlement: number } | { filing: number } | { wht_certificate: number } };

export type AttachmentContentType = "pdf" | "png" | "jpeg" | "gif" | "webp";

export interface DocumentAttachment {
  id: number;
  record: RecordKey;
  file_name: string;
  file_extension: string;
  content_type: AttachmentContentType;
  file_size: number;
  sha256: string;
  attached_by: string;
  attached_at: string;
}

export interface FileFolder {
  id: number;
  parent: number | null;
  name: string;
  created_by: string;
  created_at: string;
}

export interface CenterFileVersion {
  version: number;
  file_size: number;
  sha256: string;
  uploaded_by: string;
  uploaded_at: string;
}

export interface CenterFileItem {
  id: number;
  folder: number;
  name: string;
  extension: string;
  file_type: string;
  current_version: number;
  versions: CenterFileVersion[];
  deleted_at?: string | null;
}

export const filesApi = {
  attachments: (code: string, query?: { record_kind?: string; record?: RecordKey }) =>
    request<DocumentAttachment[]>(`${book(code)}/files/attachments`, {
      query: {
        record_kind: query?.record_kind,
        record: query?.record ? JSON.stringify(query.record) : undefined,
      },
    }),
  uploadAttachment: (code: string, record: RecordKey, file: File) => {
    const fd = new FormData();
    fd.append("record", JSON.stringify(record));
    fd.append("file", file, file.name);
    return uploadMultipart<DocumentAttachment>(`${book(code)}/files/attachments`, fd);
  },
  downloadAttachment: (code: string, attachmentId: number, inline = false) =>
    requestFile(`${book(code)}/files/attachments/${attachmentId}/download`, inline ? { inline: "true" } : undefined),
  removeAttachment: (code: string, attachmentId: number) =>
    request<DocumentAttachment>(`${book(code)}/files/attachments/${attachmentId}`, { method: "DELETE" }),
  folders: (code: string) => request<FileFolder[]>(`${book(code)}/files/folders`),
  createFolder: (code: string, body: { name: string; parent?: number | null }) =>
    request<FileFolder>(`${book(code)}/files/folders`, { method: "POST", body }),
  items: (code: string, query?: { folder_id?: number; include_deleted?: boolean }) =>
    request<CenterFileItem[]>(`${book(code)}/files/items`, {
      query: {
        folder_id: query?.folder_id,
        include_deleted: query?.include_deleted ? "true" : undefined,
      },
    }),
  uploadItem: (code: string, folderId: number, file: File) => {
    const fd = new FormData();
    fd.append("folder_id", String(folderId));
    fd.append("file", file, file.name);
    return uploadMultipart<CenterFileItem>(`${book(code)}/files/items`, fd);
  },
  downloadItem: (code: string, fileId: number, inline = false) =>
    requestFile(`${book(code)}/files/items/${fileId}/download`, inline ? { inline: "true" } : undefined),
  deleteItem: (code: string, fileId: number) =>
    request<void>(`${book(code)}/files/items/${fileId}`, { method: "DELETE" }),
  linkItem: (code: string, fileId: number, record: RecordKey) =>
    request<{ attachment_id: number; link_id: number }>(`${book(code)}/files/items/${fileId}/link`, {
      method: "POST",
      body: { record },
    }),
};
