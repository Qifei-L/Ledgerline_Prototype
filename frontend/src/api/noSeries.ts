import { book, request } from "./client";

const enc = encodeURIComponent;
const base = (code: string) => `${book(code)}/no-series`;

export interface NoSeriesLine {
  line_no: number;
  starting_date: string | null;
  starting_no: string;
  ending_no: string;
  warning_no: string;
  increment_by: number;
  last_no_used: string;
  last_date_used: string | null;
  open: boolean;
}

export interface NoSeries {
  code: string;
  description: string;
  default_nos: boolean;
  manual_nos: boolean;
  date_order: boolean;
  version: number;
  starting_date: string | null;
  starting_no: string;
  ending_no: string;
  last_date_used: string | null;
  last_no_used: string;
  next_no: string | null;
  used_for: string[];
  lines: NoSeriesLine[];
}

export interface NoSeriesInput {
  code: string;
  description: string;
  default_nos: boolean;
  manual_nos: boolean;
  date_order: boolean;
  lines: NoSeriesLine[];
  expected_version: number | null;
}

export interface NoSeriesSetupRow {
  usage: string;
  area: string;
  area_label: string;
  label: string;
  series_code: string | null;
}

export interface NoSeriesLink {
  usage: string;
  series_code: string | null;
}

export interface NextNo {
  usage: string;
  series_code: string | null;
  next_no: string | null;
  manual_nos: boolean;
}

export const noSeriesApi = {
  list: (code: string) => request<NoSeries[]>(base(code), { query: { limit: 500 } }),
  get: (code: string, series: string) => request<NoSeries>(`${base(code)}/${enc(series)}`),
  create: (code: string, body: NoSeriesInput) => request<NoSeries>(base(code), { method: "POST", body }),
  update: (code: string, series: string, body: NoSeriesInput) =>
    request<NoSeries>(`${base(code)}/${enc(series)}`, { method: "PUT", body }),
  remove: (code: string, series: string) => request<void>(`${base(code)}/${enc(series)}`, { method: "DELETE" }),
  setup: (code: string) => request<NoSeriesSetupRow[]>(`${base(code)}/setup`),
  saveSetup: (code: string, body: NoSeriesLink[]) =>
    request<NoSeriesSetupRow[]>(`${base(code)}/setup`, { method: "PUT", body }),
  next: (code: string, usage: string, date?: string) =>
    request<NextNo>(`${base(code)}/next`, { query: { usage, date } }),
};
