
export interface LookupText {
  code: string;
  name: string;
}

export function cellText(o: LookupText): string {
  return o.code.trim() !== "" ? o.code : o.name;
}

export function optionText(o: LookupText): string {
  return [o.code, o.name].filter((p) => p.trim() !== "").join(" · ");
}
