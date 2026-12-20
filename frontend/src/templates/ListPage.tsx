import { useEffect, useMemo, useState, type ReactNode } from "react";
import { SearchBox, ToolbarButton, buttonClassNames, makeStyles, tokens } from "@fluentui/react-components";
import { FilterRegular, InfoRegular, SearchRegular } from "@fluentui/react-icons";
import { useSession } from "../session";
import { ActionBar, type Action, type ActionGroup, type ListViewOption } from "./parts/ActionBar";
import { useFactBoxToggle } from "./parts/FactBox";
import { FilterPane, type FilterDef } from "./parts/FilterPane";
import { IconButton, ShareMenu } from "./parts/PageChrome";
import { PageHeader } from "./parts/PageHeader";
import { usePageKind } from "../shell/pageKind";
import { OverlayListScope } from "../shell/cardOverlay";
import { useLocation } from "react-router-dom";
import type { PagedList } from "../lib/usePagedList";
import { Body, LoadState, PageSurface } from "./Layout";

const useStyles = makeStyles({
  search: {
    fontWeight: tokens.fontWeightRegular,
    [`& .${buttonClassNames.icon}`]: { color: tokens.colorBrandForeground1 },
  },
  box: { width: "220px" },
  withFilter: {
    display: "flex",
    alignItems: "stretch",
    columnGap: tokens.spacingHorizontalM,
  },
  content: {
    flexGrow: 1,
    minWidth: 0,
  },
});

