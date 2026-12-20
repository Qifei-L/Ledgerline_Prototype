import { useMemo, useState } from "react";
import {
  Button,
  Dropdown,
  Input,
  Option,
  Popover,
  PopoverSurface,
  PopoverTrigger,
  Text,
  Tooltip,
  makeStyles,
  mergeClasses,
  tokens,
} from "@fluentui/react-components";
import { AddRegular, DeleteRegular, GlobeRegular } from "@fluentui/react-icons";
import type { RecordTranslation } from "../../api/translations";
import { EXTRA_LANGUAGE_CHOICES, languageLabel } from "../../lib/localLanguage";

const useStyles = makeStyles({
  trigger: {
    minWidth: "24px",
    width: "24px",
    height: "24px",
    padding: 0,
    color: tokens.colorNeutralForeground3,
    ":hover": { color: tokens.colorBrandForeground1 },
  },
  active: { color: tokens.colorBrandForeground1 },
  surface: { width: "360px", display: "flex", flexDirection: "column", rowGap: tokens.spacingVerticalS },
  title: { fontWeight: tokens.fontWeightSemibold },
  row: { display: "grid", gridTemplateColumns: "110px 1fr auto", columnGap: tokens.spacingHorizontalS, alignItems: "center" },
  addRow: { display: "grid", gridTemplateColumns: "1fr auto", columnGap: tokens.spacingHorizontalS, alignItems: "center", paddingTop: tokens.spacingVerticalXS, borderTop: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}` },
});

export function TranslationGlobe(props: {
  label: string;
  entries: RecordTranslation[];
  excludeLangTag?: string | null;
  disabled?: boolean;
  onChange: (langTag: string, text: string, immediate?: boolean) => void;
}) {
  const s = useStyles();
  const [open, setOpen] = useState(false);
  const [newLang, setNewLang] = useState("zh-CN");
  const [addedTags, setAddedTags] = useState<string[]>([]);

  const visibleEntries = useMemo(() => {
    const exclude = (props.excludeLangTag ?? "").toLowerCase();
    const map = new Map<string, string>();
    for (const e of props.entries) {
      if (exclude && e.lang_tag.toLowerCase() === exclude) continue;
      map.set(e.lang_tag, e.text);
    }
    for (const t of addedTags) {
      if (exclude && t.toLowerCase() === exclude) continue;
      if (!map.has(t)) map.set(t, "");
    }
    return Array.from(map.entries());
  }, [props.entries, props.excludeLangTag, addedTags]);

  const availableChoices = useMemo(() => {
    const used = new Set(visibleEntries.map(([t]) => t.toLowerCase()));
    if (props.excludeLangTag) used.add(props.excludeLangTag.toLowerCase());
    return EXTRA_LANGUAGE_CHOICES.filter((c) => !used.has(c.tag.toLowerCase()));
  }, [visibleEntries, props.excludeLangTag]);

  const pickedLang = availableChoices.find((c) => c.tag === newLang)?.tag ?? availableChoices[0]?.tag ?? "";
  const count = visibleEntries.filter(([, text]) => text.trim() !== "").length;

  return (
    <Popover open={open} onOpenChange={(_, d) => setOpen(d.open)} positioning="below-end">
      <PopoverTrigger disableButtonEnhancement>
        <Tooltip content={count > 0 ? `Other languages (${count})` : "Other languages"} relationship="label">
          <Button
            className={mergeClasses(s.trigger, count > 0 && s.active)}
            appearance="transparent"
            size="small"
            icon={<GlobeRegular fontSize={15} />}
            disabled={props.disabled}
            aria-label={`Other languages for ${props.label}`}
          />
        </Tooltip>
      </PopoverTrigger>
      <PopoverSurface className={s.surface}>
        <Text className={s.title}>{props.label} — Other Languages</Text>
        {visibleEntries.map(([tag, text]) => (
          <div key={tag} className={s.row}>
            <Text size={200} truncate wrap={false} title={tag}>
              {languageLabel(tag)}
            </Text>
            <Input
              size="small"
              value={text}
              onChange={(_, d) => props.onChange(tag, d.value, false)}
              onBlur={() => props.onChange(tag, text, true)}
            />
            <Button
              appearance="subtle"
              size="small"
              icon={<DeleteRegular fontSize={14} />}
              aria-label={`Clear ${languageLabel(tag)}`}
              onClick={() => {
                setAddedTags((prev) => prev.filter((x) => x !== tag));
                props.onChange(tag, "", true);
              }}
            />
          </div>
        ))}
        {availableChoices.length > 0 && (
          <div className={s.addRow}>
            <Dropdown
              size="small"
              value={languageLabel(pickedLang)}
              selectedOptions={pickedLang ? [pickedLang] : []}
              onOptionSelect={(_, d) => d.optionValue && setNewLang(d.optionValue)}
            >
              {availableChoices.map((c) => (
                <Option key={c.tag} value={c.tag} text={c.label}>
                  {c.label} ({c.tag})
                </Option>
              ))}
            </Dropdown>
            <Button
              size="small"
              appearance="subtle"
              icon={<AddRegular />}
              disabled={!pickedLang}
              onClick={() => pickedLang && setAddedTags((prev) => (prev.includes(pickedLang) ? prev : [...prev, pickedLang]))}
            >
              Add
            </Button>
          </div>
        )}
      </PopoverSurface>
    </Popover>
  );
}
