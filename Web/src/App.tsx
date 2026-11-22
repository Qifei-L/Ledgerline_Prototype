// The shell: a top bar (module, user, company), the module's menu on the left, the page on the right, a status bar.
// Each page has its own URL (the description's path), so refresh and back work.
import { useEffect, useState } from "react";
import {
  FluentProvider, makeStyles, Menu, MenuButton, MenuItem, MenuItemRadio, MenuList, MenuPopover, MenuTrigger, MessageBar,
  MessageBarBody, Nav, NavItem, NavSectionHeader, Tab, TabList, Text, tokens, webDarkTheme,
} from "@fluentui/react-components";
import { NavigationRegular, PersonRegular, BuildingRegular } from "@fluentui/react-icons";
import { getData, getJson, text, type Row } from "./api";
import { company, type Page } from "./desc";
import { componentFor, MODULE, PAGES } from "./pages/registry";
import { NAVY, theme } from "./theme";

interface Group { title: string; items: { page: string; title: string }[] }

function usePath(): [string, (to: string, replace?: boolean) => void] {
  const [path, setPath] = useState(location.pathname);
  useEffect(() => {
    const back = () => setPath(location.pathname);
    window.addEventListener("popstate", back);
    return () => window.removeEventListener("popstate", back);
  }, []);
  const go = (to: string, replace = false) => {
    if (to === location.pathname) return;
    history[replace ? "replaceState" : "pushState"](null, "", to);
    setPath(to);
  };
  return [path, go];
}

// The top bar's tabs in a dark theme (white text, as on the desktop); its menus open in the light theme.
const darkBar = { ...webDarkTheme, fontFamilyBase: theme.fontFamilyBase, fontSizeBase300: "13px", colorNeutralBackground1: NAVY };

const useStyles = makeStyles({
  shell: { display: "grid", gridTemplateColumns: "180px 1fr", gridTemplateRows: "40px 1fr 24px", height: "100%" },
  top: { gridColumn: "1 / 3", display: "flex", alignItems: "center", gap: "8px", padding: "0 10px", backgroundColor: NAVY, color: "#fff" },
  brand: { fontWeight: tokens.fontWeightBold, fontSize: "15px", marginRight: "14px" },
  tabs: { backgroundColor: "transparent", alignSelf: "stretch", display: "flex", alignItems: "stretch" },
  barButton: {
    color: "#dfe6f1",
    ":hover": { color: "#fff", backgroundColor: "rgba(255,255,255,.08)" },
    ":hover:active": { color: "#fff", backgroundColor: "rgba(255,255,255,.14)" },
  },
  who: { marginLeft: "auto" },
  side: { borderRight: `1px solid ${tokens.colorNeutralStroke2}`, backgroundColor: tokens.colorNeutralBackground2, overflowY: "auto", paddingTop: "4px" },
  nav: { backgroundColor: "transparent" },
  main: { overflow: "auto", padding: `0 ${tokens.spacingHorizontalL} ${tokens.spacingVerticalS}`, minWidth: 0 },
  status: {
    gridColumn: "1 / 3", display: "flex", alignItems: "center", padding: "0 12px", borderTop: `1px solid ${tokens.colorNeutralStroke2}`,
    backgroundColor: tokens.colorNeutralBackground2, color: tokens.colorNeutralForeground3,
  },
  right: { marginLeft: "auto" },
});

