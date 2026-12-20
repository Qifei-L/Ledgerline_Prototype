import { useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Link, makeStyles } from "@fluentui/react-components";
import {
  AddRegular,
  CheckmarkCircleRegular,
  DeleteRegular,
  EditRegular,
  HistoryRegular,
  PersonRegular,
  PreviewLinkRegular,
} from "@fluentui/react-icons";
import { approvalsApi, type ApprovalDocKind } from "../../api/approvals";
import { arApApi } from "../../api/arAp";
import { tradeApi, type DraftRow } from "../../api/trade";
import { amount, date } from "../../lib/format";
import { useNotify } from "../../lib/notify";
import { selectAfterPost } from "../../lib/selectAfterPost";
import { formOf, postProblem, postedPath, type DocType } from "../../lib/trade";
import { useLoad } from "../../lib/useLoad";
import { usePagedList } from "../../lib/usePagedList";
import { ListPage } from "../../templates/ListPage";
import { ConfirmDialog, postQuestion } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import type { FilterDef } from "../../templates/parts/FilterPane";
import { StyledText } from "../../templates/parts/Cells";
import { docStatusStyle, docStatusText } from "../../lib/ledger";
import { FactBoxPane } from "../../templates/parts/FactBox";
import { ErrorBanner } from "../../templates/parts/UiStates";
import { PostingPreviewDialog } from "../gl/PostingPreviewDialog";
import { PartyDetailsFactBox, usePartyBalance } from "../ledgers/PartyStatistics";
import { tradePostingPreview } from "./TradeDocument";

const useStyles = makeStyles({
  link: { fontWeight: "inherit" },
});

