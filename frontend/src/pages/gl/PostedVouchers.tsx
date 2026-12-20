import { useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Link, makeStyles } from "@fluentui/react-components";
import {
  ArrowUndoRegular,
  BookRegular,
  DocumentBulletListRegular,
  DocumentSearchRegular,
  DocumentTableRegular,
  EyeRegular,
} from "@fluentui/react-icons";
import { adminApi } from "../../api/admin";
import { glApi, type PostedVoucherRow, type PostedVoucherSummary } from "../../api/gl";
import { amount, date, documentType, label } from "../../lib/format";
import { useSelectAfterPost } from "../../lib/selectAfterPost";
import { useLoad } from "../../lib/useLoad";
import { usePagedList } from "../../lib/usePagedList";
import { txText } from "../../lib/voucher";
import { ListPage } from "../../templates/ListPage";
import type { FilterDef } from "../../templates/parts/FilterPane";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FactBox, FactBoxPane, FactRows } from "../../templates/parts/FactBox";
import { RelatedGlEntriesFactBox } from "../../templates/parts/RelatedGlEntries";
import { ErrorBanner, StatusBadge } from "../../templates/parts/UiStates";
import { useWithdrawn } from "../../templates/parts/Withdrawn";
import { greyed } from "./accountActions";
import { useDeletePosted } from "./DeletePostedDialog";
import { ReverseDialog } from "./ReverseDialog";
import { reverseBlock } from "./reversal";
import { ReadOnlyCheck } from "../../templates/parts/Cells";

const useStyles = makeStyles({ link: { fontWeight: "inherit" } });

