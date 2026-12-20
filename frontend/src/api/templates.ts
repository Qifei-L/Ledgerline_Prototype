
import { book as bookPath, getToken, request, type ApiFile } from "./client";

export type Format = "pdf" | "excel";
export interface RunPair {
  key: string;
  value: string;
}
export interface RunOption {
  key: string;
  label: string;
  kind: "date" | "bool" | "text" | "choice" | "lookup";
  required: boolean;
  choices: RunPair[];
  lookup: { path: string; query: RunPair[]; value: string; columns: string[] } | null;
}
export interface RunTarget {
  name: string;
  pdf: string | null;
  excel: string | null;
  fixed: RunPair[];
  options: RunOption[];
}
export interface Builtin {
  key: string;
  domain: string;
  area: string;
  name: string;
  supports_pdf: boolean;
  supports_excel: boolean;
  library_pdf: boolean;
  library_excel: boolean;
  printable_pdf: boolean;
  printable_excel: boolean;
  run_pdf: RunTarget[];
  run_excel: RunTarget[];
  run_note_pdf: string | null;
  run_note_excel: string | null;
}
export interface Version {
  id: number;
  template: string;
  format: Format;
  name: string;
  description?: string;
  content: string;
  changed_by: string;
  changed_at: string;
}
export interface Overview {
  builtin: Builtin[];
  library_error: string | null;
  versions: Version[];
  choices: { template: string; format: Format; version: number }[];
}

const tpl = (code: string) => `${bookPath(code)}/templates`;
export const templatesApi = {
  overview: (code: string) => request<Overview>(tpl(code)),
  builtin: (code: string, key: string, format: Format) =>
    request<{ content: string }>(`${tpl(code)}/builtin/${encodeURIComponent(key)}/${format}`),
  create: (code: string, body: { template: string; format: Format; name: string; description: string; content: string }) =>
    request<Version>(tpl(code), { method: "POST", body }),
  update: (
    code: string,
    id: number,
    body: { name?: string | null; description?: string | null; content?: string | null },
  ) => request<Version>(`${tpl(code)}/${id}`, { method: "PUT", body }),
  saveAs: (code: string, id: number, body: { name: string; description: string }) =>
    request<Version>(`${tpl(code)}/${id}/save-as`, { method: "POST", body }),
  remove: (code: string, id: number) => request<unknown>(`${tpl(code)}/${id}`, { method: "DELETE" }),
  choose: (code: string, body: { template: string; format: Format; version_id: number | null }) =>
    request<unknown>(`${tpl(code)}/choose`, { method: "PUT", body }),
  previewPdf: async (code: string, body: { template_id: string; format: string; version_id?: number | null; content?: string | null }): Promise<ApiFile> => {
    const token = getToken();
    const res = await fetch(`/api/v1/${tpl(code)}/preview`, {
      method: "POST",
      credentials: "same-origin",
      headers: {
        "Content-Type": "application/json",
        ...(token ? { Authorization: `Bearer ${token}` } : {}),
      },
      body: JSON.stringify(body),
    });
    if (!res.ok) throw new Error(await res.text());
    return { blob: await res.blob(), name: `${body.template_id}.pdf` };
  },
};
