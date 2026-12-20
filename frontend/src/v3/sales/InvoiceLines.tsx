import {
  Button,
  Input,
  Select,
  Table,
  TableBody,
  TableCell,
  TableHeader,
  TableHeaderCell,
  TableRow,
  makeStyles,
  mergeClasses,
  tokens,
} from "@fluentui/react-components";
import { DeleteRegular } from "@fluentui/react-icons";
import { lineAmount } from "../../lib/decimal";
import { amount } from "../../lib/format";
import { isBlankLine, type LineForm } from "../../lib/trade";
import { LookupCombo, type LookupOption } from "../LookupCombo";

export type LineKind = "item" | "gl_account";

const useStyles = makeStyles({
  table: { tableLayout: "fixed", width: "100%" },
  type: { width: "140px" },
  no: { width: "152px" },
  qty: { width: "96px" },
  price: { width: "112px" },
  disc: { width: "136px" },
  lineAmount: { width: "124px" },
  remove: { width: "40px" },
  right: { "& .fui-TableHeaderCell__button": { justifyContent: "flex-end" } },
  head: {
    boxSizing: "border-box",
    paddingLeft: `calc(${tokens.spacingHorizontalXS} + ${tokens.strokeWidthThin} + ${tokens.spacingHorizontalM})`,
    paddingRight: `calc(${tokens.spacingHorizontalXS} + ${tokens.strokeWidthThin} + ${tokens.spacingHorizontalM})`,
  },
  cell: {
    paddingTop: tokens.spacingVerticalXS,
    paddingBottom: tokens.spacingVerticalXS,
    paddingLeft: tokens.spacingHorizontalXS,
    paddingRight: tokens.spacingHorizontalXS,
  },
  row: {
    ":hover": { backgroundColor: tokens.colorSubtleBackgroundHover },
    ":active": { backgroundColor: tokens.colorSubtleBackgroundHover },
    "& .fui-Input:not(:focus-within)": {
      backgroundColor: tokens.colorTransparentBackground,
      borderTopColor: tokens.colorTransparentStroke,
      borderRightColor: tokens.colorTransparentStroke,
      borderBottomColor: tokens.colorTransparentStroke,
      borderLeftColor: tokens.colorTransparentStroke,
    },
    "& .fui-Combobox:not(:focus-within)": {
      backgroundColor: tokens.colorTransparentBackground,
      borderTopColor: tokens.colorTransparentStroke,
      borderRightColor: tokens.colorTransparentStroke,
      borderBottomColor: tokens.colorTransparentStroke,
      borderLeftColor: tokens.colorTransparentStroke,
    },
    "& .fui-Select__select:not(:focus)": {
      backgroundColor: tokens.colorTransparentBackground,
      borderTopColor: tokens.colorTransparentStroke,
      borderRightColor: tokens.colorTransparentStroke,
      borderBottomColor: tokens.colorTransparentStroke,
      borderLeftColor: tokens.colorTransparentStroke,
    },
    "& .fui-Select__icon": { opacity: 0 },
    "& .fui-Combobox__expandIcon": { opacity: 0 },
    ":hover .fui-Select__icon": { opacity: 1 },
    ":hover .fui-Combobox__expandIcon": { opacity: 1 },
    "& .fui-Select:focus-within .fui-Select__icon": { opacity: 1 },
    "& .fui-Combobox:focus-within .fui-Combobox__expandIcon": { opacity: 1 },
  },
  field: { width: "100%", minWidth: 0 },
  num: { textAlign: "right", fontVariantNumeric: "tabular-nums" },
  amountText: {
    display: "block",
    textAlign: "right",
    fontVariantNumeric: "tabular-nums",
    paddingRight: `calc(${tokens.strokeWidthThin} + ${tokens.spacingHorizontalM})`,
  },
});

