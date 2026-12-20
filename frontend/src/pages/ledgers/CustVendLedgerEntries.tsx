import { useState } from "react";
import { useNavigate, useParams, useSearchParams } from "react-router-dom";
import { MessageBar, MessageBarBody } from "@fluentui/react-components";
import {
  ArrowUndoRegular,
  DocumentRegular,
  DocumentSearchRegular,
  MoneyRegular,
  LinkMultipleRegular,
  LinkDismissRegular,
  PersonRegular,
} from "@fluentui/react-icons";
import { arApApi, type CvEntry, type PartyKind } from "../../api/arAp";
import { amount, date, documentType } from "../../lib/format";
import { appliedEntryIds, cvEntryDocumentPath, paymentPath } from "../../lib/cvDocument";
import { cvEntryStyle, isOpenAmount, signedText } from "../../lib/ledger";
import { today } from "../../lib/period";
import { useLoad } from "../../lib/useLoad";
import { usePagedList } from "../../lib/usePagedList";
import { useSession } from "../../session";
import { ListPage } from "../../templates/ListPage";
import { CellLink, ReadOnlyCheck, StyledText } from "../../templates/parts/Cells";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { DrillFilterBar, dateRangeFilter } from "../../templates/parts/DrillFilterBar";
import type { FilterDef } from "../../templates/parts/FilterPane";
import { FactBox, FactBoxPane, FactRows } from "../../templates/parts/FactBox";
import { RelatedGlEntriesFactBox } from "../../templates/parts/RelatedGlEntries";
import { useWithdrawn } from "../../templates/parts/Withdrawn";
import { txText } from "../../lib/voucher";
import { useDeletePosted } from "../gl/DeletePostedDialog";
import { ApplyEntriesDialog } from "./ApplyEntriesDialog";
import { PartyDetailsFactBox, usePartyBalance } from "./PartyStatistics";
import { ReverseEntryDialog } from "./ReverseEntryDialog";
import { UnapplyDialog } from "./UnapplyDialog";

