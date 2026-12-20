import { useEffect, useRef, useState } from "react";
import type { SaveState } from "../templates/parts/PageHeader";

export const SAVE_DELAY_MS = 600;
export const CHECK_DELAY_MS = 2000;

export type SaveOutcome = "saved" | "held";

export interface Autosave<T> {
  form: T | null;
  latest: () => T | null;
  reset: (value: T) => void;
  change: (next: T | ((prev: T) => T)) => void;
  saveNow: () => Promise<void>;
  cancel: () => void;
  state: SaveState;
  error: string | null;
  setError: (e: string | null) => void;
  savedTick: number;
}

export function useAutosave<T>(save: (current: T) => Promise<SaveOutcome | void>, initialState: SaveState = "saved"): Autosave<T> {
  const [form, setForm] = useState<T | null>(null);
  const [state, setState] = useState<SaveState>(initialState);
  const [error, setError] = useState<string | null>(null);
  const [savedTick, setSavedTick] = useState(0);
  const latest = useRef<T | null>(null);
  const savedOf = useRef<T | null>(null);
  const timer = useRef<number | undefined>(undefined);
  const queue = useRef<Promise<void>>(Promise.resolve());
  const saveRef = useRef(save);
  saveRef.current = save;

  const saveNow = () => {
    window.clearTimeout(timer.current);
    queue.current = queue.current.then(async () => {
      const f = latest.current;
      if (f === null || f === savedOf.current) {
        if (f !== null) setState("saved");
        return;
      }
      setState("saving");
      try {
        const outcome = await saveRef.current(f);
        savedOf.current = f;
        setError(null);
        setState(latest.current !== f ? "saving" : outcome === "held" ? "error" : "saved");
        setSavedTick((n) => n + 1);
      } catch (e) {
        setState("error");
        setError(e instanceof Error ? e.message : String(e));
      }
    });
    return queue.current;
  };

  const change = (next: T | ((prev: T) => T)) => {
    const prev = latest.current;
    const value = typeof next === "function" ? (prev === null ? null : (next as (p: T) => T)(prev)) : next;
    if (value === null || value === prev) return;
    latest.current = value;
    setForm(value);
    setState("saving");
    window.clearTimeout(timer.current);
    timer.current = window.setTimeout(() => void saveNow(), SAVE_DELAY_MS);
  };

  const reset = (value: T) => {
    window.clearTimeout(timer.current);
    latest.current = value;
    savedOf.current = value;
    setForm(value);
    setState("saved");
  };

  const cancel = () => {
    window.clearTimeout(timer.current);
    savedOf.current = latest.current;
  };

  const flush = useRef(saveNow);
  flush.current = saveNow;
  useEffect(
    () => () => {
      if (latest.current !== null && latest.current !== savedOf.current) void flush.current();
      window.clearTimeout(timer.current);
    },
    [],
  );

  return { form, latest: () => latest.current, reset, change, saveNow, cancel, state, error, setError, savedTick };
}

export function useIdleCheck(run: () => (() => void) | void, ready: boolean, keys: unknown[]) {
  const runRef = useRef(run);
  runRef.current = run;
  useEffect(() => {
    if (!ready) return;
    let stop: (() => void) | void;
    const t = window.setTimeout(() => {
      stop = runRef.current();
    }, CHECK_DELAY_MS);
    return () => {
      window.clearTimeout(t);
      stop?.();
    };
  }, [ready, ...keys]);
}

export interface LineChanges<L> {
  upsert: L[];
  delete: number[];
}

export function lineChanges<L>(saved: L[], current: L[], key: (l: L) => number): LineChanges<L> {
  const before = new Map(saved.map((l) => [key(l), l]));
  const now = new Set<number>();
  const upsert: L[] = [];
  for (const l of current) {
    const k = key(l);
    now.add(k);
    const old = before.get(k);
    if (old === l) continue;
    if (old !== undefined && JSON.stringify(old) === JSON.stringify(l)) continue;
    upsert.push(l);
  }
  const removed = saved.map(key).filter((k) => !now.has(k));
  return { upsert, delete: removed };
}

export function sameValues(a: Record<string, unknown>, b: Record<string, unknown>, keys: string[]): boolean {
  return keys.every((k) => JSON.stringify(a[k]) === JSON.stringify(b[k]));
}
