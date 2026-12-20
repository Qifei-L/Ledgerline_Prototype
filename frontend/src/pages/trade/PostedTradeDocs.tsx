import { useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Link, makeStyles, tokens } from "@fluentui/react-components";
import { ReadOnlyCheck } from "../../templates/parts/Cells";
import {
  ArrowUndoRegular,
  DocumentAddRegular,
  DocumentEditRegular,
  DocumentSearchRegular,
  DocumentSettingsRegular,
  EyeRegular,
  PersonRegular,
  PrintRegular,
} from "@fluentui/react-icons";
import { arApApi } from "../../api/arAp";
import { tradeApi, type PostedTradeDoc, type ReversalOutcome } from "../../api/trade";
import { amount, date } from "../../lib/format";
import { useBookLocalLanguage } from "../../lib/localLanguage";
import { layoutChoices, reportLayoutsPath, tradeTemplateKey, usePrintTemplates } from "../../lib/printTemplates";
import { selectAfterPost, useSelectAfterPost } from "../../lib/selectAfterPost";
import { docType, postedPath, type DocType } from "../../lib/trade";
import { useLoad } from "../../lib/useLoad";
import { usePagedList } from "../../lib/usePagedList";
import { txText } from "../../lib/voucher";
import { ListPage } from "../../templates/ListPage";
import { useWithdrawn } from "../../templates/parts/Withdrawn";
import { useDeletePosted } from "../gl/DeletePostedDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import type { FilterDef } from "../../templates/parts/FilterPane";
import { FactBoxPane } from "../../templates/parts/FactBox";
import { RelatedGlEntriesFactBox } from "../../templates/parts/RelatedGlEntries";
import { PrintPreviewDialog } from "../../templates/parts/PrintPreviewDialog";
import { CorrectDialog } from "./CorrectDialog";
import { CorrectiveCreditMemoDialog } from "./CorrectiveCreditMemoDialog";
import { TradeReverseDialog } from "./TradeReverseDialog";

const useStyles = makeStyles({
  link: { fontWeight: "inherit" },
  unfavorable: { color: tokens.colorPaletteRedForeground1 },
});

export function afterCancel(bookPath: string, o: ReversalOutcome): { to: string; state: ReturnType<typeof selectAfterPost> } {
  const t = docType(o.reversal.side, o.reversal.kind);
  return { to: `${bookPath}/${t ? postedPath(t) : ""}/${o.reversal.posted_no}`, state: selectAfterPost(String(o.reversal.posted_no)) };
}

