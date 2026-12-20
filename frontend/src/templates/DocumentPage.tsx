import { useEffect, useState, type ReactNode } from "react";
import { Button, Tooltip, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import { FullScreenMaximizeRegular, FullScreenMinimizeRegular, InfoRegular, TableSettingsRegular } from "@fluentui/react-icons";
import { ActionBar, type Action, type ActionGroup, type ActionMenu } from "./parts/ActionBar";
import { useFactBoxToggle } from "./parts/FactBox";
import { IconButton } from "./parts/PageChrome";
import { PageHeader, type SaveState } from "./parts/PageHeader";
import { usePageKind } from "../shell/pageKind";
import { Body, LoadState, PageSurface } from "./Layout";

const useStyles = makeStyles({
  lines: {
    marginTop: tokens.spacingVerticalXXL,
    paddingBottom: tokens.spacingVerticalS,
  },
  linesFocused: {
    marginTop: tokens.spacingVerticalM,
  },
  linesHead: {
    display: "flex",
    alignItems: "flex-start",
    justifyContent: "space-between",
    paddingLeft: tokens.spacingHorizontalL,
    paddingRight: tokens.spacingHorizontalM,
    columnGap: tokens.spacingHorizontalS,
  },
  linesBarWrap: { flex: "1 1 auto", minWidth: 0 },
  linesTools: { display: "flex", alignItems: "center", columnGap: tokens.spacingHorizontalXS, flexShrink: 0, minHeight: "40px" },
  totals: { marginTop: tokens.spacingVerticalL },
});

export function DocumentPage(props: {
  caption: string;
  title: string;
  save?: SaveState;
  groups?: ActionGroup[];
  menus?: ActionMenu[];
  headerIcons?: Action[];
  loading: boolean;
  error: string | null;
  header: ReactNode;
  linesTitle?: string;
  lineActions?: ActionGroup[];
  linesExtra?: ReactNode;
  moreColumns?: { more: boolean; toggle: () => void };
  lines: ReactNode;
  totals?: ReactNode;
  after?: ReactNode;
  factbox?: ReactNode;
}) {
  const s = useStyles();
  const [focusMode, setFocusMode] = useState(false);
  const hasFactBox = Boolean(props.factbox);
  const factboxToggle = useFactBoxToggle(hasFactBox);
  usePageKind("sheet");

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.ctrlKey && e.shiftKey && e.key === "F12") {
        e.preventDefault();
        setFocusMode((v) => !v);
      }
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, []);

  return (
    <PageSurface tone="card" header={<PageHeader caption={props.caption} title={props.title} save={props.save} icons={props.headerIcons} />}>
      <ActionBar
        groups={props.groups}
        menus={props.menus}
        end={
          hasFactBox && !focusMode ? (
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
        <LoadState loading={props.loading} error={props.error} />
      ) : (
        <Body factbox={!focusMode && factboxToggle.open ? props.factbox : undefined}>
          {!focusMode && props.header}
          <section
            className={mergeClasses(s.lines, focusMode && s.linesFocused)}
            aria-label={props.linesTitle ?? "Lines"}
          >
            <div className={s.linesHead}>
              <div className={s.linesBarWrap}>
                <ActionBar title={props.linesTitle ?? "Lines"} groups={props.lineActions} part />
              </div>
              <div className={s.linesTools}>
                {props.linesExtra}
                {props.moreColumns && (
                  <Button
                    size="small"
                    appearance="subtle"
                    icon={<TableSettingsRegular />}
                    aria-pressed={props.moreColumns.more}
                    onClick={props.moreColumns.toggle}
                  >
                    {props.moreColumns.more ? "Fewer Columns" : "More Columns"}
                  </Button>
                )}
                <Tooltip
                  content={focusMode ? "Exit focus mode (Ctrl+Shift+F12)" : "Focus mode (Ctrl+Shift+F12)"}
                  relationship="label"
                >
                  <Button
                    size="small"
                    appearance="subtle"
                    aria-label={focusMode ? "Exit focus mode" : "Focus mode"}
                    aria-pressed={focusMode}
                    icon={focusMode ? <FullScreenMinimizeRegular /> : <FullScreenMaximizeRegular />}
                    onClick={() => setFocusMode((v) => !v)}
                  />
                </Tooltip>
              </div>
            </div>
            {props.lines}
          </section>
          {props.totals && <div className={s.totals}>{props.totals}</div>}
          {!focusMode && props.after}
        </Body>
      )}
    </PageSurface>
  );
}
