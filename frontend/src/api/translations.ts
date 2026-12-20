import { book, request } from "./client";
import type { components } from "./schema";

export type TranslationEntityKind = components["schemas"]["TranslationEntityKind"] | "party" | "company";
export type RecordTranslation = Omit<components["schemas"]["RecordTranslation"], "entity_kind"> & {
  entity_kind: TranslationEntityKind;
};
export type UpsertTranslationsResult = components["schemas"]["UpsertTranslationsResult"];

export interface TranslationsQuery {
  entity_kind?: TranslationEntityKind;
  entity_id?: string;
  lang_tag?: string;
}

export const translationsApi = {
  list: (code: string, query?: TranslationsQuery) =>
    request<RecordTranslation[]>(`${book(code)}/translations`, { query: query as Record<string, string | undefined> }),
  put: (code: string, items: RecordTranslation[]) =>
    request<UpsertTranslationsResult>(`${book(code)}/translations`, { method: "PUT", body: { items } }),
};
