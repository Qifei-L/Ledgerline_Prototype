import { useEffect, useState } from "react";
import {
  Button,
  Dialog,
  DialogActions,
  DialogBody,
  DialogContent,
  DialogSurface,
  DialogTitle,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import { inventoryApi } from "../../api/inventory";
import type { TaxTypeTotal } from "../../api/trade";
import { isDecimal, lineAmount, percentOf, subtractDecimals, sumDecimals } from "../../lib/decimal";
import { amount, label } from "../../lib/format";
import type { TaxCalcType } from "../../api/tax";
import { CALC_TYPE_TEXT } from "../../lib/taxSetup";
import { CellText } from "../../templates/parts/Cells";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FastTab } from "../../templates/parts/FastTab";
import { FieldGrid, TextField } from "../../templates/parts/Field";
import { ErrorBanner } from "../../templates/parts/UiStates";

const useStyles = makeStyles({
  surface: { maxWidth: "880px", width: "92vw" },
  body: { display: "grid", rowGap: tokens.spacingVerticalM },
});

export interface StatisticsLine {
  item: number | null;
  quantity: string;
  unit_price: string;
  discount_pct: string;
  net_weight?: string | null;
  gross_weight?: string | null;
  unit_volume?: string | null;
}

const mul = (a: string, b: string) => lineAmount(a || "0", b || "0", "0", 5);
const isSet = (v: string | null | undefined) => v !== null && v !== undefined && /[1-9]/.test(v);

