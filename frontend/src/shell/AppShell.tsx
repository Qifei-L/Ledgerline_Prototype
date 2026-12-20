import { useEffect, useLayoutEffect, useMemo, useRef, useState, type ReactNode } from "react";
import { Outlet, useLocation, useMatch, useNavigate } from "react-router-dom";
import {
  Avatar,
  Badge,
  Button,
  Divider,
  Input,
  Link,
  Menu,
  MenuDivider,
  MenuItem,
  MenuList,
  MenuPopover,
  MenuTrigger,
  MessageBar,
  MessageBarBody,
  Popover,
  PopoverSurface,
  PopoverTrigger,
  Text,
  Tooltip,
  makeStyles,
  mergeClasses,
  tokens,
} from "@fluentui/react-components";
import {
  AlertRegular,
  CalendarLtrRegular,
  ChevronDownRegular,
  ChevronUpRegular,
  FolderRegular,
  GridDotsRegular,
  NavigationRegular,
  PersonRegular,
  SearchRegular,
  SettingsRegular,
  SignOutRegular,
} from "@fluentui/react-icons";
import { authApi } from "../api/auth";
import { booksApi, settingsApi } from "../api/books";
import { notificationsApi, type InAppNotification } from "../api/notifications";
import { searchApi, type SearchHit } from "../api/search";
import { AiPanel } from "../pages/home/AiPanel";
import { useSession } from "../session";
import { ErrorBoundary } from "../templates/parts/UiStates";
import { useLoad } from "../lib/useLoad";
import { applyBookTimeZone, rememberBookTimeZone } from "../lib/period";
import { applyBookCurrencyScales, rememberCurrencyScales } from "../lib/format";
import { glApi } from "../api/gl";
import { setupApi } from "../api/setup";
import { useFullScreen } from "../templates/parts/PageChrome";
import { ExplorerOverlay } from "./ExplorerOverlay";
import { GEAR_MENU, MENU, pageHits, visibleMenus, type MenuLink } from "./menu";
import { MySettingsDialog } from "./MySettingsDialog";
import { PageKindProvider, type PageKind } from "./pageKind";
import { AiShellProvider, type AiScreen } from "./aiContext";

const AI_OPEN_KEY = "ledgerline.aiPanelOpen";