export function ListPage(props: {
  caption: string;
  title?: string;
  pageKey?: string;
  views?: ListViewOption[];
  activeView?: string;
  onSelectView?: (id: string) => void;
  filterDefs?: FilterDef[];
  filters?: Record<string, string>;
  onFiltersChange?: (next: Record<string, string>) => void;
  onExportExcel?: () => void;
  quick?: Action[];
  groups?: ActionGroup[];
  search?: { value: string; onChange: (value: string) => void };
  list?: PagedList<unknown>;
  loading?: boolean;
  error?: string | null;
  onRetry?: () => void;
  factbox?: ReactNode;
  children: ReactNode;
}) {
  const s = useStyles();
  usePageKind("list");
  const { pathname } = useLocation();
  const { activeBook, bookPreferences, patchBookPreferences } = useSession();
  const [searching, setSearching] = useState(false);
  const [filterOpen, setFilterOpen] = useState(false);
  const hasFactBox = Boolean(props.factbox);
  const factboxToggle = useFactBoxToggle(hasFactBox);

  const list = props.list;
  const filters = props.filters ?? list?.filters;
  const onFiltersChange = props.onFiltersChange ?? list?.setFilters;
  const loading = props.loading ?? (list ? list.loading && list.rows.length === 0 : false);
  const error = props.error ?? list?.error ?? null;
  const hasFilters = Boolean(props.filterDefs && props.filterDefs.length > 0 && onFiltersChange);
  const savedViews = useMemo(
    () => (props.pageKey ? (bookPreferences?.saved_views?.[props.pageKey] ?? []) : []),
    [bookPreferences?.saved_views, props.pageKey],
  );

  const allViews: ListViewOption[] = useMemo(() => {
    const base = props.views ?? [];
    if (base.length === 0 && savedViews.length === 0) return [];
    const builtIn = base.length > 0 ? base : [{ id: "all", label: "All" }];
    const custom = savedViews.map((v) => ({ id: `saved:${v.id}`, label: v.name, custom: true }));
    return [...builtIn, ...custom];
  }, [props.views, savedViews]);

  useEffect(() => {
    if (!hasFilters) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.shiftKey && e.key === "F3") {
        e.preventDefault();
        setFilterOpen((v) => !v);
      }
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [hasFilters]);

  const handleSelectView = (id: string) => {
    if (id.startsWith("saved:")) {
      const svId = id.slice("saved:".length);
      const sv = savedViews.find((v) => v.id === svId);
      if (sv && onFiltersChange) {
        const next: Record<string, string> = {};
        for (const [k, v] of Object.entries(sv.query ?? {})) {
          if (typeof v === "string") next[k] = v;
        }
        onFiltersChange(next);
      }
    }
    props.onSelectView?.(id);
  };

  const handleSaveView = (name: string) => {
    if (!props.pageKey || !activeBook) return;
    const id = crypto.randomUUID ? crypto.randomUUID() : String(Date.now());
    const next = [...savedViews, { id, name, query: { ...(filters ?? {}) } }];
    void patchBookPreferences(activeBook, { saved_views: { [props.pageKey]: next } }).catch(() => undefined);
    props.onSelectView?.(`saved:${id}`);
  };

  const handleDeleteView = (viewId: string) => {
    if (!props.pageKey || !activeBook || !viewId.startsWith("saved:")) return;
    const svId = viewId.slice("saved:".length);
    const next = savedViews.filter((v) => v.id !== svId);
    void patchBookPreferences(activeBook, { saved_views: { [props.pageKey]: next } }).catch(() => undefined);
    if (props.activeView === viewId) props.onSelectView?.(props.views?.[0]?.id ?? "all");
  };

  const activeFilterCount = Object.values(filters ?? {}).filter((v) => v !== "").length;
  const search = props.search ?? (list ? { value: list.search, onChange: list.setSearch } : undefined);
  const lead = search ? (
    searching || search.value !== "" ? (
      <SearchBox
        className={s.box}
        size="small"
        appearance="filled-lighter"
        autoFocus
        placeholder="Search"
        value={search.value}
        onChange={(_, d) => search.onChange(d.value)}
        onBlur={() => setSearching(false)}
      />
    ) : (
      <ToolbarButton className={s.search} icon={<SearchRegular />} onClick={() => setSearching(true)}>
        Search
      </ToolbarButton>
    )
  ) : undefined;

  return (
    <OverlayListScope path={pathname}>
    <PageSurface tone="list" header={<PageHeader caption={props.caption} />}>
      <ActionBar
        title={props.title}
        views={allViews.length > 0 ? allViews : undefined}
        activeView={props.activeView}
        onSelectView={allViews.length > 0 ? handleSelectView : undefined}
        onDeleteView={props.pageKey ? handleDeleteView : undefined}
        lead={lead}
        quick={props.quick}
        groups={props.groups}
        end={
          <>
            <ShareMenu excel={Boolean(props.onExportExcel)} onExcel={props.onExportExcel} />
            {hasFilters && (
              <IconButton
                label={filterOpen ? "Hide filter pane (Shift+F3)" : "Show filter pane (Shift+F3)"}
                icon={<FilterRegular />}
                active={filterOpen || activeFilterCount > 0}
                onClick={() => setFilterOpen((v) => !v)}
              />
            )}
            {hasFactBox && (
              <IconButton
                label={factboxToggle.open ? "Hide FactBox pane (Alt+F2)" : "Show FactBox pane (Alt+F2)"}
                icon={<InfoRegular />}
                active={factboxToggle.open}
                onClick={factboxToggle.toggle}
              />
            )}
          </>
        }
      />
      {loading || error ? (
        <LoadState loading={loading} error={error} onRetry={props.onRetry ?? list?.reload} />
      ) : (
        <Body factbox={factboxToggle.open ? props.factbox : undefined}>
          {hasFilters && filterOpen ? (
            <div className={s.withFilter}>
              <FilterPane
                title={props.title ?? props.caption}
                defs={props.filterDefs ?? []}
                values={filters ?? {}}
                onChange={(next) => onFiltersChange?.(next)}
                onReset={() => onFiltersChange?.({})}
                onSaveView={props.pageKey ? handleSaveView : undefined}
                onClose={() => setFilterOpen(false)}
              />
              <div className={s.content}>{props.children}</div>
            </div>
          ) : (
            props.children
          )}
        </Body>
      )}
    </PageSurface>
    </OverlayListScope>
  );
}
