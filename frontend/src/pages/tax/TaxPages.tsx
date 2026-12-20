import { useMemo, useState } from "react";
import { useParams } from "react-router-dom";
import { CheckmarkCircleRegular } from "@fluentui/react-icons";
import { glApi } from "../../api/gl";
import { taxApi, type TaxFiling, type VatEntry, type WhtEntry } from "../../api/tax";
import { ACCT_CLASSES, accountOptions as filterAccountOptions } from "../../lib/accountFilter";
import { amount, date, label } from "../../lib/format";
import { monthOf, today } from "../../lib/period";
import { useLoad } from "../../lib/useLoad";
import { usePagedList } from "../../lib/usePagedList";
import { ListPage } from "../../templates/ListPage";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import type { FilterDef } from "../../templates/parts/FilterPane";
import { FieldGrid, LookupField, TextField } from "../../templates/parts/Field";
import { SeriesNoField } from "../../templates/parts/SeriesNoField";
import { ErrorBanner, StatusBadge } from "../../templates/parts/UiStates";
import { CellText } from "../../templates/parts/Cells";
import { useRunAction } from "../../templates/parts/ErrorDialog";

const VAT_CALC_TEXT: Record<string, string> = {
  standard: "Normal VAT",
  zero_rated: "Normal VAT",
  exempt: "Normal VAT",
  reverse_charge: "Reverse Charge VAT",
  full_vat: "Full VAT",
};

