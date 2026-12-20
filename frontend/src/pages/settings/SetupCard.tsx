import { useRef, useState, type ReactNode } from "react";
import { MessageBar, MessageBarBody } from "@fluentui/react-components";
import { label } from "../../lib/format";
import type { Loaded } from "../../lib/useLoad";
import { CardPage } from "../../templates/CardPage";
import { FastTab } from "../../templates/parts/FastTab";
import { ChoiceField, FieldGrid, SwitchField } from "../../templates/parts/Field";
import type { SaveState } from "../../templates/parts/PageHeader";
import type { ActionGroup } from "../../templates/parts/ActionBar";

export interface CardField<T> {
  key: keyof T & string;
  label: string;
  choices?: readonly string[];
  texts?: Record<string, string>;
}

export function SetupCard<T extends object>(props: {
  caption: string;
  loaded: Loaded<T>;
  save: (next: T) => Promise<T>;
  tabs: { title: string; left: CardField<T>[]; right: CardField<T>[] }[];
  groups?: ActionGroup[];
  extra?: ReactNode;
}) {
  const [rec, setRec] = useState<T | null>(null);
  const [save, setSave] = useState<SaveState>("saved");
  const [error, setError] = useState<string | null>(null);
  const queue = useRef<Promise<void>>(Promise.resolve());
  const shown = rec ?? props.loaded.data;

  const update = (next: T) => {
    setRec(next);
    setSave("saving");
    queue.current = queue.current.then(async () => {
      try {
        setRec(await props.save(next));
        setSave("saved");
        setError(null);
      } catch (e) {
        setSave("error");
        setError(e instanceof Error ? e.message : String(e));
      }
    });
  };

  const field = (f: CardField<T>, r: T) => {
    const v = r[f.key] as unknown;
    if (f.choices)
      return (
        <ChoiceField
          key={f.key}
          label={f.label}
          value={String(v)}
          choices={f.choices.map((c) => ({ value: c, text: f.texts?.[c] ?? label(c) }))}
          onChange={(x) => update({ ...r, [f.key]: x })}
        />
      );
    return (
      <SwitchField key={f.key} label={f.label} checked={v === true} onChange={(x) => update({ ...r, [f.key]: x })} />
    );
  };

  return (
    <CardPage
      caption={props.caption}
      title={props.caption}
      save={save}
      groups={props.groups}
      loading={props.loaded.loading && !props.loaded.data}
      error={props.loaded.error}
    >
      {error && (
        <MessageBar intent="error">
          <MessageBarBody>{error}</MessageBarBody>
        </MessageBar>
      )}
      {shown &&
        props.tabs.map((t) => (
          <FastTab key={t.title} title={t.title}>
            <FieldGrid
              left={<>{t.left.map((f) => field(f, shown))}</>}
              right={<>{t.right.map((f) => field(f, shown))}</>}
            />
          </FastTab>
        ))}
      {shown && props.extra}
    </CardPage>
  );
}