export function CustVendLedgerEntriesPage(props: { kind: PartyKind }) {
  const kind = props.kind;
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const [params] = useSearchParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const partyParam = params.get("party");
  const partyId = partyParam === null ? undefined : Number(partyParam);
  const fromParam = params.get("from")?.trim() || undefined;
  const toParam = params.get("to")?.trim() || undefined;
  const sideParam = params.get("side") === "debit" || params.get("side") === "credit" ? params.get("side") : undefined;
  const openOnly = params.get("open") === "true";
  const idsParam = params.get("ids");
  const onlyIds = idsParam ? new Set(idsParam.split(",").map(Number)) : null;
  const appliedTo = params.get("applied_to");
  const { bookPreferences } = useSession();
  const workDate = bookPreferences?.work_date ?? today();
  const [reload, setReload] = useState(0);
  const withdrawn = useWithdrawn(`arap.entries.${kind}`);
  const list = usePagedList(
    (q) =>
      arApApi.entriesPage(book, kind, {
        kind,
        party_id: partyId,
        from: fromParam,
        to: toParam,
        side: sideParam ?? undefined,
        ids: idsParam ?? undefined,
        open: openOnly ? "true" : undefined,
        ...withdrawn.query,
        ...q,
      }),
    [book, kind, partyId, fromParam, toParam, sideParam, idsParam, openOnly, reload, withdrawn.show],
  );
  const loaded = useLoad(
    () =>
      Promise.all([
        arApApi.parties(book, kind),
        arApApi.applications(book, kind, { kind, party_id: partyId, active: true }).catch(() => []),
      ]),
    [book, kind, partyId, reload],
  );
  const [selected, setSelected] = useState<number | null>(null);
  const [dialog, setDialog] = useState<"apply" | "unapply" | "reverse" | null>(null);
  const [error, setError] = useState<string | null>(null);

  const entries = list.rows;
  const [parties, apps] = loaded.data ?? [[], []];
  const partyById = new Map(parties.map((p) => [p.system_id, p]));
  const party = partyId === undefined ? undefined : partyById.get(partyId);
  const rows = entries;
  const del = useDeletePosted(book);
  const deleteBlock = (e: CvEntry) =>
    e.reversed_by !== null ? "This entry has already been reversed." : e.reverses !== null ? "This entry is itself a reversal." : null;
  const filterDefs: FilterDef[] = [
    { key: "from", label: "Posting Date from", kind: "date" },
    { key: "to", label: "Posting Date to", kind: "date" },
    { key: "document_no", label: "Document No.", kind: "text" },
    { key: "due_to", label: "Due Date to", kind: "date" },
    {
      key: "open",
      label: "Open",
      kind: "choice",
      choices: [
        { value: "true", text: "Open only" },
      ],
    },
  ];
  const drillFilters = [
    party ? `${party.document_no} · ${party.name}` : null,
    dateRangeFilter(fromParam, toParam),
    sideParam ? (sideParam === "debit" ? "Debit entries" : "Credit entries") : null,
    openOnly ? "Open only" : null,
    onlyIds ? (appliedTo ? `Applied entries of ${appliedTo}` : `${onlyIds.size} selected ${onlyIds.size === 1 ? "entry" : "entries"}`) : null,
  ].filter((x): x is string => x !== null);
  const current = rows.find((e) => e.system_id === selected) ?? rows[0] ?? null;
  const [balanceTick, setBalanceTick] = useState(0);
  const currentBalance = usePartyBalance(book, kind, current?.party_id, balanceTick);
  const who = kind === "customer" ? "Customer" : "Vendor";
  const title = kind === "customer" ? "Customer Ledger Entries" : "Vendor Ledger Entries";
  const look = (e: CvEntry) => cvEntryStyle(e, workDate, e.closed_at_date ?? null);
  const showDocument = async (e: CvEntry) => {
    setError(null);
    const path = await cvEntryDocumentPath(book, bookPath, e);
    if (path) navigate(path);
    else setError(`There is no document to show for ${e.document_no}.`);
  };
  const canPayTo = (e: CvEntry | null) =>
    e !== null &&
    isOpenAmount(e.remaining_foreign) &&
    (e.doc_type === "invoice" || e.doc_type === "finance_charge_memo" || e.doc_type === "reminder");
  const createPayment = () => {
    if (!current) return;
    const q = new URLSearchParams({ party: String(current.party_id) });
    if (canPayTo(current)) {
      q.set("apply", String(current.system_id));
      q.set("amount", current.remaining_foreign);
    }
    navigate(`${bookPath}/${paymentPath(kind)}/new?${q.toString()}`);
  };
  const applied = current ? appliedEntryIds(current.system_id, apps) : [];
  const openApplied = () =>
    current &&
    navigate(
      `${bookPath}/${kind === "customer" ? "sales/customer-entries" : "purchases/vendor-entries"}?ids=${applied.join(",")}&applied_to=${encodeURIComponent(current.document_no)}`,
    );
  const applyCurrent = () => {
    if (!current) return;
    if (!isOpenAmount(current.remaining_foreign)) {
      setError("One or more of the entries that you selected is closed. You cannot apply closed entries.");
      return;
    }
    setError(null);
    setDialog("apply");
  };
  const done = () => {
    setDialog(null);
    setReload((n) => n + 1);
  };

  // BACKEND-GAP(field): Customer Posting Group shown per entry, Bal. Account, Pmt. Discount Date,
  // Original Pmt. Disc. Possible, Payment Method, Salesperson / Purchaser, User ID, Source Code and
  // the entry's dimensions: an entry from GET ar-ap/entries carries none of them.
  const columns: Column<CvEntry>[] = [
    { id: "date", header: "Posting Date", width: 100, render: (e) => date(e.posting_date) },
    { id: "docdate", header: "Document Date", width: 100, render: (e) => date(e.document_date) },
    {
      id: "type",
      header: "Document Type",
      width: 110,
      render: (e) => <StyledText look={look(e)}>{e.doc_type ? documentType(e.doc_type) : ""}</StyledText>,
    },
    {
      id: "doc",
      header: "Document No.",
      width: 120,
      render: (e) => (
        <CellLink look={look(e)} onClick={() => void showDocument(e)}>
          {e.document_no}
        </CellLink>
      ),
    },
    { id: "party", header: `${who} No.`, width: 100, render: (e) => partyById.get(e.party_id)?.document_no ?? "" },
    { id: "name", header: `${who} Name`, width: 180, render: (e) => partyById.get(e.party_id)?.name ?? "" },
    { id: "desc", header: "Description", width: 200, render: (e) => e.memo },
    { id: "cur", header: "Currency Code", width: 80, render: (e) => e.original_foreign.currency },
    {
      id: "orig",
      header: "Original Amount",
      width: 120,
      align: "end",
      render: (e) => amount(signedText(e.original_foreign.amount, e.side), e.original_foreign.currency),
    },
    {
      id: "origlcy",
      header: "Original Amt. (LCY)",
      width: 120,
      align: "end",
      defaultHidden: true,
      render: (e) => amount(signedText(e.original_base.amount, e.side)),
    },
    {
      id: "amt",
      header: "Amount",
      width: 120,
      align: "end",
      render: (e) => amount(signedText(e.original_foreign.amount, e.side), e.original_foreign.currency),
    },
    {
      id: "lcy",
      header: "Amount (LCY)",
      width: 120,
      align: "end",
      render: (e) => amount(signedText(e.original_base.amount, e.side)),
    },
    {
      id: "rem",
      header: "Remaining Amount",
      width: 120,
      align: "end",
      render: (e) => amount(signedText(e.remaining_foreign, e.side), e.original_foreign.currency),
    },
    {
      id: "remlcy",
      header: "Remaining Amt. (LCY)",
      width: 130,
      align: "end",
      render: (e) => amount(signedText(e.remaining_base, e.side)),
    },
    { id: "due", header: "Due Date", width: 100, render: (e) => <StyledText look={look(e)}>{date(e.due_date)}</StyledText> },
    {
      id: "open",
      header: "Open",
      width: 60,
      render: (e) => <ReadOnlyCheck checked={isOpenAmount(e.remaining_foreign)} label="Open" />,
    },
    {
      id: "reversed",
      header: "Reversed",
      width: 70,
      defaultHidden: true,
      render: (e) => <ReadOnlyCheck checked={e.reversed_by !== null || e.reverses !== null} label="Reversed" />,
    },
    {
      id: "closedat",
      header: "Closed at Date",
      width: 100,
      defaultHidden: true,
      render: (e) => date(e.closed_at_date ?? null),
    },
    {
      id: "revby",
      header: "Reversed by Entry No.",
      width: 90,
      align: "end",
      defaultHidden: true,
      render: (e) => (e.reversed_by !== null ? String(e.reversed_by) : ""),
    },
    {
      id: "revof",
      header: "Reversed Entry No.",
      width: 90,
      align: "end",
      defaultHidden: true,
      render: (e) => (e.reverses !== null ? String(e.reverses) : ""),
    },
    { id: "no", header: "Entry No.", width: 80, align: "end", render: (e) => String(e.system_id) },
  ];
  const extColumn: Column<CvEntry> = {
    id: "ext",
    header: "External Document No.",
    width: 120,
    defaultHidden: kind === "customer",
    render: (e) => e.external_document_no ?? "",
  };
  if (kind === "customer") columns.push(extColumn);
  else columns.splice(columns.findIndex((c) => c.id === "doc") + 1, 0, extColumn);

  return (
    <>
      <ListPage
        caption={party ? `${party.document_no} · ${party.name}` : title}
        title={title}
        list={list}
        filterDefs={filterDefs}
        quick={[withdrawn.action]}
        // BACKEND-GAP(missing): Create Finance Charge Memo, Reminder/Fin. Charge Entries, Detailed
        // Ledger Entries, Dimensions / Set Dimension Filter (an entry has no dimensions), Show
        // Document (the entry does not carry its posted document's number): nothing in the backend.
        // Create Reminder: the reminders design is paused (owner); left out.
        groups={[
          {
            label: "Process",
            actions: [
              {
                label: "Show Document",
                icon: <DocumentRegular />,
                disabled: !current,
                onClick: () => current && void showDocument(current),
              },
              {
                label: "Apply Entries",
                icon: <LinkMultipleRegular />,
                split: true,
                disabled: !current,
                onClick: applyCurrent,
                menu: [
                  {
                    label: "Apply Entries",
                    icon: <LinkMultipleRegular />,
                    disabled: !current,
                    onClick: applyCurrent,
                  },
                  {
                    label: "Unapply Entries",
                    icon: <LinkDismissRegular />,
                    disabled: !current,
                    onClick: () => setDialog("unapply"),
                  },
                ],
              },
              {
                label: "Find entries...",
                icon: <DocumentSearchRegular />,
                disabled: !current,
                onClick: () =>
                  current &&
                  navigate(
                    `${bookPath}/gl/find-entries?document_no=${encodeURIComponent(current.document_no)}&posting_date=${encodeURIComponent(current.posting_date)}`,
                  ),
              },
              {
                label: "Create Payment",
                icon: <MoneyRegular />,
                disabled: !current,
                onClick: createPayment,
              },
              {
                label: "Reverse Transaction...",
                icon: <ArrowUndoRegular />,
                disabled: !current || current.reversed_by !== null || current.reverses !== null,
                onClick: () => setDialog("reverse"),
              },
              del.action(current?.gl_tx ? txText(current.gl_tx) : null, current?.document_no, current ? deleteBlock(current) : null),
            ],
          },
          {
            label: "Entry",
            actions: [
              {
                label: "Applied Entries",
                icon: <LinkMultipleRegular />,
                disabled: !current || applied.length === 0,
                onClick: openApplied,
              },
              {
                label: who,
                icon: <PersonRegular />,
                disabled: !current,
                onClick: () =>
                  current &&
                  navigate(`${bookPath}/${kind === "customer" ? "customers" : "vendors"}/${current.party_id}`),
              },
            ],
          },
        ]}
        factbox={
          current ? (
            <FactBoxPane>
              {/* BACKEND-GAP(missing): Detailed Ledger Entries count (BC page 9106 NoOfDetailedCustomerEntries) and Pmt. Discount Date: there is no detailed customer/vendor ledger entry list in ar-ap. */}
              <FactBox title={`${kind === "customer" ? "Customer" : "Vendor"} Ledger Entry Details`}>
                <FactRows
                  rows={[
                    [
                      "Document",
                      <CellLink onClick={() => void showDocument(current)}>
                        {`${current.doc_type ? documentType(current.doc_type) : ""} ${current.document_no}`.trim()}
                      </CellLink>,
                    ],
                    ["Due Date", <StyledText look={look(current)}>{date(current.due_date)}</StyledText>],
                    [
                      "Applied Entries",
                      applied.length > 0 ? (
                        <CellLink onClick={openApplied}>
                          {String(applied.length)}
                        </CellLink>
                      ) : (
                        "0"
                      ),
                    ],
                  ]}
                />
              </FactBox>
              <PartyDetailsFactBox
                kind={kind}
                party={partyById.get(current.party_id)}
                balance={currentBalance.data}
                onOpenParty={() => navigate(`${bookPath}/${kind === "customer" ? "customers" : "vendors"}/${current.party_id}`)}
              />
              <RelatedGlEntriesFactBox
                book={book}
                txs={[current.gl_tx]}
                onOpenVoucher={(tx) => navigate(`${bookPath}/gl/vouchers/${tx}`)}
              />
            </FactBoxPane>
          ) : undefined
        }
        error={list.error ?? loaded.error}
      >
        <DrillFilterBar
          filters={drillFilters}
          onClear={() => navigate(`${bookPath}/${kind === "customer" ? "sales/customer-entries" : "purchases/vendor-entries"}`)}
        />
        {error && (
          <MessageBar intent="error">
            <MessageBarBody>{error}</MessageBarBody>
          </MessageBar>
        )}
        <DataTable
          label={title}
          layoutKey={`arap.entries.${kind}`}
          rows={rows}
          columns={columns}
          rowKey={(e) => e.system_id}
          selectedKey={current?.system_id ?? null}
          onSelect={(e) => setSelected(e.system_id)}
          paging={list}
          rowActions={(e) => [del.action(e.gl_tx ? txText(e.gl_tx) : null, e.document_no, deleteBlock(e))]}
        />
      </ListPage>
      {del.dialog}
      <ApplyEntriesDialog
        book={book}
        entry={dialog === "apply" ? current : null}
        onDone={done}
        onClose={() => setDialog(null)}
      />
      <UnapplyDialog
        book={book}
        entry={dialog === "unapply" ? current : null}
        onDone={done}
        onClose={() => setDialog(null)}
      />
      <ReverseEntryDialog
        entry={dialog === "reverse" ? current : null}
        reverse={async (reversalDate, memo) => {
          if (!current) return;
          const r = await arApApi.reverseEntry(book, kind, current.system_id, { reversal_date: reversalDate, memo });
          setSelected(r.system_id);
          setError(null);
          setBalanceTick((n) => n + 1);
          done();
        }}
        onClose={() => setDialog(null)}
      />
    </>
  );
}