export function InvoiceLines(props: {
  lines: LineForm[];
  items: LookupOption[];
  accounts: LookupOption[];
  onType: (line: LineForm, type: LineKind) => void;
  onNo: (line: LineForm, id: number) => void;
  onChange: (line: LineForm, patch: Partial<LineForm>) => void;
  onDelete: (line: LineForm) => void;
}) {
  const s = useStyles();
  return (
    <Table className={s.table} aria-label="Lines">
      <TableHeader>
        <TableRow>
          <TableHeaderCell className={mergeClasses(s.head, s.type)}>Type</TableHeaderCell>
          <TableHeaderCell className={mergeClasses(s.head, s.no)}>No.</TableHeaderCell>
          <TableHeaderCell className={s.head}>Description</TableHeaderCell>
          <TableHeaderCell className={mergeClasses(s.head, s.qty, s.right)}>Quantity</TableHeaderCell>
          <TableHeaderCell className={mergeClasses(s.head, s.price, s.right)}>Unit Price</TableHeaderCell>
          <TableHeaderCell className={mergeClasses(s.head, s.disc, s.right)}>Line Discount %</TableHeaderCell>
          <TableHeaderCell className={mergeClasses(s.head, s.lineAmount, s.right)}>Line Amount</TableHeaderCell>
          <TableHeaderCell className={s.remove} aria-label="Delete" />
        </TableRow>
      </TableHeader>
      <TableBody>
        {props.lines.map((l, i) => {
          const blank = isBlankLine(l);
          const kind: LineKind = l.type === "item" ? "item" : "gl_account";
          const hasNo = kind === "item" ? l.item !== null : l.account !== null;
          return (
            <TableRow key={l.line_no} className={s.row}>
              <TableCell className={s.cell}>
                <Select
                  className={s.field}
                  aria-label={`Type, line ${i + 1}`}
                  value={kind}
                  onChange={(_, d) => props.onType(l, d.value as LineKind)}
                >
                  <option value="item">Item</option>
                  <option value="gl_account">G/L Account</option>
                </Select>
              </TableCell>
              <TableCell className={s.cell}>
                <LookupCombo
                  label={`No., line ${i + 1}`}
                  show="code"
                  placeholder={blank ? (kind === "item" ? "Add an item…" : "Add an account…") : undefined}
                  options={kind === "item" ? props.items : props.accounts}
                  value={kind === "item" ? l.item : l.account}
                  onSelect={(id) => props.onNo(l, id)}
                />
              </TableCell>
              <TableCell className={s.cell}>
                <Input
                  className={s.field}
                  aria-label={`Description, line ${i + 1}`}
                  value={l.description}
                  onChange={(_, d) => props.onChange(l, { description: d.value })}
                />
              </TableCell>
              <TableCell className={s.cell}>
                <Input
                  className={s.field}
                  input={{ className: s.num }}
                  inputMode="decimal"
                  aria-label={`Quantity, line ${i + 1}`}
                  value={blank && l.quantity === "1" ? "" : l.quantity}
                  onChange={(_, d) => props.onChange(l, { quantity: d.value })}
                />
              </TableCell>
              <TableCell className={s.cell}>
                <Input
                  className={s.field}
                  input={{ className: s.num }}
                  inputMode="decimal"
                  aria-label={`Unit Price, line ${i + 1}`}
                  value={blank && l.unit_price === "0" ? "" : l.unit_price}
                  onChange={(_, d) => props.onChange(l, { unit_price: d.value })}
                />
              </TableCell>
              <TableCell className={s.cell}>
                <Input
                  className={s.field}
                  input={{ className: s.num }}
                  inputMode="decimal"
                  aria-label={`Line Discount %, line ${i + 1}`}
                  value={blank && l.discount_pct === "0" ? "" : l.discount_pct}
                  onChange={(_, d) => props.onChange(l, { discount_pct: d.value })}
                />
              </TableCell>
              <TableCell className={s.cell}>
                <span className={s.amountText}>
                  {hasNo ? amount(lineAmount(l.quantity || "0", l.unit_price || "0", l.discount_pct || "0")) : ""}
                </span>
              </TableCell>
              <TableCell className={s.cell}>
                {!blank && (
                  <Button
                    appearance="subtle"
                    icon={<DeleteRegular />}
                    aria-label={`Delete line ${i + 1}`}
                    onClick={() => props.onDelete(l)}
                  />
                )}
              </TableCell>
            </TableRow>
          );
        })}
      </TableBody>
    </Table>
  );
}
