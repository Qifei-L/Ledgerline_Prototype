import { book, request } from "./client";
import type { components } from "./schema";

export type UserSummary = components["schemas"]["UserSummary"];
export type MyOrgSummary = components["schemas"]["MyOrgSummary"];
export type UserPreferences = components["schemas"]["UserPreferences"];
export type UserPreferencesPatch = components["schemas"]["PatchPreferencesReq"];
export type UserBookmark = components["schemas"]["UserBookmark"];
export type SavedView = components["schemas"]["SavedView"];
export type UserBookPreferences = components["schemas"]["UserBookPreferences"];
export type UserBookPreferencesPatch = components["schemas"]["PatchBookPreferencesReq"];
export type AuthStatusResp = components["schemas"]["AuthStatusResp"];
export type SignInResp = components["schemas"]["SignInResp"];
export type MeResp = components["schemas"]["MeResp"];
export type RegisterResp = components["schemas"]["RegisterResp"];
export type AuthSessionRow = components["schemas"]["SessionResp"];

export interface ListLayoutPref {
  widths?: Record<string, number>;
  hidden?: string[];
  sort?: { col: string; dir: "asc" | "desc" } | null;
}

export interface ApiTokenRecord {
  id: string;
  user_id: string;
  name: string;
  read_only: boolean;
  books: string[] | null;
  expires_at: string;
  last_used_at: string | null;
  revoked_at: string | null;
  created_at: string;
}

export interface OAuthGrantView {
  grant: {
    id: string;
    user_id: string;
    client_id: string;
    books: string[];
    read_only: boolean;
    scope: string;
    created_at: string;
    updated_at: string;
    last_used_at: string | null;
  };
  client: {
    client_id: string;
    kind: string;
    name: string;
    redirect_uris: string[];
    registered_at: string;
    fetched_at: string | null;
    last_used: string | null;
    source_ip: string | null;
  } | null;
  user_id: string;
  user_email: string;
  user_name: string;
}

export interface UserBookUsage {
  book_id: string;
  favorite: boolean;
  last_opened_at: string | null;
}

export const authApi = {
  status: () => request<AuthStatusResp>("auth/status", { auth: false }),
  signIn: (email: string, password: string) =>
    request<SignInResp>("auth/sign-in", { method: "POST", body: { email, password }, auth: false }),
  register: (email: string, name: string, password: string, organization_name?: string) =>
    request<RegisterResp>("auth/register", {
      method: "POST",
      body: { email, name, password, ...(organization_name ? { organization_name } : {}) },
      auth: false,
    }),
  signOut: () => request<void>("auth/sign-out", { method: "POST" }),
  changePassword: (current_password: string, new_password: string) =>
    request<UserSummary>("auth/change-password", { method: "POST", body: { current_password, new_password } }),
  me: () => request<MeResp>("me"),
  patchMe: (body: components["schemas"]["PatchMeReq"]) => request<UserSummary>("me", { method: "PATCH", body }),
  preferences: () => request<UserPreferences>("me/preferences"),
  patchPreferences: (body: UserPreferencesPatch) =>
    request<UserPreferences>("me/preferences", { method: "PATCH", body }),
  bookPreferences: (code: string) => request<UserBookPreferences>(`me/${book(code)}/preferences`),
  patchBookPreferences: (code: string, body: UserBookPreferencesPatch) =>
    request<UserBookPreferences>(`me/${book(code)}/preferences`, { method: "PATCH", body }),
  setBookFavorite: (code: string, favorite: boolean) =>
    request<UserBookUsage>(`me/${book(code)}/favorite`, { method: "PUT", body: { favorite } }),
  markBookOpened: (code: string) => request<UserBookUsage>(`me/${book(code)}/opened`, { method: "POST" }),
  sessions: () => request<AuthSessionRow[]>("auth/sessions"),
  revokeSession: (id: string) => request<void>(`auth/sessions/${encodeURIComponent(id)}`, { method: "DELETE" }),
  revokeOtherSessions: () => request<void>("auth/sessions/revoke-others", { method: "POST" }),
  tokens: () => request<ApiTokenRecord[]>("tokens"),
  createToken: (body: { name: string; read_only: boolean; books?: string[] | null; expires_in_days: number }) =>
    request<{ token: string; record: ApiTokenRecord }>("tokens", { method: "POST", body }),
  revokeToken: (id: string) => request<void>(`tokens/${encodeURIComponent(id)}`, { method: "DELETE" }),
  oauthGrants: (all?: boolean) =>
    request<OAuthGrantView[]>("oauth/grants", { query: all ? { all: "true" } : undefined }),
  revokeOAuthGrant: (id: string) => request<void>(`oauth/grants/${encodeURIComponent(id)}`, { method: "DELETE" }),
};