export function VatEntriesPage() {
  const { book = "" } = useParams();
  const [selected, setSelected] = useState<number | null>(null);
  const list = usePagedList((q) => taxApi.vatEntriesPage(book, q), [book]);
  const rows = list.rows;
  const runner = useRunAction();
  const [vatDates, setVatDates] = useState<Record<number, string>>({});
  const commitVatDate = (r: VatEntry) => {
    const next = vatDates[r.system_id];
    if (next === undefined || next === "" || next === r.vat_date) return;
    void runner
      .run(async () => {
        await taxApi.setVatDate(book, r.system_id, next);
        list.reload();
      }, "The VAT Date can't be changed")
      .finally(() =>
        setVatDates((m) => {
          const { [r.system_id]: _, ...rest } = m;
          return rest;
        }),
      );
  };
  const filterDefs: FilterDef[] = [
    { key: "from", label: "Posting Date from", kind: "date" },
    { key: "to", label: "Posting Date to", kind: "date" },
    { key: "document_no", label: "Document No.", kind: "text" },
    {
      key: "direction",
      label: "Direction",
      kind: "choice",
      choices: [
        { value: "output", text: "Output" },
        { value: "input", text: "Input" },
      ],
    },
  ];

  const yes = (v: boolean) => (v ? "Yes" : "No");
  const no = (v: number | null) => (v === null ? "" : String(v));
  const columns: Column<VatEntry>[] = [
    { id: "date", header: "Posting Date", width: 110, render: (r) => date(r.posting_date) },
    {
      id: "vdate",
      header: "VAT Date",
      width: 130,
      render: (r) =>
        r.settled_by !== null || r.reversed ? (
          date(r.vat_date)
        ) : (
          <CellText
            label="VAT Date"
            date
            value={vatDates[r.system_id] ?? r.vat_date}
            disabled={runner.busy}
            onChange={(v) => setVatDates((m) => ({ ...m, [r.system_id]: v }))}
            onCommit={() => commitVatDate(r)}
          />
        ),
    },
    { id: "ddate", header: "Document Date", width: 110, defaultHidden: true, render: (r) => (r.document_date ? date(r.document_date) : "") },
    { id: "dtype", header: "Document Type", width: 120, render: (r) => (r.document_type ? label(r.document_type) : "") },
    { id: "doc", header: "Document No.", width: 150, render: (r) => r.document_no },
    { id: "ext", header: "External Document No.", width: 150, defaultHidden: true, render: (r) => r.external_document_no ?? "" },
    { id: "dir", header: "Type", width: 90, render: (r) => (r.direction === "output" ? "Sale" : "Purchase") },
    { id: "bus", header: "VAT Bus. Posting Group", width: 120, render: (r) => r.vat_bus_group ?? "" },
    { id: "prod", header: "VAT Prod. Posting Group", width: 120, render: (r) => r.vat_prod_group ?? "" },
    { id: "ttype", header: "Tax Type", width: 110, render: (r) => r.tax_type },
    { id: "tkind", header: "Tax Kind", width: 90, defaultHidden: true, render: (r) => r.tax_kind.toUpperCase() },
    { id: "calc", header: "VAT Calculation Type", width: 130, render: (r) => VAT_CALC_TEXT[r.kind] ?? label(r.kind) },
    { id: "rate", header: "VAT %", width: 70, align: "end", render: (r) => r.rate_pct },
    { id: "base", header: "Base", width: 120, align: "end", render: (r) => amount(r.base_amount.amount) },
    { id: "vat", header: "Amount", width: 120, align: "end", render: (r) => amount(r.vat_amount.amount) },
    { id: "ndbase", header: "Non-Deductible VAT Base", width: 130, align: "end", defaultHidden: true, render: (r) => amount(r.non_deductible_base) },
    { id: "ndamt", header: "Non-Deductible VAT Amount", width: 130, align: "end", render: (r) => amount(r.non_deductible_amount) },
    { id: "diff", header: "VAT Difference", width: 110, align: "end", render: (r) => amount(r.vat_difference) },
    { id: "ubase", header: "Unrealized Base", width: 120, align: "end", defaultHidden: true, render: (r) => amount(r.unrealized_base) },
    { id: "uamt", header: "Unrealized Amount", width: 120, align: "end", defaultHidden: true, render: (r) => amount(r.unrealized_amount) },
    { id: "rubase", header: "Remaining Unrealized Base", width: 130, align: "end", defaultHidden: true, render: (r) => amount(r.remaining_unrealized_base) },
    { id: "ruamt", header: "Remaining Unrealized Amount", width: 130, align: "end", defaultHidden: true, render: (r) => amount(r.remaining_unrealized_amount) },
    { id: "uno", header: "Unrealized VAT Entry No.", width: 110, align: "end", defaultHidden: true, render: (r) => no(r.unrealized_vat_entry_no) },
    { id: "rbase", header: "Realized Base", width: 120, align: "end", defaultHidden: true, render: (r) => amount(r.realized_base) },
    { id: "ramt", header: "Realized Amount", width: 120, align: "end", defaultHidden: true, render: (r) => amount(r.realized_amount) },
    { id: "bpd", header: "Base Before Pmt. Disc.", width: 130, align: "end", defaultHidden: true, render: (r) => amount(r.base_before_pmt_disc) },
    { id: "scur", header: "Source Currency Code", width: 100, render: (r) => r.source_currency ?? "" },
    { id: "sbase", header: "Source Currency VAT Base", width: 130, align: "end", render: (r) => (r.source_currency ? amount(r.source_base) : "") },
    { id: "samt", header: "Source Currency VAT Amount", width: 130, align: "end", render: (r) => (r.source_currency ? amount(r.source_amount) : "") },
    { id: "party", header: "Bill-to/Pay-to No.", width: 120, render: (r) => r.party_no ?? "" },
    { id: "tin", header: "VAT Registration No.", width: 130, defaultHidden: true, render: (r) => r.counterparty_tin ?? "" },
    { id: "closed", header: "Closed", width: 70, render: (r) => yes(r.settled_by !== null) },
    { id: "rev", header: "Reversed", width: 80, render: (r) => yes(r.reversed) },
    { id: "revby", header: "Reversed by Entry No.", width: 110, align: "end", render: (r) => no(r.reversed_by_entry_no) },
    { id: "reven", header: "Reversed Entry No.", width: 110, align: "end", render: (r) => no(r.reversed_entry_no) },
    { id: "id", header: "Entry No.", width: 90, align: "end", render: (r) => String(r.system_id) },
  ];


  return (
    <ListPage
      caption="VAT Entries"
      title="VAT Entries"
      list={list}
      filterDefs={filterDefs}
    >
      <DataTable
        columns={columns}
        rows={rows}
        rowKey={(r) => r.system_id}
        selectedKey={selected ?? rows[0]?.system_id ?? null}
        onSelect={(r) => setSelected(r.system_id)}
        paging={list}
        label="VAT entries"
      />
      {runner.dialog}
    </ListPage>
  );
}

