import { useState } from "react";
import { useNavigate, useParams, useSearchParams } from "react-router-dom";
import {
  Button,
  Dialog,
  DialogActions,
  DialogBody,
  DialogContent,
  DialogSurface,
  DialogTitle,
} from "@fluentui/react-components";
import {
  ArrowUndoRegular,
  HistoryRegular,
  TagEditRegular,
  DocumentSearchRegular,
  FilterRegular,
  TagMultipleRegular,
  TextBulletListSquareRegular,
  BoxMultipleRegular,
} from "@fluentui/react-icons";
import { glApi, type GlLine, type PostedVoucherSummary } from "../../api/gl";
import { amount, date, documentType } from "../../lib/format";
import { notifyDataChanged } from "../../lib/dataChanged";
import { useLoad } from "../../lib/useLoad";
import { usePagedList } from "../../lib/usePagedList";
import { txText } from "../../lib/voucher";
import { ListPage } from "../../templates/ListPage";
import { CellChoice } from "../../templates/parts/Cells";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { DrillFilterBar, dateRangeFilter } from "../../templates/parts/DrillFilterBar";
import { FactBoxPane } from "../../templates/parts/FactBox";
import { RelatedGlEntriesFactBox } from "../../templates/parts/RelatedGlEntries";
import { ErrorBanner } from "../../templates/parts/UiStates";
import { useWithdrawn } from "../../templates/parts/Withdrawn";
import { useDeletePosted } from "./DeletePostedDialog";
import { ReverseDialog } from "./ReverseDialog";
import { lineReverseBlock, reverseBlock } from "./reversal";
import { CorrectDimensionsDialog, DimCorrectionHistoryDialog, type CorrectScope } from "./CorrectDimensionsDialog";

interface EntryRow {
  key: string;
  line: GlLine;
}

interface DimRow {
  code: string;
  name: string;
  value: string;
  valueName: string;
}

const accountText = (a: { code: string; name: string } | undefined, id: string) => (a ? `${a.code} · ${a.name}` : `#${id}`);

const parseDims = (raw: string | undefined): Record<string, string> =>
  Object.fromEntries(
    (raw ?? "")
      .split(",")
      .map((pair) => pair.trim())
      .filter((pair) => pair.includes(":"))
      .map((pair) => {
        const at = pair.indexOf(":");
        return [pair.slice(0, at).trim(), pair.slice(at + 1).trim()];
      }),
  );