export function PostedVouchersPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const withdrawn = useWithdrawn("gl.vouchers.posted");
  const list = usePagedList((q) => glApi.vouchersPage(book, { ...q, ...withdrawn.query }), [book, withdrawn.show]);
  const people = useLoad(
    () =>
      adminApi
        .people(book)
        .then((p) => new Map([...p.organization_admins.map((u) => [u.id, u.email] as const), ...p.members.map((m) => [m.user_id, m.email] as const)]))
        .catch(() => new Map<string, string>()),
    [book],
  );
  const userId = (id: string) => people.data?.get(id) ?? id;
  const [selected, setSelected] = useState<string | null>(useSelectAfterPost());
  const [reversing, setReversing] = useState<PostedVoucherSummary | null>(null);
  const [error, setError] = useState<string | null>(null);

  const rows = list.rows;
  const del = useDeletePosted(book);
  const current = rows.find((v) => txText(v.id) === selected) ?? rows[0] ?? null;
  const currentTx = current ? txText(current.id) : "";
  const open = (v: PostedVoucherRow) => navigate(`${bookPath}/gl/vouchers/${txText(v.id)}`);
  const detail = useLoad(() => (currentTx ? glApi.voucher(book, currentTx) : Promise.resolve(null)), [book, currentTx]);
  const currentLines = detail.data && txText(detail.data.id) === currentTx ? detail.data.lines : undefined;
  const reverseHint = current ? reverseBlock(current) : null;
  const startReverse = async (v: PostedVoucherSummary) => {
    setError(null);
    try {
      const full = await glApi.voucher(book, txText(v.id));
      const blocked = reverseBlock(full);
      if (blocked) setError(blocked);
      else setReversing(full);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    }
  };

  const filterDefs: FilterDef[] = [
    { key: "from", label: "Posting Date from", kind: "date" },
    { key: "to", label: "Posting Date to", kind: "date" },
    { key: "document_no", label: "Document No.", kind: "text" },
  ];

  // BACKEND-GAP(field): Amount Including VAT: GET gl/vouchers gives the debit total in LCY only.
  const columns: Column<PostedVoucherRow>[] = [
    {
      id: "no",
      header: "No.",
      width: 200,
      render: (v) => (
        <Link className={s.link} onClick={() => open(v)}>
          {v.header.document_no}
        </Link>
      ),
    },
    { id: "date", header: "Posting Date", width: 110, render: (v) => date(v.date.date) },
    { id: "type", header: "Document Type", width: 110, render: (v) => documentType(v.header.document_type) },
    { id: "source", header: "Source Code", width: 150, render: (v) => label(v.header.source_code) },
    { id: "desc", header: "Description", width: 260, render: (v) => v.description },
    { id: "amount", header: "Amount", width: 130, align: "end", render: (v) => amount(v.amount) },
    { id: "ext", header: "External Document No.", width: 160, render: (v) => v.header.external_document_no ?? "" },
    { id: "user", header: "User ID", width: 160, render: (v) => userId(v.header.user) },
    { id: "tx", header: "Transaction No.", width: 110, render: (v) => txText(v.id) },
    {
      id: "reversed",
      header: "Reversed",
      width: 80,
      render: (v) => <ReadOnlyCheck checked={v.reversed_by !== null} label="Reversed" />,
    },
    {
      id: "reversal",
      header: "Reversal",
      width: 80,
      render: (v) => <ReadOnlyCheck checked={v.reverses !== null} label="Reversal" />,
    },
  ];

  const factbox = current ? (
    <FactBoxPane book={book} recordKey={{ gl: { transaction: current.id } }}>
      <FactBox title="Voucher Details">
        <FactRows
          rows={[
            ["No.", current.header.document_no],
            ["Transaction No.", txText(current.id)],
            ["Status", <StatusBadge status={current.reversed_by !== null ? "voided" : "posted"} label={current.reversed_by !== null ? "Reversed" : "Posted"} />],
            ["Posting Date", date(current.date.date)],
            ["Document Type", documentType(current.header.document_type)],
            ["Source Code", label(current.header.source_code)],
            ["External Doc. No.", current.header.external_document_no || "—"],
            ["User ID", current.header.user ? userId(current.header.user) : "—"],
          ]}
        />
      </FactBox>
      <RelatedGlEntriesFactBox book={book} txs={[current.id]} onOpenVoucher={(tx) => navigate(`${bookPath}/gl/vouchers/${tx}`)} />
    </FactBoxPane>
  ) : undefined;

  return (
    <>
      <ListPage
        caption="Posted Journal Vouchers"
        title="Posted Journal Vouchers"
        list={list}
        filterDefs={filterDefs}
        quick={[withdrawn.action]}
        groups={[
          {
            label: "Process",
            actions: [
              {
                label: "General Ledger",
                icon: <DocumentBulletListRegular />,
                disabled: !current,
                onClick: () =>
                  current && navigate(`${bookPath}/gl/entries?document_no=${encodeURIComponent(current.header.document_no)}`),
              },
              // BACKEND-GAP(no-api): Customer Ledger, Vendor Ledger, Bank Account Ledger, Fixed Asset Ledger and VAT Entries
              // per register need the entries of one transaction split by ledger; Find entries covers them for now.
              {
                label: "Find entries...",
                icon: <DocumentSearchRegular />,
                disabled: !current,
                onClick: () =>
                  current &&
                  navigate(
                    `${bookPath}/gl/find-entries?document_no=${encodeURIComponent(current.header.document_no)}&posting_date=${encodeURIComponent(current.date.date)}`,
                  ),
              },
            ],
          },
          {
            label: "Correct",
            actions: [
              {
                label: "Reverse",
                icon: <ArrowUndoRegular />,
                disabled: !current || reverseHint !== null || (currentLines === undefined && detail.loading),
                hint: reverseHint ?? undefined,
                onClick: () => current && void startReverse(current),
              },
              del.action(current ? txText(current.id) : null, current?.header.document_no, reverseHint),
            ],
          },
          {
            label: "Report",
            actions: [
              { label: "Detail Trial Balance", icon: <DocumentTableRegular />, onClick: () => navigate(`${bookPath}/reports/detail-trial-balance`) },
              {
                label: "Trial Balance by Period",
                icon: <DocumentTableRegular />,
                onClick: () => navigate(`${bookPath}/reports/trial-balance-by-period`),
              },
              // BACKEND-GAP(missing): G/L Register report (BC report 3) needs a real G/L Register (From / To Entry No.).
              greyed("G/L Register", <BookRegular />),
            ],
          },
        ]}
        factbox={factbox}
      >
        <ErrorBanner message={error} onDismiss={() => setError(null)} />
        <DataTable
          label="Posted Journal Vouchers"
          layoutKey="gl.vouchers.posted"
          rows={rows}
          columns={columns}
          rowKey={(v) => txText(v.id)}
          selectedKey={currentTx || null}
          onSelect={(v) => setSelected(txText(v.id))}
          onOpen={open}
          paging={list}
          rowActions={(v) => [
            { label: "View", icon: <EyeRegular />, onClick: () => open(v) },
            {
              label: "Find entries...",
              icon: <DocumentSearchRegular />,
              onClick: () =>
                navigate(
                  `${bookPath}/gl/find-entries?document_no=${encodeURIComponent(v.header.document_no)}&posting_date=${encodeURIComponent(v.date.date)}`,
                ),
            },
            {
              label: "Reverse",
              icon: <ArrowUndoRegular />,
              disabled: reverseBlock(v) !== null,
              hint: reverseBlock(v) ?? undefined,
              onClick: () => void startReverse(v),
            },
            del.action(txText(v.id), v.header.document_no, reverseBlock(v)),
          ]}
          rowMuted={(v) => v.reversed_by !== null || v.reverses !== null}
        />
      </ListPage>
      <ReverseDialog
        book={book}
        voucher={reversing}
        onDone={(reversal) => navigate(`${bookPath}/gl/vouchers/${txText(reversal)}`)}
        onError={setError}
        onClose={() => setReversing(null)}
      />
      {del.dialog}
    </>
  );
}