export function DocumentStatisticsDialog(props: {
  open: boolean;
  book: string;
  title: string;
  side: "sales" | "purchase";
  party: string;
  currency: string;
  lines: StatisticsLine[];
  invoiceDiscount: string;
  totalNet: string | null;
  totalVat: string | null;
  totalGross: string | null;
  toLcy: (value: string) => string | null;
  balance: string | null;
  creditLimit: string | null;
  taxLines: TaxTypeTotal[] | null;
  taxError: string | null;
  allowVatDifference: boolean;
  onVatAmount: (taxType: string, vatDifference: string) => void;
  onClose: () => void;
}) {
  const s = useStyles();
  const [costs, setCosts] = useState<Map<number, string> | null>(null);
  const [typing, setTyping] = useState<Record<string, string>>({});
  const taxLines = props.taxLines ?? [];
  const lineKey = (r: TaxTypeTotal) => `${r.tax_type}|${r.positive ? "+" : "-"}`;
  const editable = (r: TaxTypeTotal) =>
    props.allowVatDifference && taxLines.filter((x) => x.tax_type === r.tax_type).length === 1;
  const commit = (r: TaxTypeTotal) => {
    const v = typing[lineKey(r)];
    if (v === undefined) return;
    setTyping((t) => {
      const rest = { ...t };
      delete rest[lineKey(r)];
      return rest;
    });
    if (!isDecimal(v) || v.trim() === r.amount) return;
    props.onVatAmount(r.tax_type, subtractDecimals(v.trim(), r.calculated_amount));
  };
  const taxColumns: Column<TaxTypeTotal>[] = [
    { id: "type", header: "Tax Type", width: 110, render: (r) => r.tax_type },
    { id: "calc", header: "VAT Calculation Type", width: 140, render: (r) => CALC_TYPE_TEXT[r.calc_type as TaxCalcType] ?? label(r.calc_type) },
    { id: "rate", header: "VAT %", width: 60, align: "end", render: (r) => r.rate_pct },
    { id: "base", header: "VAT Base", width: 110, align: "end", render: (r) => amount(r.base) },
    {
      id: "amount",
      header: "VAT Amount",
      width: 120,
      align: "end",
      render: (r) =>
        editable(r) ? (
          <CellText
            label={`VAT Amount, ${r.tax_type}`}
            amount
            value={typing[lineKey(r)] ?? r.amount}
            onChange={(v) => setTyping((t) => ({ ...t, [lineKey(r)]: v }))}
            onCommit={() => commit(r)}
          />
        ) : (
          amount(r.amount)
        ),
    },
    { id: "calcamt", header: "Calculated VAT Amount", width: 120, align: "end", render: (r) => amount(r.calculated_amount) },
    { id: "diff", header: "VAT Difference", width: 100, align: "end", render: (r) => amount(r.vat_difference) },
  ];
  const itemIds = [...new Set(props.lines.map((l) => l.item).filter((x): x is number => x !== null))];
  const key = itemIds.join(",");

  useEffect(() => {
    if (!props.open || props.side !== "sales") return;
    let alive = true;
    setCosts(null);
    void Promise.all(
      itemIds.map((id) =>
        inventoryApi
          .itemStats(props.book, id)
          .then((st) => [id, st.unit_cost] as const)
          .catch(() => [id, "0"] as const),
      ),
    ).then((rows) => alive && setCosts(new Map(rows)));
    return () => {
      alive = false;
    };
  }, [props.open, props.book, props.side, key]);

  const amountExcl = sumDecimals(props.lines.map((l) => lineAmount(l.quantity || "0", l.unit_price || "0", l.discount_pct || "0")));
  const qty = sumDecimals(props.lines.map((l) => l.quantity || "0"), 0);
  const weigh = (f: "net_weight" | "gross_weight" | "unit_volume") =>
    sumDecimals(props.lines.filter((l) => isSet(l[f])).map((l) => mul(l.quantity, String(l[f]))), 2);
  const lcy = props.totalNet !== null ? props.toLcy(props.totalNet) : null;
  const cost =
    props.side === "sales" && costs
      ? sumDecimals(props.lines.filter((l) => l.item !== null).map((l) => mul(l.quantity, costs.get(l.item as number) ?? "0")), 2)
      : null;
  const profit = lcy !== null && cost !== null ? subtractDecimals(lcy, cost) : null;
  const profitPct = profit !== null && lcy !== null && isSet(lcy) ? percentOf(profit, lcy) : null;
  const limitSet = isSet(props.creditLimit);
  const expended =
    props.balance !== null && limitSet ? percentOf(sumDecimals([props.balance, lcy ?? "0"]), String(props.creditLimit)) : null;
  const show = (v: string | null) => (v === null ? "" : amount(v));

  return (
    <Dialog open={props.open} onOpenChange={(_, d) => !d.open && props.onClose()}>
      <DialogSurface className={s.surface}>
        <DialogBody>
          <DialogTitle>{props.title}</DialogTitle>
          <DialogContent className={s.body}>
            <FastTab title="General">
              <FieldGrid
                left={
                  <>
                    <TextField label="Amount Excl. VAT" value={amount(amountExcl)} readOnly number />
                    <TextField label="Inv. Discount Amount" value={amount(props.invoiceDiscount || "0")} readOnly number />
                    <TextField label="Total Excl. VAT" value={show(props.totalNet)} readOnly number />
                    <TextField label="VAT Amount" value={show(props.totalVat)} readOnly number />
                    <TextField label="Total Incl. VAT" value={show(props.totalGross)} readOnly number />
                    <TextField label={props.side === "sales" ? "Sales (LCY)" : "Purchase (LCY)"} value={show(lcy)} readOnly number />
                    {props.side === "sales" && (
                      <>
                        <TextField label="Original Profit (LCY)" value={show(profit)} readOnly number />
                        <TextField label="Original Profit %" value={profitPct === null ? "" : profitPct} readOnly number />
                      </>
                    )}
                  </>
                }
                right={
                  <>
                    <TextField label="Quantity" value={amount(qty)} readOnly number />
                    <TextField label="Net Weight" value={amount(weigh("net_weight"))} readOnly number />
                    <TextField label="Gross Weight" value={amount(weigh("gross_weight"))} readOnly number />
                    <TextField label="Volume" value={amount(weigh("unit_volume"))} readOnly number />
                    {props.side === "sales" && <TextField label="Original Cost (LCY)" value={show(cost)} readOnly number />}
                  </>
                }
              />
            </FastTab>
            <FastTab title="VAT">
              {props.taxError ? (
                <ErrorBanner message={props.taxError} />
              ) : (
                <DataTable
                  label="VAT Amount Lines"
                  rows={taxLines}
                  columns={taxColumns}
                  rowKey={lineKey}
                  selectedKey={null}
                  onSelect={() => undefined}
                  grid={{ minRows: 2 }}
                />
              )}
            </FastTab>
            <FastTab title={props.party}>
              <FieldGrid
                left={
                  <>
                    <TextField label="Balance (LCY)" value={show(props.balance)} readOnly number />
                    {props.side === "sales" && (
                      <TextField label="Credit Limit (LCY)" value={limitSet ? amount(String(props.creditLimit)) : "0.00"} readOnly number />
                    )}
                  </>
                }
                right={
                  props.side === "sales" ? (
                    <TextField label="Expended % of Cr. Limit" value={expended === null ? "0" : expended} readOnly number />
                  ) : undefined
                }
              />
            </FastTab>
          </DialogContent>
          <DialogActions>
            <Button appearance="primary" onClick={props.onClose}>
              Close
            </Button>
          </DialogActions>
        </DialogBody>
      </DialogSurface>
    </Dialog>
  );
}
