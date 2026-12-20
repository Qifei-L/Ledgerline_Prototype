import { useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import {
  Link,
  MessageBar,
  MessageBarBody,
  Table,
  TableBody,
  TableCell,
  TableHeader,
  TableHeaderCell,
  TableRow,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import { ArrowUndoRegular, DocumentEditRegular, SearchRegular } from "@fluentui/react-icons";
import { glApi, type GlTransactionId } from "../../api/gl";
import { amount, date, label } from "../../lib/format";
import { useLoad } from "../../lib/useLoad";
import { postedLineRows, postedTotals, txText, type PostedLineRow } from "../../lib/voucher";
import { DocumentPage } from "../../templates/DocumentPage";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FactBox, FactBoxPane, NothingToShow } from "../../templates/parts/FactBox";
import { FastTab } from "../../templates/parts/FastTab";
import { Field, FieldGrid, SwitchField, TextField } from "../../templates/parts/Field";
import { useDeletePosted } from "./DeletePostedDialog";
import { ReverseDialog } from "./ReverseDialog";
import { correctBlock, reverseBlock } from "./reversal";

const useStyles = makeStyles({ dimHead: { fontSize: tokens.fontSizeBase200, color: tokens.colorNeutralForeground2 } });

export function VoucherViewPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "", tx = "" } = useParams();
  const loaded = useLoad(() => Promise.all([glApi.voucher(book, tx), glApi.accounts(book)]), [book, tx]);
  const [selected, setSelected] = useState<number | null>(0);
  const [reversing, setReversing] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const [voucher, accounts] = loaded.data ?? [null, []];
  const accountById = new Map(accounts.map((a) => [a.id, a]));
  const rows = voucher ? postedLineRows(voucher.lines, accountById) : [];
  const totals = voucher ? postedTotals(voucher.lines) : null;
  const current = rows.find((r) => r.key === selected) ?? null;
  const base = voucher ? (accounts[0]?.base_currency ?? "") : "";
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const reverseHint = voucher ? reverseBlock(voucher) : null;
  const del = useDeletePosted(book, () => navigate(`${bookPath}/gl/vouchers`));
  const correctHint = voucher ? correctBlock(voucher, voucher.lines) : null;

  const columns: Column<PostedLineRow>[] = [
    {
      id: "account",
      header: "Account No.",
      width: 110,
      render: (r) => <Link onClick={() => navigate(`${bookPath}/gl/accounts/${r.accountId}`)}>{r.accountNo}</Link>,
    },
    { id: "name", header: "Account Name", width: 260, render: (r) => r.accountName },
    { id: "currency", header: "Currency Code", width: 90, render: (r) => r.currency },
    { id: "amount", header: "Amount", width: 130, align: "end", render: (r) => amount(r.amount) },
    { id: "debit", header: `Debit Amount (${base})`, width: 140, align: "end", render: (r) => r.debit },
    { id: "credit", header: `Credit Amount (${base})`, width: 140, align: "end", render: (r) => r.credit },
  ];

  const link = (id: GlTransactionId | null) =>
    id ? <Link onClick={() => navigate(`${bookPath}/gl/vouchers/${txText(id)}`)}>{txText(id)}</Link> : null;

  const startCorrect = async () => {
    if (!voucher) return;
    setBusy(true);
    setError(null);
    try {
      const draft = await glApi.correctVoucher(book, txText(voucher.id));
      navigate(`${bookPath}/gl/vouchers/drafts/${draft.id}`);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  return (
    <>
      <DocumentPage
        caption="Posted Journal Voucher"
        title={voucher ? [voucher.header.document_no, voucher.description].filter(Boolean).join(" · ") : ""}
        groups={[
          {
            label: "Home",
            actions: [
              {
                label: "Correct",
                icon: <DocumentEditRegular />,
                disabled: !voucher || correctHint !== null || busy,
                hint: correctHint ?? undefined,
                onClick: () => void startCorrect(),
              },
              { ...del.action(voucher ? txText(voucher.id) : null, voucher?.header.document_no, reverseHint), disabled: !voucher || reverseHint !== null || busy },
              {
                label: "Reverse",
                icon: <ArrowUndoRegular />,
                disabled: !voucher || reverseHint !== null || busy,
                hint: reverseHint ?? undefined,
                onClick: () => setReversing(true),
              },
              {
                label: "Find Entries",
                icon: <SearchRegular />,
                disabled: !voucher,
                onClick: () =>
                  voucher &&
                  navigate(`${bookPath}/gl/find-entries?doc=${encodeURIComponent(voucher.header.document_no)}`),
              },
            ],
          },
        ]}
        loading={loaded.loading && !voucher}
        error={loaded.error}
        header={
          voucher && (
            <>
              {error && (
                <MessageBar intent="error">
                  <MessageBarBody>{error}</MessageBarBody>
                </MessageBar>
              )}
              <FastTab title="General">
                <FieldGrid
                  left={
                    <>
                      <TextField label="Document No." value={voucher.header.document_no} />
                      <TextField label="Posting Date" value={date(voucher.date.date)} />
                      <TextField label="Description" value={voucher.description} />
                      <TextField label="Source" value={label(voucher.header.source_code)} />
                    </>
                  }
                  right={
                    <>
                      <TextField label="External Document No." value={voucher.header.external_document_no ?? ""} />
                      <TextField label="Reason" value={voucher.header.reason ?? ""} />
                      <TextField label="Transaction No." value={txText(voucher.id)} />
                      <SwitchField label="Closing Date" checked={voucher.date.closing} />
                    </>
                  }
                />
              </FastTab>
            </>
          )
        }
        lines={
          <DataTable
            label="Lines"
            rows={rows}
            columns={columns}
            rowKey={(r) => r.key}
            selectedKey={selected}
            onSelect={(r) => setSelected(r.key)}
          />
        }
        totals={
          totals && (
            <FieldGrid
              left={<TextField label={`Total Debit (${base})`} value={totals.debit} number />}
              right={<TextField label={`Total Credit (${base})`} value={totals.credit} number strong />}
            />
          )
        }
        after={
          voucher && (voucher.reverses || voucher.reversed_by) ? (
            <FastTab title="Reversal">
              <FieldGrid
                left={<Field label="Reverses">{() => link(voucher.reverses)}</Field>}
                right={<Field label="Reversed By">{() => link(voucher.reversed_by)}</Field>}
              />
            </FastTab>
          ) : null
        }
        factbox={
          <FactBoxPane book={book} recordKey={voucher ? { gl: { transaction: voucher.id } } : undefined}>
            <FactBox title="Dimensions">
              {current && current.dimensions.length > 0 ? (
                <Table size="small" aria-label="Dimensions">
                  <TableHeader>
                    <TableRow>
                      <TableHeaderCell className={s.dimHead}>Dimension Code</TableHeaderCell>
                      <TableHeaderCell className={s.dimHead}>Dimension Value Code</TableHeaderCell>
                    </TableRow>
                  </TableHeader>
                  <TableBody>
                    {current.dimensions.map(([d, v]) => (
                      <TableRow key={d}>
                        <TableCell>{d}</TableCell>
                        <TableCell>{v}</TableCell>
                      </TableRow>
                    ))}
                  </TableBody>
                </Table>
              ) : (
                <NothingToShow />
              )}
            </FactBox>
          </FactBoxPane>
        }
      />
      <ReverseDialog
        book={book}
        voucher={reversing ? voucher : null}
        onDone={(reversal) => navigate(`${bookPath}/gl/vouchers/${txText(reversal)}`)}
        onError={setError}
        onClose={() => setReversing(false)}
      />
      {del.dialog}
    </>
  );
}
