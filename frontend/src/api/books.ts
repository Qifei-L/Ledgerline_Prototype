import { book, request } from "./client";

export interface BookSummary {
  id: string;
  code: string;
  user_code: string;
  name: string;
  archived: boolean;
  role: string;
  permissions: string[];
  favorite?: boolean;
  last_opened_at?: string | null;
}

export const booksApi = { list: () => request<BookSummary[]>("books") };

export interface ModuleState {
  key: string;
  enabled: boolean;
  dependencies: string[];
}

export interface ModulesResp {
  modules: ModuleState[];
  switch_blocked_accounts: number[];
}

export const settingsApi = { modules: (code: string) => request<ModulesResp>(`${book(code)}/settings/modules`) };
