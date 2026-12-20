import { useMemo, useState } from "react";
import { Combobox, Option, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";

export interface LookupOption {
  id: number;
  code: string;
  name: string;
}

const MAX_SHOWN = 50;

const useStyles = makeStyles({
  root: { minWidth: 0, width: "100%" },
  input: { minWidth: 0, width: "100%" },
  code: { display: "inline-block", minWidth: "72px", color: tokens.colorNeutralForeground2 },
  empty: { padding: tokens.spacingVerticalS, color: tokens.colorNeutralForeground3 },
});

export function LookupCombo(props: {
  options: LookupOption[];
  value: number | null;
  onSelect: (id: number) => void;
  show: "code" | "name";
  label: string;
  placeholder?: string;
  className?: string;
  appearance?: "outline" | "underline" | "filled-darker" | "filled-lighter";
}) {
  const s = useStyles();
  const [query, setQuery] = useState<string | null>(null);
  const selected = props.value !== null ? props.options.find((o) => o.id === props.value) : undefined;
  const shown = selected ? (props.show === "code" ? selected.code : selected.name) : "";
  const matches = useMemo(() => {
    const q = (query ?? "").trim().toLowerCase();
    const list = q
      ? props.options.filter((o) => o.code.toLowerCase().includes(q) || o.name.toLowerCase().includes(q))
      : props.options;
    return list.slice(0, MAX_SHOWN);
  }, [props.options, query]);

  return (
    <Combobox
      className={mergeClasses(s.root, props.className)}
      input={{ className: s.input }}
      aria-label={props.label}
      appearance={props.appearance}
      placeholder={props.placeholder}
      freeform
      value={query ?? shown}
      selectedOptions={props.value !== null ? [String(props.value)] : []}
      onInput={(e) => setQuery((e.target as HTMLInputElement).value)}
      onOpenChange={(_, d) => {
        if (!d.open) setQuery(null);
      }}
      onOptionSelect={(_, d) => {
        setQuery(null);
        if (d.optionValue) props.onSelect(Number(d.optionValue));
      }}
    >
      {matches.length === 0 ? (
        <div className={s.empty}>No matches</div>
      ) : (
        matches.map((o) => (
          <Option key={o.id} value={String(o.id)} text={props.show === "code" ? o.code : o.name}>
            <span className={s.code}>{o.code}</span>
            {o.name}
          </Option>
        ))
      )}
    </Combobox>
  );
}
