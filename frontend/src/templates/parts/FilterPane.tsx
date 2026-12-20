import { useState, type ReactNode } from "react";
import {
  Button,
  Divider,
  Dropdown,
  Input,
  Option,
  Text,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import { DismissRegular, SaveRegular } from "@fluentui/react-icons";

export interface FilterDef {
  key: string;
  label: string;
  kind: "choice" | "text" | "date";
  choices?: { value: string; text: string }[];
  placeholder?: string;
}

const useStyles = makeStyles({
  pane: {
    width: "260px",
    flexShrink: 0,
    backgroundColor: tokens.colorNeutralBackground1,
    borderRight: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke1}`,
    padding: tokens.spacingHorizontalM,
    boxSizing: "border-box",
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalM,
  },
  head: {
    display: "flex",
    alignItems: "center",
    justifyContent: "space-between",
  },
  sectionTitle: {
    fontSize: tokens.fontSizeBase300,
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground1,
  },
  field: {
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalXXS,
  },
  label: {
    fontSize: tokens.fontSizeBase200,
    color: tokens.colorNeutralForeground2,
  },
  control: {
    minWidth: 0,
    width: "100%",
  },
  actions: {
    display: "flex",
    alignItems: "center",
    justifyContent: "space-between",
    columnGap: tokens.spacingHorizontalS,
  },
  saveRow: {
    display: "flex",
    columnGap: tokens.spacingHorizontalXS,
    alignItems: "center",
  },
});

export function FilterPane(props: {
  title: string;
  defs: FilterDef[];
  values: Record<string, string>;
  onChange: (next: Record<string, string>) => void;
  onReset: () => void;
  onSaveView?: (name: string) => void;
  onClose: () => void;
  extra?: ReactNode;
}) {
  const s = useStyles();
  const [saving, setSaving] = useState(false);
  const [viewName, setViewName] = useState("");

  const commitSave = () => {
    const trimmed = viewName.trim();
    if (!trimmed || !props.onSaveView) return;
    props.onSaveView(trimmed);
    setViewName("");
    setSaving(false);
  };

  return (
    <aside className={s.pane} aria-label={`Filter ${props.title}`}>
      <div className={s.head}>
        <Text className={s.sectionTitle}>Filter list by:</Text>
        <Button appearance="transparent" size="small" icon={<DismissRegular />} aria-label="Close filter pane" onClick={props.onClose} />
      </div>

      {props.defs.map((def) => {
        const val = props.values[def.key] ?? "";
        if (def.kind === "choice") {
          const choices = def.choices ?? [];
          const selected = choices.find((c) => c.value === val);
          return (
            <div key={def.key} className={s.field}>
              <Text className={s.label}>{def.label}</Text>
              <Dropdown
                className={s.control}
                size="small"
                value={selected?.text ?? "All"}
                selectedOptions={[val]}
                onOptionSelect={(_, d) =>
                  props.onChange({ ...props.values, [def.key]: d.optionValue ?? "" })
                }
              >
                <Option key="" value="" text="All">
                  All
                </Option>
                {choices.map((c) => (
                  <Option key={c.value} value={c.value} text={c.text}>
                    {c.text}
                  </Option>
                ))}
              </Dropdown>
            </div>
          );
        }
        return (
          <div key={def.key} className={s.field}>
            <Text className={s.label}>{def.label}</Text>
            <Input
              className={s.control}
              size="small"
              type={def.kind === "date" ? "date" : "text"}
              placeholder={def.placeholder}
              value={val}
              onChange={(_, d) => props.onChange({ ...props.values, [def.key]: d.value })}
            />
          </div>
        );
      })}

      {props.extra}

      <Divider />
      <div className={s.actions}>
        <Button size="small" appearance="subtle" onClick={props.onReset}>
          Reset filters
        </Button>
        {props.onSaveView && !saving && (
          <Button size="small" appearance="subtle" icon={<SaveRegular />} onClick={() => setSaving(true)}>
            Save view
          </Button>
        )}
      </div>
      {saving && (
        <div className={s.saveRow}>
          <Input
            size="small"
            placeholder="View name"
            value={viewName}
            onChange={(_, d) => setViewName(d.value)}
            onKeyDown={(e) => e.key === "Enter" && commitSave()}
          />
          <Button size="small" appearance="primary" disabled={!viewName.trim()} onClick={commitSave}>
            Save
          </Button>
        </div>
      )}
    </aside>
  );
}