export function App() {
  const s = useStyles();
  const [path, go] = usePath();
  const [groups, setGroups] = useState<Group[]>([]);
  const [pages, setPages] = useState<Record<string, Page>>({});
  const [companies, setCompanies] = useState<Row[]>([]);
  const [modules, setModules] = useState<string[]>([]);
  const [error, setError] = useState("");

  useEffect(() => {
    Promise.all([
      getJson("/api/ui/nav"),
      getData("companies"),
      ...PAGES.map((id) => getJson(`/api/ui/pages/${encodeURIComponent(id)}`)),
    ]).then(([nav, cs, ...descs]) => {
      const rows = (cs?.rows ?? []) as Row[];
      setCompanies(rows);
      const open = rows.find((c) => c.open);
      setModules(((nav?.modules ?? []) as any[]).map((m) => m.title));
      if (open?.amountDecimals !== undefined) company.decimals = Number(open.amountDecimals);
      const mod = (nav?.modules ?? []).find((m: any) => m.key === MODULE);
      setGroups(((mod?.groups ?? []) as Group[])
        .map((g) => ({ title: g.title, items: g.items.filter((i) => PAGES.includes(i.page)) }))
        .filter((g) => g.items.length));
      setPages(Object.fromEntries((descs as Page[]).map((d) => [d.id, d])));
    }, (e) => setError(e.message));
  }, []);

  const open = companies.find((c) => c.open);
  const companyLine = open ? `${text(open.code)} · 本位币 ${text(open.currency)} · 金额 ${text(open.amountDecimals)} 位小数` : "";
  const first = groups[0]?.items[0] && pages[groups[0].items[0].page];
  const current = Object.values(pages).find((p) => p.path === path);
  useEffect(() => {
    if (!current && first) go(first.path, true);
  }, [current, first]);

  const View = current && componentFor(current);

  useEffect(() => {
    document.title = current ? `${current.title} - ${MODULE}` : MODULE;
  }, [current]);

  return (
    <div className={s.shell}>
      <header className={s.top}>
        <NavigationRegular fontSize={18} />
        <span className={s.brand}>Ledgerline</span>
        <FluentProvider theme={darkBar} className={s.tabs}>
          <TabList selectedValue={MODULE} appearance="transparent" size="medium">
            {modules.map((m) => (
              <Tab key={m} value={m} title={m === MODULE ? undefined : "网页版还没有这个模块"}>{m}</Tab>
            ))}
          </TabList>
        </FluentProvider>
        <Menu>
          <MenuTrigger disableButtonEnhancement>
            <MenuButton className={`${s.barButton} ${s.who}`} appearance="transparent" size="small" icon={<PersonRegular />}>用户：选择用户</MenuButton>
          </MenuTrigger>
          <MenuPopover>
            <MenuList>
              <MenuItem disabled>切换用户（网页版还没有）</MenuItem>
            </MenuList>
          </MenuPopover>
        </Menu>
        <Menu checkedValues={{ company: open ? [text(open.code)] : [] }}>
          <MenuTrigger disableButtonEnhancement>
            <MenuButton className={s.barButton} appearance="transparent" size="small" icon={<BuildingRegular />}>{text(open?.name)}</MenuButton>
          </MenuTrigger>
          <MenuPopover>
            <MenuList>
              {companies.map((c) => (
                <MenuItemRadio key={text(c.code)} name="company" value={text(c.code)} disabled={!c.open}
                  secondaryContent={c.open ? undefined : "网页版还不能切换"}>
                  {text(c.name)}
                </MenuItemRadio>
              ))}
            </MenuList>
          </MenuPopover>
        </Menu>
      </header>
      <aside className={s.side}>
        <Nav className={s.nav} selectedValue={current?.id ?? ""} density="small">
          {groups.map((g) => [
            <NavSectionHeader key={"h:" + g.title}>{g.title}</NavSectionHeader>,
            ...g.items.map((i) => {
              const p = pages[i.page];
              return p ? (
                <NavItem key={i.page} value={p.id} href={p.path} onClick={(e) => { e.preventDefault(); go(p.path); }}>{i.title}</NavItem>
              ) : null;
            }),
          ])}
        </Nav>
      </aside>
      <main className={s.main}>
        {error && <MessageBar intent="error"><MessageBarBody>{error}</MessageBarBody></MessageBar>}
        {current && (View ? <View key={current.id} page={current} /> : <Text>这一页在网页版还没有。</Text>)}
      </main>
      <footer className={s.status}>
        <Text size={200}>{current ? current.title : ""}</Text>
        <Text size={200} className={s.right}>{companyLine}</Text>
      </footer>
    </div>
  );
}
