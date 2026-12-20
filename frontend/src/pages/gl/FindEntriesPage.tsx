import { useEffect, useMemo, useRef, useState } from "react";
import { useNavigate, useParams, useSearchParams } from "react-router-dom";
import { Link, MessageBar, MessageBarBody, Text, makeStyles, tokens } from "@fluentui/react-components";
import { ListRegular, PrintRegular, SearchRegular } from "@fluentui/react-icons";
import { arApApi } from "../../api/arAp";
import { bankApi } from "../../api/bank";
import { glApi, type FindEntriesResult } from "../../api/gl";
import { inventoryApi } from "../../api/inventory";
import { amount, date } from "../../lib/format";
import { useLoad } from "../../lib/useLoad";
import { txText } from "../../lib/voucher";
import { ReportPage } from "../../templates/ReportPage";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FastTab } from "../../templates/parts/FastTab";
import { FieldGrid, TextField } from "../../templates/parts/Field";

const useStyles = makeStyles({
  section: { marginTop: tokens.spacingVerticalL, display: "flex", flexDirection: "column", rowGap: tokens.spacingVerticalS },
  heading: { fontSize: tokens.fontSizeBase400, fontWeight: tokens.fontWeightSemibold },
});

interface LedgerBucket {
  key: string;
  label: string;
  count: number;
}

const BUCKETS: { key: keyof FindEntriesResult; countKey: string; label: string }[] = [
  { key: "gl_entries", countKey: "gl_entries", label: "G/L Entry" },
  { key: "posted_trade_documents", countKey: "posted_trade_documents", label: "Posted Trade Document" },
  { key: "ar_ap_entries", countKey: "ar_ap_entries", label: "Cust./Vendor Ledger Entry" },
  { key: "detailed_cv_entries", countKey: "detailed_cv_entries", label: "Detailed Cust./Vendor Entry" },
  { key: "bank_entries", countKey: "bank_entries", label: "Bank Account Ledger Entry" },
  { key: "item_entries", countKey: "item_entries", label: "Item Ledger Entry" },
  { key: "value_entries", countKey: "value_entries", label: "Value Entry" },
  { key: "vat_entries", countKey: "vat_entries", label: "VAT Entry" },
  { key: "wht_entries", countKey: "wht_entries", label: "WHT Entry" },
  { key: "fa_entries", countKey: "fa_entries", label: "FA Ledger Entry" },
  { key: "project_entries", countKey: "project_entries", label: "Project Ledger Entry" },
  { key: "service_entries", countKey: "service_entries", label: "Service Entry" },
  { key: "capacity_entries", countKey: "capacity_entries", label: "Capacity Ledger Entry" },
];

function str(v: unknown): string {
  if (v === null || v === undefined) return "";
  if (typeof v === "string" || typeof v === "number" || typeof v === "boolean") return String(v);
  return JSON.stringify(v);
}

