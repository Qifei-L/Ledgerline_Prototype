import type { ReactNode } from "react";
import { InfoRegular } from "@fluentui/react-icons";
import { ActionBar, type Action, type ActionGroup } from "./parts/ActionBar";
import { useFactBoxToggle } from "./parts/FactBox";
import { IconButton } from "./parts/PageChrome";
import { PageHeader, type SaveState } from "./parts/PageHeader";
import { usePageKind } from "../shell/pageKind";
import { Body, LoadState, PageSurface } from "./Layout";

export function CardPage(props: {
  caption: string;
  title: string;
  save?: SaveState;
  icons?: Action[];
  groups?: ActionGroup[];
  loading: boolean;
  error: string | null;
  onRetry?: () => void;
  factbox?: ReactNode;
  children: ReactNode;
}) {
  usePageKind("sheet");
  const hasFactBox = Boolean(props.factbox);
  const factboxToggle = useFactBoxToggle(hasFactBox);
  return (
    <PageSurface
      tone="card"
      header={<PageHeader caption={props.caption} title={props.title} save={props.save} icons={props.icons} />}
    >
      <ActionBar
        groups={props.groups}
        end={
          hasFactBox ? (
            <IconButton
              label={factboxToggle.open ? "Hide FactBox pane (Alt+F2)" : "Show FactBox pane (Alt+F2)"}
              icon={<InfoRegular />}
              active={factboxToggle.open}
              onClick={factboxToggle.toggle}
            />
          ) : undefined
        }
      />
      {props.loading || props.error ? (
        <LoadState loading={props.loading} error={props.error} onRetry={props.onRetry} />
      ) : (
        <Body factbox={factboxToggle.open ? props.factbox : undefined}>{props.children}</Body>
      )}
    </PageSurface>
  );
}
