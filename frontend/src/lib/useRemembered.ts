import { useCallback, useEffect, useState } from "react";
import { useParams } from "react-router-dom";
import { useSession } from "../session";

function storageKey(user: number | string | undefined, book: string, name: string): string | null {
  if (user === undefined || book === "") return null;
  return `ll.report.${user}.${book}.${name}`;
}

function read<T extends object>(key: string | null, defaults: T): T {
  if (!key) return defaults;
  try {
    const raw = localStorage.getItem(key);
    if (!raw) return defaults;
    const saved = JSON.parse(raw) as Partial<T>;
    return { ...defaults, ...saved };
  } catch {
    return defaults;
  }
}

export function useRemembered<T extends object>(name: string, defaults: T): [T, (patch: Partial<T>) => void, () => void] {
  const { book = "" } = useParams();
  const { user } = useSession();
  const key = storageKey(user?.id, book, name);
  const [value, setValue] = useState<T>(() => read(key, defaults));
  const [loadedKey, setLoadedKey] = useState(key);

  useEffect(() => {
    if (key === loadedKey) return;
    setLoadedKey(key);
    setValue(read(key, defaults));
  }, [key, loadedKey, defaults]);

  const set = useCallback(
    (patch: Partial<T>) =>
      setValue((prev) => {
        const next = { ...prev, ...patch };
        if (key) localStorage.setItem(key, JSON.stringify(next));
        return next;
      }),
    [key],
  );

  const reset = useCallback(() => {
    if (key) localStorage.removeItem(key);
    setValue(defaults);
  }, [key, defaults]);

  return [value, set, reset];
}
