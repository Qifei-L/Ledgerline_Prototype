import type { ReactNode } from "react";
import type { AddressFieldSpec, FixedAddress } from "../../api/regions";
import type { LocalLanguageInfo } from "../../lib/localLanguage";
import { LocalTextField, TextField } from "./Field";

export function addressFieldNodes(props: {
  specs: AddressFieldSpec[];
  value: FixedAddress;
  onChange?: (field: keyof FixedAddress, value: string) => void;
  local?: LocalLanguageInfo;
}): ReactNode[] {
  return props.specs.map((f) =>
    props.local ? (
      <LocalTextField
        key={f.field}
        label={f.caption}
        lang={props.local}
        value={props.value[f.field]}
        onChange={props.onChange ? (v) => props.onChange?.(f.field, v) : undefined}
      />
    ) : (
      <TextField
        key={f.field}
        label={f.caption}
        value={props.value[f.field]}
        onChange={props.onChange ? (v) => props.onChange?.(f.field, v) : undefined}
      />
    ),
  );
}

export function localOrder(specs: AddressFieldSpec[], localFormat: string[][] | null | undefined): AddressFieldSpec[] {
  if (!localFormat || localFormat.length === 0) return specs;
  const order = localFormat.flat();
  const rank = (f: string) => {
    const i = order.indexOf(f);
    return i < 0 ? order.length : i;
  };
  return [...specs].sort((a, b) => rank(a.field) - rank(b.field));
}
