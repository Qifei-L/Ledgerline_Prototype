// The FactBox pane on the right (BC's FactBoxes): each box a collapsible section of label / value rows. A box with its
// own `source` follows the current row (a journal line's customer); the others read the page's record. The pane can be
// closed; whether it is open is remembered.
import { useEffect, useState } from "react";
import {
  Accordion, AccordionHeader, AccordionItem, AccordionPanel, Button, DrawerBody, DrawerHeader, DrawerHeaderTitle, InlineDrawer,
  Link, makeStyles, Spinner, Text, ToggleButton, tokens, Tooltip,
} from "@fluentui/react-components";
import { DismissRegular, PanelRightRegular } from "@fluentui/react-icons";
import { getData, text, type Row } from "./api";
import { cellText, fill, isNumeric, type FactBox, type Page } from "./desc";

const KEY = "ledgerline.factboxes.open";

/** Whether the pane is open (remembered; open by default). */
export function usePaneOpen(): [boolean, (v: boolean) => void] {
  const [open, setOpen] = useState(() => {
    try {
      return localStorage.getItem(KEY) !== "0";
    } catch {
      return true;
    }
  });
  const set = (v: boolean) => {
    setOpen(v);
    try {
      localStorage.setItem(KEY, v ? "1" : "0");
    } catch {
      // no storage: for this visit only
    }
  };
  return [open, set];
}

/** The bar's button that shows / hides the pane. */
export function PaneToggle({ open, set }: { open: boolean; set: (v: boolean) => void }) {
  return (
    <Tooltip content={open ? "隐藏详情窗格（BC：FactBox）" : "显示详情窗格（BC：FactBox）"} relationship="description">
      <ToggleButton size="small" appearance="subtle" checked={open} icon={<PanelRightRegular />} onClick={() => set(!open)}>详情</ToggleButton>
    </Tooltip>
  );
}

