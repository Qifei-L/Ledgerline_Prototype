import { type ReactNode } from "react";
import {
  Spinner,
  makeStyles,
  mergeClasses,
  tokens,
} from "@fluentui/react-components";
import { ErrorBanner } from "./parts/UiStates";
import { GUTTER, NARROW, useInOverlay } from "../shell/cardOverlay";

export const CONTENT_INDENT = "66px";

const useStyles = makeStyles({
  sheet: {
    height: "100%",
    boxSizing: "border-box",
    display: "flex",
    flexDirection: "column",
    marginLeft: tokens.spacingHorizontalXXXL,
    marginRight: tokens.spacingHorizontalXXXL,
    backgroundColor: tokens.colorNeutralBackground1,
    "@media (max-width: 1180px)": {
      marginLeft: tokens.spacingHorizontalM,
      marginRight: tokens.spacingHorizontalM,
    },
  },
  backdrop: {
    height: "100%",
    boxSizing: "border-box",
    paddingLeft: GUTTER,
    paddingRight: GUTTER,
    backgroundColor: tokens.colorBackgroundOverlay,
    [NARROW]: { paddingLeft: 0, paddingRight: 0 },
  },
  raised: { marginLeft: 0, marginRight: 0, boxShadow: tokens.shadow8, "@media (max-width: 1180px)": { marginLeft: 0, marginRight: 0 } },
  floating: { marginLeft: 0, marginRight: 0, "@media (max-width: 1180px)": { marginLeft: 0, marginRight: 0 } },
  head: {
    paddingLeft: tokens.spacingHorizontalL,
    paddingRight: tokens.spacingHorizontalXXXL,
    "@media (max-width: 1180px)": {
      paddingLeft: tokens.spacingHorizontalM,
      paddingRight: tokens.spacingHorizontalL,
    },
  },
  body: {
    flexGrow: 1,
    minHeight: 0,
    display: "flex",
    flexDirection: "column",
    overflowY: "auto",
    paddingLeft: CONTENT_INDENT,
    paddingRight: tokens.spacingHorizontalXXXL,
    paddingBottom: tokens.spacingVerticalXXXL,
    "@media (max-width: 1180px)": {
      paddingLeft: tokens.spacingHorizontalL,
      paddingRight: tokens.spacingHorizontalL,
    },
  },
  grey: { backgroundColor: tokens.colorNeutralBackground3 },
  columns: {
    flexGrow: 1,
    minHeight: 0,
    display: "grid",
    gridTemplateColumns: "minmax(0, 1fr) 300px",
    columnGap: tokens.spacingHorizontalXXL,
    "@media (max-width: 1180px)": {
      flexGrow: 0,
      flexShrink: 0,
      gridTemplateColumns: "minmax(0, 1fr)",
      rowGap: tokens.spacingVerticalXL,
    },
  },
  main: {
    minHeight: 0,
    overflowY: "auto",
    paddingRight: tokens.spacingHorizontalS,
    "@media (max-width: 1180px)": { overflowY: "visible", paddingRight: 0, minHeight: "auto" },
  },
  side: {
    minHeight: 0,
    overflowY: "auto",
    scrollbarGutter: "stable",
    paddingRight: tokens.spacingHorizontalM,
    "@media (max-width: 1180px)": { overflowY: "visible", minHeight: "auto", paddingRight: 0 },
  },
  status: { paddingTop: tokens.spacingVerticalXL },
  loadingCenter: {
    display: "flex",
    justifyContent: "center",
    paddingTop: tokens.spacingVerticalXXXL,
    paddingBottom: tokens.spacingVerticalXXXL,
  },
});

export function PageSurface(props: { header?: ReactNode; tone: "list" | "card"; children: ReactNode }) {
  const s = useStyles();
  const floating = useInOverlay();
  const raised = props.tone === "list" && !floating;
  const sheet = (
    <div className={mergeClasses(s.sheet, floating && s.floating, raised && s.raised)}>
      {props.header && <div className={s.head}>{props.header}</div>}
      <div className={mergeClasses(s.body, props.tone === "list" && s.grey)}>{props.children}</div>
    </div>
  );
  return raised ? <div className={s.backdrop}>{sheet}</div> : sheet;
}

export function Body(props: { factbox?: ReactNode; children: ReactNode }) {
  const s = useStyles();
  if (!props.factbox) return <div>{props.children}</div>;
  return (
    <div className={s.columns}>
      <div className={s.main}>{props.children}</div>
      <div className={s.side}>{props.factbox}</div>
    </div>
  );
}

export function LoadState(props: { loading: boolean; error: string | null; onRetry?: () => void }) {
  const s = useStyles();
  if (props.error) {
    return (
      <div className={s.status}>
        <ErrorBanner message={props.error} onRetry={props.onRetry ?? (() => window.location.reload())} />
      </div>
    );
  }
  if (props.loading) {
    return (
      <div className={s.loadingCenter}>
        <Spinner size="medium" />
      </div>
    );
  }
  return null;
}
