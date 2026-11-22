// The shell: a top bar (module, company), the module's menu on the left, the page on the right. Each page has its own
// URL (the description's path), so refresh and back work.
import { useEffect, useState, type MouseEvent } from "react";
import { getData, getJson, text, type Row } from "./api";
import { company, type Page } from "./desc";
import { componentFor, MODULE, PAGES } from "./pages/registry";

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

export function App() {
  const [path, go] = usePath();
  const [groups, setGroups] = useState<Group[]>([]);
  const [pages, setPages] = useState<Record<string, Page>>({});
  const [companyName, setCompanyName] = useState("");
  const [modules, setModules] = useState<string[]>([]);
  const [companyLine, setCompanyLine] = useState("");
  const [error, setError] = useState("");

  useEffect(() => {
    Promise.all([
      getJson("/api/ui/nav"),
      getData("companies"),
      ...PAGES.map((id) => getJson(`/api/ui/pages/${encodeURIComponent(id)}`)),
    ]).then(([nav, companies, ...descs]) => {
      const open = ((companies?.rows ?? []) as Row[]).find((c) => c.open);
      setCompanyName(text(open?.name));
      setCompanyLine(open ? `${text(open.code)} · 本位币 ${text(open.currency)} · 金额 ${text(open.amountDecimals)} 位小数` : "");
      setModules(((nav?.modules ?? []) as any[]).map((m) => m.title));
      if (open?.amountDecimals !== undefined) company.decimals = Number(open.amountDecimals);
      const mod = (nav?.modules ?? []).find((m: any) => m.key === MODULE);
      setGroups(((mod?.groups ?? []) as Group[])
        .map((g) => ({ title: g.title, items: g.items.filter((i) => PAGES.includes(i.page)) }))
        .filter((g) => g.items.length));
      setPages(Object.fromEntries((descs as Page[]).map((d) => [d.id, d])));
    }, (e) => setError(e.message));
  }, []);

  const first = groups[0]?.items[0] && pages[groups[0].items[0].page];
  const current = Object.values(pages).find((p) => p.path === path);
  useEffect(() => {
    if (!current && first) go(first.path, true);
  }, [current, first]);

  const link = (p: Page) => (e: MouseEvent) => {
    e.preventDefault();
    go(p.path);
  };
  const View = current && componentFor(current);

  useEffect(() => {
    document.title = current ? `${current.title} - ${MODULE}` : MODULE;
  }, [current]);

  return (
    <div className="shell">
      <header>
        <span className="burger">☰</span>
        <span className="brand">Ledgerline</span>
        <div className="modules">
          {modules.map((m) => <span key={m} className={m === MODULE ? "mod on" : "mod"}>{m}</span>)}
        </div>
        <span className="who">用户：选择用户 ⌄</span>
        <span className="company">{companyName} ⌄</span>
      </header>
      <nav>
        {groups.map((g) => (
          <div key={g.title} className="group">
            <div className="group-title">{g.title}</div>
            {g.items.map((i) => {
              const p = pages[i.page];
              return p ? (
                <a key={i.page} href={p.path} className={p === current ? "on" : ""} onClick={link(p)}>{i.title}</a>
              ) : null;
            })}
          </div>
        ))}
      </nav>
      <main>
        {error && <div className="message">{error}</div>}
        {current && (View ? <View key={current.id} page={current} /> : <div className="status">这一页在网页版还没有。</div>)}
      </main>
      <footer>
        <span>{current ? current.title : ""}</span>
        <span className="right">{companyLine}</span>
      </footer>
    </div>
  );
}
