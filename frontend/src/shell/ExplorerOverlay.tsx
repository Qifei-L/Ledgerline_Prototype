import { useMemo, useState } from "react";
import {
  Button,
  Input,
  Link,
  Switch,
  Tab,
  TabList,
  Text,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import {
  DismissRegular,
  SearchRegular,
  StarFilled,
  StarRegular,
} from "@fluentui/react-icons";
import { useSession } from "../session";
import { GEAR_MENU, MENU, REPORTS_CATALOG, visibleLinks, visibleMenus, type MenuLink } from "./menu";

const useStyles = makeStyles({
  backdrop: {
    position: "fixed",
    zIndex: 1100,
    top: "48px",
    left: 0,
    right: 0,
    bottom: 0,
    backgroundColor: tokens.colorNeutralBackground1,
    display: "flex",
    flexDirection: "column",
    overflow: "hidden",
  },
  header: {
    display: "flex",
    alignItems: "center",
    columnGap: tokens.spacingHorizontalL,
    paddingLeft: "72px",
    paddingRight: tokens.spacingHorizontalXXXL,
    paddingTop: tokens.spacingVerticalM,
    paddingBottom: tokens.spacingVerticalS,
    borderBottom: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke1}`,
    flexShrink: 0,
  },
  spacer: { flexGrow: 1 },
  find: { width: "260px" },
  body: {
    flexGrow: 1,
    overflowY: "auto",
    paddingLeft: "72px",
    paddingRight: tokens.spacingHorizontalXXXL,
    paddingTop: tokens.spacingVerticalXL,
    paddingBottom: tokens.spacingVerticalXXXL,
  },
  pinnedSection: {
    marginBottom: tokens.spacingVerticalXL,
    paddingBottom: tokens.spacingVerticalL,
    borderBottom: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
  },
  pinnedTitle: {
    display: "block",
    fontSize: tokens.fontSizeBase400,
    fontWeight: tokens.fontWeightSemibold,
    marginBottom: tokens.spacingVerticalS,
  },
  pinnedRow: {
    display: "flex",
    flexWrap: "wrap",
    columnGap: tokens.spacingHorizontalXL,
    rowGap: tokens.spacingVerticalS,
  },
  grid: {
    display: "grid",
    gridTemplateColumns: "repeat(auto-fill, minmax(260px, 1fr))",
    columnGap: tokens.spacingHorizontalXXXL,
    rowGap: tokens.spacingVerticalXXL,
  },
  moduleCard: {
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalM,
  },
  moduleHead: {
    display: "flex",
    alignItems: "center",
    justifyContent: "space-between",
    borderBottom: `${tokens.strokeWidthThick} solid ${tokens.colorBrandStroke1}`,
    paddingBottom: tokens.spacingVerticalXS,
  },
  moduleTitle: {
    fontSize: tokens.fontSizeBase500,
    fontWeight: tokens.fontWeightSemibold,
  },
  section: {
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalXS,
  },
  sectionTitle: {
    fontSize: tokens.fontSizeBase200,
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground3,
    textTransform: "uppercase",
    letterSpacing: "0.03em",
  },
  linkRow: {
    display: "flex",
    alignItems: "center",
    justifyContent: "space-between",
    columnGap: tokens.spacingHorizontalS,
  },
  star: {
    minWidth: "24px",
    width: "24px",
    height: "24px",
    padding: 0,
    color: tokens.colorBrandForeground1,
  },
});

export function ExplorerOverlay(props: {
  open: boolean;
  initialTab: "all" | "reports";
  bookCode: string;
  enabledModules: Set<string>;
  onFollow: (link: MenuLink) => void;
  onClose: () => void;
}) {
  const s = useStyles();
  const { bookPreferences, patchBookPreferences } = useSession();
  const [tab, setTab] = useState<"all" | "reports">(props.initialTab);
  const [query, setQuery] = useState("");
  const [editingMenus, setEditingMenus] = useState(false);

  const [lastInitial, setLastInitial] = useState(props.initialTab);
  if (props.initialTab !== lastInitial) {
    setLastInitial(props.initialTab);
    setTab(props.initialTab);
  }

  const hiddenKeys = useMemo(() => new Set(bookPreferences?.hidden_menu_keys ?? []), [bookPreferences?.hidden_menu_keys]);
  const pinnedReports = useMemo(() => new Set(bookPreferences?.pinned_reports ?? []), [bookPreferences?.pinned_reports]);

  const allModules = useMemo(() => visibleMenus(MENU, props.enabledModules), [props.enabledModules]);
  const reportGroups = useMemo(() => visibleMenus(REPORTS_CATALOG, props.enabledModules), [props.enabledModules]);
  const gearLinks = useMemo(() => visibleLinks(GEAR_MENU, props.enabledModules), [props.enabledModules]);

  if (!props.open) return null;

  const q = query.trim().toLowerCase();
  const matches = (l: MenuLink, groupLabel: string) =>
    !q || l.label.toLowerCase().includes(q) || groupLabel.toLowerCase().includes(q);

  const toggleMenuVisibility = (key: string) => {
    const next = new Set(hiddenKeys);
    if (next.has(key)) next.delete(key);
    else next.add(key);
    void patchBookPreferences(props.bookCode, { hidden_menu_keys: Array.from(next) }).catch(() => undefined);
  };

  const togglePinReport = (reportKey: string) => {
    const next = new Set(pinnedReports);
    if (next.has(reportKey)) next.delete(reportKey);
    else next.add(reportKey);
    void patchBookPreferences(props.bookCode, { pinned_reports: Array.from(next) }).catch(() => undefined);
  };

  const allReportLinks = reportGroups.flatMap((g) => g.links);
  const pinnedList = allReportLinks.filter((r) => r.key && pinnedReports.has(r.key));

  return (
    <div className={s.backdrop} role="dialog" aria-label="Role and Report Explorer">
      <div className={s.header}>
        <TabList selectedValue={tab} onTabSelect={(_, d) => setTab(d.value as "all" | "reports")}>
          <Tab value="all">All</Tab>
          <Tab value="reports">Reports &amp; Analysis</Tab>
        </TabList>
        <span className={s.spacer} />
        {tab === "all" && (
          <Switch
            label="Customize navigation bar"
            checked={editingMenus}
            onChange={(_, d) => setEditingMenus(d.checked)}
          />
        )}
        <Input
          className={s.find}
          size="small"
          contentBefore={<SearchRegular />}
          placeholder="Find"
          aria-label="Find in explorer"
          value={query}
          onChange={(_, d) => setQuery(d.value)}
        />
        <Button appearance="subtle" icon={<DismissRegular />} aria-label="Close" onClick={props.onClose} />
      </div>

      <div className={s.body}>
        {tab === "all" ? (
          <div className={s.grid}>
            {allModules.map((mod) => {
              const sections = mod.sections
                .map((sec) => ({ ...sec, links: sec.links.filter((l) => matches(l, mod.label)) }))
                .filter((sec) => sec.links.length > 0);
              if (sections.length === 0) return null;
              return (
                <section key={mod.key} className={s.moduleCard}>
                  <div className={s.moduleHead}>
                    <Text className={s.moduleTitle}>{mod.label}</Text>
                    {editingMenus && (
                      <Switch
                        checked={!hiddenKeys.has(mod.key)}
                        aria-label={`Show ${mod.label} on navigation bar`}
                        onChange={() => toggleMenuVisibility(mod.key)}
                      />
                    )}
                  </div>
                  {sections.map((sec) => (
                    <div key={sec.title} className={s.section}>
                      <Text className={s.sectionTitle}>{sec.title}</Text>
                      {sec.links.map((link) => (
                        <div key={link.label} className={s.linkRow}>
                          <Link disabled={!link.to} onClick={() => props.onFollow(link)}>
                            {link.label}
                          </Link>
                        </div>
                      ))}
                    </div>
                  ))}
                </section>
              );
            })}

            {gearLinks.some((l) => matches(l, "Settings")) && (
              <section className={s.moduleCard}>
                <div className={s.moduleHead}>
                  <Text className={s.moduleTitle}>Setup &amp; Administration</Text>
                </div>
                <div className={s.section}>
                  {gearLinks
                    .filter((l) => matches(l, "Settings"))
                    .map((link) => (
                      <div key={link.label} className={s.linkRow}>
                        <Link disabled={!link.to} onClick={() => props.onFollow(link)}>
                          {link.label}
                        </Link>
                      </div>
                    ))}
                </div>
              </section>
            )}
          </div>
        ) : (
          <>
            {pinnedList.length > 0 && !q && (
              <div className={s.pinnedSection}>
                <Text className={s.pinnedTitle}>Pinned Reports</Text>
                <div className={s.pinnedRow}>
                  {pinnedList.map((r) => (
                    <div key={r.key} className={s.linkRow}>
                      <Link disabled={!r.to} onClick={() => props.onFollow(r)}>
                        {r.label}
                      </Link>
                      {r.key && (
                        <Button
                          className={s.star}
                          appearance="transparent"
                          size="small"
                          icon={<StarFilled fontSize={14} />}
                          aria-label={`Unpin ${r.label}`}
                          onClick={() => togglePinReport(r.key!)}
                        />
                      )}
                    </div>
                  ))}
                </div>
              </div>
            )}
            <div className={s.grid}>
              {reportGroups.map((grp) => {
                const sections = grp.sections
                  .map((sec) => ({ ...sec, links: sec.links.filter((l) => matches(l, grp.label)) }))
                  .filter((sec) => sec.links.length > 0);
                if (sections.length === 0) return null;
                return (
                  <section key={grp.key} className={s.moduleCard}>
                    <div className={s.moduleHead}>
                      <Text className={s.moduleTitle}>{grp.label}</Text>
                    </div>
                    {sections.map((sec) => (
                      <div key={sec.title} className={s.section}>
                        <Text className={s.sectionTitle}>{sec.title}</Text>
                        {sec.links.map((r) => {
                          const isPinned = Boolean(r.key && pinnedReports.has(r.key));
                          return (
                            <div key={r.label} className={s.linkRow}>
                              <Link disabled={!r.to} onClick={() => props.onFollow(r)}>
                                {r.label}
                              </Link>
                              {r.key && (
                                <Button
                                  className={s.star}
                                  appearance="transparent"
                                  size="small"
                                  icon={isPinned ? <StarFilled fontSize={14} /> : <StarRegular fontSize={14} />}
                                  aria-label={isPinned ? `Unpin ${r.label}` : `Pin ${r.label}`}
                                  onClick={() => togglePinReport(r.key!)}
                                />
                              )}
                            </div>
                          );
                        })}
                      </div>
                    ))}
                  </section>
                );
              })}
            </div>
          </>
        )}
      </div>
    </div>
  );
}
