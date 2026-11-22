// 核销 (Zoho-style receipt application): the receipt journal's one 核销 cell opens this dialog over the row's customer's open
// entries. Tick an entry (本次核销 = its remaining, less the payment discount when the row's date is within the discount date),
// type 本次核销 (part of it; 0 unticks), or 「按日期自动分配」 the row's 收款金额 oldest first. Same-direction entries (credit memos,
// earlier payments) can be shown and ticked to net them. 「确定」 hands the result to the grid, which writes it with the row:
// one whole document as 核销单据编号 (Applies-to Doc. No.), anything else as marks with amounts (Applies-to ID, as 核销分录).
import Decimal from "decimal.js";
import { useEffect, useMemo, useState } from "react";
import {
  Button, Checkbox, Dialog, DialogActions, DialogBody, DialogContent, DialogSurface, DialogTitle, makeStyles, MessageBar, MessageBarBody,
  Spinner, Switch, Table, TableBody, TableCell, TableHeader, TableHeaderCell, TableRow, Text, tokens, Tooltip,
} from "@fluentui/react-components";
import { getData, text, type Row } from "./api";
import { fmtMoney, parseAmount } from "./desc";

/** A mark: the entry and how much of it is applied, in the entry's terms (positive; its whole remaining = all of it). */
export interface ApplyMark {
  entryNo: number;
  amountToApply: string;
}

/** What the dialog decided: marks (Applies-to ID) or one whole document (docNo), and for the cell 「3 张 · 3,500.00」. */
export interface Applied {
  entries: ApplyMark[];
  docNo: string;
  count: number;
  first: string;
  /** 核销合计: what the row's amount pays (less discounts; same-direction entries netted). */
  total: string;
}

/** The grid row as the dialog reads it. */
export interface ApplyCtx {
  accountType: string;
  accountNo: string;
  accountName: string;
  documentType: string;
  /** yyyy-mm-dd: the payment discount is still possible up to its date. */
  postingDate: string;
  /** 收款金额 as shown (positive); null when blank. */
  amount: Decimal | null;
  current: { entries: ApplyMark[]; docNo: string };
}

interface Cand {
  entryNo: number;
  documentType: string;
  documentNo: string;
  postingDate: string;
  dueDate: string;
  currency: string;
  remaining: Decimal;
  disc: Decimal;
  same: boolean;
}

interface Mark {
  on: boolean;
  text: string;
}

const ZERO = new Decimal(0);
const num = (t: string) => {
  const n = parseAmount(t);
  return n ? n : ZERO;
};

const useStyles = makeStyles({
  surface: { width: "860px", maxWidth: "94vw", fontSize: "12px" },
  title: { fontSize: "14px" },
  bar: { display: "flex", alignItems: "center", gap: "12px", marginBottom: "6px" },
  grow: { flexGrow: 1 },
  scroll: { maxHeight: "48vh", overflow: "auto", border: `1px solid ${tokens.colorNeutralStroke2}` },
  table: { tableLayout: "auto", width: "100%" },
  cell: { whiteSpace: "nowrap", paddingLeft: "6px", paddingRight: "6px", fontSize: "12px" },
  num: { textAlign: "right", "& .fui-TableHeaderCell__button": { justifyContent: "flex-end" } },
  muted: { color: tokens.colorNeutralForeground3 },
  amt: {
    width: "110px", font: "inherit", textAlign: "right", padding: "2px 5px", height: "22px", boxSizing: "border-box",
    border: `1px solid ${tokens.colorNeutralStroke1}`, borderRadius: tokens.borderRadiusSmall, background: tokens.colorNeutralBackground1,
    color: "inherit", outline: "none", ":focus": { borderBottomColor: tokens.colorBrandStroke1, borderBottomWidth: "2px" },
  },
  bad: { borderBottomColor: tokens.colorPaletteRedBorderActive, borderBottomWidth: "2px" },
  foot: { display: "grid", gridTemplateColumns: "repeat(4, auto)", justifyContent: "end", columnGap: "28px", rowGap: "2px", marginTop: "8px" },
  fl: { color: tokens.colorNeutralForeground3, textAlign: "right" },
  fv: { textAlign: "right", fontWeight: tokens.fontWeightSemibold, fontVariantNumeric: "tabular-nums" },
  warn: { marginTop: "6px" },
  hint: { padding: "12px 0" },
});

