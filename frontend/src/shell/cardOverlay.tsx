import {
  createContext,
  useContext,
  useEffect,
  useMemo,
  useRef,
  useSyncExternalStore,
  type ReactNode,
} from "react";
import {
  Outlet,
  UNSAFE_NavigationContext,
  UNSAFE_RouteContext,
  useLocation,
  useNavigate,
  type Location,
  type To,
} from "react-router-dom";
import { Button, makeStyles, tokens } from "@fluentui/react-components";
import { ChevronLeftRegular, ChevronRightRegular } from "@fluentui/react-icons";
import { notifyDataChanged } from "../lib/dataChanged";

const KEY = "cardOverlay";
const SESSION = Math.random().toString(36).slice(2);

interface OverlayState {
  session: string;
  bg: Location;
  step: boolean;
}

export interface OverlayList {
  path: string;
  rows: unknown[];
  selectedIndex: number;
  select: (row: unknown) => void;
  open: (row: unknown) => void;
}

let activeList: { owner: object; list: OverlayList } | null = null;
let listPage: { owner: object; path: string } | null = null;
let version = 0;
const listeners = new Set<() => void>();
let stepping = false;

function bump() {
  version += 1;
  for (const l of listeners) l();
}

function subscribe(fn: () => void) {
  listeners.add(fn);
  return () => listeners.delete(fn);
}

function readOverlay(state: unknown): OverlayState | null {
  const ov = (state as Record<string, unknown> | null)?.[KEY] as OverlayState | undefined;
  return ov && ov.session === SESSION ? ov : null;
}

function withOverlay(state: unknown, ov: OverlayState | null): unknown {
  const base = state && typeof state === "object" ? { ...(state as Record<string, unknown>) } : {};
  if (ov) base[KEY] = ov;
  else delete base[KEY];
  return base;
}

function pathOf(to: To, fallback: string): string {
  if (typeof to === "string") return new URL(to, `${window.location.origin}${fallback}`).pathname;
  return to.pathname ?? fallback;
}

export function OverlayNavigation(props: { isCard: (pathname: string) => boolean; children: ReactNode }) {
  const isCard = props.isCard;
  const ctx = useContext(UNSAFE_NavigationContext);
  const location = useLocation();
  const locRef = useRef(location);
  useEffect(() => {
    locRef.current = location;
  }, [location]);
  const value = useMemo(() => {
    const nav = ctx.navigator;
    return {
      ...ctx,
      navigator: {
        createHref: (to: To) => nav.createHref(to),
        createURL: nav.createURL ? (to: To) => nav.createURL!(to) : undefined,
        encodeLocation: nav.encodeLocation ? (to: To) => nav.encodeLocation!(to) : undefined,
        go: (n: number) => nav.go(n),
        push: (to: To, state?: unknown, opts?: Parameters<typeof nav.push>[2]) => {
          const cur = locRef.current;
          const ov = readOverlay(cur.state);
          const target = pathOf(to, cur.pathname);
          if (ov && stepping) {
            stepping = false;
            nav.replace(to, withOverlay(state, ov), opts);
            return;
          }
          if (!ov && listPage?.path === cur.pathname && isCard(target)) {
            const step = target.startsWith(`${cur.pathname}/`);
            nav.push(to, withOverlay(state, { session: SESSION, bg: cur, step }), opts);
            return;
          }
          nav.push(to, state, opts);
        },
        replace: (to: To, state?: unknown, opts?: Parameters<typeof nav.replace>[2]) => {
          const cur = locRef.current;
          const ov = readOverlay(cur.state);
          const target = pathOf(to, cur.pathname);
          const keep = ov !== null && readOverlay(state) === null && isCard(target);
          nav.replace(to, keep ? withOverlay(state, ov) : state, opts);
        },
      },
    };
  }, [ctx, isCard]);
  return <UNSAFE_NavigationContext.Provider value={value}>{props.children}</UNSAFE_NavigationContext.Provider>;
}

export function useOverlayBackground(location: Location): Location | null {
  return readOverlay(location.state)?.bg ?? null;
}

function canStepIn(location: Location): boolean {
  return readOverlay(location.state)?.step ?? false;
}

const ListPathContext = createContext<string | null>(null);

export function OverlayListScope(props: { path: string; children: ReactNode }) {
  const owner = useRef({});
  useEffect(() => {
    listPage = { owner: owner.current, path: props.path };
    return () => {
      if (listPage?.owner === owner.current) listPage = null;
    };
  }, [props.path]);
  return <ListPathContext.Provider value={props.path}>{props.children}</ListPathContext.Provider>;
}

