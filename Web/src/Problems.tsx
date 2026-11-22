// The entry grid's problems in three layers (Excel data validation / AG Grid cell tips, Access / SAP row status, Fiori
// message popover): the reason on the cell, a status mark per row, and a count in the page head that lists them all.
import { useState } from "react";
import {
  Button, makeStyles, Popover, PopoverSurface, PopoverTrigger, Spinner, Text, tokens, Tooltip,
} from "@fluentui/react-components";
import { CheckmarkFilled, CircleSmallFilled, ErrorCircleFilled, WarningFilled } from "@fluentui/react-icons";

/** One problem: a cell (row 1-based, column title) or the page (row 0). */
export interface Problem {
  row: number;
  col: string;
  msg: string;
  /** The cell to put the keyboard in (data-cell), when there is one. */
  cell: string | null;
}

const useStyles = makeStyles({
  warn: { color: tokens.colorStatusWarningForeground3, ":hover": { color: tokens.colorStatusWarningForeground3 } },
  warnIcon: { color: tokens.colorStatusWarningForeground1 },
  surface: { padding: `${tokens.spacingVerticalS} ${tokens.spacingHorizontalXS}`, maxWidth: "600px", maxHeight: "60vh", overflowY: "auto" },
  head: { display: "block", padding: `0 ${tokens.spacingHorizontalS} ${tokens.spacingVerticalXS}` },
  list: { listStyle: "none", margin: 0, padding: 0 },
  item: {
    display: "flex", gap: tokens.spacingHorizontalS, alignItems: "flex-start", width: "100%", textAlign: "left", border: 0,
    background: "none", font: "inherit", color: tokens.colorNeutralForeground1, padding: `5px ${tokens.spacingHorizontalS}`,
    borderRadius: tokens.borderRadiusMedium, cursor: "pointer",
    ":hover": { backgroundColor: tokens.colorNeutralBackground1Hover },
    ":focus-visible": { outline: `2px solid ${tokens.colorStrokeFocus2}` },
  },
  where: { color: tokens.colorNeutralForeground3, whiteSpace: "nowrap" },
  bad: { color: tokens.colorStatusDangerForeground1, flexShrink: 0, marginTop: "2px" },
  tip: {
    display: "flex", gap: "6px", alignItems: "flex-start", maxWidth: "360px", padding: "5px 9px", pointerEvents: "none",
    fontSize: tokens.fontSizeBase200, lineHeight: tokens.lineHeightBase200,
  },
  rowTip: { margin: 0, paddingLeft: "16px" },
  mark: { display: "inline-flex", fontSize: "14px", verticalAlign: "middle" },
  dirty: { color: tokens.colorNeutralForeground3 },
  saved: { color: tokens.colorStatusSuccessForeground1 },
});

const where = (p: Problem) => (p.row ? `第 ${p.row} 行 · ${p.col}：` : "");

/** The page head's 「⚠ N 个问题」: only when there are problems; each one takes the keyboard to its cell. */
export function ProblemsButton({ list, onGo }: { list: Problem[]; onGo: (p: Problem) => void }) {
  const s = useStyles();
  const [open, setOpen] = useState(false);
  if (!list.length) return null;
  return (
    <Popover open={open} onOpenChange={(_, d) => setOpen(d.open)} positioning="below-end" withArrow>
      <PopoverTrigger disableButtonEnhancement>
        <Button appearance="subtle" size="small" className={s.warn} icon={<WarningFilled className={s.warnIcon} />} data-problems>
          {list.length} 个问题
        </Button>
      </PopoverTrigger>
      <PopoverSurface className={s.surface} aria-label="问题">
        <Text weight="semibold" className={s.head}>{list.length} 个问题，点一条跳到那一格</Text>
        <ul className={s.list}>
          {list.map((p, i) => (
            <li key={i}>
              <button type="button" className={s.item} onClick={() => { setOpen(false); onGo(p); }}>
                <ErrorCircleFilled className={s.bad} />
                <span><span className={s.where}>{where(p)}</span>{p.msg}</span>
              </button>
            </li>
          ))}
        </ul>
      </PopoverSurface>
    </Popover>
  );
}

/** The reason under the mouse or the keyboard: a small surface above the cell (the picker opens below it); it never
 *  takes the keyboard. */
export function CellTip({ target, msg }: { target: HTMLElement | null | undefined; msg: string }) {
  const s = useStyles();
  if (!target || !msg) return null;
  return (
    <Popover open positioning={{ target, position: "above", align: "start", offset: 6 }} withArrow size="small" unstable_disableAutoFocus>
      <PopoverSurface className={s.tip} role="tooltip" data-cell-tip>
        <ErrorCircleFilled className={s.bad} />
        <span>{msg}</span>
      </PopoverSurface>
    </Popover>
  );
}

export type RowState = "none" | "dirty" | "saving" | "saved" | "error";

/** The narrow first column: nothing, a grey dot (typed, not saved), a spinner, a check that fades, or the error mark. */
export function RowStatus({ state, problems }: { state: RowState; problems: Problem[] }) {
  const s = useStyles();
  switch (state) {
    case "none":
      return null;
    case "saving":
      return <Spinner size="extra-tiny" aria-label="正在保存" className={s.mark} />;
    case "saved":
      return <span className={"rs-saved " + s.mark + " " + s.saved} aria-label="已保存"><CheckmarkFilled /></span>;
    case "dirty":
      return (
        <Tooltip content="已修改，离开这一行时保存" relationship="label">
          <span className={s.mark + " " + s.dirty}><CircleSmallFilled /></span>
        </Tooltip>
      );
    case "error":
      return (
        <Tooltip relationship="description" withArrow positioning="after"
          content={<ul className={s.rowTip}>{problems.map((p, i) => <li key={i}>{p.col}：{p.msg}</li>)}</ul>}>
          <span className={s.mark + " " + s.bad} data-row-error><ErrorCircleFilled /></span>
        </Tooltip>
      );
  }
}