export function TradeDraftsPage(props: { type: DocType }) {
  const t = props.type;
  const s = useStyles();
  const navigate = useNavigate();
  const notify = useNotify();
  const { book = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const [reload, setReload] = useState(0);
  const list = usePagedList(
    (q) => tradeApi.draftsPage(book, t.side, { side: t.side, kind: t.kind, open: "true", ...q }),
    [book, t.path, reload],
  );
  const loaded = useLoad(() => arApApi.parties(book, t.side === "sales" ? "customer" : "vendor"), [book, t.path]);
  const [selected, setSelected] = useState<number | null>(null);
  const [confirm, setConfirm] = useState<"post" | "delete" | "preview" | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const parties = loaded.data ?? [];
  const partyById = new Map(parties.map((p) => [p.system_id, p]));
  const rows = list.rows;
  const filterDefs: FilterDef[] = [
    { key: "from", label: "Posting Date from", kind: "date" },
    { key: "to", label: "Posting Date to", kind: "date" },
    { key: "document_no", label: "No.", kind: "text" },
    {
      key: "party",
      label: t.party,
      kind: "choice",
      choices: parties.map((p) => ({ value: String(p.system_id), text: `${p.document_no} · ${p.name}` })),
    },
  ];
  const current = rows.find((d) => d.draft_no === selected) ?? rows[0] ?? null;

  const pending = useLoad(
    () =>
      approvalsApi
        .entries(book, { doc_type: `${t.side}_${t.kind}` as ApprovalDocKind, status: "open" })
        .then((list) => new Set(list.map((a) => a.doc_no)))
        .catch(() => new Set<string>()),
    [book, t.path, reload],
  );
  const isPending = (d: DraftRow) => pending.data?.has(d.document.document_no) ?? false;

  const currentPartyId = current?.document.party ?? null;
  const partyKind = t.side === "sales" ? "customer" : "vendor";
  const balance = usePartyBalance(book, partyKind, currentPartyId);
  const open = (d: DraftRow) => navigate(`${bookPath}/${t.path}/${d.draft_no}`);
  const ledger = t.side === "sales" ? "Cust. Ledger Entry" : "Vendor Ledger Entry";

  const run = async (what: () => Promise<void>) => {
    setBusy(true);
    setError(null);
    try {
      await what();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
      setConfirm(null);
    }
  };
  const post = () =>
    void run(async () => {
      if (!current) return;
      const blocked = postProblem(formOf(current.document), t.party);
      if (blocked) throw new Error(blocked);
      const posted = await tradeApi.postDraft(book, t.side, current.draft_no);
      notify.success(`Posted ${current.document.document_no}`);
      navigate(`${bookPath}/${postedPath(t)}`, selectAfterPost(String(posted.posted_no)));
    });
  const remove = () =>
    void run(async () => {
      if (!current) return;
      await tradeApi.deleteDraft(book, t.side, current.draft_no);
      notify.info(`Deleted draft ${current.document.document_no}`);
      setReload((n) => n + 1);
    });

  const columns: Column<DraftRow>[] = [
    {
      id: "no",
      header: "No.",
      width: 130,
      render: (d) => (
        <Link className={s.link} onClick={() => open(d)}>
          {d.document.document_no}
        </Link>
      ),
    },
    {
      id: "party",
      header: t.side === "sales" ? "Sell-to Customer No." : "Buy-from Vendor No.",
      width: 120,
      render: (d) => partyById.get(d.document.party)?.document_no ?? "",
    },
    {
      id: "name",
      header: t.side === "sales" ? "Sell-to Customer Name" : "Buy-from Vendor Name",
      width: 220,
      render: (d) => partyById.get(d.document.party)?.name ?? "",
    },
    {
      id: "ext",
      header: t.side === "sales" ? "External Document No." : "Vendor Invoice No.",
      width: 140,
      render: (d) => d.document.external_document_no ?? "",
    },
    { id: "cur", header: "Currency Code", width: 80, render: (d) => d.document.currency },
    { id: "docdate", header: "Document Date", width: 100, render: (d) => date(d.document.document_date) },
    {
      id: "status",
      header: "Status",
      width: 110,
      render: (d) => (
        <StyledText look={docStatusStyle(d.document.status, isPending(d))}>
          {docStatusText(d.document.status, isPending(d))}
        </StyledText>
      ),
    },
    { id: "date", header: "Posting Date", width: 100, render: (d) => date(d.document.posting_date) },
    { id: "due", header: "Due Date", width: 100, render: (d) => date(d.document.due_date) },
    {
      id: "amount",
      header: "Amount",
      width: 110,
      align: "end",
      render: (d) => (d.total_net != null ? amount(d.total_net) : ""),
    },
    {
      id: "amount_vat",
      header: "Amount Including VAT",
      width: 120,
      align: "end",
      render: (d) => (d.total_gross != null ? amount(d.total_gross) : ""),
    },
  ];

  const currentParty = current ? partyById.get(current.document.party) : undefined;
  const factbox = current ? (
    <FactBoxPane book={book} recordKey={{ trade: { draft: current.draft_no } }}>
      <PartyDetailsFactBox
        kind={partyKind}
        party={currentParty}
        balance={balance.data}
        onOpenParty={currentParty ? () => navigate(`${bookPath}/${t.side === "sales" ? "customers" : "vendors"}/${currentParty.system_id}`) : undefined}
        onOpenBalance={
          currentParty
            ? () => navigate(`${bookPath}/${t.side === "sales" ? "sales/customer-entries" : "purchases/vendor-entries"}?party=${currentParty.system_id}`)
            : undefined
        }
      />
    </FactBoxPane>
  ) : undefined;

  return (
    <>
      <ListPage
        caption={t.list}
        title={t.list}
        list={list}
        filterDefs={filterDefs}
        quick={[
          { label: "New", icon: <AddRegular />, onClick: () => navigate(`${bookPath}/${t.path}/new`) },
          { label: "Edit", icon: <EditRegular />, disabled: !current, onClick: () => current && open(current) },
          { label: "Delete", icon: <DeleteRegular />, disabled: !current || busy, onClick: () => setConfirm("delete") },
        ]}
        groups={[
          {
            label: "Posting",
            actions: [
              {
                label: "Post",
                icon: <CheckmarkCircleRegular />,
                disabled: !current || busy,
                onClick: () => setConfirm("post"),
              },
              {
                label: "Preview Posting",
                icon: <PreviewLinkRegular />,
                disabled: !current,
                onClick: () => setConfirm("preview"),
              },
            ],
          },
          {
            label: t.kind === "invoice" ? "Invoice" : "Credit Memo",
            actions: [
              {
                label: t.party,
                icon: <PersonRegular />,
                disabled: !current,
                onClick: () =>
                  current &&
                  navigate(
                    `${bookPath}/${t.side === "sales" ? "customers" : "vendors"}/${current.document.party}`,
                  ),
              },
              {
                label: t.postedList,
                icon: <HistoryRegular />,
                onClick: () => navigate(`${bookPath}/${postedPath(t)}`),
              },
            ],
          },
        ]}
        factbox={factbox}
        error={list.error ?? loaded.error}
        onRetry={() => setReload((n) => n + 1)}
      >
        <ErrorBanner message={error} onDismiss={() => setError(null)} />
        <DataTable
          label={t.list}
          layoutKey={`trade.drafts.${t.path}`}
          rows={rows}
          columns={columns}
          rowKey={(d) => d.draft_no}
          selectedKey={current?.draft_no ?? null}
          onSelect={(d) => setSelected(d.draft_no)}
          onOpen={open}
          paging={list}
          rowActions={(d) => [
            { label: "Edit", icon: <EditRegular />, onClick: () => open(d) },
            {
              label: "Post",
              icon: <CheckmarkCircleRegular />,
              disabled: busy,
              onClick: () => {
                setSelected(d.draft_no);
                setConfirm("post");
              },
            },
            {
              label: "Preview Posting",
              icon: <PreviewLinkRegular />,
              onClick: () => {
                setSelected(d.draft_no);
                setConfirm("preview");
              },
            },
            {
              label: "Delete",
              icon: <DeleteRegular />,
              disabled: busy,
              onClick: () => {
                setSelected(d.draft_no);
                setConfirm("delete");
              },
            },
          ]}
        />
      </ListPage>
      <PostingPreviewDialog
        open={confirm === "preview" && current !== null}
        load={async () => {
          const d = current!.document;
          const p = await tradeApi.preview(book, t.side, { ...d, document_date: d.document_date }, current!.draft_no);
          return tradePostingPreview(p, ledger);
        }}
        canPost={current !== null}
        busy={busy}
        onPost={post}
        onClose={() => setConfirm(null)}
      />
      <ConfirmDialog open={confirm === "post"} title="Post" busy={busy} onYes={post} onNo={() => setConfirm(null)}>
        {postQuestion(t.card, current?.document.document_no)}
      </ConfirmDialog>
      <ConfirmDialog open={confirm === "delete"} title="Delete" busy={busy} onYes={remove} onNo={() => setConfirm(null)}>
        {`Do you want to delete ${current?.document.document_no ?? ""}?`}
      </ConfirmDialog>
    </>
  );
}
