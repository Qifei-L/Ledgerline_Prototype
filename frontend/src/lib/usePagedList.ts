import { useCallback, useEffect, useRef, useState } from "react";
import type { Page, Query } from "../api/client";
import { onDataChanged } from "./dataChanged";

export const PAGE_SIZE = 100;

export interface PagedList<T> {
  rows: T[];
  total: number;
  loading: boolean;
  loadingMore: boolean;
  error: string | null;
  hasMore: boolean;
  loadMore: () => void;
  reload: () => void;
  search: string;
  setSearch: (value: string) => void;
  filters: Record<string, string>;
  setFilters: (next: Record<string, string>) => void;
  filtered: boolean;
  clearFilters: () => void;
}

export type PagedLoader<T> = (query: Query) => Promise<Page<T>>;

interface State<T> {
  rows: T[];
  total: number;
  next: number | null;
  loading: boolean;
  loadingMore: boolean;
  error: string | null;
}

const message = (e: unknown) => (e instanceof Error ? e.message : String(e));

export function usePagedList<T>(
  load: PagedLoader<T>,
  deps: unknown[],
  options: { pageSize?: number; initialFilters?: Record<string, string>; initialSearch?: string } = {},
): PagedList<T> {
  const pageSize = options.pageSize ?? PAGE_SIZE;
  const [search, setSearch] = useState(options.initialSearch ?? "");
  const [debounced, setDebounced] = useState(search);
  const [filters, setFilters] = useState<Record<string, string>>(options.initialFilters ?? {});
  const [changed, setChanged] = useState(0);
  const [state, setState] = useState<State<T>>({
    rows: [],
    total: 0,
    next: null,
    loading: true,
    loadingMore: false,
    error: null,
  });
  const stateRef = useRef(state);
  stateRef.current = state;
  const seq = useRef(0);
  const lastKey = useRef<string | null>(null);
  const loadRef = useRef(load);
  loadRef.current = load;

  useEffect(() => onDataChanged(() => setChanged((n) => n + 1)), []);

  useEffect(() => {
    const t = window.setTimeout(() => setDebounced(search), 300);
    return () => window.clearTimeout(t);
  }, [search]);

  const q = debounced.trim();
  const inputsKey = JSON.stringify([deps, filters, q, pageSize]);
  const queryFor = useCallback(
    (offset: number, limit: number): Query => {
      const set = Object.fromEntries(Object.entries(filters).filter(([, v]) => v !== ""));
      return { ...set, q: q || undefined, offset: offset || undefined, limit };
    },
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [inputsKey],
  );

  useEffect(() => {
    const same = lastKey.current === inputsKey;
    lastKey.current = inputsKey;
    const keep = same ? Math.max(pageSize, stateRef.current.rows.length) : pageSize;
    const id = ++seq.current;
    setState((s) => ({ ...s, loading: true, loadingMore: false, error: null }));
    loadRef
      .current(queryFor(0, keep))
      .then((page) => {
        if (id !== seq.current) return;
        setState({ rows: page.rows, total: page.total, next: page.nextOffset, loading: false, loadingMore: false, error: null });
      })
      .catch((e: unknown) => {
        if (id !== seq.current) return;
        setState({ rows: [], total: 0, next: null, loading: false, loadingMore: false, error: message(e) });
      });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [inputsKey, changed]);

  const loadMore = useCallback(() => {
    const s = stateRef.current;
    if (s.next === null || s.loadingMore || s.loading) return;
    const id = seq.current;
    stateRef.current = { ...s, loadingMore: true };
    setState((cur) => ({ ...cur, loadingMore: true }));
    loadRef
      .current(queryFor(s.next, pageSize))
      .then((page) => {
        if (id !== seq.current) return;
        setState((cur) => ({
          ...cur,
          rows: [...cur.rows, ...page.rows],
          total: page.total,
          next: page.nextOffset,
          loadingMore: false,
        }));
      })
      .catch((e: unknown) => {
        if (id !== seq.current) return;
        setState((cur) => ({ ...cur, loadingMore: false, error: message(e) }));
      });
  }, [queryFor, pageSize]);

  const reload = useCallback(() => setChanged((n) => n + 1), []);

  const filtered = q !== "" || Object.values(filters).some((v) => v !== "");
  const clearFilters = useCallback(() => {
    setSearch("");
    setDebounced("");
    setFilters({});
  }, []);

  return {
    rows: state.rows,
    total: state.total,
    loading: state.loading,
    loadingMore: state.loadingMore,
    error: state.error,
    hasMore: state.next !== null,
    loadMore,
    reload,
    search,
    setSearch,
    filters,
    setFilters,
    filtered,
    clearFilters,
  };
}