export function GlEntriesPage() {
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const [params] = useSearchParams();
  const drill = {
    account_ids: params.get("account_ids") ?? undefined,
    from: params.get("from"),
    to: params.get("to"),
    dims: params.get("dims") ?? undefined,
    document_no: params.get("document_no") ?? undefined,
  };
  const withdrawn = useWithdrawn("gl.entries");
  const withdrawnQuery = params.get("hide_withdrawn") === "false" ? { hide_withdrawn: "false" } : withdrawn.query;
  const list = usePagedList(
    (q) =>
      glApi.entriesPage(book, {
        ...q,
        account_ids: drill.account_ids,
        from: drill.from,
        to: drill.to,
        dims: drill.dims,
        document_no: drill.document_no,
        ...withdrawnQuery,
      }),
    [book, drill.account_ids, drill.from, drill.to, drill.dims, drill.document_no, withdrawnQuery.hide_withdrawn],
  );
  const loaded = useLoad(() => Promise.all([glApi.accounts(book), glApi.currencies(book)]), [book]);
  const dimsLoaded = useLoad(() => glApi.dimensions(book).catch(() => []), [book]);
  const [selected, setSelected] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [reversing, setReversing] = useState<PostedVoucherSummary | null>(null);
  const [busy, setBusy] = useState(false);
  const [showDims, setShowDims] = useState(false);
  const [dimFilter, setDimFilter] = useState<Record<string, string> | null>(null);
  const [correcting, setCorrecting] = useState(false);
  const [history, setHistory] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);

  const lines = list.rows;
  const [accounts, currencies] = loaded.data ?? [[], null];
  const dimensions = dimsLoaded.data ?? [];
  const byId = new Map(accounts.map((a) => [a.id, a]));
  const drillIds = (drill.account_ids ?? "").split(",").map((x) => x.trim()).filter((x) => x !== "");
  const account = drillIds.length === 1 ? byId.get(Number(drillIds[0])) : undefined;
  const drillFilters = [
    drillIds.length > 0
      ? drillIds.length <= 3
        ? drillIds.map((id) => accountText(byId.get(Number(id)), id)).join(", ")
        : `${drillIds.slice(0, 3).map((id) => accountText(byId.get(Number(id)), id)).join(", ")} and ${drillIds.length - 3} more accounts`
      : null,
    dateRangeFilter(drill.from, drill.to),
    drill.dims
      ? drill.dims
          .split(",")
          .map((pair) => pair.replace(":", " = "))
          .join(", ")
      : null,
    drill.document_no ? `Document No. ${drill.document_no}` : null,
  ];
  const rows: EntryRow[] = lines.map((line, i) => ({
    key: line.entry_no === null || line.entry_no === undefined ? `${txText(line.transaction)}:${i}` : String(line.entry_no),
    line,
  }));
  const del = useDeletePosted(book);
  const current = rows.find((r) => r.key === selected) ?? rows[0] ?? null;
  const currentTx = current ? txText(current.line.transaction) : "";
  const reverseHint = current ? lineReverseBlock(current.line) : null;
  const entryNosOf = (ls: GlLine[]) =>
    ls.flatMap((l) => (l.entry_no === null || l.entry_no === undefined ? [] : [l.entry_no]));
  const correctScopes: CorrectScope[] = current
    ? [
        { value: "entry", text: `Entry ${current.line.entry_no ?? ""}`, entryNos: entryNosOf([current.line]) },
        {
          value: "tx",
          text: `All entries of ${current.line.header.document_no}`,
          entryNos: entryNosOf(lines.filter((l) => txText(l.transaction) === currentTx)),
        },
        { value: "shown", text: "All entries shown", entryNos: entryNosOf(rows.map((r) => r.line)) },
      ].filter((sc) => sc.entryNos.length > 0)
    : [];

  const dimRows: DimRow[] = (current?.line.facts.dimensions ?? []).map(([code, value]) => {
    const d = dimensions.find((x) => x.code === code);
    return { code, name: d?.name ?? "", value, valueName: d?.values[value]?.name ?? "" };
  });

  const findEntries = () =>
    current &&
    navigate(
      `${bookPath}/gl/find-entries?document_no=${encodeURIComponent(current.line.header.document_no)}&posting_date=${encodeURIComponent(current.line.date.date)}`,
    );

  const startReverse = async () => {
    if (!current) return;
    setBusy(true);
    setError(null);
    try {
      const v = await glApi.voucher(book, txText(current.line.transaction));
      const blocked = reverseBlock(v);
      if (blocked) setError(blocked);
      else setReversing(v);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  const applyDimFilter = (filter: Record<string, string>) => {
    const next = new URLSearchParams(params);
    const dims = Object.entries(filter)
      .filter(([, v]) => v !== "")
      .map(([k, v]) => `${k}:${v}`)
      .join(",");
    if (dims === "") next.delete("dims");
    else next.set("dims", dims);
    setDimFilter(null);
    const qs = next.toString();
    navigate(`${bookPath}/gl/entries${qs ? `?${qs}` : ""}`);
  };

  // BACKEND-GAP(field): Business Central's entries (page 20) show by default Description,
  // Gen. Posting Type, Gen. Bus. / Gen. Prod. Posting Group, Bal. Account Type, Bal. Account No.
  // and G/L Register No.; an entry from GET gl/entries has none of them.
  const columns: Column<EntryRow>[] = [
    { id: "date", header: "Posting Date", width: 110, render: (r) => date(r.line.date.date) },
    { id: "type", header: "Document Type", width: 110, render: (r) => documentType(r.line.header.document_type) },
    { id: "doc", header: "Document No.", width: 140, render: (r) => r.line.header.document_no },
    {
      id: "acc",
      header: "G/L Account",
      width: 220,
      render: (r) => {
        const a = byId.get(r.line.account);
        return a ? `${a.code} · ${a.name}` : "";
      },
    },
    {
      id: "amount",
      header: currencies ? `Amount (${currencies.base_currency})` : "Amount",
      width: 130,
      align: "end",
      render: (r) => amount(r.line.base),
    },
    { id: "cur", header: "Source Currency Code", width: 110, render: (r) => r.line.currency },
    {
      id: "src",
      header: "Source Currency Amount",
      width: 140,
      align: "end",
      render: (r) => amount(r.line.transaction_amount),
    },
    { id: "tx", header: "Transaction No.", width: 110, render: (r) => txText(r.line.transaction) },
    { id: "entry", header: "Entry No.", width: 90, align: "end", render: (r) => (r.line.entry_no ?? "").toString() },
    { id: "reversed", header: "Reversed", width: 80, render: (r) => (r.line.reversed ? "Yes" : "No") },
    {
      id: "revby",
      header: "Reversed by Entry No.",
      width: 140,
      align: "end",
      render: (r) => (r.line.reversed_by_entry_no ?? "").toString(),
    },
    {
      id: "reventry",
      header: "Reversed Entry No.",
      width: 130,
      align: "end",
      render: (r) => (r.line.reversed_entry_no ?? "").toString(),
    },
    { id: "ext", header: "External Document No.", width: 160, render: (r) => r.line.header.external_document_no ?? "" },
  ];

  return (
    <>
      <ListPage
        caption={account ? `${account.code} ${account.name}` : "General Ledger Entries"}
        title="General Ledger Entries"
        list={list}
        quick={[withdrawn.action]}
        groups={[
          {
            label: "Home",
            actions: [
              {
                label: "Correct Dimensions",
                icon: <TagEditRegular />,
                disabled: correctScopes.length === 0,
                onClick: () => setCorrecting(true),
              },
              { label: "Find entries...", icon: <DocumentSearchRegular />, disabled: !current, onClick: () => void findEntries() },
              {
                label: "Reverse Transaction...",
                icon: <ArrowUndoRegular />,
                disabled: !current || reverseHint !== null || busy,
                hint: reverseHint ?? undefined,
                onClick: () => void startReverse(),
              },
              del.action(currentTx || null, current?.line.header.document_no, reverseHint),
              {
                label: "Entry",
                icon: <TextBulletListSquareRegular />,
                onClick: () => undefined,
                menu: [
                  { label: "Dimensions", icon: <TagMultipleRegular />, disabled: !current, onClick: () => setShowDims(true) },
                  { label: "Dimension Corrections", icon: <HistoryRegular />, onClick: () => setHistory(true) },
                  {
                    label: "Set Dimension Filter",
                    icon: <FilterRegular />,
                    onClick: () => setDimFilter(parseDims(drill.dims)),
                  },
                  {
                    label: "Value Entries",
                    icon: <BoxMultipleRegular />,
                    disabled: !current,
                    onClick: () =>
                      current &&
                      navigate(
                        `${bookPath}/inventory/value-entries?document_no=${encodeURIComponent(current.line.header.document_no)}`,
                      ),
                  },
                ],
              },
            ],
          },
        ]}
        factbox={
          current ? (
            <FactBoxPane>
              <RelatedGlEntriesFactBox
                book={book}
                txs={[current.line.transaction]}
                onOpenVoucher={(tx) => navigate(`${bookPath}/gl/vouchers/${encodeURIComponent(tx)}`)}
              />
            </FactBoxPane>
          ) : undefined
        }
        error={list.error ?? loaded.error}
      >
        <DrillFilterBar filters={drillFilters} onClear={() => navigate(`${bookPath}/gl/entries`)} />
        <ErrorBanner message={error} onDismiss={() => setError(null)} />
        <ErrorBanner intent="success" message={notice} onDismiss={() => setNotice(null)} />
        <DataTable
          label="General Ledger Entries"
          rows={rows}
          columns={columns}
          rowKey={(r) => r.key}
          selectedKey={current?.key ?? null}
          onSelect={(r) => setSelected(r.key)}
          paging={list}
          rowMuted={(r) => Boolean(r.line.reversed) || r.line.reversal}
        />
      </ListPage>
      {del.dialog}
      <CorrectDimensionsDialog
        book={book}
        open={correcting}
        scopes={correctScopes}
        dimensions={dimensions}
        accountText={(id) => accountText(byId.get(id), String(id))}
        onDone={(message) => {
          setCorrecting(false);
          setNotice(message);
          notifyDataChanged();
        }}
        onClose={() => setCorrecting(false)}
      />
      <DimCorrectionHistoryDialog book={book} open={history} onClose={() => setHistory(false)} />
      <ReverseDialog
        book={book}
        voucher={reversing}
        onDone={(reversal) => navigate(`${bookPath}/gl/vouchers/${txText(reversal)}`)}
        onError={setError}
        onClose={() => setReversing(null)}
      />
      <Dialog open={showDims} onOpenChange={(_, d) => !d.open && setShowDims(false)}>
        <DialogSurface>
          <DialogBody>
            <DialogTitle>{`Dimension Set Entries${current ? ` - ${txText(current.line.transaction)}` : ""}`}</DialogTitle>
            <DialogContent>
              <DataTable
                label="Dimension Set Entries"
                rows={dimRows}
                rowKey={(r) => r.code}
                columns={[
                  { id: "code", header: "Dimension Code", width: 110, render: (r) => r.code },
                  { id: "name", header: "Dimension Name", width: 120, render: (r) => r.name },
                  { id: "value", header: "Dimension Value Code", width: 120, render: (r) => r.value },
                  { id: "vname", header: "Dimension Value Name", width: 140, render: (r) => r.valueName },
                ]}
              />
            </DialogContent>
            <DialogActions>
              <Button appearance="primary" onClick={() => setShowDims(false)}>
                Close
              </Button>
            </DialogActions>
          </DialogBody>
        </DialogSurface>
      </Dialog>
      <ConfirmDialog
        open={dimFilter !== null}
        wide
        title="Set Dimension Filter"
        yesLabel="OK"
        noLabel="Cancel"
        onYes={() => dimFilter && applyDimFilter(dimFilter)}
        onNo={() => setDimFilter(null)}
      >
        <DataTable
          label="Dimension Filter"
          rows={dimensions.filter((d) => !d.blocked || (dimFilter?.[d.code] ?? "") !== "")}
          rowKey={(d) => d.code}
          columns={[
            { id: "code", header: "Dimension Code", width: 150, render: (d) => d.code },
            { id: "name", header: "Dimension Name", width: 200, render: (d) => d.name },
            {
              id: "filter",
              header: "Dimension Value Filter",
              width: 260,
              render: (d) => (
                <CellChoice
                  label={`${d.code} Dimension Value Filter`}
                  value={dimFilter?.[d.code] ?? ""}
                  choices={[
                    { value: "", text: "" },
                    ...Object.entries(d.values).map(([code, v]) => ({ value: code, text: `${code} · ${v.name}` })),
                  ]}
                  onChange={(v) => setDimFilter({ ...(dimFilter ?? {}), [d.code]: v })}
                />
              ),
            },
          ]}
        />
      </ConfirmDialog>
    </>
  );
}
