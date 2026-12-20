import { createContext, useCallback, useContext, useEffect, useRef, useState, type ReactNode } from "react";
import {
  authApi,
  type MyOrgSummary,
  type UserBookPreferences,
  type UserBookPreferencesPatch,
  type UserPreferences,
  type UserPreferencesPatch,
  type UserSummary,
} from "./api/auth";
import { getToken, setBookWorkDate, setToken } from "./api/client";

interface Session {
  user: UserSummary | null;
  organization: MyOrgSummary | null;
  preferences: UserPreferences | null;
  activeBook: string | null;
  bookPreferences: UserBookPreferences | null;
  loading: boolean;
  signIn: (email: string, password: string) => Promise<void>;
  signInWithToken: (token: string, user: UserSummary, org?: MyOrgSummary | null) => void;
  signOut: () => Promise<void>;
  refreshMe: () => Promise<void>;
  setActiveBook: (code: string | null) => void;
  patchPreferences: (patch: UserPreferencesPatch) => Promise<UserPreferences | null>;
  patchBookPreferences: (bookCode: string, patch: UserBookPreferencesPatch) => Promise<UserBookPreferences | null>;
}

const SessionContext = createContext<Session | null>(null);

export function SessionProvider({ children }: { children: ReactNode }) {
  const [user, setUser] = useState<UserSummary | null>(null);
  const [organization, setOrganization] = useState<MyOrgSummary | null>(null);
  const [preferences, setPreferences] = useState<UserPreferences | null>(null);
  const [activeBook, setActiveBookState] = useState<string | null>(null);
  const [bookPreferences, setBookPreferences] = useState<UserBookPreferences | null>(null);
  const [loading, setLoading] = useState(() => getToken() !== null);
  const bookReqId = useRef(0);

  const refreshMe = useCallback(async () => {
    const me = await authApi.me();
    setUser(me.user);
    setOrganization(me.organization ?? null);
    setPreferences(me.preferences ?? null);
  }, []);

  useEffect(() => {
    if (!getToken()) return;
    refreshMe()
      .catch(() => {
        setUser(null);
        setOrganization(null);
        setPreferences(null);
      })
      .finally(() => setLoading(false));
  }, [refreshMe]);

  useEffect(() => {
    const onSignedOut = () => {
      setUser(null);
      setOrganization(null);
      setPreferences(null);
      setBookPreferences(null);
    };
    const onMustChange = () => {
      setUser((prev) => (prev ? { ...prev, must_change_password: true } : prev));
    };
    window.addEventListener("ledgerline:signed-out", onSignedOut);
    window.addEventListener("ledgerline:must-change-password", onMustChange);
    return () => {
      window.removeEventListener("ledgerline:signed-out", onSignedOut);
      window.removeEventListener("ledgerline:must-change-password", onMustChange);
    };
  }, []);

  const setActiveBook = useCallback(
    (code: string | null) => {
      setActiveBookState((prev) => (prev === code ? prev : code));
      if (!code || !user) {
        setBookPreferences(null);
        return;
      }
      const reqId = ++bookReqId.current;
      authApi
        .bookPreferences(code)
        .then((prefs) => {
          if (reqId !== bookReqId.current) return;
          setBookPreferences(prefs);
          setBookWorkDate(code, prefs.work_date ?? null);
        })
        .catch(() => {
          if (reqId === bookReqId.current) setBookPreferences(null);
        });
    },
    [user],
  );

  useEffect(() => {
    if (!user || !activeBook) return;
    const reqId = ++bookReqId.current;
    authApi
      .bookPreferences(activeBook)
      .then((prefs) => {
        if (reqId !== bookReqId.current) return;
        setBookPreferences(prefs);
        setBookWorkDate(activeBook, prefs.work_date ?? null);
      })
      .catch(() => undefined);
  }, [user?.id, activeBook]);

  const signIn = useCallback(async (email: string, password: string) => {
    const resp = await authApi.signIn(email, password);
    setToken(resp.token);
    setUser(resp.user);
    await authApi
      .me()
      .then((me) => {
        setUser(me.user);
        setOrganization(me.organization ?? null);
        setPreferences(me.preferences ?? null);
      })
      .catch(() => undefined);
  }, []);

  const signInWithToken = useCallback((token: string, nextUser: UserSummary, org?: MyOrgSummary | null) => {
    setToken(token);
    setUser(nextUser);
    if (org !== undefined) setOrganization(org);
  }, []);

  const signOut = useCallback(async () => {
    await authApi.signOut().catch(() => undefined);
    setToken(null);
    setUser(null);
    setOrganization(null);
    setPreferences(null);
    setBookPreferences(null);
  }, []);

  const patchPreferences = useCallback(async (patch: UserPreferencesPatch) => {
    const updated = await authApi.patchPreferences(patch);
    setPreferences(updated);
    return updated;
  }, []);

  const patchBookPreferences = useCallback(
    async (bookCode: string, patch: UserBookPreferencesPatch) => {
      setBookPreferences((prev) => {
        if (!prev) return prev;
        const next: UserBookPreferences = { ...prev };
        if (patch.hidden_menu_keys) next.hidden_menu_keys = patch.hidden_menu_keys;
        if (patch.clear_work_date) next.work_date = null;
        else if (patch.work_date !== undefined) next.work_date = patch.work_date || null;
        if (patch.bookmarks) next.bookmarks = patch.bookmarks;
        if (patch.pinned_reports) next.pinned_reports = patch.pinned_reports;
        if (patch.list_layouts) {
          const merged = { ...(prev.list_layouts ?? {}) };
          for (const [k, v] of Object.entries(patch.list_layouts)) {
            if (v === null) delete merged[k];
            else merged[k] = v;
          }
          next.list_layouts = merged;
        }
        if (patch.saved_views) {
          const merged = { ...(prev.saved_views ?? {}) };
          for (const [k, v] of Object.entries(patch.saved_views)) {
            if (v === null) delete merged[k];
            else merged[k] = v;
          }
          next.saved_views = merged;
        }
        return next;
      });
      if (patch.clear_work_date) setBookWorkDate(bookCode, null);
      else if (patch.work_date !== undefined) setBookWorkDate(bookCode, patch.work_date || null);

      const updated = await authApi.patchBookPreferences(bookCode, patch);
      setBookPreferences(updated);
      setBookWorkDate(bookCode, updated.work_date ?? null);
      return updated;
    },
    [],
  );

  return (
    <SessionContext.Provider
      value={{
        user,
        organization,
        preferences,
        activeBook,
        bookPreferences,
        loading,
        signIn,
        signInWithToken,
        signOut,
        refreshMe,
        setActiveBook,
        patchPreferences,
        patchBookPreferences,
      }}
    >
      {children}
    </SessionContext.Provider>
  );
}

export function useSession(): Session {
  const s = useContext(SessionContext);
  if (!s) throw new Error("useSession outside SessionProvider");
  return s;
}