const useStyles = makeStyles({
  drawer: { width: "260px", backgroundColor: tokens.colorNeutralBackground2, borderLeft: `1px solid ${tokens.colorNeutralStroke2}` },
  head: { padding: `${tokens.spacingVerticalS} ${tokens.spacingHorizontalS} 0 ${tokens.spacingHorizontalM}` },
  body: { padding: `0 ${tokens.spacingHorizontalS} ${tokens.spacingVerticalM}` },
  box: { backgroundColor: tokens.colorNeutralBackground1, borderRadius: tokens.borderRadiusMedium, boxShadow: tokens.shadow2, marginTop: tokens.spacingVerticalS },
  panel: { margin: `0 ${tokens.spacingHorizontalM} ${tokens.spacingVerticalS}` },
  row: { display: "flex", gap: tokens.spacingHorizontalS, padding: "3px 0", borderBottom: `1px solid ${tokens.colorNeutralStroke3}` },
  label: { color: tokens.colorNeutralForeground3, flexShrink: 0, maxWidth: "58%" },
  value: { marginLeft: "auto", textAlign: "right", overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap", minWidth: 0 },
  num: { fontVariantNumeric: "tabular-nums" },
  strong: { fontWeight: tokens.fontWeightSemibold },
  muted: { color: tokens.colorNeutralForeground3, display: "block", padding: "4px 0" },
});

type State = { kind: "empty" } | { kind: "loading" } | { kind: "ok"; data: Row } | { kind: "error"; message: string };

/** The data a box shows: the context itself, or its source read for the context (once the cursor rests a moment). */
function useBoxData(box: FactBox, ctx: Row, version: unknown): State {
  const ok = !box.when || Object.entries(box.when).every(([k, v]) => text(ctx[k]) === v);
  const params = box.source ? fill(box.source.params, ctx) : {};
  const blank = !ok || Object.values(params).some((v) => v.trim() === "");
  const key = box.source && !blank ? JSON.stringify([box.source.name, params]) : "";
  const [state, setState] = useState<State>({ kind: "empty" });
  useEffect(() => {
    if (!box.source) return;
    if (!key) return setState({ kind: "empty" });
    let live = true;
    const h = setTimeout(() => {
      setState((s) => (s.kind === "ok" ? s : { kind: "loading" }));
      getData(box.source!.name, params).then(
        (j) => { if (live) setState({ kind: "ok", data: (j?.record ?? j?.rows?.[0] ?? {}) as Row }); },
        (e) => { if (live) setState({ kind: "error", message: (e as Error).message }); },
      );
    }, 250);
    return () => { live = false; clearTimeout(h); };
  }, [key, version]);
  return box.source ? state : { kind: "ok", data: ctx };
}

function Box({ box, ctx, version }: { box: FactBox; ctx: Row; version: unknown }) {
  const s = useStyles();
  const st = useBoxData(box, ctx, version);
  let content;
  if (st.kind === "empty") content = <Text className={s.muted}>{box.empty ?? "没有可显示的内容。"}</Text>;
  else if (st.kind === "loading") content = <Spinner size="extra-tiny" label="正在读取…" />;
  else if (st.kind === "error") content = <Text className={s.muted}>{st.message}</Text>;
  else {
    const rows = box.rows.filter((c) => !(c.hideIfEmpty && text(st.data[c.key]) === ""));
    content = (
      <>
        {rows.map((c) => {
          const v = cellText(c, st.data);
          return (
            <div key={c.key} className={s.row} title={c.hint}>
              <Text className={s.label}>{c.title}</Text>
              <Text className={`${s.value} ${isNumeric(c) ? s.num : ""} ${c.strong ? s.strong : ""}`} title={v}>{v}</Text>
            </div>
          );
        })}
        {box.links?.map((l) => <Link key={l.title} disabled title="网页版还没有这一页" className={s.muted}>{l.title}</Link>)}
        {box.note && <Text size={200} className={s.muted}>{box.note}</Text>}
      </>
    );
  }
  const title = <Text weight="semibold">{box.title}</Text>;
  return (
    <AccordionItem value={box.key} className={s.box}>
      <AccordionHeader size="small" expandIconPosition="end">
        {box.hint ? <Tooltip content={box.hint} relationship="description">{title}</Tooltip> : title}
      </AccordionHeader>
      <AccordionPanel className={s.panel}>{content}</AccordionPanel>
    </AccordionItem>
  );
}

/** The pane. `ctx`: what the boxes read (the current row, then the page's record and filters); `version` re-reads. */
/** A section filled by the page itself (e.g. the current line's names and the batch balances, BC's journal footer). */
export interface LocalBox { key: string; title: string; rows: { label: string; value: string; num?: boolean; hint?: string }[] }

function Local({ box }: { box: LocalBox }) {
  const s = useStyles();
  return (
    <AccordionItem value={box.key} className={s.box}>
      <AccordionHeader size="small" expandIconPosition="end"><Text weight="semibold">{box.title}</Text></AccordionHeader>
      <AccordionPanel className={s.panel}>
        {box.rows.map((r) => (
          <div key={r.label} className={s.row} title={r.hint}>
            <Text className={s.label}>{r.label}</Text>
            <Text className={`${s.value} ${r.num ? s.num : ""}`} title={r.value}>{r.value}</Text>
          </div>
        ))}
      </AccordionPanel>
    </AccordionItem>
  );
}

export function FactBoxPane({ page, ctx, open, setOpen, version, local }: { page: Page; ctx: Row; open: boolean; setOpen: (v: boolean) => void; version?: unknown; local?: LocalBox }) {
  const s = useStyles();
  const boxes = page.factboxes ?? [];
  if (!boxes.length && !local) return null;
  return (
    <InlineDrawer open={open} position="end" className={s.drawer}>
      <DrawerHeader className={s.head}>
        <DrawerHeaderTitle action={<Button appearance="subtle" size="small" aria-label="隐藏详情窗格" icon={<DismissRegular />} onClick={() => setOpen(false)} />}>
          <Text weight="semibold" size={400}>详情</Text>
        </DrawerHeaderTitle>
      </DrawerHeader>
      <DrawerBody className={s.body}>
        <Accordion multiple collapsible defaultOpenItems={[...(local ? [local.key] : []), ...boxes.map((b) => b.key)]}>
          {local && <Local box={local} />}
          {boxes.map((b) => <Box key={b.key} box={b} ctx={ctx} version={version} />)}
        </Accordion>
      </DrawerBody>
    </InlineDrawer>
  );
}