export function WhtEntriesPage() {
  const { book = "" } = useParams();
  const [selected, setSelected] = useState<number | null>(null);
  const list = usePagedList((q) => taxApi.whtEntriesPage(book, q), [book]);
  const rows = list.rows;
  const filterDefs: FilterDef[] = [
    { key: "from", label: "Posting Date from", kind: "date" },
    { key: "to", label: "Posting Date to", kind: "date" },
    { key: "document_no", label: "Document No.", kind: "text" },
  ];

  const columns: Column<WhtEntry>[] = [
    { id: "date", header: "Posting Date", width: 110, render: (r) => date(r.posting_date) },
    { id: "doc", header: "Document No.", width: 160, render: (r) => r.document_no },
    { id: "dir", header: "Type", width: 90, render: (r) => (r.direction === "output" ? "Sale" : "Purchase") },
    { id: "bus", header: "VAT Bus. Posting Group", width: 120, render: (r) => r.vat_bus_group ?? "" },
    { id: "prod", header: "VAT Prod. Posting Group", width: 120, render: (r) => r.vat_prod_group ?? "" },
    { id: "ttype", header: "Tax Type", width: 110, render: (r) => r.tax_type },
    { id: "rate", header: "WHT %", width: 80, align: "end", render: (r) => r.rate_pct },
    { id: "base", header: "Base", width: 130, align: "end", render: (r) => amount(r.taxable_base.amount) },
    { id: "wht", header: "Amount", width: 130, align: "end", render: (r) => amount(r.wht_amount.amount) },
    { id: "rev", header: "Reversed", width: 80, render: (r) => (r.reversed ? "Yes" : "No") },
    { id: "revby", header: "Reversed by Entry No.", width: 110, align: "end", render: (r) => (r.reversed_by_entry_no === null ? "" : String(r.reversed_by_entry_no)) },
    { id: "reven", header: "Reversed Entry No.", width: 110, align: "end", render: (r) => (r.reversed_entry_no === null ? "" : String(r.reversed_entry_no)) },
    { id: "id", header: "Entry No.", width: 90, align: "end", render: (r) => String(r.system_id) },
  ];


  return (
    <ListPage
      caption="Withholding Tax Entries"
      title="Withholding Tax Entries"
      list={list}
      filterDefs={filterDefs}
    >
      <DataTable
        columns={columns}
        rows={rows}
        rowKey={(r) => r.system_id}
        selectedKey={selected ?? rows[0]?.system_id ?? null}
        onSelect={(r) => setSelected(r.system_id)}
        paging={list}
        label="WHT entries"
      />
    </ListPage>
  );
}

