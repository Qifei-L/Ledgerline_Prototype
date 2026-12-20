import { useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { MessageBar, MessageBarBody } from "@fluentui/react-components";
import {
  ArrowUndoRegular,
  DocumentArrowLeftRegular,
  DocumentEditRegular,
  DocumentSearchRegular,
  LinkRegular,
  PersonRegular,
  PrintRegular,
  DocumentSettingsRegular,
  TextBulletListSquareRegular,
  TagMultipleRegular,
  VehicleTruckProfileRegular,
  MailRegular,
  DocumentTableArrowRightRegular,
} from "@fluentui/react-icons";
import { arApApi } from "../../api/arAp";
import { glApi } from "../../api/gl";
import { inventoryApi } from "../../api/inventory";
import { assetsApi } from "../../api/assets";
import { tradeApi, type TradeLine } from "../../api/trade";
import { lineAmount } from "../../lib/decimal";
import { basePerForeign, foreignPerBase } from "../../lib/fx";
import { amount, date } from "../../lib/format";
import { useBookLocalLanguage } from "../../lib/localLanguage";
import { layoutChoices, reportLayoutsPath, tradeTemplateKey, usePrintTemplates } from "../../lib/printTemplates";
import { docType, postedPath, type DocType } from "../../lib/trade";
import { useLoad } from "../../lib/useLoad";
import { DocumentPage } from "../../templates/DocumentPage";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FactBoxPane } from "../../templates/parts/FactBox";
import { FastTab } from "../../templates/parts/FastTab";
import { FieldGrid, SwitchField, TextField } from "../../templates/parts/Field";
import { PrintPreviewDialog } from "../../templates/parts/PrintPreviewDialog";
import { txText } from "../../lib/voucher";
import { greyed } from "../gl/accountActions";
import { useDeletePosted } from "../gl/DeletePostedDialog";
import { CorrectDialog } from "./CorrectDialog";
import { CorrectiveCreditMemoDialog } from "./CorrectiveCreditMemoDialog";
import { afterCancel } from "./PostedTradeDocs";
import { TradeReverseDialog } from "./TradeReverseDialog";
import { EmailDialog } from "./EmailDialog";
import { PartyDetailsFactBox, PartyStatisticsFactBox, usePartyStats } from "../ledgers/PartyStatistics";
import { RelatedGlEntriesFactBox } from "../../templates/parts/RelatedGlEntries";
import { useRunAction } from "../../templates/parts/ErrorDialog";
import { saveFile } from "../../lib/download";

