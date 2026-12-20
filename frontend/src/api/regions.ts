import { book, request } from "./client";

export const ADDRESS_FIELDS = [
  "address_line1",
  "address_line2",
  "dependent_locality",
  "locality",
  "admin_area",
  "postal_code",
] as const;

export type AddressField = (typeof ADDRESS_FIELDS)[number];

export type FixedAddress = Record<AddressField, string>;

export interface AddressFieldSpec {
  field: AddressField;
  caption: string;
  required?: boolean;
}

export interface Region {
  code: string;
  name: string;
  native_name: string;
  statutory_language: string | null;
  currency: string | null;
  address_fields: AddressFieldSpec[];
  address_format: string[][];
  address_local_format: string[][] | null;
  layout_source: string;
  date_format: string;
  decimal_separator: string;
  group_separator: string;
  overridden: boolean;
}

export interface RegionOverride {
  name?: string;
  native_name?: string;
  statutory_language?: string | null;
  currency?: string | null;
  address_fields?: AddressFieldSpec[];
  address_format?: string[][];
  address_local_format?: string[][] | null;
  date_format?: string;
  decimal_separator?: string;
  group_separator?: string;
}

const enc = encodeURIComponent;

export const regionsApi = {
  list: (code: string) => request<Region[]>(`${book(code)}/regions`),
  get: (code: string, region: string) => request<Region>(`${book(code)}/regions/${enc(region)}`),
  put: (code: string, region: string, body: RegionOverride) =>
    request<Region>(`${book(code)}/regions/${enc(region)}`, { method: "PUT", body }),
};
