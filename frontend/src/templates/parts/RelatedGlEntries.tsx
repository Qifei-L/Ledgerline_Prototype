import {
  Link,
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
import { glApi, type GlTransactionId } from "../../api/gl";
import { amount } from "../../lib/format";
import { useLoad } from "../../lib/useLoad";
import { txText } from "../../lib/voucher";
import { FactBox, NothingToShow } from "./FactBox";

const useStyles = makeStyles({
  table: { tableLayout: "auto" },
  head: { fontSize: tokens.fontSizeBase200, color: tokens.colorNeutralForeground2, paddingLeft: 0 },
  cell: { fontSize: tokens.fontSizeBase200, paddingLeft: 0, whiteSpace: "nowrap" },
  name: {
    fontSize: tokens.fontSizeBase200,
    paddingLeft: 0,
    maxWidth: "120px",
    overflow: "hidden",
    textOverflow: "ellipsis",
    whiteSpace: "nowrap",
  },
  end: { textAlign: "right" },
});

export function RelatedGlEntriesFactBox(props: {
  book: string;
  txs: (GlTransactionId | null | undefined)[];
  onOpenVoucher?: (tx: string) => void;
}) {
  const s = useStyles();
  const ids = props.txs.filter((x): x is GlTransactionId => Boolean(x)).map(txText);
  const key = ids.join(",");
  const loaded = useLoad(
    () =>
      ids.length === 0
        ? Promise.resolve(null)
        : Promise.all([Promise.all(ids.map((id) => glApi.voucher(props.book, id).catch(() => null))), glApi.accounts(props.book)]),
    [props.book, key],
  );
  const [vouchers, accounts] = loaded.data ?? [[], []];
  const byId = new Map(accounts.map((a) => [a.id, a]));
  const lines = vouchers.flatMap((v) => (v ? v.lines.map((l) => ({ tx: txText(v.id), l })) : []));
  return (
    <FactBox title="Related G/L Entries">
      {lines.length === 0 ? (
        <NothingToShow />
      ) : (
        <Table className={s.table} size="extra-small" aria-label="Related G/L Entries">
          <TableHeader>
            <TableRow>
              <TableHeaderCell className={s.head}>G/L Account No.</TableHeaderCell>
              <TableHeaderCell className={s.head}>G/L Account Name</TableHeaderCell>
              <TableHeaderCell className={s.head}>
                <span className={s.end}>Amount</span>
              </TableHeaderCell>
            </TableRow>
          </TableHeader>
          <TableBody>
            {lines.map(({ tx, l }, i) => {
              const a = byId.get(l.account);
              return (
                <TableRow key={`${tx}-${i}`}>
                  <TableCell className={s.cell}>
                    {props.onOpenVoucher ? (
                      <Link onClick={() => props.onOpenVoucher?.(tx)}>{a?.code ?? String(l.account)}</Link>
                    ) : (
                      (a?.code ?? String(l.account))
                    )}
                  </TableCell>
                  <TableCell className={s.name} title={a?.name ?? ""}>
                    {a?.name ?? ""}
                  </TableCell>
                  <TableCell className={mergeClasses(s.cell, s.end)}>{amount(l.base)}</TableCell>
                </TableRow>
              );
            })}
          </TableBody>
        </Table>
      )}
    </FactBox>
  );
}