export function useOverlayList(list: Omit<OverlayList, "path"> | null) {
  const path = useContext(ListPathContext);
  const owner = useRef({});
  useEffect(() => {
    if (!list || path === null) return;
    if (activeList && activeList.owner !== owner.current && activeList.list.path === path) return;
    const prev = activeList?.owner === owner.current ? activeList.list : null;
    activeList = { owner: owner.current, list: { ...list, path } };
    if (!prev || prev.rows.length !== list.rows.length || prev.selectedIndex !== list.selectedIndex) bump();
  });
  useEffect(
    () => () => {
      if (activeList?.owner === owner.current) {
        activeList = null;
        bump();
      }
    },
    [],
  );
}

const InOverlayContext = createContext(false);

const CoveredContext = createContext(false);

export function CoveredByCard(props: { covered: boolean }) {
  return (
    <CoveredContext.Provider value={props.covered}>
      <Outlet />
    </CoveredContext.Provider>
  );
}

export function useCoveredByCard(): boolean {
  return useContext(CoveredContext);
}

export function useInOverlay(): boolean {
  return useContext(InOverlayContext);
}

export const GUTTER = "48px";
const ARROW = "32px";
export const NARROW = "@media (max-width: 899px)";

const useStyles = makeStyles({
  mask: {
    position: "absolute",
    inset: 0,
    zIndex: 100,
    backgroundColor: tokens.colorBackgroundOverlay,
  },
  panel: {
    position: "absolute",
    top: 0,
    bottom: 0,
    left: GUTTER,
    right: GUTTER,
    [NARROW]: { left: 0, right: 0 },
    overflow: "auto",
    backgroundColor: tokens.colorNeutralBackground1,
    boxShadow: tokens.shadow28,
  },
  prev: {
    position: "absolute",
    top: "50%",
    left: `calc((${GUTTER} - ${ARROW}) / 2)`,
    transform: "translateY(-50%)",
    zIndex: 1,
    width: ARROW,
    minWidth: ARROW,
    height: ARROW,
    [NARROW]: { display: "none" },
  },
  next: {
    position: "absolute",
    top: "50%",
    right: `calc((${GUTTER} - ${ARROW}) / 2)`,
    transform: "translateY(-50%)",
    zIndex: 1,
    width: ARROW,
    minWidth: ARROW,
    height: ARROW,
    [NARROW]: { display: "none" },
  },
});

export function CardOverlay(props: { location: Location; children: ReactNode }) {
  const s = useStyles();
  const navigate = useNavigate();
  const panelRef = useRef<HTMLDivElement | null>(null);
  useSyncExternalStore(subscribe, () => version);
  const steppable = canStepIn(props.location);
  const list = steppable ? (activeList?.list ?? null) : null;
  const index = list ? list.selectedIndex : -1;
  const canStep = (d: number) =>
    Boolean(list) && index >= 0 && index + d >= 0 && index + d < (list?.rows.length ?? 0);
  const step = (d: number) => {
    if (!list || !canStep(d)) return;
    const row = list.rows[index + d];
    list.select(row);
    stepping = true;
    list.open(row);
    stepping = false;
  };
  const close = () => navigate(-1);

  useEffect(() => () => notifyDataChanged(), []);

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key !== "Escape" || e.defaultPrevented) return;
      const popups = [...document.querySelectorAll('[role="dialog"], [role="alertdialog"], [role="menu"], [role="listbox"]')];
      if (popups.some((el) => el !== panelRef.current)) return;
      navigate(-1);
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [navigate]);

  return (
    <div className={s.mask} onClick={(e) => e.target === e.currentTarget && close()}>
      {list && (
        <Button
          className={s.prev}
          shape="circular"
          icon={<ChevronLeftRegular />}
          aria-label="Previous record"
          disabled={!canStep(-1)}
          onClick={() => step(-1)}
        />
      )}
      <div ref={panelRef} className={s.panel} role="dialog" aria-modal="true">
        <InOverlayContext.Provider value={true}>
          <UNSAFE_RouteContext.Provider value={{ outlet: null, matches: [], isDataRoute: false }}>
            {props.children}
          </UNSAFE_RouteContext.Provider>
        </InOverlayContext.Provider>
      </div>
      {list && (
        <Button
          className={s.next}
          shape="circular"
          icon={<ChevronRightRegular />}
          aria-label="Next record"
          disabled={!canStep(1)}
          onClick={() => step(1)}
        />
      )}
    </div>
  );
}
