import { useLocation, useNavigate } from "react-router-dom";
import { Button, Spinner, Text, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import {
  ArrowLeftRegular,
  ArrowMaximizeRegular,
  ArrowMinimizeRegular,
  BookmarkFilled,
  BookmarkRegular,
  CheckmarkRegular,
  ErrorCircleRegular,
  WindowNewRegular,
} from "@fluentui/react-icons";
import { useSession } from "../../session";
import { useAiScreen } from "../../shell/aiContext";
import type { Action } from "./ActionBar";
import { IconButton, ShareMenu, toggleFullScreen, useFullScreen } from "./PageChrome";

export type SaveState = "saved" | "saving" | "error";

const useStyles = makeStyles({
  row: { display: "flex", alignItems: "center", columnGap: tokens.spacingHorizontalL, minHeight: "62px" },
  back: {
    minWidth: "34px",
    width: "34px",
    height: "34px",
    borderRadius: tokens.borderRadiusCircular,
    backgroundColor: tokens.colorBrandBackground2,
    color: tokens.colorNeutralForeground1,
  },
  caption: { fontSize: tokens.fontSizeBase300, color: tokens.colorNeutralForeground3 },
  listCaption: { fontSize: tokens.fontSizeBase400 },
  spacer: { flexGrow: 1 },
  page: { display: "flex", paddingLeft: tokens.spacingHorizontalXL },
  status: {
    display: "flex",
    alignItems: "center",
    columnGap: tokens.spacingHorizontalXS,
    paddingLeft: tokens.spacingHorizontalXL,
    fontSize: tokens.fontSizeBase200,
    color: tokens.colorNeutralForeground3,
  },
  error: { color: tokens.colorPaletteRedForeground1 },
  title: {
    display: "block",
    marginTop: `calc(-1 * ${tokens.spacingVerticalL})`,
    paddingLeft: "50px",
    paddingBottom: tokens.spacingVerticalL,
    fontSize: tokens.fontSizeHero700,
    lineHeight: tokens.lineHeightHero700,
    fontWeight: tokens.fontWeightRegular,
  },
});

export function PageHeader(props: { caption: string; title?: string; save?: SaveState; icons?: Action[] }) {
  const s = useStyles();
  const navigate = useNavigate();
  const { pathname } = useLocation();
  const { activeBook, bookPreferences, patchBookPreferences } = useSession();
  const full = useFullScreen();
  const list = props.title === undefined;
  useAiScreen(props.caption, props.title?.trim() || null, pathname);

  const bookRelPath = activeBook
    ? pathname.replace(new RegExp(`^/b/${encodeURIComponent(activeBook)}/?`), "")
    : null;
  const bookmarks = bookPreferences?.bookmarks ?? [];
  const isBookmarked = Boolean(bookRelPath && bookmarks.some((b) => b.path === bookRelPath));

  const toggleBookmark = () => {
    if (!activeBook || !bookRelPath) return;
    const next = isBookmarked
      ? bookmarks.filter((b) => b.path !== bookRelPath)
      : [...bookmarks, { page_key: bookRelPath, label: props.caption, path: bookRelPath }];
    void patchBookPreferences(activeBook, { bookmarks: next }).catch(() => undefined);
  };

  return (
    <div>
      <div className={s.row}>
        <Button
          className={s.back}
          appearance="subtle"
          icon={<ArrowLeftRegular />}
          aria-label="Back"
          onClick={() => navigate(-1)}
        />
        <Text className={mergeClasses(s.caption, props.title === undefined && s.listCaption)}>{props.caption}</Text>
        <span className={s.spacer} />
        {!list && <ShareMenu />}
        {props.icons?.map((a) => (
          <IconButton
            key={a.label}
            label={a.label}
            icon={a.icon ?? <span />}
            disabled={a.disabled}
            onClick={a.onClick}
          />
        ))}
        {props.save === "saved" && !/\/new\/?$/.test(window.location.pathname) && (
          <span className={s.status}>
            <CheckmarkRegular /> Saved
          </span>
        )}
        {props.save === "saving" && (
          <span className={s.status}>
            <Spinner size="extra-tiny" /> Saving
          </span>
        )}
        {props.save === "error" && (
          <span className={mergeClasses(s.status, s.error)}>
            <ErrorCircleRegular /> Not saved
          </span>
        )}
        <span className={s.page}>
          {list && (
            <IconButton
              label={isBookmarked ? "Remove bookmark" : "Add bookmark"}
              icon={isBookmarked ? <BookmarkFilled /> : <BookmarkRegular />}
              disabled={!activeBook || !bookRelPath}
              active={isBookmarked}
              onClick={toggleBookmark}
            />
          )}
          <IconButton
            label="Open in new window"
            icon={<WindowNewRegular />}
            onClick={() => window.open(window.location.href, "_blank")}
          />
          <IconButton
            label={full ? "Exit full screen" : "Full screen"}
            icon={full ? <ArrowMinimizeRegular /> : <ArrowMaximizeRegular />}
            onClick={toggleFullScreen}
          />
        </span>
      </div>
      {props.title !== undefined && <Text className={s.title}>{props.title}</Text>}
    </div>
  );
}