export function TaxFilingsPage() {
  const { book = "" } = useParams();
  const [search, setSearch] = useState("");
  const [selected, setSelected] = useState<string | null>(null);
  const [tick, setTick] = useState(0);
  const loaded = useLoad(() => Promise.all([taxApi.filings(book), glApi.accounts(book)]), [book, tick]);
  const [filings, accounts] = loaded.data ?? [[], []];
  const accountOptions = useMemo(
    () => filterAccountOptions(accounts, { classes: ACCT_CLASSES.assetOrLiability }),
    [accounts],
  );
  const [settling, setSettling] = useState<"vat" | "wht" | null>(null);
  const [settleTitleKind, setSettleTitleKind] = useState<"vat" | "wht">("vat");
  const [fromDate, setFromDate] = useState(() => monthOf(today()).from);
  const [toDate, setToDate] = useState(() => today());
  const [settleDate, setSettleDate] = useState(() => today());
  const [acctId, setAcctId] = useState<number | null>(null);
  const [docNo, setDocNo] = useState("");
  const [desc, setDesc] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [info, setInfo] = useState<string | null>(null);

  const rows = useMemo(() => {
    const q = search.trim().toLowerCase();
    return filings.filter(
      (r) => !q || r.filing_no.toLowerCase().includes(q) || r.tax_type.toLowerCase().includes(q),
    );
  }, [filings, search]);

  const openSettle = (kind: "vat" | "wht") => {
    setError(null);
    setInfo(null);
    setDocNo(`${kind.toUpperCase()}-SET-${today().slice(0, 7)}`);
    setDesc(`${kind.toUpperCase()} settlement ${monthOf(today()).from}..${today()}`);
    setSettleTitleKind(kind);
    setSettling(kind);
  };

  const runSettle = async () => {
    if (!settling || !acctId) return;
    setBusy(true);
    setError(null);
    try {
      const body = {
        from_date: fromDate,
        to_date: toDate,
        settlement_date: settleDate,
        settlement_account: acctId,
        document_no: docNo.trim(),
        reason: null,
        dimensions: null,
        description: desc.trim() || `${settling.toUpperCase()} Settlement`,
      };
      const res = settling === "vat" ? await taxApi.settleVat(book, body) : await taxApi.settleWht(book, body);
      setSettling(null);
      setInfo(
        res.settlement
          ? `${settling.toUpperCase()} settlement posted.`
          : `No open ${settling.toUpperCase()} entries to settle in ${fromDate}..${toDate}.`,
      );
      setTick((t) => t + 1);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
      setSettling(null);
    } finally {
      setBusy(false);
    }
  };

  const columns: Column<TaxFiling>[] = [
    { id: "no", header: "Filing No.", width: 140, render: (r) => r.filing_no },
    { id: "type", header: "Tax Type", width: 140, render: (r) => label(r.tax_type) },
    { id: "from", header: "Period Start", width: 110, render: (r) => date(r.period_from) },
    { id: "to", header: "Period End", width: 110, render: (r) => date(r.period_to) },
    {
      id: "status",
      header: "Status",
      width: 110,
      render: (r) => <StatusBadge status={r.status} />,
    },
    { id: "due", header: "Tax Due", width: 130, align: "end", render: (r) => (r.total_tax_due ? amount(r.total_tax_due) : "") },
    { id: "memo", header: "Memo", width: 220, render: (r) => r.memo ?? "" },
  ];

  return (
    <>
      <ListPage
        caption="Tax Returns & Filings"
        title="Tax Returns & Filings"
        search={{ value: search, onChange: setSearch }}
        groups={[
          {
            label: "Settlement",
            actions: [
              { label: "Settle VAT...", icon: <CheckmarkCircleRegular />, disabled: busy, onClick: () => openSettle("vat") },
              { label: "Settle WHT...", icon: <CheckmarkCircleRegular />, disabled: busy, onClick: () => openSettle("wht") },
            ],
          },
        ]}
        loading={loaded.loading && !loaded.data}
        error={loaded.error}
      >
        <ErrorBanner message={error} onDismiss={() => setError(null)} />
        <ErrorBanner message={info} intent="success" onDismiss={() => setInfo(null)} />
        <DataTable
          columns={columns}
          rows={rows}
          rowKey={(r) => r.filing_no}
          selectedKey={selected ?? rows[0]?.filing_no ?? null}
          onSelect={(r) => setSelected(r.filing_no)}
          label="Tax filings"
        />
      </ListPage>
      <ConfirmDialog
        open={settling !== null}
        wide
        title={settleTitleKind === "vat" ? "Calculate & Post VAT Settlement" : "Calculate & Post WHT Settlement"}
        busy={busy}
        yesLabel="Post Settlement"
        noLabel="Cancel"
        canConfirm={Boolean(fromDate && toDate && settleDate && acctId && (settling === "vat" || docNo.trim()))}
        onYes={() => void runSettle()}
        onNo={() => setSettling(null)}
      >
        <FieldGrid
          left={
            <>
              <TextField label="Starting Date" type="date" required value={fromDate} onChange={setFromDate} />
              <TextField label="Ending Date" type="date" required value={toDate} onChange={setToDate} />
              <TextField label="Posting Date" type="date" required value={settleDate} onChange={setSettleDate} />
            </>
          }
          right={
            <>
              {settling === "vat" ? (
                <SeriesNoField label="Document No." usage="vat_settlement" date={settleDate} value={docNo} onChange={setDocNo} />
              ) : (
                <TextField label="Document No." required value={docNo} onChange={setDocNo} />
              )}
              <LookupField
                label="Settlement Account"
                required
                options={accountOptions}
                value={acctId}
                onPick={(id) => setAcctId(Number(id))}
              />
              <TextField label="Description" value={desc} onChange={setDesc} />
            </>
          }
        />
      </ConfirmDialog>
    </>
  );
}
