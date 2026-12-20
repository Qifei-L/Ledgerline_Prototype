import { useMemo, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Badge, Link, makeStyles } from "@fluentui/react-components";
import { AddRegular, EditRegular, LightbulbRegular } from "@fluentui/react-icons";
import { arApApi, type PaymentDirection, type PaymentVoucher } from "../../api/arAp";
import { bankApi } from "../../api/bank";
import { amount, date } from "../../lib/format";
import { sumDecimals } from "../../lib/decimal";
import { useSelectAfterPost } from "../../lib/selectAfterPost";
import { useLoad } from "../../lib/useLoad";
import { usePagedList } from "../../lib/usePagedList";
import { ListPage } from "../../templates/ListPage";
import { txText } from "../../lib/voucher";
import { useWithdrawn } from "../../templates/parts/Withdrawn";
import { useDeletePosted } from "../gl/DeletePostedDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import type { FilterDef } from "../../templates/parts/FilterPane";

const useStyles = makeStyles({ link: { fontWeight: "inherit" } });

export function PaymentVouchersPage(props: { direction: PaymentDirection }) {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const isReceipt = props.direction === "receipt";
  const basePath = isReceipt ? "sales/receipts" : "purchases/payments";
  const title = isReceipt ? "Customer Receipts" : "Vendor Payments";
  const pageKey = isReceipt ? "sales.receipts" : "purchases.payments";

  const [activeView, setActiveView] = useState("all");
  const withdrawn = useWithdrawn(pageKey, "reversedVoided");
  const del = useDeletePosted(book);
  const list = usePagedList(
    (q) =>
      arApApi.paymentVouchersPage(book, props.direction === "receipt" ? "customer" : "vendor", {
        direction: props.direction,
        status: activeView === "draft" || activeView === "posted" ? activeView : undefined,
        ...withdrawn.query,
        ...q,
      }),
    [book, props.direction, activeView, withdrawn.show],
  );
  const loaded = useLoad(
    () =>
      Promise.all([
        bankApi.accounts(book).catch(() => []),
        arApApi.parties(book, isReceipt ? "customer" : "vendor").catch(() => []),
      ]),
    [book],
  );

  const [banks, parties] = loaded.data ?? [[], []];
  const bankById = useMemo(() => new Map(banks.map((b) => [b.id, b])), [banks]);
  const partyById = useMemo(() => new Map(parties.map((p) => [p.system_id, p])), [parties]);

  const [selected, setSelected] = useState<string | null>(useSelectAfterPost());

  const filterDefs: FilterDef[] = [
    {
      key: "status",
      label: "Status",
      kind: "choice",
      choices: [
        { value: "draft", text: "Draft" },
        { value: "posted", text: "Posted" },
        { value: "voided", text: "Voided" },
      ],
    },
    {
      key: "bank_account",
      label: "Bank Account",
      kind: "choice",
      choices: banks.map((b) => ({ value: String(b.id), text: `${b.code} · ${b.name}` })),
    },
    { key: "from", label: "Posting Date from", kind: "date" },
    { key: "to", label: "Posting Date to", kind: "date" },
    { key: "document_no", label: "Document No.", kind: "text" },
  ];

  const rows = list.rows;

  const current = rows.find((v) => String(v.system_id) === selected) ?? rows[0] ?? null;
  const open = (v: PaymentVoucher) => navigate(`${bookPath}/${basePath}/${v.system_id}`);

  const totalOf = (v: PaymentVoucher) => sumDecimals(v.lines.map((l) => l.amount));

  const columns: Column<PaymentVoucher>[] = [
    {
      id: "no",
      header: "Document No.",
      width: 140,
      sortValue: (v) => v.document_no,
      render: (v) => (
        <Link className={s.link} onClick={() => open(v)}>
          {v.document_no}
        </Link>
      ),
    },
    { id: "date", header: "Posting Date", width: 105, sortValue: (v) => v.posting_date, render: (v) => date(v.posting_date) },
    {
      id: "bank",
      header: "Bank Account",
      width: 160,
      sortValue: (v) => bankById.get(v.bank_account)?.code ?? "",
      render: (v) => {
        const b = bankById.get(v.bank_account);
        return b ? `${b.code} · ${b.name}` : "";
      },
    },
    {
      id: "parties",
      header: isReceipt ? "Customer" : "Vendor",
      width: 210,
      render: (v) =>
        Array.from(new Set(v.lines.map((l) => partyById.get(l.party_id)?.name ?? ""))).filter(Boolean).join(", "),
    },
    { id: "desc", header: "Description", width: 220, render: (v) => v.description },
    { id: "cur", header: "Currency", width: 80, render: (v) => v.currency },
    { id: "total", header: "Total Amount", width: 125, align: "end", render: (v) => amount(totalOf(v)) },
    {
      id: "status",
      header: "Status",
      width: 95,
      sortValue: (v) => v.status,
      render: (v) => (
        <Badge appearance="tint" color={v.status === "posted" ? "success" : v.status === "draft" ? "warning" : "subtle"}>
          {v.withdrawn ? "Reversed" : v.status === "posted" ? "Posted" : v.status === "draft" ? "Draft" : "Voided"}
        </Badge>
      ),
    },
  ];

  return (
    <ListPage
      caption={title}
      title={title}
      pageKey={pageKey}
      views={[
        { id: "all", label: "All" },
        { id: "draft", label: "Drafts" },
        { id: "posted", label: "Posted" },
      ]}
      activeView={activeView}
      onSelectView={setActiveView}
      filterDefs={filterDefs}
      list={list}
      quick={[
        { label: "New", icon: <AddRegular />, onClick: () => navigate(`${bookPath}/${basePath}/new`) },
        { label: "Open", icon: <EditRegular />, disabled: !current, onClick: () => current && open(current) },
        del.action(
          current?.gl_tx ? txText(current.gl_tx) : null,
          current?.document_no,
          current?.status === "voided" ? "This voucher has been voided." : current?.status === "draft" ? "This voucher is not posted." : null,
        ),
        withdrawn.action,
        ...(isReceipt
          ? []
          : [
              {
                label: "Suggest Vendor Payments",
                icon: <LightbulbRegular />,
                onClick: () => navigate(`${bookPath}/purchases/suggest-payments`),
              },
            ]),
      ]}
      error={list.error ?? loaded.error}
    >
      <DataTable
        label={title}
        layoutKey={pageKey}
        rows={rows}
        columns={columns}
        rowKey={(v) => String(v.system_id)}
        selectedKey={current ? String(current.system_id) : null}
        onSelect={(v) => setSelected(String(v.system_id))}
        rowMuted={(v) => v.status === "voided"}
        rowActions={(v) => [{ label: "Open", icon: <EditRegular />, onClick: () => open(v) }]}
        paging={list}
      />
      {del.dialog}
    </ListPage>
  );
}
