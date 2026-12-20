import { Fragment, useEffect, useState, type ReactNode } from "react";
import { Button, Link, Text, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import { ChevronDownRegular, ChevronRightRegular } from "@fluentui/react-icons";
import type { RecordKey } from "../../api/files";
import { AttachmentsFactBox } from "./AttachmentsFactBox";

const useStyles = makeStyles({
  pane: {
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalL,
  },
  box: {
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalS,
  },
  head: {
    alignSelf: "flex-start",
    paddingLeft: 0,
    minWidth: 0,
    fontSize: tokens.fontSizeBase400,
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground1,
  },
  rows: {
    display: "grid",
    gridTemplateColumns: "auto 1fr",
    columnGap: tokens.spacingHorizontalL,
    rowGap: tokens.spacingVerticalXS,
    fontSize: tokens.fontSizeBase300,
  },
  rowLabel: { color: tokens.colorNeutralForeground2 },
  rowValue: { textAlign: "right" },
  tiles: { display: "flex", flexWrap: "wrap", gap: tokens.spacingHorizontalXS },
  tile: {
    display: "flex",
    flexDirection: "column",
    justifyContent: "space-between",
    width: "78px",
    height: "72px",
    padding: tokens.spacingHorizontalXS,
    boxSizing: "border-box",
    border: "none",
    borderRadius: tokens.borderRadiusSmall,
    backgroundColor: tokens.colorBrandBackground,
    color: tokens.colorNeutralForegroundOnBrand,
    textAlign: "left",
    cursor: "pointer",
    ":hover": { backgroundColor: tokens.colorBrandBackgroundHover },
  },
  tileOff: {
    cursor: "default",
    backgroundColor: tokens.colorNeutralBackgroundDisabled,
    color: tokens.colorNeutralForegroundDisabled,
    ":hover": { backgroundColor: tokens.colorNeutralBackgroundDisabled },
  },
  tileNumber: { alignSelf: "flex-end", fontSize: tokens.fontSizeBase500, lineHeight: tokens.lineHeightBase500 },
  tileCaption: { fontSize: tokens.fontSizeBase100, lineHeight: tokens.lineHeightBase100 },
  issues: {
    display: "grid",
    rowGap: tokens.spacingVerticalS,
    paddingTop: tokens.spacingVerticalS,
    paddingBottom: tokens.spacingVerticalS,
  },
  issueCount: { color: tokens.colorPaletteRedForeground1, fontWeight: tokens.fontWeightSemibold },
  tileGood: {
    backgroundColor: tokens.colorPaletteGreenBackground3,
    ":hover": { backgroundColor: tokens.colorPaletteGreenBorderActive },
  },
  tileBad: {
    backgroundColor: tokens.colorPaletteRedBackground3,
    ":hover": { backgroundColor: tokens.colorPaletteRedBorderActive },
  },
  tileStatic: { cursor: "default", ":hover": { backgroundColor: tokens.colorBrandBackground } },
  checkSection: { display: "flex", flexDirection: "column", rowGap: tokens.spacingVerticalXS },
  checkHead: { fontWeight: tokens.fontWeightSemibold },
  attention: { color: tokens.colorPaletteRedForeground1 },
  empty: {
    textAlign: "center",
    fontSize: tokens.fontSizeBase200,
    color: tokens.colorNeutralForeground2,
    paddingTop: tokens.spacingVerticalL,
    paddingBottom: tokens.spacingVerticalL,
  },
});

const FACTBOX_STORAGE_KEY = "ll.factbox.open";

export function useFactBoxToggle(available: boolean): { open: boolean; toggle: () => void } {
  const [open, setOpen] = useState<boolean>(() => {
    try {
      return localStorage.getItem(FACTBOX_STORAGE_KEY) !== "0";
    } catch {
      return true;
    }
  });

  const toggle = () => {
    setOpen((prev) => {
      const next = !prev;
      try {
        localStorage.setItem(FACTBOX_STORAGE_KEY, next ? "1" : "0");
      } catch {
      }
      return next;
    });
  };

  useEffect(() => {
    if (!available) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.altKey && e.key === "F2") {
        e.preventDefault();
        toggle();
      }
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [available]);

  return { open, toggle };
}

export function FactBoxPane(props: { book?: string; recordKey?: RecordKey | null; children: ReactNode }) {
  const s = useStyles();
  return (
    <aside className={s.pane}>
      {props.children}
      {props.book && props.recordKey && <AttachmentsFactBox book={props.book} recordKey={props.recordKey} />}
    </aside>
  );
}

export function FactBox(props: { title: string; children: ReactNode }) {
  const s = useStyles();
  const [open, setOpen] = useState(true);
  return (
    <section className={s.box}>
      <Button
        className={s.head}
        appearance="transparent"
        icon={open ? <ChevronDownRegular /> : <ChevronRightRegular />}
        iconPosition="after"
        onClick={() => setOpen(!open)}
      >
        {props.title}
      </Button>
      {open && props.children}
    </section>
  );
}

export function NothingToShow() {
  const s = useStyles();
  return <div className={s.empty}>(There is nothing to show in this view)</div>;
}

export function FactRows(props: { rows: [string, ReactNode][] }) {
  const s = useStyles();
  return (
    <div className={s.rows}>
      {props.rows.map(([k, v]) => (
        <Fragment key={k}>
          <Text className={s.rowLabel}>{k}</Text>
          <div className={s.rowValue}>{typeof v === "string" ? <Text>{v}</Text> : v}</div>
        </Fragment>
      ))}
    </div>
  );
}

export interface CueTile {
  label: string;
  count: number | null;
  onOpen?: () => void;
}

export function CueTiles(props: { tiles: CueTile[] }) {
  const s = useStyles();
  return (
    <div className={s.tiles}>
      {props.tiles.map((tile) => {
        const off = tile.count === null;
        return (
          <button
            key={tile.label}
            type="button"
            className={mergeClasses(s.tile, off && s.tileOff)}
            disabled={off}
            onClick={tile.onOpen}
          >
            <span className={s.tileNumber}>{off ? "" : tile.count}</span>
            <span className={s.tileCaption}>{tile.label}</span>
          </button>
        );
      })}
    </div>
  );
}

export interface DocumentIssue {
  text: string;
  onOpen?: () => void;
}

export function DocumentCheckFactBox(props: { issues: DocumentIssue[] }) {
  const s = useStyles();
  const total = props.issues.length;
  return (
    <FactBox title="Document Check">
      <div className={s.issues}>
        <div className={s.tiles}>
          <div
            className={mergeClasses(s.tile, s.tileStatic, total === 0 ? s.tileGood : s.tileBad)}
            role="group"
            aria-label={`Issues Total ${total}`}
          >
            <span className={s.tileNumber}>{total}</span>
            <span className={s.tileCaption}>Issues Total</span>
          </div>
        </div>
        <div className={s.checkSection}>
          {total === 0 ? (
            <Text>No issues found.</Text>
          ) : (
            props.issues.map((i, n) =>
              i.onOpen ? (
                <Link key={n} onClick={i.onOpen}>
                  {i.text}
                </Link>
              ) : (
                <Text key={n} className={s.attention}>
                  {i.text}
                </Text>
              ),
            )
          )}
        </div>
      </div>
    </FactBox>
  );
}

export interface JournalIssue {
  text: string;
  line?: number;
  onOpen?: () => void;
}

export function JournalCheckFactBox(props: {
  linesChecked: number;
  issues: JournalIssue[];
  currentLine: number | null;
  onRefresh?: () => void;
}) {
  const s = useStyles();
  const [showAll, setShowAll] = useState(false);
  const total = props.issues.length;
  const withIssues = new Set(props.issues.flatMap((i) => (i.line === undefined ? [] : [i.line]))).size;
  const lineIssues = props.issues.filter((i) => i.line !== undefined && i.line === props.currentLine);
  const general = props.issues.filter((i) => i.line === undefined);
  const lineText =
    lineIssues.length === 0
      ? ["No issues found."]
      : lineIssues.length > 2
        ? [lineIssues[0].text, `(+${lineIssues.length - 1} other issues)`]
        : lineIssues.map((i) => i.text);
  return (
    <FactBox title="Journal Check">
      <div className={s.issues}>
        <div className={s.tiles}>
          <div className={mergeClasses(s.tile, s.tileStatic)} role="group" aria-label={`Lines checked ${props.linesChecked}`}>
            <span className={s.tileNumber}>{props.linesChecked}</span>
            <span className={s.tileCaption}>Lines checked</span>
          </div>
          <div className={mergeClasses(s.tile, s.tileStatic)} role="group" aria-label={`Lines with issues ${withIssues}`}>
            <span className={s.tileNumber}>{withIssues}</span>
            <span className={s.tileCaption}>Lines with issues</span>
          </div>
          <button
            type="button"
            className={mergeClasses(s.tile, total === 0 ? s.tileGood : s.tileBad)}
            aria-label={`Issues Total ${total}`}
            aria-expanded={showAll}
            onClick={() => setShowAll(!showAll)}
          >
            <span className={s.tileNumber}>{total}</span>
            <span className={s.tileCaption}>Issues Total</span>
          </button>
        </div>
        {props.onRefresh && (
          <Link className={s.checkHead} onClick={props.onRefresh}>
            Refresh
          </Link>
        )}
        <div className={s.checkSection}>
          <Text className={s.checkHead}>Current line</Text>
          {lineText.map((t, n) => (
            <Text key={n} className={lineIssues.length > 0 ? s.attention : undefined}>
              {t}
            </Text>
          ))}
        </div>
        {general.length > 0 && (
          <div className={s.checkSection}>
            <Text className={s.checkHead}>Whole journal</Text>
            {general.map((i, n) =>
              i.onOpen ? (
                <Link key={n} onClick={i.onOpen}>
                  {i.text}
                </Link>
              ) : (
                <Text key={n} className={s.attention}>
                  {i.text}
                </Text>
              ),
            )}
          </div>
        )}
        {showAll && total > 0 && (
          <div className={s.checkSection}>
            <Text className={s.checkHead}>All issues</Text>
            {props.issues.map((i, n) =>
              i.onOpen ? (
                <Link key={n} onClick={i.onOpen}>
                  {i.text}
                </Link>
              ) : (
                <Text key={n}>{i.text}</Text>
              ),
            )}
          </div>
        )}
      </div>
    </FactBox>
  );
}
