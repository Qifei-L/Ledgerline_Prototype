import { useMemo, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Badge, Link, makeStyles } from "@fluentui/react-components";
import { AddRegular, EditRegular } from "@fluentui/react-icons";
import { arApApi, type ApplicationVoucher, type PartyKind } from "../../api/arAp";
import { sumDecimals } from "../../lib/decimal";
import { amount, date } from "../../lib/format";
import { useSelectAfterPost } from "../../lib/selectAfterPost";
import { useLoad } from "../../lib/useLoad";
import { usePagedList } from "../../lib/usePagedList";
import { ListPage } from "../../templates/ListPage";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import type { FilterDef } from "../../templates/parts/FilterPane";
import { useWithdrawn } from "../../templates/parts/Withdrawn";

const useStyles = makeStyles({ link: { fontWeight: "inherit" } });

export function ApplicationVouchersPage(props: { kind: PartyKind }) {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const isCust = props.kind === "customer";
  const basePath = isCust ? "sales/application-vouchers" : "purchases/application-vouchers";
  const title = isCust ? "Customer Application Vouchers" : "Vendor Application Vouchers";

  const [activeView, setActiveView] = useState("all");
  const voided = useWithdrawn(`arap.application-vouchers.${props.kind}`, "voided");
  const list = usePagedList(
    (q) =>
      arApApi.appVouchersPage(book, props.kind, {
        kind: props.kind,
        hide_voided: voided.show ? undefined : "true",
        status: activeView === "draft" || activeView === "posted" ? activeView : undefined,
        ...q,
      }),
    [book, props.kind, activeView, voided.show],
  );
  const loaded = useLoad(() => arApApi.parties(book, props.kind), [book, props.kind]);
  const parties = loaded.data ?? [];
  const partyById = useMemo(() => new Map(parties.map((p) => [p.system_id, p])), [parties]);
  const [selected, setSelected] = useState<string | null>(useSelectAfterPost());
  const rows = list.rows;
  const filterDefs: FilterDef[] = [
    { key: "from", label: "Posting Date from", kind: "date" },
    { key: "to", label: "Posting Date to", kind: "date" },
    { key: "document_no", label: "Document No.", kind: "text" },
    {
      key: "party_id",
      label: isCust ? "Customer" : "Vendor",
      kind: "choice",
      choices: parties.map((p) => ({ value: String(p.system_id), text: `${p.document_no} · ${p.name}` })),
    },
  ];

  const current = rows.find((v) => String(v.system_id) === selected) ?? rows[0] ?? null;
  const open = (v: ApplicationVoucher) => navigate(`${bookPath}/${basePath}/${v.system_id}`);

  const columns: Column<ApplicationVoucher>[] = [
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
      id: "party",
      header: isCust ? "Customer" : "Vendor",
      width: 220,
      sortValue: (v) => partyById.get(v.party_id)?.name ?? "",
      render: (v) => {
        const p = partyById.get(v.party_id);
        return p ? `${p.document_no} · ${p.name}` : "";
      },
    },
    { id: "desc", header: "Description", width: 240, render: (v) => v.description },
    {
      id: "total",
      header: "Applied Total",
      width: 125,
      align: "end",
      render: (v) => amount(sumDecimals(v.lines.map((l) => l.amount))),
    },
    {
      id: "status",
      header: "Status",
      width: 95,
      render: (v) => (
        <Badge appearance="tint" color={v.status === "posted" ? "success" : v.status === "draft" ? "warning" : "subtle"}>
          {v.status === "posted" ? "Posted" : v.status === "draft" ? "Draft" : "Voided"}
        </Badge>
      ),
    },
  ];

  return (
    <ListPage
      caption={title}
      title={title}
      views={[
        { id: "all", label: "All" },
        { id: "draft", label: "Drafts" },
        { id: "posted", label: "Posted" },
      ]}
      activeView={activeView}
      onSelectView={setActiveView}
      list={list}
      filterDefs={filterDefs}
      quick={[
        { label: "New", icon: <AddRegular />, onClick: () => navigate(`${bookPath}/${basePath}/new`) },
        { label: "Open", icon: <EditRegular />, disabled: !current, onClick: () => current && open(current) },
        voided.action,
      ]}
      error={list.error ?? loaded.error}
    >
      <DataTable
        label={title}
        rows={rows}
        columns={columns}
        rowKey={(v) => String(v.system_id)}
        selectedKey={current ? String(current.system_id) : null}
        onSelect={(v) => setSelected(String(v.system_id))}
        rowMuted={(v) => v.status === "voided"}
        paging={list}
      />
    </ListPage>
  );
}
