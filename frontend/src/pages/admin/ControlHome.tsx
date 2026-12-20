import { useEffect, useMemo, useRef, useState, type KeyboardEvent, type MouseEvent } from "react";
import { useNavigate } from "react-router-dom";
import {
  Button,
  Card,
  Link,
  MessageBar,
  MessageBarBody,
  SearchBox,
  Switch,
  Table,
  TableBody,
  TableCell,
  TableHeader,
  TableHeaderCell,
  TableRow,
  Text,
  Tooltip,
  createTableColumn,
  makeStyles,
  mergeClasses,
  tokens,
  useTableFeatures,
  useTableSort,
  type TableColumnDefinition,
  type TableColumnId,
} from "@fluentui/react-components";
import {
  BookAddRegular,
  BookRegular,
  DocumentBulletListRegular,
  PeopleTeamRegular,
  PersonAddRegular,
  SettingsRegular,
  StarFilled,
  StarRegular,
} from "@fluentui/react-icons";
import { adminApi, type AuditEvent, type OrgUser } from "../../api/admin";
import { authApi } from "../../api/auth";
import { booksApi, type BookSummary } from "../../api/books";
import { label } from "../../lib/format";
import { bookDateTime } from "../../lib/period";
import { useLoad } from "../../lib/useLoad";
import { useSession } from "../../session";
import { usePageKind } from "../../shell/pageKind";
import { LoadState } from "../../templates/Layout";
import { EmptyState, StatusBadge } from "../../templates/parts/UiStates";

const CARD_MIN_WIDTH = 220;
const CARD_MAX = 6;
const PAGE_ROWS = 100;