export function PostedTradeDocsPage(props: { type: DocType }) {
  const t = props.type;
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const withdrawn = useWithdrawn(`trade.posted.${t.side}.${t.kind}`);
  const partyKind = t.side === "sales" ? "customer" : "vendor";
  const list = usePagedList(
    (q) =>
      tradeApi.postedPage(book, t.side, {
        side: t.side,
        kind: t.kind,
        ...withdrawn.query,
        ...q,
      }),
    [book, t.path, withdrawn.show],
  );
  const loaded = useLoad(() => arApApi.parties(book, partyKind), [book, partyKind]);
  const entryIds = list.rows.map((d) => d.cv_entry_id).join(",");
  const entriesLoaded = useLoad(
    () =>
      entryIds === ""
        ? Promise.resolve([])
        : arApApi
            .entriesPage(book, partyKind, { kind: partyKind, ids: entryIds })
            .then((p) => p.rows)
            .catch(() => []),
    [book, partyKind, entryIds],
  );
  const [selected, setSelected] = useState<string | null>(useSelectAfterPost());
  const [cancelling, setCancelling] = useState<PostedTradeDoc | null>(null);
  const [printing, setPrinting] = useState(false);
  const layouts = usePrintTemplates(book);
  const { localLang } = useBookLocalLanguage(book);
  const [correcting, setCorrecting] = useState<PostedTradeDoc | null>(null);

  const [crediting, setCrediting] = useState<PostedTradeDoc | null>(null);
  const parties = loaded.data ?? [];
  const entries = entriesLoaded.data ?? [];
  const entryById = new Map(entries.map((e) => [e.system_id, e]));
  const remaining = (d: PostedTradeDoc) => entryById.get(d.cv_entry_id)?.remaining_foreign ?? null;
  const isZero = (v: string) => /^-?0*(\.0*)?$/.test(v.trim());
  const closed = (d: PostedTradeDoc) => {
    const r = remaining(d);
    return r !== null && isZero(r);
  };
  const correctBlock = (d: PostedTradeDoc | null) =>
    !d ? "Select a document" : d.reversed_by !== null ? "This document is already cancelled" : null;
  const partyById = new Map(parties.map((p) => [p.system_id, p]));
  const rows = list.rows;
  const del = useDeletePosted(book);
  const deleteBlock = (d: PostedTradeDoc) =>
    d.reversed_by !== null
      ? "This document is already cancelled"
      : d.reverses !== null
        ? "This document is itself a reversal"
        : null;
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
  const current = rows.find((d) => String(d.posted_no) === selected) ?? rows[0] ?? null;
  const open = (d: PostedTradeDoc) => navigate(`${bookPath}/${postedPath(t)}/${d.posted_no}`);
  const printParty = current ? partyById.get(current.party) : undefined;
  const kindsToPrint = t.side === "sales" && t.kind === "invoice" ? (["tax", "commercial", "state_charge"] as const) : (["tax"] as const);
  const printBlocks = kindsToPrint.map((k) => layouts.block(tradeTemplateKey(t.side, t.kind, k)));
  const printBlocked = printBlocks.every((b) => b !== null) ? printBlocks[0] : null;

  const columns: Column<PostedTradeDoc>[] = [
    {
      id: "no",
      header: "No.",
      width: 150,
      render: (d) => (
        <Link className={s.link} onClick={() => open(d)}>
          {d.document_no}
        </Link>
      ),
    },
    {
      id: "ext",
      header: t.side === "sales" ? "External Document No." : t.kind === "invoice" ? "Vendor Invoice No." : "Vendor Cr. Memo No.",
      width: 100,
      render: (d) => d.external_document_no ?? "",
    },
    {
      id: "party",
      header: t.side === "sales" ? "Sell-to Customer No." : "Buy-from Vendor No.",
      width: 90,
      render: (d) => partyById.get(d.party)?.document_no ?? "",
    },
    {
      id: "name",
      header: t.side === "sales" ? "Sell-to Customer Name" : "Buy-from Vendor Name",
      width: 170,
      render: (d) => partyById.get(d.party)?.name ?? "",
    },
    { id: "cur", header: "Currency Code", width: 70, render: (d) => d.currency },
    { id: "due", header: "Due Date", width: 90, render: (d) => date(d.due_date) },
    { id: "amount", header: "Amount", width: 100, align: "end", render: (d) => amount(d.total_net) },
    {
      id: "gross",
      header: "Amount Including VAT",
      width: 100,
      align: "end",
      render: (d) => amount(d.total_gross),
    },
    {
      id: "remaining",
      header: "Remaining Amount",
      width: 100,
      align: "end",
      render: (d) => {
        const r = remaining(d);
        return r === null ? "" : amount(r);
      },
    },
    { id: "date", header: "Posting Date", width: 100, render: (d) => date(d.posting_date) },
    { id: "closed", header: "Closed", width: 70, render: (d) => (closed(d) ? "Yes" : "No") },
    {
      id: "cancelled",
      header: "Cancelled",
      width: 80,
      render: (d) => (d.reversed_by !== null ? <span className={s.unfavorable}>Yes</span> : "No"),
    },
    {
      id: "corrective",
      header: "Corrective",
      width: 80,
      render: (d) => <ReadOnlyCheck checked={d.reverses !== null} label="Corrective" />,
    },
  ];

  return (
    <>
      <ListPage
        caption={t.postedList}
        title={t.postedList}
        pageKey={`trade.posted.${t.side}.${t.kind}`}
        list={list}
        filterDefs={filterDefs}
        quick={[
          { label: "View", icon: <EyeRegular />, disabled: !current, onClick: () => current && open(current) },
          withdrawn.action,
        ]}
        // Tabs from page 143 (Promoted). BACKEND-GAP(missing): Update Document (Process); Email,
        // Send (Print/Send); Statistics, Comments, Activity Log (Invoice): nothing in the backend.
        // Not built yet; endpoints exist: Attach as PDF and Incoming Document (files/items/{id}/link),
        // Dimensions (the snapshot's dimensions), Create Corrective Credit Memo (trade/documents/copy).
        groups={[
          {
            label: "Process",
            actions: [
              {
                label: "Find entries...",
                icon: <DocumentSearchRegular />,
                disabled: !current,
                onClick: () =>
                  current &&
                  navigate(`${bookPath}/gl/entries?document_no=${encodeURIComponent(current.document_no)}`),
              },
            ],
          },
          {
            label: "Print/Send",
            actions: [
              {
                label: "Print",
                icon: <PrintRegular />,
                disabled: !current || printBlocked !== null,
                hint: printBlocked ?? undefined,
                onClick: () => setPrinting(true),
              },
              ...(printBlocked !== null
                ? [{ label: "Report Layouts", icon: <DocumentSettingsRegular />, onClick: () => navigate(reportLayoutsPath(book)) }]
                : []),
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
                  navigate(`${bookPath}/${t.side === "sales" ? "customers" : "vendors"}/${current.party}`),
              },
            ],
          },
          {
            label: "Correct",
            actions: [
              ...(t.kind === "invoice"
                ? [
                    {
                      label: "Correct",
                      icon: <DocumentEditRegular />,
                      disabled: correctBlock(current) !== null,
                      hint: correctBlock(current) ?? undefined,
                      onClick: () => setCorrecting(current),
                    },
                  ]
                : []),
              {
                label: "Cancel",
                icon: <ArrowUndoRegular />,
                disabled: correctBlock(current) !== null,
                hint: correctBlock(current) ?? undefined,
                onClick: () => setCancelling(current),
              },
              del.action(current ? txText(current.gl_tx) : null, current?.document_no, current ? deleteBlock(current) : null),
              ...(t.kind === "invoice"
                ? [
                    {
                      label: "Create Corrective Credit Memo",
                      icon: <DocumentAddRegular />,
                      disabled: !current || current.reversed_by !== null,
                      onClick: () => setCrediting(current),
                    },
                  ]
                : []),
            ],
          },
        ]}
        factbox={
          current ? (
            <FactBoxPane book={book} recordKey={{ trade: { posted: current.posted_no } }}>
              <RelatedGlEntriesFactBox
                book={book}
                txs={[current.gl_tx, current.inventory_gl_tx]}
                onOpenVoucher={(tx) => navigate(`${bookPath}/gl/vouchers/${tx}`)}
              />
            </FactBoxPane>
          ) : undefined
        }
        error={list.error ?? loaded.error}
      >
        <DataTable
          label={t.postedList}
          layoutKey={`trade.posted.${t.side}.${t.kind}`}
          rows={rows}
          columns={columns}
          rowKey={(d) => String(d.posted_no)}
          selectedKey={current ? String(current.posted_no) : null}
          onSelect={(d) => setSelected(String(d.posted_no))}
          onOpen={open}
          paging={list}
          rowMuted={(d) => d.reversed_by !== null}
          rowActions={(d) => [
            {
              label: t.party,
              icon: <PersonRegular />,
              onClick: () => navigate(`${bookPath}/${t.side === "sales" ? "customers" : "vendors"}/${d.party}`),
            },
            ...(t.kind === "invoice"
              ? [
                  {
                    label: "Correct",
                    icon: <DocumentEditRegular />,
                    disabled: correctBlock(d) !== null,
                    onClick: () => setCorrecting(d),
                  },
                ]
              : []),
            {
              label: "Cancel",
              icon: <ArrowUndoRegular />,
              disabled: correctBlock(d) !== null,
              onClick: () => setCancelling(d),
            },
            del.action(txText(d.gl_tx), d.document_no, deleteBlock(d)),
            ...(t.kind === "invoice"
              ? [
                  {
                    label: "Create Corrective Credit Memo",
                    icon: <DocumentAddRegular />,
                    disabled: d.reversed_by !== null,
                    onClick: () => setCrediting(d),
                  },
                ]
              : []),
            { label: "View", icon: <EyeRegular />, onClick: () => open(d) },
          ]}
        />
      </ListPage>
      {del.dialog}
      <TradeReverseDialog
        book={book}
        doc={cancelling}
        onDone={(o) => {
          setCancelling(null);
          const a = afterCancel(bookPath, o);
          navigate(a.to, a.state);
        }}
        onClose={() => setCancelling(null)}
      />
      <CorrectDialog
        book={book}
        doc={correcting}
        onDone={(draftNo) => navigate(`${bookPath}/${t.path}/${draftNo}`)}
        onClose={() => setCorrecting(null)}
      />
      <CorrectiveCreditMemoDialog
        book={book}
        doc={crediting}
        onDone={(draftNo) => {
          const memo = docType(t.side, "credit_memo");
          if (memo) navigate(`${bookPath}/${memo.path}/${draftNo}`);
        }}
        onClose={() => setCrediting(null)}
      />
      {current && (
        <PrintPreviewDialog
          open={printing}
          title={`Print ${current.document_no}`}
          showInvoiceKind={t.side === "sales" && t.kind === "invoice"}
          defaultKind={printParty?.vat_registration_no || printParty?.tax_id ? "tax" : "commercial"}
          taxInvoiceWarnings={[
            ...(!(printParty?.vat_registration_no || printParty?.tax_id)
              ? [`${t.party} has no VAT Registration No. (TIN).`]
              : []),
            ...(localLang && printParty && !printParty.local_name?.trim()
              ? [`${t.party} is missing local statutory name (${localLang.shortCode}).`]
              : []),
          ]}
          versions={(kind) =>
            layouts.overview ? layoutChoices(layouts.overview, tradeTemplateKey(t.side, t.kind, kind)) : []
          }
          loadPdf={(opts) => tradeApi.postedPdf(book, current.posted_no, opts)}
          layoutsPath={reportLayoutsPath(book)}
          onClose={() => setPrinting(false)}
        />
      )}
    </>
  );
}
