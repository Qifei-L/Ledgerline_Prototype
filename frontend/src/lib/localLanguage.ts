import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { setupApi, type CompanyInfo } from "../api/setup";
import {
  translationsApi,
  type RecordTranslation,
  type TranslationEntityKind,
} from "../api/translations";
import { findRegion, languageName, regionLanguage, useRegions } from "./address";

export interface LocalLanguageInfo {
  tag: string;
  label: string;
  shortCode: string;
}

export const COUNTRY_CHOICES: { value: string; text: string }[] = [
  { value: "", text: "(None)" },
  { value: "KH", text: "KH — Cambodia (Khmer)" },
  { value: "VN", text: "VN — Vietnam (Vietnamese)" },
  { value: "TH", text: "TH — Thailand (Thai)" },
  { value: "ID", text: "ID — Indonesia (Indonesian)" },
  { value: "MY", text: "MY — Malaysia (Malay)" },
  { value: "LA", text: "LA — Laos (Lao)" },
  { value: "MM", text: "MM — Myanmar (Burmese)" },
  { value: "SG", text: "SG — Singapore" },
  { value: "CN", text: "CN — China (Chinese)" },
  { value: "TW", text: "TW — Taiwan (Traditional Chinese)" },
  { value: "JP", text: "JP — Japan (Japanese)" },
  { value: "KR", text: "KR — Korea (Korean)" },
  { value: "US", text: "US — United States" },
  { value: "GB", text: "GB — United Kingdom" },
  { value: "AU", text: "AU — Australia" },
];

export const LANGUAGE_CHOICES: { value: string; text: string }[] = [
  { value: "en", text: "English (en)" },
  { value: "km-KH", text: "Khmer (km-KH)" },
  { value: "vi-VN", text: "Vietnamese (vi-VN)" },
  { value: "th-TH", text: "Thai (th-TH)" },
  { value: "id-ID", text: "Indonesian (id-ID)" },
  { value: "ms-MY", text: "Malay (ms-MY)" },
  { value: "lo-LA", text: "Lao (lo-LA)" },
  { value: "my-MM", text: "Burmese (my-MM)" },
  { value: "zh-CN", text: "Chinese Simplified (zh-CN)" },
  { value: "zh-TW", text: "Chinese Traditional (zh-TW)" },
  { value: "ja-JP", text: "Japanese (ja-JP)" },
  { value: "ko-KR", text: "Korean (ko-KR)" },
];

export const TIMEZONE_CHOICES: { value: string; text: string }[] = [
  { value: "UTC", text: "UTC" },
  { value: "+07:00", text: "+07:00 (Phnom Penh, Bangkok)" },
  { value: "+08:00", text: "+08:00 (Singapore, Beijing)" },
  { value: "+09:00", text: "+09:00 (Tokyo, Seoul)" },
  { value: "+06:30", text: "+06:30 (Yangon)" },
  { value: "+05:30", text: "+05:30 (India)" },
  { value: "+04:00", text: "+04:00 (Dubai)" },
  { value: "+01:00", text: "+01:00 (Central Europe)" },
  { value: "-05:00", text: "-05:00 (US Eastern)" },
  { value: "-08:00", text: "-08:00 (US Pacific)" },
];

export const EXTRA_LANGUAGE_CHOICES: LocalLanguageInfo[] = [
  { tag: "zh-CN", label: "Chinese (Simplified)", shortCode: "ZH" },
  { tag: "km-KH", label: "Khmer", shortCode: "KH" },
  { tag: "vi-VN", label: "Vietnamese", shortCode: "VN" },
  { tag: "th-TH", label: "Thai", shortCode: "TH" },
  { tag: "id-ID", label: "Indonesian", shortCode: "ID" },
  { tag: "ms-MY", label: "Malay", shortCode: "MY" },
  { tag: "ja-JP", label: "Japanese", shortCode: "JP" },
  { tag: "ko-KR", label: "Korean", shortCode: "KR" },
  { tag: "en", label: "English", shortCode: "EN" },
];

