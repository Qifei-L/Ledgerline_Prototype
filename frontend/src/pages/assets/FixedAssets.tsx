import { useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Link, makeStyles, tokens } from "@fluentui/react-components";
import {
  AddRegular,
  BookRegular,
  CalculatorRegular,
  CopyRegular,
  DocumentTableRegular,
  EditRegular,
  TextBulletListSquareRegular,
} from "@fluentui/react-icons";
import { assetsApi, type AssetDeprBook, type FaAsset } from "../../api/assets";
import { amount, decimalText, subtractDecimals, sumDecimals } from "../../lib/format";
import { selectAfterPost } from "../../lib/selectAfterPost";
import { useLoad } from "../../lib/useLoad";
import { usePagedList } from "../../lib/usePagedList";
import { ListPage } from "../../templates/ListPage";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FactBox, FactBoxPane, FactRows } from "../../templates/parts/FactBox";
import { TextField } from "../../templates/parts/Field";
import { SeriesNoField } from "../../templates/parts/SeriesNoField";
import { ErrorBanner, StatusBadge } from "../../templates/parts/UiStates";
import { CopyAssetDialog, DepreciationDialog, skippedText } from "./AssetDialogs";
import { ReadOnlyCheck } from "../../templates/parts/Cells";

const useStyles = makeStyles({
  link: { fontWeight: "inherit" },
  body: { display: "grid", rowGap: tokens.spacingVerticalS, marginTop: tokens.spacingVerticalM },
});

export function bookValue(c: AssetDeprBook): string {
  return decimalText(
    subtractDecimals(
      sumDecimals([c.acquisition_cost, c.appreciations]),
      sumDecimals([c.write_downs, c.accumulated_depreciation]),
    ),
  );
}

