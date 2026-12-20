import { book, request } from "./client";
import type { components } from "./schema";

export type RecordNote = components["schemas"]["RecordNote"];
export type InAppNotification = components["schemas"]["Notification"];
export type CreateNoteReq = Omit<components["schemas"]["CreateNoteReq"], "record"> & {
  record?: Record<string, unknown> | null;
};

export const notificationsApi = {
  list: (code: string, unreadOnly?: boolean, limit = 50) =>
    request<InAppNotification[]>(`${book(code)}/notifications`, {
      query: { unread_only: unreadOnly ? "true" : undefined, limit },
    }),
  markRead: (code: string, id: number) =>
    request<InAppNotification>(`${book(code)}/notifications/${id}/read`, { method: "POST" }),
  markAllRead: (code: string) =>
    request<components["schemas"]["ReadAllResp"]>(`${book(code)}/notifications/read-all`, {
      method: "POST",
    }),
  notes: (code: string, query: { record_kind?: string; record_id?: string; record?: string }) =>
    request<RecordNote[]>(`${book(code)}/notes`, { query }),
  addNote: (code: string, body: CreateNoteReq) =>
    request<RecordNote>(`${book(code)}/notes`, { method: "POST", body }),
  deleteNote: (code: string, id: number) =>
    request<void>(`${book(code)}/notes/${id}`, { method: "DELETE" }),
};
