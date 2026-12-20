import { ApiError } from "./client";

export interface ConnectBook {
  code: string;
  name: string;
  role: string;
  archived: boolean;
  checked: boolean;
}

export interface ConnectContext {
  client: {
    name: string;
    verified_host: string | null;
    returns_to: string;
    loopback: boolean;
  };
  read_only_scope: boolean;
  read_description: string;
  write_description: string;
  form: Record<string, string>;
  user: { email: string; name: string; must_change_password: boolean } | null;
  books: ConnectBook[];
  allow_writes: boolean;
  csrf: string;
}

export const AUTHORIZE_URL = "/oauth/authorize";

export async function connectContext(query: string): Promise<ConnectContext> {
  const res = await fetch(`/oauth/authorize/context${query ? `?${query}` : ""}`, {
    headers: { Accept: "application/json" },
    credentials: "same-origin",
  });
  const data = (await res.json().catch(() => ({}))) as Partial<ConnectContext> & { error?: string };
  if (!res.ok) throw new ApiError(res.status, "oauth", data.error ?? (res.statusText || `HTTP ${res.status}`));
  return data as ConnectContext;
}
