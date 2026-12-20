import { useEffect, useState } from "react";
import { ADDRESS_FIELDS, regionsApi, type AddressField, type AddressFieldSpec, type FixedAddress, type Region } from "../api/regions";
import type { LocalLanguageInfo } from "./localLanguage";

const regionCache = new Map<string, Region[]>();
const pending = new Map<string, Promise<Region[]>>();

function loadRegions(book: string): Promise<Region[]> {
  const hit = pending.get(book);
  if (hit) return hit;
  const p = regionsApi.list(book).then(
    (list) => {
      regionCache.set(book, list);
      return list;
    },
    (e) => {
      pending.delete(book);
      throw e;
    },
  );
  pending.set(book, p);
  return p;
}

export function invalidateRegions(book: string) {
  regionCache.delete(book);
  pending.delete(book);
}

export function useRegions(book: string): Region[] {
  const [list, setList] = useState<Region[]>(() => regionCache.get(book) ?? []);
  useEffect(() => {
    if (!book) return;
    let alive = true;
    loadRegions(book)
      .then((l) => alive && setList(l))
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [book]);
  return list;
}

export function findRegion(list: Region[], code?: string | null): Region | null {
  const c = (code ?? "").trim().toUpperCase();
  if (!c) return null;
  return list.find((r) => r.code === c) ?? null;
}

export const GENERIC_ADDRESS_FIELDS: AddressFieldSpec[] = [
  { field: "address_line1", caption: "Address" },
  { field: "address_line2", caption: "Address 2" },
  { field: "locality", caption: "City" },
  { field: "admin_area", caption: "County" },
  { field: "postal_code", caption: "Post Code" },
];

export function addressFieldsOf(region: Region | null): AddressFieldSpec[] {
  return region && region.address_fields.length > 0 ? region.address_fields : GENERIC_ADDRESS_FIELDS;
}

export function emptyAddress(): FixedAddress {
  return {
    address_line1: "",
    address_line2: "",
    dependent_locality: "",
    locality: "",
    admin_area: "",
    postal_code: "",
  };
}

export function addressOf(src: { [K in AddressField]?: string | null } | null | undefined): FixedAddress {
  const out = emptyAddress();
  if (!src) return out;
  for (const f of ADDRESS_FIELDS) out[f] = src[f] ?? "";
  return out;
}

export function addressPayload(a: FixedAddress): Record<string, string | null> {
  const out: Record<string, string | null> = {};
  for (const f of ADDRESS_FIELDS) out[f] = a[f].trim() || null;
  return out;
}

export function formatAddress(a: Partial<FixedAddress>, lines?: string[][] | null): string {
  const use = lines && lines.length > 0 ? lines : ADDRESS_FIELDS.map((f) => [f]);
  return use
    .map((l) =>
      l
        .map((f) => (a[f as keyof FixedAddress] ?? "").trim())
        .filter(Boolean)
        .join(" "),
    )
    .filter(Boolean)
    .join(", ");
}

const languageNames = (() => {
  try {
    return new Intl.DisplayNames(["en"], { type: "language" });
  } catch {
    return null;
  }
})();

export function languageName(tag?: string | null): string {
  const t = (tag ?? "").trim();
  if (!t) return "";
  try {
    return languageNames?.of(t) ?? t;
  } catch {
    return t;
  }
}

export function regionLanguage(region: Region | null, fallbackTag?: string | null): LocalLanguageInfo | null {
  const tag = (region?.statutory_language ?? fallbackTag ?? "").trim();
  if (!tag) return null;
  const lower = tag.toLowerCase();
  if (lower === "en" || lower.startsWith("en-")) return null;
  const regionPart = tag.split("-")[1] ?? "";
  const shortCode = (region?.code ?? (regionPart || tag.split("-")[0])).slice(0, 2).toUpperCase();
  return { tag, label: languageName(tag), shortCode };
}