export function languageLabel(tag: string): string {
  return languageName(tag) || tag;
}

const companyCache = new Map<string, CompanyInfo>();

export function invalidateCompanyCache(book: string) {
  companyCache.delete(book);
}

export function useBookLocalLanguage(book: string): {
  localLang: LocalLanguageInfo | null;
  company: CompanyInfo | null;
  refresh: () => void;
} {
  const [company, setCompany] = useState<CompanyInfo | null>(() => (book ? (companyCache.get(book) ?? null) : null));
  const [tick, setTick] = useState(0);

  useEffect(() => {
    if (!book) return;
    let alive = true;
    setupApi
      .company(book)
      .then((info) => {
        companyCache.set(book, info);
        if (alive) setCompany(info);
      })
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [book, tick]);

  const regions = useRegions(book);
  const localLang = useMemo(
    () => regionLanguage(findRegion(regions, company?.country)),
    [regions, company?.country],
  );

  const refresh = useCallback(() => {
    if (book) companyCache.delete(book);
    setTick((n) => n + 1);
  }, [book]);

  return { localLang, company, refresh };
}

function tKey(entityId: string, field: string, langTag: string): string {
  return `${entityId}\u0000${field}\u0000${langTag}`;
}

export function useEntityTranslations(book: string, entityKind: TranslationEntityKind, entityId?: string) {
  const [rows, setRows] = useState<RecordTranslation[]>([]);
  const [loading, setLoading] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const pendingRef = useRef<Map<string, RecordTranslation>>(new Map());
  const timerRef = useRef<number | undefined>(undefined);

  const reload = useCallback(() => {
    if (!book) return;
    setLoading(true);
    translationsApi
      .list(book, { entity_kind: entityKind, entity_id: entityId })
      .then((data) => {
        setRows(data);
        setError(null);
      })
      .catch((e) => setError(e instanceof Error ? e.message : String(e)))
      .finally(() => setLoading(false));
  }, [book, entityKind, entityId]);

  useEffect(() => {
    reload();
  }, [reload]);

  const map = useMemo(() => {
    const m = new Map<string, string>();
    for (const r of rows) m.set(tKey(r.entity_id, r.field_name, r.lang_tag), r.text);
    return m;
  }, [rows]);

  const get = useCallback(
    (id: string | number, field: string, langTag: string): string =>
      map.get(tKey(String(id), field, langTag)) ?? "",
    [map],
  );

  const allFor = useCallback(
    (id: string | number, field: string): RecordTranslation[] => {
      const sid = String(id);
      return rows.filter((r) => r.entity_id === sid && r.field_name === field);
    },
    [rows],
  );

  const flush = useCallback(async () => {
    if (!book || pendingRef.current.size === 0) return;
    const batch = Array.from(pendingRef.current.values());
    pendingRef.current.clear();
    setSaving(true);
    try {
      await translationsApi.put(book, batch);
      setError(null);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setSaving(false);
    }
  }, [book]);

  const set = useCallback(
    (id: string | number, field: string, langTag: string, text: string, immediate = false) => {
      const sid = String(id);
      const item: RecordTranslation = {
        entity_kind: entityKind,
        entity_id: sid,
        field_name: field,
        lang_tag: langTag,
        text,
      };
      setRows((prev) => {
        const rest = prev.filter(
          (r) => !(r.entity_id === sid && r.field_name === field && r.lang_tag === langTag),
        );
        return text.trim() === "" ? rest : [...rest, item];
      });
      pendingRef.current.set(tKey(sid, field, langTag), item);
      window.clearTimeout(timerRef.current);
      if (immediate) void flush();
      else timerRef.current = window.setTimeout(() => void flush(), 500);
    },
    [entityKind, flush],
  );

  useEffect(() => () => window.clearTimeout(timerRef.current), []);

  return { rows, loading, saving, error, get, allFor, set, flush, reload };
}
