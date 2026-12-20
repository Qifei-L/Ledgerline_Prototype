import { book, request } from "./client";
import type { components } from "./schema";

export type SearchHit = components["schemas"]["SearchHit"];
export type SearchResponse = components["schemas"]["SearchResponse"];

export const searchApi = {
  search: (code: string, q: string, limit = 20) =>
    request<SearchResponse>(`${book(code)}/search`, { query: { q, limit } }),
};