const useStyles = makeStyles({
  root: { height: "100%", display: "flex", flexDirection: "column", backgroundColor: tokens.colorNeutralBackground5 },
  topBar: {
    height: "48px",
    flexShrink: 0,
    display: "flex",
    alignItems: "center",
    paddingRight: tokens.spacingHorizontalS,
    backgroundColor: tokens.colorNeutralBackgroundInverted,
    color: tokens.colorNeutralForegroundInverted,
  },
  topButton: {
    position: "relative",
    minWidth: "44px",
    height: "48px",
    borderRadius: 0,
    color: tokens.colorNeutralForegroundInverted,
    ":hover": {
      color: tokens.colorNeutralForegroundInverted,
      backgroundColor: tokens.colorNeutralBackgroundInvertedHover,
    },
    ":hover:active": {
      color: tokens.colorNeutralForegroundInverted,
      backgroundColor: tokens.colorNeutralBackgroundInvertedPressed,
    },
  },
  appName: {
    fontSize: tokens.fontSizeBase400,
    fontWeight: tokens.fontWeightSemibold,
    paddingLeft: tokens.spacingHorizontalM,
    flexShrink: 0,
    "@media (max-width: 599px)": { display: "none" },
  },
  spacer: { flexGrow: 1 },
  bookButton: { color: tokens.colorNeutralForegroundInverted, fontSize: tokens.fontSizeBase400, minWidth: "96px", flexShrink: 1 },
  bookName: { overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap" },
  searchWrap: {
    position: "relative",
    width: "clamp(200px, 24vw, 380px)",
    flexShrink: 0,
    "@media (max-width: 599px)": { width: "40px" },
  },
  search: {
    width: "100%",
    backgroundColor: tokens.colorNeutralBackgroundInvertedHover,
    border: `${tokens.strokeWidthThin} solid transparent`,
    color: tokens.colorNeutralForegroundInverted,
    "& input": { color: tokens.colorNeutralForegroundInverted },
    "& input::placeholder": { color: tokens.colorNeutralStroke1 },
    "& svg": { color: tokens.colorNeutralForegroundInverted },
  },
  results: {
    position: "absolute",
    zIndex: 1200,
    top: "38px",
    left: 0,
    right: 0,
    "@media (max-width: 599px)": { position: "fixed", top: "48px", left: tokens.spacingHorizontalS, right: tokens.spacingHorizontalS },
    display: "flex",
    flexDirection: "column",
    maxHeight: "420px",
    overflowY: "auto",
    padding: tokens.spacingVerticalXS,
    backgroundColor: tokens.colorNeutralBackground1,
    color: tokens.colorNeutralForeground1,
    boxShadow: tokens.shadow16,
  },
  resultGroup: {
    fontSize: tokens.fontSizeBase100,
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground3,
    textTransform: "uppercase",
    paddingLeft: tokens.spacingHorizontalS,
    paddingTop: tokens.spacingVerticalXS,
    paddingBottom: tokens.spacingVerticalXXS,
  },
  hit: { justifyContent: "flex-start", fontWeight: tokens.fontWeightRegular, textAlign: "left" },
  hitSub: { fontSize: tokens.fontSizeBase100, color: tokens.colorNeutralForeground3, marginLeft: tokens.spacingHorizontalXS },
  bellBadge: {
    position: "absolute",
    top: "6px",
    right: "6px",
  },
  notifSurface: { width: "340px", maxHeight: "400px", overflowY: "auto", display: "flex", flexDirection: "column", rowGap: tokens.spacingVerticalS },
  notifHead: { display: "flex", alignItems: "center", justifyContent: "space-between" },
  notifItem: {
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalXXS,
    padding: tokens.spacingVerticalXS,
    borderBottom: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
    cursor: "pointer",
    ":hover": { backgroundColor: tokens.colorNeutralBackground2 },
  },
  notifUnread: { backgroundColor: tokens.colorBrandBackground2 },
  navBar: {
    position: "relative",
    zIndex: 10,
    flexShrink: 0,
    backgroundColor: tokens.colorNeutralBackground1,
    paddingLeft: tokens.spacingHorizontalXXL,
    paddingRight: tokens.spacingHorizontalXXL,
    borderBottom: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
  },
  navRow: {
    display: "flex",
    alignItems: "center",
    columnGap: tokens.spacingHorizontalXS,
    minHeight: "44px",
    marginLeft: `calc(-1 * ${tokens.spacingHorizontalM})`,
  },
  companyHomeBtn: {
    fontSize: tokens.fontSizeBase300,
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground1,
    paddingLeft: 0,
    paddingRight: tokens.spacingHorizontalS,
    minWidth: 0,
    maxWidth: "220px",
    overflow: "hidden",
    textOverflow: "ellipsis",
    whiteSpace: "nowrap",
  },
  menuButton: {
    fontSize: tokens.fontSizeBase300,
    fontWeight: tokens.fontWeightRegular,
    color: tokens.colorNeutralForeground2,
  },
  menuOpen: { color: tokens.colorBrandForeground1, fontWeight: tokens.fontWeightSemibold },
  navDivider: {
    flexGrow: 0,
    height: "20px",
    marginLeft: tokens.spacingHorizontalS,
    marginRight: tokens.spacingHorizontalS,
  },
  navEnd: {
    marginLeft: "auto",
    display: "flex",
    alignItems: "center",
    columnGap: tokens.spacingHorizontalXS,
  },
  panel: {
    position: "absolute",
    zIndex: 50,
    top: "42px",
    display: "flex",
    flexWrap: "nowrap",
    columnGap: tokens.spacingHorizontalXXL,
    maxWidth: `calc(100% - 2 * ${tokens.spacingHorizontalXXL})`,
    overflowX: "auto",
    paddingLeft: tokens.spacingHorizontalXL,
    paddingRight: tokens.spacingHorizontalXL,
    paddingTop: tokens.spacingVerticalL,
    paddingBottom: tokens.spacingVerticalL,
    backgroundColor: tokens.colorNeutralBackground1,
    border: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
    borderRadius: tokens.borderRadiusLarge,
    boxShadow: tokens.shadow28,
  },
  panelCol: {
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalXS,
    width: "200px",
    flexShrink: 0,
  },
  panelColTitle: {
    fontSize: tokens.fontSizeBase200,
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground3,
    marginBottom: tokens.spacingVerticalXXS,
  },
  quickRow: {
    display: "flex",
    alignItems: "center",
    flexWrap: "wrap",
    columnGap: tokens.spacingHorizontalL,
    rowGap: tokens.spacingVerticalXXS,
    minHeight: "36px",
    borderTop: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
  },
  inlineQuick: {
    display: "flex",
    alignItems: "center",
    flexWrap: "nowrap",
    overflowX: "auto",
    columnGap: tokens.spacingHorizontalL,
    minHeight: "44px",
  },
  quickLink: {
    display: "inline-flex",
    alignItems: "center",
    height: "36px",
    fontSize: tokens.fontSizeBase300,
    fontWeight: tokens.fontWeightRegular,
    color: tokens.colorNeutralForeground1,
    textDecorationLine: "none",
    whiteSpace: "nowrap",
    borderBottom: `2px solid transparent`,
    ":hover": {
      color: tokens.colorBrandForeground1,
      textDecorationLine: "none",
    },
  },
  quickLinkTall: {
    height: "44px",
  },
  quickLinkActive: {
    color: tokens.colorBrandForeground1,
    fontWeight: tokens.fontWeightSemibold,
    borderBottomColor: tokens.colorBrandStroke1,
  },
  workDateBtn: {
    fontSize: tokens.fontSizeBase200,
    color: tokens.colorBrandForeground1,
    paddingTop: 0,
    paddingBottom: 0,
    minHeight: "24px",
  },
  link: { fontSize: tokens.fontSizeBase300 },
  body: { position: "relative", flexGrow: 1, minHeight: 0, display: "flex" },
  main: { flexGrow: 1, minWidth: 0, overflow: "auto", backgroundColor: tokens.colorNeutralBackground1 },
  home: { backgroundColor: tokens.colorNeutralBackground1 },
});

export function AppShell(props: { overlay?: ReactNode }) {
  const s = useStyles();
  const navigate = useNavigate();
  const { pathname } = useLocation();
  const { user, signOut, bookPreferences, setActiveBook } = useSession();
  const inBook = useMatch("/b/:book/*");
  const bookCode = inBook?.params.book ?? null;
  const onHome = useMatch({ path: "/b/:book", end: true }) !== null;
  const fullScreen = useFullScreen();

  applyBookTimeZone(bookCode);
  applyBookCurrencyScales(bookCode);

  useEffect(() => {
    setActiveBook(bookCode);
  }, [bookCode, setActiveBook]);

  useEffect(() => {
    if (!bookCode) return;
    authApi.markBookOpened(bookCode).catch(() => undefined);
  }, [bookCode]);

  useEffect(() => {
    if (!bookCode) return;
    setupApi
      .company(bookCode)
      .then((c) => rememberBookTimeZone(bookCode, c.time_zone))
      .catch(() => undefined);
    glApi
      .currencies(bookCode)
      .then((c) =>
        rememberCurrencyScales(bookCode, [{ code: c.base_currency, scale: c.base_scale }, ...c.currencies.map((x) => ({ code: x.code, scale: x.scale }))]),
      )
      .catch(() => undefined);
  }, [bookCode]);

  const books = useLoad(() => booksApi.list(), [bookCode]);
  const bookName = books.data?.find((b) => b.code === bookCode)?.name ?? bookCode ?? "";
  const switchBooks = (books.data ?? []).filter((b) => b.archived === false);
  const modules = useLoad(() => (bookCode ? settingsApi.modules(bookCode) : Promise.resolve(null)), [bookCode]);
  const enabled = useMemo(
    () => new Set((modules.data?.modules ?? []).filter((m) => m.enabled).map((m) => m.key)),
    [modules.data],
  );
  const hiddenKeys = useMemo(
    () => new Set(bookPreferences?.hidden_menu_keys ?? []),
    [bookPreferences?.hidden_menu_keys],
  );
  const menus = useMemo(
    () => (modules.data ? visibleMenus(MENU, enabled, hiddenKeys) : []),
    [modules.data, enabled, hiddenKeys],
  );
  const quickLinks: MenuLink[] = useMemo(() => {
    const bms = bookPreferences?.bookmarks ?? [];
    return bms.map((b) => ({ key: b.page_key, label: b.label, to: b.path }));
  }, [bookPreferences?.bookmarks]);

  const [openMenu, setOpenMenu] = useState<string | null>(null);
  const [query, setQuery] = useState("");
  const [recordHits, setRecordHits] = useState<SearchHit[]>([]);
  const [searchFocused, setSearchFocused] = useState(false);
  const [explorer, setExplorer] = useState<{ open: boolean; tab: "all" | "reports" }>({ open: false, tab: "all" });
  const [mySettingsOpen, setMySettingsOpen] = useState(false);
  const [notifications, setNotifications] = useState<InAppNotification[]>([]);
  const [aiOpen, setAiOpenState] = useState(() => localStorage.getItem(AI_OPEN_KEY) === "true");
  const setAiOpen = (next: boolean | ((open: boolean) => boolean)) =>
    setAiOpenState((cur) => {
      const v = typeof next === "function" ? next(cur) : next;
      localStorage.setItem(AI_OPEN_KEY, String(v));
      return v;
    });
  const [aiScreen, setAiScreen] = useState<AiScreen | null>(null);
  const [aiPrompt, setAiPrompt] = useState<{ text: string } | null>(null);
  const askAi = useMemo(
    () => (prompt?: string) => {
      setAiOpen(true);
      setAiPrompt({ text: prompt ?? "" });
    },
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [],
  );

  const [path, setPath] = useState(pathname);
  const [, setKind] = useState<PageKind>(onHome ? "list" : "sheet");
  if (path !== pathname) {
    setPath(pathname);
    setKind(onHome ? "list" : "sheet");
  }

  const searchInputRef = useRef<HTMLInputElement>(null);
  const searchWrapRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!bookCode) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.ctrlKey && e.altKey && (e.key === "q" || e.key === "Q")) {
        e.preventDefault();
        navigate(`/b/${encodeURIComponent(bookCode)}/gl/find-entries`);
      } else if (e.altKey && (e.key === "q" || e.key === "Q")) {
        e.preventDefault();
        searchInputRef.current?.focus();
        searchInputRef.current?.select();
      } else if (e.shiftKey && e.key === "F12") {
        e.preventDefault();
        setExplorer((prev) => ({ open: !prev.open, tab: "all" }));
      } else if (e.key === "Escape") {
        setExplorer((prev) => (prev.open ? { ...prev, open: false } : prev));
        setSearchFocused(false);
      }
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [bookCode, navigate]);

  useEffect(() => {
    const q = query.trim();
    if (!bookCode || q.length < 2) {
      setRecordHits([]);
      return;
    }
    const timer = window.setTimeout(() => {
      searchApi
        .search(bookCode, q, 10)
        .then((res) => setRecordHits(res.hits ?? []))
        .catch(() => setRecordHits([]));
    }, 220);
    return () => window.clearTimeout(timer);
  }, [bookCode, query]);

  useEffect(() => {
    if (!bookCode) {
      setNotifications([]);
      return;
    }
    notificationsApi
      .list(bookCode, false, 30)
      .then(setNotifications)
      .catch(() => setNotifications([]));
  }, [bookCode, pathname]);

  useEffect(() => {
    if (!searchFocused) return;
    const onDown = (e: MouseEvent) => {
      if (!searchWrapRef.current?.contains(e.target as Node)) setSearchFocused(false);
    };
    document.addEventListener("mousedown", onDown);
    return () => document.removeEventListener("mousedown", onDown);
  }, [searchFocused]);

  const follow = (link: MenuLink) => {
    setOpenMenu(null);
    setExplorer((prev) => ({ ...prev, open: false }));
    setQuery("");
    setSearchFocused(false);
    if (!bookCode || !link.to) return;
    navigate(`/b/${encodeURIComponent(bookCode)}/${link.to}`);
  };

  const followRouteHint = (hint: string | null) => {
    if (!bookCode || !hint) return;
    setQuery("");
    setSearchFocused(false);
    const clean = hint.replace(/^\/+/, "");
    if (clean.startsWith("b/")) navigate(`/${clean}`);
    else navigate(`/b/${encodeURIComponent(bookCode)}/${clean}`);
  };

  const open = menus.find((m) => m.label === openMenu);
  const hits = pageHits(menus, query, GEAR_MENU);
  const showResults = searchFocused && query.trim() !== "" && (hits.length > 0 || recordHits.length > 0);
  const unreadCount = notifications.filter((n) => !n.read_at).length;

  const navRef = useRef<HTMLElement>(null);
  const menuButtons = useRef(new Map<string, HTMLElement>());
  const panelRef = useRef<HTMLDivElement>(null);
  const [panelLeft, setPanelLeft] = useState(0);
  useLayoutEffect(() => {
    if (openMenu === null) return;
    const nav = navRef.current;
    const btn = menuButtons.current.get(openMenu);
    const panel = panelRef.current;
    if (!nav || !btn || !panel) return;
    const margin = 16;
    const navBox = nav.getBoundingClientRect();
    const want = btn.getBoundingClientRect().left - navBox.left;
    const room = navBox.width - margin - panel.offsetWidth;
    setPanelLeft(Math.max(margin, Math.min(want, room)));
  }, [openMenu]);
  useEffect(() => {
    if (openMenu === null) return;
    const onDown = (e: MouseEvent) => {
      if (!navRef.current?.contains(e.target as Node)) setOpenMenu(null);
    };
    const onKey = (e: KeyboardEvent) => {
      if (e.key === "Escape") setOpenMenu(null);
    };
    document.addEventListener("mousedown", onDown);
    document.addEventListener("keydown", onKey);
    return () => {
      document.removeEventListener("mousedown", onDown);
      document.removeEventListener("keydown", onKey);
    };
  }, [openMenu]);

  const showNav = Boolean(bookCode) && onHome;

  return (
    <div className={s.root}>
      {!fullScreen && (
        <header className={s.topBar}>
          <Button
            className={s.topButton}
            appearance="transparent"
            icon={<GridDotsRegular fontSize={20} />}
            aria-label="Home"
            onClick={() => navigate("/")}
          />
          <Text className={s.appName}>Ledgerline</Text>
          {bookCode && (
            <Menu positioning="below-start">
              <MenuTrigger disableButtonEnhancement>
                <Button
                  className={s.bookButton}
                  appearance="transparent"
                  icon={<ChevronDownRegular />}
                  iconPosition="after"
                  aria-label="Switch book"
                >
                  <span className={s.bookName}>{bookName}</span>
                </Button>
              </MenuTrigger>
              <MenuPopover>
                <MenuList>
                  {switchBooks.map((b) => (
                    <MenuItem
                      key={b.code}
                      onClick={() => navigate(`/b/${encodeURIComponent(b.code)}`)}
                    >
                      {b.name}
                    </MenuItem>
                  ))}
                </MenuList>
              </MenuPopover>
            </Menu>
          )}
          <span className={s.spacer} />
          {bookCode && (
            <div ref={searchWrapRef} className={s.searchWrap}>
              <Input
                ref={searchInputRef}
                className={s.search}
                appearance="filled-darker"
                contentBefore={<SearchRegular />}
                aria-label="Search"
                placeholder="Tell me what you want to do (Alt+Q)"
                value={query}
                onFocus={() => setSearchFocused(true)}
                onChange={(_, data) => {
                  setQuery(data.value);
                  setSearchFocused(true);
                }}
              />
              {showResults && (
                <div className={s.results} role="listbox" aria-label="Search results">
                  {hits.length > 0 && (
                    <>
                      <Text className={s.resultGroup}>Pages &amp; Tasks</Text>
                      {hits.slice(0, 10).map((hit) => (
                        <Button
                          key={hit.to}
                          className={s.hit}
                          appearance="subtle"
                          role="option"
                          onClick={() => follow({ label: hit.label, to: hit.to })}
                        >
                          {hit.label}
                          <span className={s.hitSub}>{hit.menu}</span>
                        </Button>
                      ))}
                    </>
                  )}
                  {recordHits.length > 0 && (
                    <>
                      <Text className={s.resultGroup}>Records</Text>
                      {recordHits.map((r) => (
                        <Button
                          key={`${r.kind}:${r.id}`}
                          className={s.hit}
                          appearance="subtle"
                          role="option"
                          onClick={() => followRouteHint(r.route_hint)}
                        >
                          {r.code ? `${r.code} · ${r.title}` : r.title}
                          {r.subtitle && <span className={s.hitSub}>{r.subtitle}</span>}
                        </Button>
                      ))}
                    </>
                  )}
                </div>
              )}
            </div>
          )}
          <span className={s.spacer} />
          {bookCode && (
            <>
              <Popover positioning="below-end">
                <PopoverTrigger disableButtonEnhancement>
                  <Tooltip content="Notifications" relationship="label">
                    <Button
                      className={s.topButton}
                      appearance="transparent"
                      icon={<AlertRegular fontSize={20} />}
                      aria-label="Notifications"
                    >
                      {unreadCount > 0 && (
                        <Badge className={s.bellBadge} size="extra-small" color="danger">
                          {unreadCount > 9 ? "9+" : unreadCount}
                        </Badge>
                      )}
                    </Button>
                  </Tooltip>
                </PopoverTrigger>
                <PopoverSurface className={s.notifSurface}>
                  <div className={s.notifHead}>
                    <Text weight="semibold">Notifications</Text>
                    {unreadCount > 0 && (
                      <Button
                        size="small"
                        appearance="subtle"
                        onClick={() =>
                          void notificationsApi
                            .markAllRead(bookCode)
                            .then(() =>
                              setNotifications((prev) =>
                                prev.map((n) => ({ ...n, read_at: n.read_at ?? new Date().toISOString() })),
                              ),
                            )
                            .catch(() => undefined)
                        }
                      >
                        Mark all read
                      </Button>
                    )}
                  </div>
                  {notifications.length === 0 ? (
                    <Text size={200}>No notifications.</Text>
                  ) : (
                    notifications.map((n) => (
                      <div
                        key={n.id}
                        className={mergeClasses(s.notifItem, !n.read_at && s.notifUnread)}
                        onClick={() => {
                          if (!n.read_at) {
                            void notificationsApi
                              .markRead(bookCode, n.id)
                              .then((updated) =>
                                setNotifications((prev) => prev.map((x) => (x.id === n.id ? updated : x))),
                              )
                              .catch(() => undefined);
                          }
                          followRouteHint(n.route_hint ?? null);
                        }}
                      >
                        <Text weight="semibold" size={200}>
                          {n.title}
                        </Text>
                        <Text size={200}>{n.body}</Text>
                      </div>
                    ))
                  )}
                </PopoverSurface>
              </Popover>

              <Tooltip content="File Center (opens in new tab)" relationship="label">
                <Button
                  className={s.topButton}
                  appearance="transparent"
                  icon={<FolderRegular fontSize={20} />}
                  aria-label="File Center"
                  onClick={() => window.open(`/b/${encodeURIComponent(bookCode)}/files`, "_blank", "noopener")}
                />
              </Tooltip>

              <Menu positioning="below-end">
                <MenuTrigger disableButtonEnhancement>
                  <Tooltip content="Settings" relationship="label">
                    <Button
                      className={s.topButton}
                      appearance="transparent"
                      icon={<SettingsRegular fontSize={20} />}
                      aria-label="Settings"
                    />
                  </Tooltip>
                </MenuTrigger>
                <MenuPopover>
                  <MenuList>
                    <MenuItem onClick={() => setMySettingsOpen(true)}>My Settings</MenuItem>
                    <MenuDivider />
                    {GEAR_MENU.map((link) => (
                      <MenuItem key={link.label} disabled={!link.to} onClick={() => follow(link)}>
                        {link.label}
                      </MenuItem>
                    ))}
                  </MenuList>
                </MenuPopover>
              </Menu>

            </>
          )}
          <Menu positioning="below-end">
            <MenuTrigger disableButtonEnhancement>
              <Button className={s.topButton} appearance="transparent" aria-label="Account">
                <Avatar name={user?.name || user?.email} size={28} color="brand" />
              </Button>
            </MenuTrigger>
            <MenuPopover>
              <MenuList>
                <MenuItem disabled>{user?.email}</MenuItem>
                <MenuItem icon={<PersonRegular />} onClick={() => navigate("/account")}>
                  My Account
                </MenuItem>
                <MenuItem icon={<SettingsRegular />} onClick={() => setMySettingsOpen(true)}>
                  My Settings
                </MenuItem>
                <MenuDivider />
                <MenuItem icon={<SignOutRegular />} onClick={() => void signOut()}>
                  Sign out
                </MenuItem>
              </MenuList>
            </MenuPopover>
          </Menu>
        </header>
      )}

      {showNav && bookCode && (
        <nav ref={navRef} className={s.navBar} aria-label="Navigation">
          <div className={s.navRow}>
            {menus.map((m) => (
              <Button
                key={m.key}
                className={mergeClasses(s.menuButton, openMenu === m.label && s.menuOpen)}
                appearance="transparent"
                icon={openMenu === m.label ? <ChevronUpRegular /> : <ChevronDownRegular />}
                iconPosition="after"
                aria-expanded={openMenu === m.label}
                ref={(el) => {
                  if (el) menuButtons.current.set(m.label, el);
                  else menuButtons.current.delete(m.label);
                }}
                onMouseEnter={(e) => {
                  if (openMenu === null || openMenu === m.label) return;
                  setOpenMenu(m.label);
                  if (document.activeElement && navRef.current?.contains(document.activeElement)) {
                    e.currentTarget.focus({ preventScroll: true });
                  }
                }}
                onClick={() => setOpenMenu((cur) => (cur === m.label ? null : m.label))}
              >
                {m.label}
              </Button>
            ))}
            <div className={s.navEnd}>
              {bookPreferences?.work_date && (
                <Button
                  className={s.workDateBtn}
                  appearance="transparent"
                  size="small"
                  icon={<CalendarLtrRegular fontSize={14} />}
                  onClick={() => setMySettingsOpen(true)}
                >
                  Work Date: {bookPreferences.work_date}
                </Button>
              )}
              <Divider vertical className={s.navDivider} />
              <Button
                className={s.menuButton}
                appearance="transparent"
                onClick={() => setExplorer({ open: true, tab: "reports" })}
              >
                All Reports
              </Button>
              <Tooltip content="Explore all (Shift+F12)" relationship="label">
                <Button
                  className={s.menuButton}
                  appearance="transparent"
                  icon={<NavigationRegular />}
                  aria-label="Explore"
                  onClick={() => setExplorer({ open: true, tab: "all" })}
                />
              </Tooltip>
            </div>
          </div>

          {open && (
            <div
              ref={panelRef}
              className={s.panel}
              style={{ left: panelLeft }}
              role="menu"
              aria-label={open.label}
            >
              {open.sections.map((sec) => (
                <div key={sec.title} className={s.panelCol}>
                  <Text className={s.panelColTitle}>{sec.title}</Text>
                  {sec.links.map((l) => (
                    <Link key={l.label} className={s.link} role="menuitem" disabled={!l.to} onClick={() => follow(l)}>
                      {l.label}
                    </Link>
                  ))}
                </div>
              ))}
            </div>
          )}

          {quickLinks.length > 0 && (
            <div className={s.quickRow}>
              {quickLinks.map((l) => {
                const target = l.to ? `/b/${encodeURIComponent(bookCode)}/${l.to}` : "";
                const active = Boolean(target) && (pathname === target || pathname.startsWith(`${target}/`));
                return (
                  <Link
                    key={l.label}
                    className={mergeClasses(s.quickLink, active && s.quickLinkActive)}
                    disabled={!l.to}
                    onClick={() => follow(l)}
                  >
                    {l.label}
                  </Link>
                );
              })}
            </div>
          )}
          {modules.error && (
            <MessageBar intent="error">
              <MessageBarBody>{modules.error}</MessageBarBody>
            </MessageBar>
          )}
        </nav>
      )}

      {bookCode && (
        <ExplorerOverlay
          open={explorer.open}
          initialTab={explorer.tab}
          bookCode={bookCode}
          enabledModules={enabled}
          onFollow={follow}
          onClose={() => setExplorer((prev) => ({ ...prev, open: false }))}
        />
      )}

      <MySettingsDialog
        open={mySettingsOpen}
        bookCode={bookCode}
        books={books.data ?? []}
        onClose={() => setMySettingsOpen(false)}
      />

      <div className={s.body}>
        <main
          className={mergeClasses(s.main, onHome && s.home)}
          inert={Boolean(props.overlay)}
          aria-hidden={props.overlay ? true : undefined}
        >
          <PageKindProvider setKind={setKind}>
            <AiShellProvider setScreen={setAiScreen} askAi={askAi}>
              <ErrorBoundary resetKey={location.pathname}>
                <Outlet />
              </ErrorBoundary>
            </AiShellProvider>
          </PageKindProvider>
        </main>
        {props.overlay && (
          <AiShellProvider setScreen={setAiScreen} askAi={askAi}>
            {props.overlay}
          </AiShellProvider>
        )}
      </div>

      {bookCode && !fullScreen && (
        <AiPanel
          book={bookCode}
          screen={aiScreen}
          prompt={aiPrompt}
          floating={{ open: aiOpen, onOpenChange: setAiOpen }}
          onClose={() => setAiOpen(false)}
        />
      )}
    </div>
  );
}