const useStyles = makeStyles({
  page: {
    minHeight: "100%",
    boxSizing: "border-box",
    backgroundColor: tokens.colorNeutralBackground2,
    paddingTop: tokens.spacingVerticalXXXL,
    paddingBottom: tokens.spacingVerticalXXXL,
    paddingLeft: tokens.spacingHorizontalXXL,
    paddingRight: tokens.spacingHorizontalXXL,
  },
  hero: {
    display: "flex",
    flexDirection: "column",
    alignItems: "center",
    rowGap: tokens.spacingVerticalL,
    marginBottom: tokens.spacingVerticalXXXL,
  },
  greeting: {
    fontSize: tokens.fontSizeHero700,
    lineHeight: tokens.lineHeightHero700,
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground1,
    textAlign: "center",
  },
  search: {
    width: "100%",
    maxWidth: "720px",
  },
  searchBox: {
    width: "100%",
    maxWidth: "none",
  },
  hint: {
    color: tokens.colorNeutralForeground3,
    fontSize: tokens.fontSizeBase200,
  },
  body: {
    display: "grid",
    gridTemplateColumns: "minmax(0, 1fr)",
    columnGap: tokens.spacingHorizontalXXL,
    rowGap: tokens.spacingVerticalXXL,
    alignItems: "start",
  },
  bodyWithAside: {
    gridTemplateColumns: "minmax(0, 1fr) 280px",
    "@media (max-width: 1023px)": {
      gridTemplateColumns: "minmax(0, 1fr)",
    },
  },
  main: {
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalXXL,
    minWidth: 0,
  },
  section: {
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalM,
    minWidth: 0,
  },
  sectionHead: {
    display: "flex",
    alignItems: "center",
    justifyContent: "space-between",
    columnGap: tokens.spacingHorizontalM,
    flexWrap: "wrap",
    rowGap: tokens.spacingVerticalS,
  },
  sectionTitle: {
    fontSize: tokens.fontSizeBase400,
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground1,
  },
  count: {
    color: tokens.colorNeutralForeground3,
    fontWeight: tokens.fontWeightRegular,
    marginLeft: tokens.spacingHorizontalS,
  },
  cards: {
    display: "grid",
    gridAutoFlow: "column",
    gridAutoColumns: "minmax(0, 1fr)",
    columnGap: tokens.spacingHorizontalM,
  },
  starOn: {
    color: tokens.colorPaletteMarigoldForeground1,
  },
  card: {
    minWidth: 0,
    rowGap: tokens.spacingVerticalXS,
  },
  cardTop: {
    display: "flex",
    alignItems: "center",
    justifyContent: "space-between",
    columnGap: tokens.spacingHorizontalS,
    minWidth: 0,
  },
  cardCode: {
    fontSize: tokens.fontSizeBase400,
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorBrandForeground1,
    overflow: "hidden",
    textOverflow: "ellipsis",
    whiteSpace: "nowrap",
  },
  cardName: {
    color: tokens.colorNeutralForeground1,
    overflow: "hidden",
    textOverflow: "ellipsis",
    whiteSpace: "nowrap",
  },
  cardMeta: {
    color: tokens.colorNeutralForeground3,
    fontSize: tokens.fontSizeBase200,
    overflow: "hidden",
    textOverflow: "ellipsis",
    whiteSpace: "nowrap",
  },
  emptyLine: {
    color: tokens.colorNeutralForeground3,
    fontSize: tokens.fontSizeBase300,
    paddingTop: tokens.spacingVerticalS,
    paddingBottom: tokens.spacingVerticalS,
  },
  tableWrap: {
    backgroundColor: tokens.colorNeutralBackground1,
    border: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
    borderRadius: tokens.borderRadiusMedium,
    overflowX: "auto",
  },
  table: {
    "@media (min-width: 640px)": { minWidth: "640px" },
  },
  starCol: { width: "44px" },
  wideOnly: {
    "@media (max-width: 639px)": { display: "none" },
  },
  codeCol: { width: "140px" },
  roleCol: { width: "120px" },
  openedCol: { width: "170px" },
  statusCol: { width: "110px" },
  row: {
    cursor: "pointer",
  },
  activeRow: {
    backgroundColor: tokens.colorBrandBackground2Hover,
    ":hover": { backgroundColor: tokens.colorBrandBackground2Hover },
  },
  codeText: {
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorBrandForeground1,
  },
  muted: {
    color: tokens.colorNeutralForeground3,
  },
  more: {
    display: "flex",
    justifyContent: "center",
    paddingTop: tokens.spacingVerticalS,
    paddingBottom: tokens.spacingVerticalS,
  },
  aside: {
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalXL,
    minWidth: 0,
  },
  asideTitle: {
    fontSize: tokens.fontSizeBase300,
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground1,
    marginBottom: tokens.spacingVerticalS,
  },
  actions: {
    display: "flex",
    flexDirection: "column",
    alignItems: "stretch",
  },
  action: {
    justifyContent: "flex-start",
  },
  activity: {
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalS,
  },
  activityItem: {
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalXXS,
    paddingBottom: tokens.spacingVerticalS,
    borderBottom: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
  },
  activityText: {
    fontSize: tokens.fontSizeBase300,
    color: tokens.colorNeutralForeground1,
  },
  small: {
    fontSize: tokens.fontSizeBase200,
    color: tokens.colorNeutralForeground3,
  },
});

interface HomeData {
  books: BookSummary[];
  users: OrgUser[] | null;
  audit: AuditEvent[] | null;
}

function greetingWord(now: Date): string {
  const h = now.getHours();
  if (h < 12) return "Good morning";
  if (h < 18) return "Good afternoon";
  return "Good evening";
}

function relativeTime(iso: string | null | undefined, now: number): string {
  if (!iso) return "";
  const t = new Date(iso).getTime();
  if (Number.isNaN(t)) return "";
  const minutes = Math.round((now - t) / 60000);
  if (minutes < 1) return "just now";
  const rtf = new Intl.RelativeTimeFormat("en", { numeric: "auto" });
  if (minutes < 60) return rtf.format(-minutes, "minute");
  const hours = Math.round(minutes / 60);
  if (hours < 24) return rtf.format(-hours, "hour");
  const days = Math.round(hours / 24);
  if (days < 7) return rtf.format(-days, "day");
  return bookDateTime(iso, null).slice(0, 10);
}