export function PostedTradeDocumentPage(props: { type: DocType }) {
  const t = props.type;
  const navigate = useNavigate();
  const { book = "", no = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const loaded = useLoad(
    () =>
      Promise.all([
        tradeApi.postedDoc(book, t.side, Number(no)),
        arApApi.parties(book, t.side === "sales" ? "customer" : "vendor"),
        glApi.accounts(book),
        inventoryApi.items(book).catch(() => []),
        inventoryApi.locations(book).catch(() => []),
      ]),
    [book, no],
  );
  const [cancelling, setCancelling] = useState(false);
  const [emailing, setEmailing] = useState(false);
  const [sentNotice, setSentNotice] = useState(false);
  const [correcting, setCorrecting] = useState(false);
  const [crediting, setCrediting] = useState(false);
  const [printing, setPrinting] = useState(false);
  const layouts = usePrintTemplates(book);
  const excelRunner = useRunAction();
  const [error, setError] = useState<string | null>(null);
  const { localLang } = useBookLocalLanguage(book);
  const del = useDeletePosted(book, () => navigate(`${bookPath}/${postedPath(t)}`, { replace: true }));
  const partyKind = t.side === "sales" ? "customer" : "vendor";
  const stats = usePartyStats(book, partyKind, loaded.data?.[0].posted.party, loaded.data?.[0].posted.posted_no);
  const currencies = useLoad(() => glApi.parallelCurrencies(book).catch(() => null), [book]);
  const faAssets = useLoad(() => assetsApi.assets(book).catch(() => []), [book]).data ?? [];
  const baseCurrency = currencies.data?.base_currency ?? null;

  const [detail, parties = [], accounts = [], items = [], locations = []] = loaded.data ?? [];
  const noun = t.kind === "invoice" ? "Invoice" : "Credit Memo";
  if (!detail) {
    return (
      <DocumentPage
        caption={t.postedCard}
        title=""
        loading={loaded.loading}
        error={loaded.error}
        header={null}
        lines={null}
      />
    );
  }
  const { posted, snapshot } = detail;
  const postedRates = posted.rates ?? {};
  const docForeign = baseCurrency !== null && posted.currency !== baseCurrency;
  const docRate = docForeign ? postedRates[posted.currency] : undefined;
  const parallelRates = docForeign
    ? Object.entries(postedRates).filter(([cur]) => cur !== posted.currency && cur !== baseCurrency)
    : [];
  const party = parties.find((p) => p.system_id === posted.party);
  const account = (id: number) => accounts.find((a) => a.id === id);
  const openPosted = (postedNo: number) => {
    void tradeApi.postedDoc(book, t.side, postedNo).then((d) => {
      const other = docType(d.posted.side, d.posted.kind);
      if (other) navigate(`${bookPath}/${postedPath(other)}/${postedNo}`);
    });
  };

  const appliesNo = typeof snapshot.applies_to_doc_no === "string" ? snapshot.applies_to_doc_no : null;
  const appliesType = typeof snapshot.applies_to_doc_type === "string" ? snapshot.applies_to_doc_type : null;
  const appliesTypeText =
    appliesType === "invoice" ? "Invoice" : appliesType === "credit_memo" ? "Credit Memo" : appliesType === "payment" ? "Payment" : appliesType === "refund" ? "Refund" : appliesType ?? "";
  const openApplied = () => {
    if (!appliesNo || (appliesType !== "invoice" && appliesType !== "credit_memo")) return;
    void tradeApi.posted(book, posted.side, appliesType).then((rows) => {
      const hit = rows.find((r) => r.document_no === appliesNo);
      if (hit) openPosted(hit.posted_no);
      else setError(`${appliesTypeText} ${appliesNo} was not found among the posted documents.`);
    });
  };

  const columns: Column<TradeLine>[] = [
    { id: "type", header: "Type", width: 100, render: (l) => (l.target === "comment" ? "Comment" : "gl_account" in l.target ? "G/L Account" : "item_charge" in l.target ? "Charge (Item)" : "fixed_asset" in l.target ? "Fixed Asset" : "Item") },
    {
      id: "no",
      header: "No.",
      width: 190,
      render: (l) => {
        const tg = l.target;
        if (tg === "comment") return "";
        if ("gl_account" in tg) {
          const a = account(tg.gl_account);
          return a ? `${a.code} · ${a.name}` : "";
        }
        if ("item_charge" in tg) return tg.item_charge.charge_code ?? "";
        if ("fixed_asset" in tg) {
          const a = faAssets.find((x) => x.system_id === tg.fixed_asset.asset_id);
          return a ? `${a.document_no} · ${a.name}` : "";
        }
        const it = items.find((i) => i.id === tg.item.item);
        return it ? `${it.code} · ${it.name}` : "";
      },
    },
    { id: "desc", header: "Description", width: 220, render: (l) => l.description },
    { id: "desc2", header: "Description 2", width: 160, defaultHidden: true, render: (l) => l.description_2 ?? "" },
    {
      id: "loc",
      header: "Location",
      width: 150,
      render: (l) => {
        const tg = l.target;
        if (tg === "comment" || !("item" in tg)) return "";
        const loc = locations.find((x) => x.id === tg.item.location);
        return loc ? `${loc.code} · ${loc.name}` : "";
      },
    },
    { id: "qty", header: "Quantity", width: 90, align: "end", render: (l) => (l.target === "comment" ? "" : l.quantity) },
    {
      id: "uom",
      header: "Unit of Measure Code",
      width: 90,
      render: (l) => (l.target !== "comment" && "item" in l.target ? l.target.item.uom : ""),
    },
    {
      id: "price",
      header: `${t.side === "sales" ? "Unit Price" : "Direct Unit Cost"} ${snapshot.prices_include_vat ? "Incl." : "Excl."} VAT`,
      width: 120,
      align: "end",
      render: (l) => (l.target === "comment" ? "" : amount(l.unit_price)),
    },
    { id: "disc", header: "Line Discount %", width: 90, align: "end", render: (l) => (l.target === "comment" ? "" : l.discount_pct) },
    {
      id: "vat",
      header: "VAT Prod. Posting Group",
      width: 110,
      render: (l) => l.vat_prod_group ?? "",
    },
    {
      id: "acc",
      header: "G/L Account",
      width: 190,
      render: (l) => {
        const tg = l.target;
        const id = tg === "comment" ? null : "item" in tg ? tg.item.gl_account : "item_charge" in tg ? tg.item_charge.gl_account : null;
        if (id == null) return "";
        const a = account(id);
        return a ? `${a.code} · ${a.name}` : "";
      },
    },
    {
      id: "line_amount",
      header: snapshot.prices_include_vat ? "Line Amount Incl. VAT" : "Line Amount Excl. VAT",
      width: 125,
      align: "end",
      render: (l) => (l.target === "comment" ? "" : amount(lineAmount(l.quantity, l.unit_price, l.discount_pct))),
    },
  ];

  const partyPath = `${bookPath}/${t.side === "sales" ? "customers" : "vendors"}/${posted.party}`;
  const printKinds = t.side === "sales" && t.kind === "invoice" ? (["tax", "commercial", "state_charge"] as const) : (["tax"] as const);
  const printBlocks = printKinds.map((k) => layouts.block(tradeTemplateKey(t.side, t.kind, k)));
  const printBlocked = printBlocks.every((b) => b !== null) ? printBlocks[0] : null;
  const isSalesInvoice = t.side === "sales" && t.kind === "invoice";
  const excelKinds = [
    { kind: "tax", label: "Tax Invoice" },
    { kind: "state_charge", label: "State-Charge Invoice" },
  ] as const;
  const excelBlocks = excelKinds.map((k) => layouts.block(tradeTemplateKey("sales", "invoice", k.kind), "excel"));
  const excelBlocked = excelBlocks.every((b) => b !== null) ? excelBlocks[0] : null;
  const exportExcel = (kind: "tax" | "state_charge") =>
    void excelRunner.run(async () => saveFile(await tradeApi.postedXlsx(book, posted.posted_no, { kind })), "The invoice can't be exported to Excel");
  const excelAction = {
    label: "Export to Excel",
    icon: <DocumentTableArrowRightRegular />,
    disabled: excelRunner.busy || excelBlocked !== null,
    hint: excelBlocked ?? undefined,
    onClick: () => exportExcel(excelBlocks[0] === null ? "tax" : "state_charge"),
    menu: excelKinds.map((k, i) => ({
      label: k.label,
      disabled: excelBlocks[i] !== null,
      hint: excelBlocks[i] ?? undefined,
      onClick: () => exportExcel(k.kind),
    })),
  };
  const entriesPath = `${bookPath}/${t.side === "sales" ? "sales/customer-entries" : "purchases/vendor-entries"}?party=${posted.party}`;
  const ledgerAction = {
    label: "Ledger Entries",
    icon: <TextBulletListSquareRegular />,
    onClick: () => navigate(entriesPath),
  };
  return (
    <>
      <DocumentPage
        caption={t.postedCard}
        title={[posted.document_no, party?.name].filter(Boolean).join(" · ")}
        // Tabs from page 132 (Promoted). BACKEND-GAP(missing): Update Document, Track Package,
        // Change Payment Service (Process); Email, Send (Print/Send); Statistics, Comments, Activity
        // Log: nothing in the backend.
        // Not built yet; endpoints exist: Attach as PDF and Incoming Document (files/items/{id}/link).
        // Dimensions: greyed until the owner decides.
        groups={[
          {
            label: "Correct",
            actions: [
              {
                ...del.action(
                  txText(posted.gl_tx),
                  posted.document_no,
                  posted.reversed_by !== null
                    ? "This document is already cancelled"
                    : posted.reverses !== null
                      ? "This document is itself a reversal"
                      : null,
                ),
                disabled: posted.reversed_by !== null || posted.reverses !== null,
              },
              ...(t.kind === "invoice"
                ? [
                    {
                      label: "Correct",
                      icon: <DocumentEditRegular />,
                      disabled: posted.reversed_by !== null,
                      onClick: () => setCorrecting(true),
                    },
                  ]
                : []),
              {
                label: "Cancel",
                icon: <ArrowUndoRegular />,
                disabled: posted.reversed_by !== null,
                onClick: () => setCancelling(true),
              },
              ...(t.kind === "invoice"
                ? [
                    {
                      label: "Create Corrective Credit Memo",
                      icon: <DocumentArrowLeftRegular />,
                      disabled: posted.reversed_by !== null,
                      onClick: () => setCrediting(true),
                    },
                  ]
                : []),
              {
                label: posted.reverses !== null ? `Show Canceled ${noun}` : `Show Canceling Document`,
                icon: <LinkRegular />,
                disabled: posted.reverses === null && posted.reversed_by === null,
                onClick: () => openPosted((posted.reverses ?? posted.reversed_by)!),
              },
              {
                label: "Find entries...",
                icon: <DocumentSearchRegular />,
                onClick: () => navigate(`${bookPath}/gl/find-entries?doc=${encodeURIComponent(posted.document_no)}`),
              },
            ],
          },
          {
            label: "Print/Send",
            actions: [
              {
                label: "Print",
                icon: <PrintRegular />,
                disabled: printBlocked !== null,
                hint: printBlocked ?? undefined,
                onClick: () => setPrinting(true),
              },
              {
                label: "Send by Email...",
                icon: <MailRegular />,
                onClick: () => setEmailing(true),
              },
              ...(isSalesInvoice ? [excelAction] : []),
              ...(printBlocked !== null
                ? [{ label: "Report Layouts", icon: <DocumentSettingsRegular />, onClick: () => navigate(reportLayoutsPath(book)) }]
                : []),
            ],
          },
          {
            label: noun,
            actions: [
              greyed("Dimensions", <TagMultipleRegular />),
              {
                label: "Item Charge Assignments",
                icon: <VehicleTruckProfileRegular />,
                disabled: !posted.item_charge_assignments?.length,
                hint: posted.item_charge_assignments?.length ? undefined : "No Charge (Item) lines on this document",
                onClick: () =>
                  navigate(`${bookPath}/inventory/item-charges?doc=${encodeURIComponent(posted.document_no)}`),
              },
              {
                label: t.party,
                icon: <PersonRegular />,
                onClick: () => navigate(partyPath),
              },
            ],
          },
        ]}
        menus={[
          {
            label: "Related",
            groups: [
              {
                label: t.party,
                actions: [{ label: t.party, icon: <PersonRegular />, onClick: () => navigate(partyPath) }, ledgerAction],
              },
              ...(t.kind === "credit_memo"
                ? [
                    {
                      label: "Application",
                      actions: [
                        {
                          label: appliesNo ? `Applies-to ${appliesTypeText} ${appliesNo}` : "Applies-to Document",
                          icon: <DocumentSettingsRegular />,
                          disabled: !appliesNo || (appliesType !== "invoice" && appliesType !== "credit_memo"),
                          hint: appliesNo ? undefined : "This credit memo was not applied to a document when it was posted",
                          onClick: openApplied,
                        },
                      ],
                    },
                  ]
                : []),
            ],
          },
        ]}
        loading={false}
        error={null}
        header={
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
                    <TextField label="No." value={posted.document_no} readOnly />
                    <TextField label={`${t.party} No.`} value={party?.document_no ?? ""} readOnly />
                    <TextField label={`${t.party} Name`} value={party?.name ?? ""} readOnly />
                    <TextField label="Posting Description" value={snapshot.description} readOnly />
                    <TextField label="Phone No." value={String(snapshot.phone ?? "")} readOnly />
                    <TextField label="Email" value={String(snapshot.email ?? "")} readOnly />
                    <TextField label="Contact" value={String(snapshot.contact ?? "")} readOnly />
                    <TextField
                      label={t.side === "sales" ? "Salesperson Code" : "Purchaser Code"}
                      value={String(posted.salesperson_code ?? snapshot.salesperson_code ?? "")}
                      readOnly
                    />
                    {t.side === "sales" && (
                      <TextField label="Your Reference" value={String(snapshot.your_reference ?? "")} readOnly />
                    )}
                    {t.kind === "credit_memo" && (
                      <TextField label="Applies-to Doc. Type" value={appliesTypeText} readOnly />
                    )}
                    {t.kind === "credit_memo" && (
                      <TextField label="Applies-to Doc. No." value={appliesNo ?? ""} readOnly />
                    )}
                  </>
                }
                right={
                  <>
                    <TextField label="Document Date" value={date(snapshot.document_date)} readOnly />
                    <TextField label="Posting Date" value={date(posted.posting_date)} readOnly />
                    <TextField label="Due Date" value={date(posted.due_date)} readOnly />
                    <TextField
                      label={
                        t.side === "sales"
                          ? "External Document No."
                          : t.kind === "invoice"
                            ? "Vendor Invoice No."
                            : "Vendor Cr. Memo No."
                      }
                      value={snapshot.external_document_no ?? ""}
                      readOnly
                    />
                    <SwitchField label="Cancelled" checked={posted.reversed_by !== null} />
                    <SwitchField label="Corrective" checked={posted.reverses !== null} />
                  </>
                }
              />
            </FastTab>
            <FastTab
              title={`${noun} Details`}
              summary={docRate ? [posted.currency, basePerForeign(docRate)] : [posted.currency]}
            >
              <FieldGrid
                left={
                  <>
                    <TextField label="Currency Code" value={posted.currency} readOnly />
                    {docForeign && (
                      <TextField
                        label={`Exchange Rate (${posted.currency})`}
                        title={`${baseCurrency} per 1 ${posted.currency}, the rate this document was posted with`}
                        value={docRate ? basePerForeign(docRate) : ""}
                        readOnly
                        number
                      />
                    )}
                    {parallelRates.map(([cur, rate]) => (
                      <TextField
                        key={`rate-${cur}`}
                        label={`Exchange Rate (${cur})`}
                        title={`${cur} per 1 ${baseCurrency}, the rate this document was posted with`}
                        value={foreignPerBase(rate)}
                        readOnly
                        number
                      />
                    ))}
                    <SwitchField label="Prices Including VAT" checked={snapshot.prices_include_vat} />
                  </>
                }
                right={<TextField label="Reason Code" value={snapshot.reason ?? ""} readOnly />}
              />
            </FastTab>
          </>
        }
        lines={<DataTable label="Lines" layoutKey={`trade.posted.lines.${t.side}`} rows={snapshot.lines} columns={columns} rowKey={(l) => l.line_no} />}
        totals={
          <FieldGrid
            left={
              <>
                <TextField
                  label={`Total Excl. VAT (${posted.currency})`}
                  value={amount(posted.total_net)}
                  readOnly
                  number
                />
                {posted.total_wht !== undefined && (
                  <TextField
                    label={`Withholding Tax (${posted.currency})`}
                    value={amount(posted.total_wht)}
                    readOnly
                    number
                  />
                )}
              </>
            }
            right={
              <>
                <TextField label={`Total VAT (${posted.currency})`} value={amount(posted.total_vat)} readOnly number />
                <TextField
                  label={`Total Incl. VAT (${posted.currency})`}
                  value={amount(posted.total_gross)}
                  readOnly
                  number
                  strong
                />
              </>
            }
          />
        }
        factbox={
          <FactBoxPane book={book} recordKey={{ trade: { posted: posted.posted_no } }}>
            <PartyDetailsFactBox
              kind={partyKind}
              party={party}
              balance={stats.data ? { balance: stats.data.balance, overdue: stats.data.due } : null}
              loading={stats.loading}
              onOpenParty={party ? () => navigate(partyPath) : undefined}
              onOpenBalance={party ? () => navigate(entriesPath) : undefined}
            />
            {party && (
              <PartyStatisticsFactBox
                kind={partyKind}
                party={party}
                stats={stats.data}
                loading={stats.loading}
                onOpenParty={() => navigate(partyPath)}
                onOpenEntries={() => navigate(entriesPath)}
              />
            )}
            <RelatedGlEntriesFactBox
              book={book}
              txs={[posted.gl_tx, posted.inventory_gl_tx]}
              onOpenVoucher={(tx) => navigate(`${bookPath}/gl/vouchers/${tx}`)}
            />
          </FactBoxPane>
        }
      />
      {del.dialog}
      <TradeReverseDialog
        book={book}
        doc={cancelling ? posted : null}
        onDone={(o) => {
          setCancelling(false);
          const a = afterCancel(bookPath, o);
          navigate(a.to, a.state);
        }}
        onClose={() => setCancelling(false)}
      />
      <CorrectiveCreditMemoDialog
        book={book}
        doc={crediting ? posted : null}
        onDone={(draftNo) => {
          const memo = docType(posted.side, "credit_memo");
          if (memo) navigate(`${bookPath}/${memo.path}/${draftNo}`);
        }}
        onClose={() => setCrediting(false)}
      />
      <CorrectDialog
        book={book}
        doc={correcting ? posted : null}
        onDone={(draftNo) => navigate(`${bookPath}/${t.path}/${draftNo}`)}
        onClose={() => setCorrecting(false)}
      />
      <EmailDialog
        book={book}
        open={emailing}
        to={party?.email ?? ""}
        subject={`${noun} ${posted.document_no}`}
        body={`Dear ${party?.name ?? ""},\n\nPlease find attached ${noun.toLowerCase()} ${posted.document_no}.\n\nKind regards`}
        attachmentName={`${noun.replace(" ", "")}-${posted.document_no}.pdf`}
        loadAttachment={async () => (await tradeApi.postedPdf(book, posted.posted_no)).blob}
        recordKind="trade_posted"
        recordId={String(posted.posted_no)}
        onClose={() => setEmailing(false)}
        onSent={() => {
          setEmailing(false);
          setSentNotice(true);
        }}
      />
      <ConfirmDialog
        open={sentNotice}
        title="Email sent"
        yesLabel="OK"
        noLabel="Close"
        onYes={() => setSentNotice(false)}
        onNo={() => setSentNotice(false)}
      >
        The email has been sent.
      </ConfirmDialog>
      <PrintPreviewDialog
        open={printing}
        title={`Print ${posted.document_no}`}
        showInvoiceKind={t.side === "sales" && t.kind === "invoice"}
        defaultKind={party?.vat_registration_no || party?.tax_id ? "tax" : "commercial"}
        taxInvoiceWarnings={[
          ...(!(party?.vat_registration_no || party?.tax_id) ? [`${t.party} has no VAT Registration No. (TIN).`] : []),
          ...(localLang && party && !party.local_name?.trim()
            ? [`${t.party} is missing local statutory name (${localLang.shortCode}).`]
            : []),
        ]}
        versions={(kind) =>
          layouts.overview ? layoutChoices(layouts.overview, tradeTemplateKey(t.side, t.kind, kind)) : []
        }
        loadPdf={(opts) => tradeApi.postedPdf(book, posted.posted_no, opts)}
        layoutsPath={reportLayoutsPath(book)}
        onClose={() => setPrinting(false)}
      />
      {excelRunner.dialog}
    </>
  );
}