export function ApplyDialog({ ctx, onOk, onCancel }: { ctx: ApplyCtx; onOk: (a: Applied, amount: Decimal | null) => void; onCancel: () => void }) {
  const s = useStyles();
  const party = ctx.accountType === "客户" || ctx.accountType === "供应商";
  const [cands, setCands] = useState<Cand[] | null>(null);
  const [err, setErr] = useState("");
  const [marks, setMarks] = useState<Record<number, Mark>>({});
  const [init, setInit] = useState<Record<number, Mark>>({});
  const [showSame, setShowSame] = useState(false);

  useEffect(() => {
    if (!ctx.accountNo || !party) return;
    getData("journal-apply-docs", { accountType: ctx.accountType, accountNo: ctx.accountNo, documentType: ctx.documentType, all: "true" }).then((j) => {
      const list: Cand[] = ((j?.rows ?? []) as Row[]).map((r) => {
        const same = r.sameDirection === true;
        const dd = text(r.pmtDiscDate);
        const rem = new Decimal(text(r.remaining) || 0);
        return {
          entryNo: Number(r.entryNo), documentType: text(r.documentType), documentNo: text(r.documentNo), postingDate: text(r.postingDate),
          dueDate: text(r.dueDate), currency: text(r.currency), remaining: rem, same,
          disc: !same && dd && ctx.postingDate && ctx.postingDate <= dd ? Decimal.min(new Decimal(text(r.remPmtDisc) || 0), rem) : ZERO,
        };
      });
      // The row's application as it stands: marks (an amount of 0 or the whole remaining = all of it) or one document.
      const m: Record<number, Mark> = {};
      const full = (c: Cand) => (c.same ? c.remaining : c.remaining.minus(c.disc));
      for (const e of ctx.current.entries) {
        const c = list.find((x) => x.entryNo === e.entryNo);
        if (!c) continue;
        const a = num(e.amountToApply);
        m[c.entryNo] = { on: true, text: fmtMoney(a.isZero() || a.gte(c.remaining) ? full(c) : a) };
      }
      // 核销单据编号 applies what the row's amount pays of the document (BC: a smaller amount = part of it).
      if (!ctx.current.entries.length && ctx.current.docNo)
        for (const c of list)
          if (c.documentNo === ctx.current.docNo && !c.same) m[c.entryNo] = { on: true, text: fmtMoney(ctx.amount ? Decimal.min(full(c), ctx.amount) : full(c)) };
      setCands(list);
      setMarks(m);
      setInit(m);
      setShowSame(list.some((c) => c.same && m[c.entryNo]?.on));
    }, (e) => setErr(`读不到未结清分录：${(e as Error).message}`));
  }, []);

  const shown = (cands ?? []).filter((c) => showSame || !c.same);
  const anyDisc = shown.some((c) => !c.disc.isZero());
  const anyCur = shown.some((c) => c.currency);
  const full = (c: Cand) => (c.same ? c.remaining : c.remaining.minus(c.disc));
  const cash = (c: Cand) => (marks[c.entryNo]?.on ? num(marks[c.entryNo].text) : ZERO);
  /** Paid in full: 本次核销 reaches the remaining less the discount (the discount is then taken). */
  const isFull = (c: Cand) => cash(c).gte(full(c));
  const over = (c: Cand) => cash(c).gt(c.remaining) || parseAmount(marks[c.entryNo]?.text ?? "") === undefined;

  const sum = (m: Record<number, Mark>) =>
    (cands ?? []).reduce((t, c) => (m[c.entryNo]?.on ? t.plus(c.same ? num(m[c.entryNo].text).neg() : num(m[c.entryNo].text)) : t), ZERO);
  const total = useMemo(() => sum(marks), [marks, cands]);
  const prevTotal = useMemo(() => sum(init), [init, cands]);
  const disc = (cands ?? []).reduce((t, c) => (marks[c.entryNo]?.on && !c.same && isFull(c) ? t.plus(Decimal.max(c.remaining.minus(cash(c)), 0)) : t), ZERO);
  // The row's amount follows the application while it is blank or what the old application called for.
  const follows = ctx.amount === null || ctx.amount.eq(prevTotal);
  const receipt = follows && !total.isZero() ? total : ctx.amount ?? ZERO;
  const left = receipt.minus(total);
  const bad = shown.filter((c) => marks[c.entryNo]?.on && over(c));

  const set = (c: Cand, m: Mark) => setMarks((x) => ({ ...x, [c.entryNo]: m }));
  const tick = (c: Cand, on: boolean) => set(c, { on, text: on ? fmtMoney(full(c)) : "" });
  const type = (c: Cand, t: string) => {
    const n = parseAmount(t);
    set(c, { on: n === undefined || (n !== null && !n.isZero()), text: t });
  };
  const tidy = (c: Cand) => {
    const m = marks[c.entryNo];
    const n = m && parseAmount(m.text);
    if (m && n) set(c, { on: !n.isZero(), text: n.isZero() ? "" : fmtMoney(n) });
  };

  /** 按日期自动分配: the row's amount (with the ticked same-direction entries netted in) over the other direction, oldest first. */
  function distribute() {
    if (!cands || ctx.amount === null) return;
    let rest = ctx.amount.plus(cands.filter((c) => c.same && marks[c.entryNo]?.on).reduce((t, c) => t.plus(cash(c)), ZERO));
    const next: Record<number, Mark> = {};
    for (const c of cands) if (c.same && marks[c.entryNo]?.on) next[c.entryNo] = marks[c.entryNo];
    const opp = cands.filter((c) => !c.same).sort((a, b) => a.postingDate.localeCompare(b.postingDate) || a.entryNo - b.entryNo);
    for (const c of opp) {
      if (rest.lte(0)) break;
      const take = Decimal.min(rest, full(c));
      next[c.entryNo] = { on: true, text: fmtMoney(take) };
      rest = rest.minus(take);
    }
    setMarks(next);
  }

  function ok() {
    if (!cands) return;
    const on = cands.filter((c) => marks[c.entryNo]?.on && !cash(c).isZero());
    const unchanged = JSON.stringify(on.map((c) => [c.entryNo, cash(c).toString()]))
      === JSON.stringify(cands.filter((c) => init[c.entryNo]?.on).map((c) => [c.entryNo, num(init[c.entryNo].text).toString()]));
    if (unchanged) return onCancel();
    // One whole document of the other direction: 核销单据编号; else marks, each with what it applies (whole = its remaining).
    const one = on.length === 1 && !on[0].same && isFull(on[0]) && cands.filter((c) => c.documentNo === on[0].documentNo).length === 1;
    const a: Applied = {
      entries: one ? [] : on.map((c) => ({ entryNo: c.entryNo, amountToApply: (!c.same && isFull(c) ? c.remaining : cash(c)).toString() })),
      docNo: one ? on[0].documentNo : "",
      count: on.length,
      first: on[0]?.documentNo ?? "",
      total: total.toString(),
    };
    onOk(a, follows && !total.isZero() ? total : null);
  }

  const title = `核销 · ${ctx.accountName || ctx.accountNo || "（未选账户）"}`;
  const hint = !ctx.accountNo ? "先选账户" : !party ? `只有客户、供应商的行能核销（这一行的账户类型是「${ctx.accountType || "空"}」）` : "";
  const cls = (n?: boolean) => s.cell + (n ? " " + s.num : "");

  return (
    <Dialog open modalType="modal" onOpenChange={(_, d) => { if (!d.open) onCancel(); }}>
      <DialogSurface className={s.surface} aria-label={title}>
        <DialogBody>
          <DialogTitle className={s.title}>{title}</DialogTitle>
          <DialogContent>
            {hint ? <Text className={s.hint} block>{hint}</Text>
              : err ? <MessageBar intent="error"><MessageBarBody>{err}</MessageBarBody></MessageBar>
              : !cands ? <Spinner size="extra-tiny" label="正在读取未结清分录…" />
              : (
                <>
                  <div className={s.bar}>
                    <Tooltip content={ctx.amount === null ? "先在行上填收款金额，再按日期分配" : "把收款金额按日期从早到晚分配到发票上，最后一张可能只核销一部分"} relationship="description">
                      <Button size="small" disabled={ctx.amount === null} onClick={distribute}>按日期自动分配</Button>
                    </Tooltip>
                    <span className={s.grow} />
                    <Switch label="也显示同方向的分录" checked={showSame}
                      onChange={(_, d) => {
                        setShowSame(d.checked);
                        if (!d.checked) setMarks((x) => Object.fromEntries(Object.entries(x).filter(([no]) => !cands.find((c) => c.entryNo === +no)?.same)));
                      }} />
                  </div>
                  {!shown.length ? <Text className={s.hint} block>这个{ctx.accountType}没有可以核销的未结清分录。</Text> : (
                    <div className={s.scroll}>
                      <Table size="extra-small" className={s.table} aria-label="未结清分录">
                        <TableHeader>
                          <TableRow>
                            <TableHeaderCell className={s.cell} style={{ width: 32 }} aria-label="选中" />
                            <TableHeaderCell className={cls()}>单据类型</TableHeaderCell>
                            <TableHeaderCell className={cls()}>单据编号</TableHeaderCell>
                            <TableHeaderCell className={cls()}>日期</TableHeaderCell>
                            <TableHeaderCell className={cls()}>到期日</TableHeaderCell>
                            {anyCur && <TableHeaderCell className={cls()}>币种</TableHeaderCell>}
                            <TableHeaderCell className={cls(true)}>剩余金额</TableHeaderCell>
                            {anyDisc && <TableHeaderCell className={cls(true)}>可享折扣</TableHeaderCell>}
                            <TableHeaderCell className={cls(true)}>本次核销</TableHeaderCell>
                          </TableRow>
                        </TableHeader>
                        <TableBody>
                          {shown.map((c) => {
                            const m = marks[c.entryNo];
                            const mute = c.same ? " " + s.muted : "";
                            return (
                              <TableRow key={c.entryNo} data-entry={c.documentNo}>
                                <TableCell className={s.cell}>
                                  <Checkbox size="medium" checked={!!m?.on} aria-label={`核销 ${c.documentNo}`} onChange={(_, d) => tick(c, !!d.checked)} />
                                </TableCell>
                                <TableCell className={cls() + mute}>{c.documentType || "（无类型）"}</TableCell>
                                <TableCell className={cls() + mute}>{c.documentNo}</TableCell>
                                <TableCell className={cls() + mute}>{c.postingDate}</TableCell>
                                <TableCell className={cls() + mute}>{c.dueDate}</TableCell>
                                {anyCur && <TableCell className={cls() + mute}>{c.currency || "本位币"}</TableCell>}
                                <TableCell className={cls(true) + mute}>{fmtMoney(c.same ? c.remaining.neg() : c.remaining)}</TableCell>
                                {anyDisc && <TableCell className={cls(true) + mute}>{c.disc.isZero() ? "" : fmtMoney(c.disc)}</TableCell>}
                                <TableCell className={cls(true)}>
                                  <input className={s.amt + (m?.on && over(c) ? " " + s.bad : "")} value={m?.text ?? ""} inputMode="decimal" spellCheck={false}
                                    aria-label={`${c.documentNo} 本次核销`} title={m?.on && over(c) ? `不能大于剩余金额 ${fmtMoney(c.remaining)}` : ""}
                                    onChange={(e) => type(c, e.target.value)} onBlur={() => tidy(c)} />
                                </TableCell>
                              </TableRow>
                            );
                          })}
                        </TableBody>
                      </Table>
                    </div>
                  )}
                  <div className={s.foot} role="group" aria-label="核销合计">
                    <span className={s.fl}>收款金额{follows && !total.isZero() ? "（跟随核销合计）" : ""}</span>
                    <span className={s.fv} data-foot="receipt">{fmtMoney(receipt)}</span>
                    <span className={s.fl}>核销合计</span>
                    <span className={s.fv} data-foot="total">{fmtMoney(total)}</span>
                    <span className={s.fl}>折扣</span>
                    <span className={s.fv} data-foot="disc">{fmtMoney(disc)}</span>
                    <span className={s.fl}>剩余未核销（成为预收款）</span>
                    <span className={s.fv} data-foot="left">{fmtMoney(left)}</span>
                  </div>
                  {left.lt(0) && (
                    <MessageBar intent="warning" className={s.warn}>
                      <MessageBarBody>核销合计 {fmtMoney(total)} 大于收款金额 {fmtMoney(receipt)}：少核销一些，或先改行上的收款金额。</MessageBarBody>
                    </MessageBar>
                  )}
                  {total.lt(0) && (
                    <MessageBar intent="warning" className={s.warn}>
                      <MessageBarBody>同方向的分录比发票多：核销合计是负数，这一行不能这样核销。</MessageBarBody>
                    </MessageBar>
                  )}
                  {!!bad.length && (
                    <MessageBar intent="error" className={s.warn}>
                      <MessageBarBody>{bad.map((c) => c.documentNo).join("、")} 的本次核销看不懂或大于剩余金额。</MessageBarBody>
                    </MessageBar>
                  )}
                </>
              )}
          </DialogContent>
          <DialogActions>
            {!hint && <Button appearance="primary" size="small" disabled={!cands || !!bad.length || total.lt(0)} onClick={ok}>确定</Button>}
            <Button size="small" onClick={onCancel}>{hint ? "关闭" : "取消"}</Button>
          </DialogActions>
        </DialogBody>
      </DialogSurface>
    </Dialog>
  );
}