export function FixedAssetsPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const [reload, setReload] = useState(0);
  const loaded = useLoad(
    () =>
      Promise.all([
        assetsApi.bookCards(book),
        assetsApi.deprBooks(book),
        assetsApi.classes(book),
        assetsApi.subclasses(book),
        assetsApi.locations(book),
      ]),
    [book, reload],
  );
  const list = usePagedList((q) => assetsApi.assetsPage(book, q), [book, reload]);
  const [selected, setSelected] = useState<number | null>(null);
  const [creating, setCreating] = useState(false);
  const [form, setForm] = useState({ document_no: "", name: "" });
  const [busy, setBusy] = useState(false);
  const [depr, setDepr] = useState(false);
  const [copying, setCopying] = useState(false);
  const [message, setMessage] = useState<{ intent: "success" | "error"; text: string } | null>(null);

  const [cards, books, classes, subclasses, locations] = loaded.data ?? [[], [], [], [], []];
  const defaultBook = books.find((b) => b.default_book) ?? books[0];
  const cardOf = new Map(
    cards.filter((c) => c.book_id === defaultBook?.system_id).map((c) => [c.asset_id, c] as const),
  );
  const code = (list: { system_id: number; document_no: string }[], id: number | null | undefined) =>
    list.find((x) => x.system_id === id)?.document_no ?? "";
  const rows = list.rows;
  const current = rows.find((a) => a.system_id === selected) ?? rows[0] ?? null;
  const open = (a: FaAsset) => navigate(`${bookPath}/assets/cards/${a.system_id}`);

  const columns: Column<FaAsset>[] = [
    {
      id: "no",
      header: "No.",
      width: 110,
      render: (a) => (
        <Link className={s.link} onClick={() => open(a)}>
          {a.document_no}
        </Link>
      ),
    },
    { id: "desc", header: "Description", width: 240, render: (a) => a.name },
    {
      id: "class",
      header: "FA Class Code",
      width: 110,
      render: (a) => code(classes, cardOf.get(a.system_id)?.fa_class_id),
    },
    {
      id: "sub",
      header: "FA Subclass Code",
      width: 120,
      render: (a) => code(subclasses, cardOf.get(a.system_id)?.fa_subclass_id),
    },
    {
      id: "loc",
      header: "FA Location Code",
      width: 120,
      render: (a) => code(locations, cardOf.get(a.system_id)?.fa_location_id),
    },
    {
      id: "emp",
      header: "Responsible Employee",
      width: 140,
      defaultHidden: true,
      render: (a) => cardOf.get(a.system_id)?.responsible_employee ?? "",
    },
    {
      id: "acq",
      header: "Acquired",
      width: 80,
      render: (a) => <ReadOnlyCheck checked={cardOf.get(a.system_id)?.acquired ?? false} label="Acquired" />,
    },
    {
      id: "bv",
      header: "Book Value",
      width: 120,
      align: "end",
      render: (a) => {
        const c = cardOf.get(a.system_id);
        return c ? amount(bookValue(c)) : "";
      },
    },
  ];

  const currentCard = current ? cardOf.get(current.system_id) : undefined;
  const isDisposed = currentCard != null && currentCard.disposal_status !== "active";
  const factbox = current ? (
    <FactBoxPane>
      <FactBox title="Fixed Asset Details">
        <FactRows
          rows={[
            ["No.", current.document_no],
            ["Description", current.name],
            [
              "Status",
              <StatusBadge
                status={isDisposed ? "disposed" : currentCard?.acquired ? "active" : "open"}
                label={isDisposed ? "Disposed" : currentCard?.acquired ? "Acquired" : "Not Acquired"}
              />,
            ],
            ["Acquisition Cost", currentCard ? amount(currentCard.acquisition_cost) : "—"],
            ["Accum. Depreciation", currentCard ? amount(currentCard.accumulated_depreciation) : "—"],
            ["Book Value", currentCard ? amount(bookValue(currentCard)) : "—"],
          ]}
        />
      </FactBox>
    </FactBoxPane>
  ) : undefined;

  return (
    <>
      <ListPage
        caption="Fixed Assets"
        title="Fixed Assets"
        list={list}
        quick={[
          {
            label: "New",
            icon: <AddRegular />,
            onClick: () => {
              setForm({ document_no: "", name: "" });
              setCreating(true);
            },
          },
          { label: "Edit", icon: <EditRegular />, disabled: !current, onClick: () => current && open(current) },
        ]}
        groups={[
          {
            label: "Process",
            actions: [
              {
                label: "Calculate Depreciation...",
                icon: <CalculatorRegular />,
                disabled: books.length === 0,
                onClick: () => setDepr(true),
              },
              {
                label: "Copy Fixed Asset...",
                icon: <CopyRegular />,
                disabled: !current,
                onClick: () => setCopying(true),
              },
            ],
          },
          {
            label: "Fixed Asset",
            actions: [
              {
                label: "Depreciation Books",
                icon: <BookRegular />,
                onClick: () => navigate(`${bookPath}/assets/depr-books`),
              },
              {
                label: "Ledger Entries",
                icon: <TextBulletListSquareRegular />,
                disabled: !current,
                onClick: () =>
                  current && navigate(`${bookPath}/assets/entries?asset=${encodeURIComponent(current.document_no)}`),
              },
            ],
          },
          {
            label: "Report",
            actions: [
              {
                label: "Fixed Asset - Book Value",
                icon: <DocumentTableRegular />,
                onClick: () => navigate(`${bookPath}/assets/reports/book-value`),
              },
            ],
          },
        ]}
        factbox={factbox}
        error={list.error ?? loaded.error}
        onRetry={() => setReload((n) => n + 1)}
      >
        <ErrorBanner
          message={message?.text}
          intent={message?.intent ?? "error"}
          onDismiss={() => setMessage(null)}
        />
        <DataTable
          label="Fixed Assets"
          layoutKey="assets.cards"
          rows={rows}
          columns={columns}
          rowKey={(a) => a.system_id}
          selectedKey={current?.system_id ?? null}
          onSelect={(a) => setSelected(a.system_id)}
          onOpen={open}
          paging={list}
          rowActions={(a) => [
            { label: "Edit", icon: <EditRegular />, onClick: () => open(a) },
            {
              label: "Ledger Entries",
              icon: <TextBulletListSquareRegular />,
              onClick: () => navigate(`${bookPath}/assets/entries?asset=${encodeURIComponent(a.document_no)}`),
            },
          ]}
        />
      </ListPage>
      <ConfirmDialog
        open={creating}
        title="New Fixed Asset"
        busy={busy}
        canConfirm={form.name.trim() !== ""}
        onYes={async () => {
          setBusy(true);
          try {
            const made = await assetsApi.createAsset(book, {
              document_no: form.document_no.trim() || undefined,
              name: form.name.trim(),
              budgeted_asset: false,
            });
            setCreating(false);
            open(made);
          } catch (e) {
            setMessage({ intent: "error", text: e instanceof Error ? e.message : String(e) });
            setCreating(false);
          } finally {
            setBusy(false);
          }
        }}
        onNo={() => setCreating(false)}
      >
        <div className={s.body}>
          <SeriesNoField usage="fixed_asset" value={form.document_no} onChange={(v) => setForm({ ...form, document_no: v })} />
          <TextField label="Description" value={form.name} onChange={(v) => setForm({ ...form, name: v })} />
        </div>
      </ConfirmDialog>
      <CopyAssetDialog
        book={book}
        open={copying}
        asset={current}
        onClose={() => setCopying(false)}
        onDone={(made) => {
          setCopying(false);
          open(made);
        }}
      />
      <DepreciationDialog
        book={book}
        open={depr}
        asset={null}
        onClose={() => setDepr(false)}
        onDone={(r) => {
          setDepr(false);
          setMessage({ intent: "success", text: skippedText(r) });
          if (r.lines.length > 0) navigate(`${bookPath}/assets/entries`, selectAfterPost(`b${r.lines[0].entry_id}`));
          else setReload((n) => n + 1);
        }}
      />
    </>
  );
}