function openedTime(b: BookSummary): number {
  return b.last_opened_at ? new Date(b.last_opened_at).getTime() : 0;
}

function matches(b: BookSummary, q: string): boolean {
  if (!q) return true;
  return `${b.code} ${b.user_code} ${b.name}`.toLowerCase().includes(q);
}

function useCardCount() {
  const ref = useRef<HTMLDivElement | null>(null);
  const [count, setCount] = useState(4);
  useEffect(() => {
    const el = ref.current;
    if (!el || typeof ResizeObserver === "undefined") return;
    const measure = () => {
      const gap = 12;
      const fit = Math.floor((el.clientWidth + gap) / (CARD_MIN_WIDTH + gap));
      setCount(Math.max(1, Math.min(CARD_MAX, fit)));
    };
    const ro = new ResizeObserver(measure);
    ro.observe(el);
    measure();
    return () => ro.disconnect();
  }, []);
  return { ref, count };
}

export function ControlHomePage() {
  const s = useStyles();
  usePageKind("sheet");
  const { user, organization } = useSession();
  const isAdmin = Boolean(organization?.is_admin || user?.service_admin);
  const navigate = useNavigate();
  const [query, setQuery] = useState("");
  const [showArchived, setShowArchived] = useState(false);
  const [active, setActive] = useState(0);
  const [limit, setLimit] = useState(PAGE_ROWS);
  const [favorites, setFavorites] = useState<Record<string, boolean>>({});
  const [starError, setStarError] = useState<string | null>(null);
  const searchRef = useRef<HTMLInputElement | null>(null);
  const rowRefs = useRef(new Map<number, HTMLElement>());
  const { ref: cardsRef, count: cardCount } = useCardCount();
  const now = useMemo(() => Date.now(), []);

  const loaded = useLoad<HomeData>(async () => {
    const books = await booksApi.list();
    if (!isAdmin) return { books, users: null, audit: null };
    const [users, audit] = await Promise.all([
      adminApi.users().catch(() => null),
      adminApi.audit({ limit: 5 }).catch(() => null),
    ]);
    return { books, users, audit };
  }, [isAdmin]);

  useEffect(() => {
    searchRef.current?.focus();
  }, []);

  const books = useMemo(() => loaded.data?.books ?? [], [loaded.data]);
  const usageReady = books.length > 0 && books.some((b) => b.favorite !== undefined);
  const isFavorite = (b: BookSummary) => favorites[b.code] ?? b.favorite ?? false;

  const q = query.trim().toLowerCase();
  const pool = useMemo(
    () => books.filter((b) => (showArchived || !b.archived) && matches(b, q)),
    [books, showArchived, q],
  );

  const columns = useMemo<TableColumnDefinition<BookSummary>[]>(
    () => [
      createTableColumn<BookSummary>({
        columnId: "favorite",
        compare: (a, b) => Number(favorites[b.code] ?? b.favorite ?? false) - Number(favorites[a.code] ?? a.favorite ?? false),
      }),
      createTableColumn<BookSummary>({ columnId: "code", compare: (a, b) => a.code.localeCompare(b.code) }),
      createTableColumn<BookSummary>({ columnId: "name", compare: (a, b) => a.name.localeCompare(b.name) }),
      createTableColumn<BookSummary>({ columnId: "role", compare: (a, b) => a.role.localeCompare(b.role) }),
      createTableColumn<BookSummary>({ columnId: "opened", compare: (a, b) => openedTime(a) - openedTime(b) }),
      createTableColumn<BookSummary>({ columnId: "status", compare: (a, b) => Number(a.archived) - Number(b.archived) }),
    ],
    [favorites],
  );

  const {
    sort: { getSortDirection, toggleColumnSort, sort },
  } = useTableFeatures({ columns, items: pool }, [
    useTableSort({ defaultSortState: { sortColumn: "code", sortDirection: "ascending" } }),
  ]);
  const sorted = useMemo(() => sort(pool.map((item, rowId) => ({ item, rowId }))).map((r) => r.item), [sort, pool]);
  const shown = sorted.slice(0, limit);
  const activeIndex = Math.min(active, Math.max(sorted.length - 1, 0));

  useEffect(() => {
    rowRefs.current.get(activeIndex)?.scrollIntoView({ block: "nearest" });
  }, [activeIndex]);

  const pinned = useMemo(() => {
    const open = books.filter((b) => !b.archived);
    const fav = open
      .filter((b) => favorites[b.code] ?? b.favorite ?? false)
      .sort((a, b) => openedTime(b) - openedTime(a) || a.code.localeCompare(b.code));
    const recent = open
      .filter((b) => !(favorites[b.code] ?? b.favorite ?? false) && b.last_opened_at)
      .sort((a, b) => openedTime(b) - openedTime(a));
    return [...fav, ...recent].slice(0, cardCount);
  }, [books, favorites, cardCount]);

  const openBook = (b: BookSummary) => void navigate(`/b/${encodeURIComponent(b.code)}`);

  const toggleFavorite = (b: BookSummary, e: MouseEvent) => {
    e.stopPropagation();
    const next = !isFavorite(b);
    setFavorites((m) => ({ ...m, [b.code]: next }));
    setStarError(null);
    authApi.setBookFavorite(b.code, next).catch((err: unknown) => {
      setFavorites((m) => ({ ...m, [b.code]: !next }));
      setStarError(err instanceof Error ? err.message : String(err));
    });
  };

  const onSearchKey = (e: KeyboardEvent<HTMLInputElement>) => {
    if (e.key === "ArrowDown") {
      e.preventDefault();
      const next = Math.min(activeIndex + 1, sorted.length - 1);
      if (next >= limit) setLimit((l) => l + PAGE_ROWS);
      setActive(Math.max(next, 0));
    } else if (e.key === "ArrowUp") {
      e.preventDefault();
      setActive(Math.max(activeIndex - 1, 0));
    } else if (e.key === "Enter") {
      const target = sorted[activeIndex];
      if (target) {
        e.preventDefault();
        openBook(target);
      }
    }
  };

  const star = (b: BookSummary) => {
    const on = isFavorite(b);
    const button = (
      <Button
        appearance="transparent"
        size="small"
        icon={on ? <StarFilled className={s.starOn} /> : <StarRegular />}
        aria-label={on ? `Remove ${b.code} from favorites` : `Add ${b.code} to favorites`}
        aria-pressed={on}
        disabled={!usageReady}
        onClick={(e) => toggleFavorite(b, e)}
      />
    );
    return usageReady ? button : (
      <Tooltip content="Favorites are not available on this server yet" relationship="description">
        <span>{button}</span>
      </Tooltip>
    );
  };

  const users = loaded.data?.users ?? null;
  const audit = loaded.data?.audit ?? null;
  const openCount = books.filter((b) => !b.archived).length;
  const memberCount = users ? users.filter((u) => u.active).length : null;
  const firstName = (user?.name ?? "").trim().split(/\s+/)[0] ?? "";

  const header = (id: TableColumnId, text: string, className?: string, ariaLabel?: string) => (
    <TableHeaderCell
      className={className}
      aria-label={ariaLabel}
      sortDirection={getSortDirection(id)}
      onClick={(e) => toggleColumnSort(e, id)}
    >
      {text}
    </TableHeaderCell>
  );

  return (
    <div className={s.page}>
      <div className={s.hero}>
        <Text as="h1" className={s.greeting}>
          {greetingWord(new Date())}
          {firstName ? `, ${firstName}` : ""}
        </Text>
        <div className={s.search}>
          <SearchBox
            ref={searchRef}
            size="large"
            className={s.searchBox}
            placeholder="Search books by code or name"
            aria-label="Search books"
            value={query}
            onChange={(_, d) => {
              setQuery(d.value);
              setActive(0);
              setLimit(PAGE_ROWS);
            }}
            onKeyDown={onSearchKey}
          />
        </div>
        <Text className={s.hint}>Use ↑ ↓ to pick a book and Enter to open it.</Text>
      </div>

      <LoadState loading={loaded.loading && !loaded.data} error={loaded.error} />

      {loaded.data && (
        <div className={mergeClasses(s.body, isAdmin && s.bodyWithAside)}>
          <div className={s.main}>
            <section className={s.section} aria-label="Favorites and recent books">
              <div className={s.sectionHead}>
                <Text className={s.sectionTitle}>Favorites &amp; Recent</Text>
              </div>
              <div ref={cardsRef}>
                {pinned.length > 0 ? (
                  <div className={s.cards}>
                    {pinned.map((b) => (
                      <Card
                        key={b.code}
                        className={s.card}
                        onClick={() => openBook(b)}
                        aria-label={`Open ${b.code} ${b.name}`}
                      >
                        <div className={s.cardTop}>
                          <span className={s.cardCode}>{b.code}</span>
                          {star(b)}
                        </div>
                        <Text className={s.cardName}>{b.name}</Text>
                        <Text className={s.cardMeta}>
                          {label(b.role)}
                          {b.last_opened_at ? ` · Opened ${relativeTime(b.last_opened_at, now)}` : ""}
                        </Text>
                      </Card>
                    ))}
                    {Array.from({ length: cardCount - pinned.length }, (_, i) => (
                      <div key={`slot-${i}`} aria-hidden="true" />
                    ))}
                  </div>
                ) : (
                  <Text className={s.emptyLine}>
                    {usageReady
                      ? "Star a book or open one, and it shows up here."
                      : "Favorites and recently opened books show up here once the server supports them."}
                  </Text>
                )}
              </div>
            </section>

            {starError && (
              <MessageBar intent="error">
                <MessageBarBody>{starError}</MessageBarBody>
              </MessageBar>
            )}

            <section className={s.section} aria-label="All books">
              <div className={s.sectionHead}>
                <Text className={s.sectionTitle}>
                  All Books
                  <span className={s.count}>{sorted.length}</span>
                </Text>
                <Switch
                  checked={showArchived}
                  onChange={(_, d) => {
                    setShowArchived(d.checked);
                    setActive(0);
                  }}
                  label="Show archived"
                />
              </div>
              {sorted.length === 0 ? (
                <EmptyState
                  title={q ? "No books match your search" : "No books yet"}
                  filtered={Boolean(q)}
                  onClearFilter={() => setQuery("")}
                  actionLabel={isAdmin && !q ? "New Book" : undefined}
                  onAction={isAdmin && !q ? () => void navigate("/books?new=1") : undefined}
                />
              ) : (
                <div className={s.tableWrap}>
                  <Table className={s.table} size="small" aria-label="All books" sortable>
                    <TableHeader>
                      <TableRow>
                        {header("favorite", "", s.starCol, "Favorite")}
                        {header("code", "Code", s.codeCol)}
                        {header("name", "Company Name")}
                        {header("role", "Role", mergeClasses(s.roleCol, s.wideOnly))}
                        {header("opened", "Last Opened", mergeClasses(s.openedCol, s.wideOnly))}
                        {header("status", "Status", mergeClasses(s.statusCol, s.wideOnly))}
                      </TableRow>
                    </TableHeader>
                    <TableBody>
                      {shown.map((b, i) => (
                        <TableRow
                          key={b.code}
                          ref={(el) => {
                            if (el) rowRefs.current.set(i, el);
                            else rowRefs.current.delete(i);
                          }}
                          className={mergeClasses(s.row, i === activeIndex && s.activeRow)}
                          aria-selected={i === activeIndex}
                          onClick={() => openBook(b)}
                        >
                          <TableCell>{star(b)}</TableCell>
                          <TableCell>
                            <span className={s.codeText}>{b.code}</span>
                          </TableCell>
                          <TableCell>{b.name}</TableCell>
                          <TableCell className={s.wideOnly}>{label(b.role)}</TableCell>
                          <TableCell className={s.wideOnly}>
                            <span className={s.muted} title={b.last_opened_at ? bookDateTime(b.last_opened_at, b.code) : undefined}>
                              {b.last_opened_at ? relativeTime(b.last_opened_at, now) : "Never"}
                            </span>
                          </TableCell>
                          <TableCell className={s.wideOnly}>
                            <StatusBadge status={b.archived ? "archived" : "active"} label={b.archived ? "Archived" : "Active"} />
                          </TableCell>
                        </TableRow>
                      ))}
                    </TableBody>
                  </Table>
                  {sorted.length > shown.length && (
                    <div className={s.more}>
                      <Button appearance="subtle" onClick={() => setLimit((l) => l + PAGE_ROWS)}>
                        Show more ({sorted.length - shown.length} more)
                      </Button>
                    </div>
                  )}
                </div>
              )}
            </section>
          </div>

          {isAdmin && (
            <aside className={s.aside} aria-label="Administration">
              <div>
                <Text as="h2" block className={s.asideTitle}>
                  Quick Actions
                </Text>
                <div className={s.actions}>
                  <Button appearance="subtle" className={s.action} icon={<BookAddRegular />} onClick={() => void navigate("/books?new=1")}>
                    New Book
                  </Button>
                  <Button appearance="subtle" className={s.action} icon={<PersonAddRegular />} onClick={() => void navigate("/members?new=1")}>
                    New Member
                  </Button>
                  <Button appearance="subtle" className={s.action} icon={<SettingsRegular />} onClick={() => void navigate("/organization")}>
                    Organization Settings
                  </Button>
                  <Button appearance="subtle" className={s.action} icon={<PeopleTeamRegular />} onClick={() => void navigate("/members")}>
                    Members &amp; Permissions
                  </Button>
                  <Button appearance="subtle" className={s.action} icon={<DocumentBulletListRegular />} onClick={() => void navigate("/audit")}>
                    Audit Log
                  </Button>
                  <Button appearance="subtle" className={s.action} icon={<BookRegular />} onClick={() => void navigate("/books")}>
                    All Books
                  </Button>
                </div>
              </div>

              <div>
                <Text as="h2" block className={s.asideTitle}>
                  Recent Activity
                </Text>
                {audit && audit.length > 0 ? (
                  <div className={s.activity}>
                    {audit.slice(0, 5).map((ev) => (
                      <div key={ev.id} className={s.activityItem}>
                        <Text className={s.activityText}>
                          {label(ev.event.replace(/\./g, "_"))}
                          {ev.book_code ? ` · ${ev.book_code}` : ""}
                        </Text>
                        <Text className={s.small}>
                          {ev.actor_name || ev.email || "System"} · {bookDateTime(ev.occurred_at, ev.book_code)}
                        </Text>
                      </div>
                    ))}
                    <Link onClick={() => void navigate("/audit")}>Open Audit Log</Link>
                  </div>
                ) : (
                  <Text className={s.small}>No recent activity.</Text>
                )}
              </div>

              <Text className={s.small}>
                {openCount} {openCount === 1 ? "book" : "books"}
                {memberCount !== null ? ` · ${memberCount} ${memberCount === 1 ? "member" : "members"}` : ""}
              </Text>
            </aside>
          )}
        </div>
      )}
    </div>
  );
}