export function FindEntriesPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const [params, setParams] = useSearchParams();

  const [doc, setDoc] = useState(params.get("doc") ?? params.get("document_no") ?? "");
  const [extDoc, setExtDoc] = useState(params.get("ext") ?? "");
  const [txNo, setTxNo] = useState(params.get("tx") ?? "");
  const [postingDate, setPostingDate] = useState(params.get("date") ?? params.get("posting_date") ?? "");
  const [result, setResult] = useState<FindEntriesResult | null>(null);
  const [selectedKey, setSelectedKey] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const refsLoaded = useLoad(
    () =>
      Promise.all([
        glApi.accounts(book).catch(() => []),
        inventoryApi.items(book).catch(() => []),
        inventoryApi.locations(book).catch(() => []),
        arApApi.allParties(book).catch(() => []),
        bankApi.accounts(book).catch(() => []),
      ]),
    [book],
  );
  const [accounts, items, locations, parties, bankAccounts] = refsLoaded.data ?? [[], [], [], [], []];
  const accountById = useMemo(() => new Map(accounts.map((a) => [a.id, a])), [accounts]);
  const itemById = useMemo(() => new Map(items.map((i) => [i.id, i])), [items]);
  const locationById = useMemo(() => new Map(locations.map((l) => [l.id, l])), [locations]);
  const partyById = useMemo(() => new Map(parties.map((p) => [p.system_id, p])), [parties]);
  const bankById = useMemo(() => new Map(bankAccounts.map((b) => [b.id, b])), [bankAccounts]);

  const formatCell = (key: string, val: unknown): string => {
    if (typeof val === "number") {
      if (key === "account" || key === "account_id" || key === "gl_account") {
        const a = accountById.get(val);
        if (a) return `${a.code} · ${a.name}`;
      }
      if (key === "item" || key === "item_id") {
        const it = itemById.get(val);
        if (it) return `${it.code} · ${it.name}`;
      }
      if (key === "location" || key === "location_id") {
        const loc = locationById.get(val);
        if (loc) return `${loc.code} · ${loc.name}`;
      }
      if (key === "party" || key === "party_id") {
        const p = partyById.get(val);
        if (p) return `${p.document_no} · ${p.name}`;
      }
      if (key === "bank_account" || key === "bank_account_id") {
        const b = bankById.get(val);
        if (b) return `${b.code} · ${b.name}`;
      }
    }
    return str(val);
  };

  const runSearch = async (d = doc, e = extDoc, t = txNo, dt = postingDate) => {
    const cleanDoc = d.trim();
    const cleanExt = e.trim();
    const cleanTx = t.trim();
    const cleanDate = dt.trim();
    if (!cleanDoc && !cleanExt && !cleanTx && !cleanDate) {
      setError("Enter a Document No., External Document No., Transaction No., or Posting Date.");
      return;
    }
    const nextParams = new URLSearchParams();
    if (cleanDoc) nextParams.set("doc", cleanDoc);
    if (cleanExt) nextParams.set("ext", cleanExt);
    if (cleanTx) nextParams.set("tx", cleanTx);
    if (cleanDate) nextParams.set("date", cleanDate);
    setParams(nextParams, { replace: true });

    setLoading(true);
    setError(null);
    try {
      const parsedTx = cleanTx ? Number(cleanTx.replace(/^TX-/i, "")) : undefined;
      const res = await glApi.findEntries(book, {
        doc: cleanDoc || undefined,
        external_document_no: cleanExt || undefined,
        tx_no: parsedTx !== undefined && Number.isFinite(parsedTx) ? parsedTx : undefined,
        date: cleanDate || undefined,
      });
      setResult(res);
      const firstNonEmpty = BUCKETS.find((b) => {
        const arr = res[b.key];
        return Array.isArray(arr) && arr.length > 0;
      });
      setSelectedKey(firstNonEmpty?.countKey ?? null);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
      setResult(null);
    } finally {
      setLoading(false);
    }
  };

  useEffect(() => {
    const d = params.get("doc") ?? params.get("document_no") ?? "";
    const e = params.get("ext") ?? "";
    const t = params.get("tx") ?? "";
    const dt = params.get("date") ?? params.get("posting_date") ?? "";
    if (d || e || t || dt) {
      void runSearch(d, e, t, dt);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [book]);

  const summaryRows: LedgerBucket[] = result
    ? BUCKETS.map((b) => {
        const arr = result[b.key];
        const count = result.counts?.[b.countKey] ?? (Array.isArray(arr) ? arr.length : 0);
        return { key: b.countKey, label: b.label, count };
      }).filter((r) => r.count > 0)
    : [];

  const summaryColumns: Column<LedgerBucket>[] = [
    {
      id: "table",
      header: "Related Entries",
      width: 260,
      render: (r) => <Link onClick={() => showRelated(r.key)}>{r.label}</Link>,
    },
    { id: "count", header: "No. of Entries", width: 140, align: "end", render: (r) => String(r.count) },
  ];

  const activeBucket = BUCKETS.find((b) => b.countKey === selectedKey);
  const detailRef = useRef<HTMLDivElement>(null);
  const showRelated = (key: string | null) => {
    if (key === null) return;
    setSelectedKey(key);
    requestAnimationFrame(() => detailRef.current?.scrollIntoView({ behavior: "smooth", block: "start" }));
  };

  return (
    <ReportPage
      caption="Find Entries"
      title="Find Entries"
      onRecalculate={() => void runSearch()}
      reportTabLast
      groups={[
        {
          label: "Home",
          actions: [
            {
              label: "Show Related Entries",
              icon: <ListRegular />,
              disabled: selectedKey === null,
              onClick: () => showRelated(selectedKey),
            },
            { label: "Find", icon: <SearchRegular />, disabled: loading, onClick: () => void runSearch() },
            { label: "Print...", icon: <PrintRegular />, disabled: true, hint: "Not available yet", onClick: () => undefined },
          ],
        },
      ]}
      loading={loading}
      error={error}
      options={
        <FastTab title="Document" summary={[doc, extDoc, txNo, postingDate]}>
          <FieldGrid
            left={
              <>
                <TextField label="Document No." value={doc} onChange={setDoc} onCommit={() => void runSearch()} />
                <TextField
                  label="External Document No."
                  value={extDoc}
                  onChange={setExtDoc}
                  onCommit={() => void runSearch()}
                />
              </>
            }
            right={
              <>
                <TextField label="Transaction No." value={txNo} onChange={setTxNo} onCommit={() => void runSearch()} />
                <TextField
                  label="Posting Date"
                  type="date"
                  value={postingDate}
                  onChange={setPostingDate}
                  onCommit={() => void runSearch()}
                />
              </>
            }
          />
        </FastTab>
      }
    >
      {result?.truncated && (
        <MessageBar intent="warning">
          <MessageBarBody>More than 500 records matched in one or more tables. Narrow your filter to inspect all entries.</MessageBarBody>
        </MessageBar>
      )}

      {result && summaryRows.length === 0 && (
        <MessageBar intent="info">
          <MessageBarBody>No matching entries found across any ledger.</MessageBarBody>
        </MessageBar>
      )}

      {summaryRows.length > 0 && (
        <div className={s.section}>
          <Text className={s.heading}>{`Related Entries (${result?.total_count ?? 0})`}</Text>
          <DataTable
            columns={summaryColumns}
            rows={summaryRows}
            rowKey={(r) => r.key}
            selectedKey={selectedKey}
            onSelect={(r) => setSelectedKey(r.key)}
            label="Related ledger counts"
          />
        </div>
      )}

      {result && activeBucket && selectedKey === "gl_entries" && (
        <div className={s.section} ref={detailRef}>
          <Text className={s.heading}>G/L Entries ({result.gl_entries.length})</Text>
          <DataTable
            columns={[
              {
                id: "tx",
                header: "Transaction",
                width: 110,
                render: (r) => {
                  const id = txText(r.transaction);
                  return (
                    <Link onClick={() => navigate(`${bookPath}/gl/vouchers/${encodeURIComponent(id)}`)}>{id}</Link>
                  );
                },
              },
              { id: "date", header: "Posting Date", width: 110, render: (r) => date(r.date.date) },
              { id: "doc", header: "Document No.", width: 140, render: (r) => r.header.document_no },
              {
                id: "acct",
                header: "G/L Account",
                width: 220,
                render: (r) => {
                  const a = accountById.get(r.account);
                  return a ? `${a.code} · ${a.name}` : String(r.account);
                },
              },
              { id: "cur", header: "Currency", width: 80, render: (r) => r.currency },
              { id: "amt", header: "Amount", width: 130, align: "end", render: (r) => amount(r.transaction_amount) },
              { id: "base", header: "Amount (LCY)", width: 130, align: "end", render: (r) => amount(r.base) },
            ]}
            rows={result.gl_entries.map((row, idx) => ({ ...row, _k: `${txText(row.transaction)}-${idx}` }))}
            rowKey={(r) => r._k}
            label="Matched G/L entries"
          />
        </div>
      )}

      {result && activeBucket && selectedKey === "posted_trade_documents" && (
        <div className={s.section} ref={detailRef}>
          <Text className={s.heading}>Posted Trade Documents ({result.posted_trade_documents.length})</Text>
          <DataTable
            columns={[
              {
                id: "doc",
                header: "No.",
                width: 150,
                render: (r) => {
                  const base =
                    r.side === "sales"
                      ? r.kind === "credit_memo"
                        ? "sales/posted-credit-memos"
                        : "sales/posted-invoices"
                      : r.kind === "credit_memo"
                        ? "purchases/posted-credit-memos"
                        : "purchases/posted-invoices";
                  return (
                    <Link onClick={() => navigate(`${bookPath}/${base}/${r.posted_no}`)}>{r.document_no}</Link>
                  );
                },
              },
              { id: "side", header: "Type", width: 150, render: (r) => `${r.side} ${r.kind.replace(/_/g, " ")}` },
              { id: "date", header: "Posting Date", width: 110, render: (r) => date(r.posting_date) },
              { id: "ext", header: "External Doc. No.", width: 150, render: (r) => r.external_document_no ?? "" },
              { id: "cur", header: "Currency", width: 80, render: (r) => r.currency },
              { id: "gross", header: "Total Incl. VAT", width: 140, align: "end", render: (r) => amount(r.total_gross) },
            ]}
            rows={result.posted_trade_documents}
            rowKey={(r) => String(r.posted_no)}
            label="Matched posted trade documents"
          />
        </div>
      )}

      {result && activeBucket && selectedKey !== "gl_entries" && selectedKey !== "posted_trade_documents" && (
        <div className={s.section} ref={detailRef}>
          <Text className={s.heading}>
            {activeBucket.label} ({(result[activeBucket.key] as Record<string, unknown>[]).length})
          </Text>
          <GenericRecordTable
            rows={result[activeBucket.key] as Record<string, unknown>[]}
            label={activeBucket.label}
            formatCell={formatCell}
          />
        </div>
      )}
    </ReportPage>
  );
}

function GenericRecordTable(props: {
  rows: Record<string, unknown>[];
  label: string;
  formatCell: (key: string, val: unknown) => string;
}) {
  const sample = props.rows[0] ?? {};
  const keys = Object.keys(sample).slice(0, 8);
  const keyed = props.rows.map((r, i) => ({ ...r, _k: str(r.entry_no ?? r.system_id ?? r.id ?? i) + `-${i}` }));
  const columns: Column<Record<string, unknown> & { _k: string }>[] = keys.map((k) => ({
    id: k,
    header: k.replace(/_/g, " ").replace(/\b\w/g, (m) => m.toUpperCase()),
    width: ["item", "item_id", "location", "location_id", "party", "party_id", "bank_account", "bank_account_id", "account", "gl_account"].includes(k)
      ? 190
      : 140,
    render: (r) => props.formatCell(k, r[k]),
  }));
  return <DataTable columns={columns} rows={keyed} rowKey={(r) => r._k} label={props.label} />;
}
