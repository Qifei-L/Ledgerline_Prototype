import { useEffect, useRef, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Button, MessageBar, MessageBarBody } from "@fluentui/react-components";
import {
  ArrowExitRegular,
  ArrowTrendingDownRegular,
  ArrowTrendingRegular,
  BookRegular,
  BoxCheckmarkRegular,
  CalculatorRegular,
  CartRegular,
  CopyRegular,
  DeleteRegular,
  ArrowUndoRegular,
  DocumentTableRegular,
  OrganizationRegular,
  ReceiptMoneyRegular,
  TextBulletListSquareRegular,
  AddRegular,
} from "@fluentui/react-icons";
import { assetsApi, deprMethodText, type AssetDeprBook, type UpdateFaAssetReq } from "../../api/assets";
import { amount, date } from "../../lib/format";
import { selectAfterPost } from "../../lib/selectAfterPost";
import { useLoad } from "../../lib/useLoad";
import { CardPage } from "../../templates/CardPage";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import type { SaveState } from "../../templates/parts/PageHeader";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FactBox, FactBoxPane, FactRows, NothingToShow } from "../../templates/parts/FactBox";
import { FastTab } from "../../templates/parts/FastTab";
import { FieldGrid, LookupField, SwitchField, TextField } from "../../templates/parts/Field";
import {
  AcquireDialog,
  AdjustmentDialog,
  CopyAssetDialog,
  DepreciationDialog,
  DisposeDialog,
  MainAssetComponentsDialog,
  SetUpBookDialog,
  skippedText,
} from "./AssetDialogs";
import { bookValue } from "./FixedAssets";
import { ReadOnlyCheck } from "../../templates/parts/Cells";

type Dialog =
  | null
  | "acquire"
  | "depr"
  | "dispose"
  | "sale"
  | "appreciation"
  | "write_down"
  | "copy"
  | "components"
  | "new_book"
  | "delete";

export function FixedAssetCardPage() {
  const navigate = useNavigate();
  const { book = "", id = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const [reload, setReload] = useState(0);
  const loaded = useLoad(
    () =>
      Promise.all([
        assetsApi.assets(book),
        assetsApi.deprBooks(book),
        assetsApi.classes(book),
        assetsApi.subclasses(book),
        assetsApi.locations(book),
        assetsApi.postingGroups(book),
      ]),
    [book, id, reload],
  );
  const [assets, books, classes, subclasses, locations, groups] = loaded.data ?? [[], [], [], [], [], []];
  const asset = assets.find((a) => a.system_id === Number(id)) ?? null;
  const cardsLoaded = useLoad(
    () => (asset ? assetsApi.bookCards(book, { asset: asset.document_no }) : Promise.resolve([])),
    [book, asset?.document_no, reload],
  );
  const [dialog, setDialog] = useState<Dialog>(null);
  const [pendingClass, setPendingClass] = useState<number | null>(null);
  const [selected, setSelected] = useState<number | null>(null);
  const [message, setMessage] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [save, setSave] = useState<SaveState>("saved");
  const [busy, setBusy] = useState(false);
  const [text, setText] = useState({ document_no: "", name: "", responsible_employee: "" });
  const queue = useRef<Promise<void>>(Promise.resolve());

  const cards = cardsLoaded.data ?? [];
  const defaultBook = books.find((b) => b.default_book) ?? books[0];
  const main = cards.find((c) => c.book_id === defaultBook?.system_id) ?? cards[0] ?? null;
  const current = cards.find((c) => c.book_id === selected) ?? main;
  useEffect(() => {
    setText({
      document_no: asset?.document_no ?? "",
      name: asset?.name ?? "",
      responsible_employee: main?.responsible_employee ?? "",
    });
  }, [asset?.document_no, asset?.name, main?.responsible_employee]);
  const fail = (e: unknown) => {
    setSave("error");
    setError(e instanceof Error ? e.message : String(e));
  };
  const commit = (patch: Partial<UpdateFaAssetReq>) => {
    queue.current = queue.current.then(async () => {
      if (!asset) return;
      const before: UpdateFaAssetReq = {
        document_no: asset.document_no,
        name: asset.name,
        budgeted_asset: asset.budgeted_asset ?? false,
        fa_class_id: main?.fa_class_id ?? null,
        fa_subclass_id: main?.fa_subclass_id ?? null,
        fa_location_id: main?.fa_location_id ?? null,
        responsible_employee: main?.responsible_employee ?? null,
        blocked: main?.blocked ?? false,
        inactive: main?.inactive ?? false,
      };
      const body = { ...before, ...patch };
      if (JSON.stringify(body) === JSON.stringify(before)) return;
      setSave("saving");
      try {
        await assetsApi.updateAsset(book, asset.system_id, body);
        setSave("saved");
        setError(null);
        setReload((n) => n + 1);
      } catch (e) {
        fail(e);
      }
    });
  };
  const remove = async () => {
    if (!asset) return;
    setBusy(true);
    try {
      await assetsApi.deleteAsset(book, asset.system_id);
      navigate(`${bookPath}/assets/cards`, { replace: true });
    } catch (e) {
      setDialog(null);
      fail(e);
    } finally {
      setBusy(false);
    }
  };
  const options = (list: { system_id: number; document_no: string; name: string }[]) =>
    list.map((x) => ({ id: x.system_id, code: x.document_no, name: x.name }));
  const code = (list: { system_id: number; document_no: string }[], v: number | null | undefined) =>
    list.find((x) => x.system_id === v)?.document_no ?? "";
  const disposed = (c: AssetDeprBook) => typeof c.disposal_status !== "string";
  const isMain = asset !== null && assets.some((a) => a.component_of_main_asset === asset.system_id);
  const mainOf = asset?.component_of_main_asset ? code(assets, asset.component_of_main_asset) : "";
  const toEntries = (entryId: number) => {
    setDialog(null);
    if (asset)
      navigate(
        `${bookPath}/assets/entries?asset=${encodeURIComponent(asset.document_no)}`,
        selectAfterPost(`b${entryId}`),
      );
  };

  const years = (months: number) => (months / 12).toFixed(2);
  const columns: Column<AssetDeprBook>[] = [
    { id: "book", header: "Depreciation Book Code", width: 90, render: (c) => code(books, c.book_id) },
    { id: "group", header: "FA Posting Group", width: 90, render: (c) => code(groups, c.posting_group_id) },
    { id: "method", header: "Depreciation Method", width: 95, render: (c) => deprMethodText(c.method) },
    { id: "start", header: "Depreciation Starting Date", width: 90, render: (c) => date(c.starting_date) },
    {
      id: "years",
      header: "No. of Depreciation Years",
      width: 80,
      align: "end",
      render: (c) => years(c.useful_life_months),
    },
    {
      id: "end",
      header: "Depreciation Ending Date",
      width: 90,
      render: (c) => (c.ending_date ? date(c.ending_date) : ""),
    },
    {
      id: "db",
      header: "Declining-Balance %",
      width: 75,
      defaultHidden: true,
      align: "end",
      render: (c) =>
        typeof c.method === "string"
          ? ""
          : ((Object.values(c.method)[0] as { annual_rate_pct?: string }).annual_rate_pct ?? ""),
    },
    {
      id: "disposed",
      header: "Disposed Of",
      width: 55,
      defaultHidden: true,
      render: (c) => <ReadOnlyCheck checked={disposed(c)} label="Disposed Of" />,
    },
    { id: "bv", header: "Book Value", width: 95, align: "end", render: (c) => amount(bookValue(c)) },
    {
      id: "acq",
      header: "Acquisition Cost",
      width: 95,
      align: "end",
      render: (c) => amount(c.acquisition_cost),
    },
  ];

  const active = current !== null && current.acquired && !disposed(current);
  return (
    <>
      <CardPage
        caption="Fixed Asset Card"
        title={asset ? `${asset.document_no} · ${asset.name}` : "Fixed Asset Card"}
        save={asset ? save : undefined}
        // BACKEND-GAP(missing): Dimensions, Statistics, Comments, Maintenance Registration, Projected Value
        // (projected-disposal only reads a stored projected disposal, not BC's future depreciation), Serial No.,
        // Search Description, Last Date Modified.
        groups={[
          {
            label: "Home",
            actions: [
              {
                label: "Acquire",
                icon: <BoxCheckmarkRegular />,
                disabled: !asset,
                onClick: () => setDialog("acquire"),
              },
              {
                label: "Copy Fixed Asset...",
                icon: <CopyRegular />,
                disabled: !asset,
                onClick: () => setDialog("copy"),
              },
              {
                label: "Delete",
                icon: <DeleteRegular />,
                disabled: !asset || busy,
                onClick: () => setDialog("delete"),
              },
              {
                label: "Calculate Depreciation...",
                icon: <CalculatorRegular />,
                disabled: !active,
                onClick: () => setDialog("depr"),
              },
              {
                label: "Appreciation...",
                icon: <ArrowTrendingRegular />,
                disabled: !active,
                onClick: () => setDialog("appreciation"),
              },
              {
                label: "Write-Down...",
                icon: <ArrowTrendingDownRegular />,
                disabled: !active,
                onClick: () => setDialog("write_down"),
              },
              {
                label: "Dispose...",
                icon: <ArrowExitRegular />,
                disabled: !active,
                onClick: () => setDialog("dispose"),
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
                label: "Main Asset Components",
                icon: <OrganizationRegular />,
                disabled: !asset,
                onClick: () => setDialog("components"),
              },
              {
                label: "Ledger Entries",
                icon: <TextBulletListSquareRegular />,
                disabled: !asset,
                onClick: () =>
                  asset && navigate(`${bookPath}/assets/entries?asset=${encodeURIComponent(asset.document_no)}`),
              },
              {
                label: "Reverse Transaction...",
                icon: <ArrowUndoRegular />,
                disabled: !asset,
                onClick: () =>
                  asset && navigate(`${bookPath}/assets/entries?asset=${encodeURIComponent(asset.document_no)}`),
              },
              {
                label: "Acquire from Purchase...",
                icon: <CartRegular />,
                disabled: !asset,
                onClick: () => navigate(`${bookPath}/purchases/invoices/new`),
              },
              {
                label: "Dispose from Sale...",
                icon: <ReceiptMoneyRegular />,
                disabled: !active,
                onClick: () => setDialog("sale"),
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
        factbox={
          <FactBoxPane>
            <FactBox title="FA Statistics">
              {current ? (
                <FactRows
                  rows={[
                    ["Depreciation Book", code(books, current.book_id)],
                    ["Acquisition Cost", amount(current.acquisition_cost)],
                    ["Appreciation", amount(current.appreciations)],
                    ["Write-Down", amount(current.write_downs)],
                    ["Depreciation", amount(current.accumulated_depreciation)],
                    ["Book Value", amount(bookValue(current))],
                    ["Salvage Value", amount(current.salvage_value)],
                    [
                      "Last Depreciation Date",
                      current.last_depreciation_date ? date(current.last_depreciation_date) : "",
                    ],
                    ["No. of Periods Depreciated", String(current.periods_depreciated)],
                    [
                      "Disposal Date",
                      typeof current.disposal_status === "string"
                        ? ""
                        : date(current.disposal_status.disposed.disposal_date),
                    ],
                  ]}
                />
              ) : (
                <NothingToShow />
              )}
            </FactBox>
          </FactBoxPane>
        }
        loading={loaded.loading && !loaded.data}
        error={loaded.error ?? cardsLoaded.error ?? (loaded.data && !asset ? "This fixed asset does not exist." : null)}
      >
        {error && (
          <MessageBar intent="error">
            <MessageBarBody>{error}</MessageBarBody>
          </MessageBar>
        )}
        {message && (
          <MessageBar intent="success">
            <MessageBarBody>{message}</MessageBarBody>
          </MessageBar>
        )}

        <FastTab title="General">
          <FieldGrid
            left={
              <>
                <TextField
                  label="No."
                  value={text.document_no}
                  onChange={(v) => setText({ ...text, document_no: v })}
                  onCommit={() => text.document_no.trim() && commit({ document_no: text.document_no.trim() })}
                />
                <TextField
                  label="Description"
                  value={text.name}
                  onChange={(v) => setText({ ...text, name: v })}
                  onCommit={() => text.name.trim() && commit({ name: text.name.trim() })}
                />
                <LookupField
                  label="FA Class Code"
                  display="code"
                  options={options(classes)}
                  value={main?.fa_class_id ?? null}
                  onPick={
                    asset
                      ? (v) => {
                          if (main) return commit({ fa_class_id: Number(v), fa_subclass_id: null });
                          setPendingClass(Number(v));
                          setDialog("new_book");
                        }
                      : undefined
                  }
                  onClear={() => commit({ fa_class_id: null, fa_subclass_id: null })}
                />
                <LookupField
                  label="FA Subclass Code"
                  display="code"
                  options={options(
                    subclasses.filter((x) => main?.fa_class_id == null || x.class_id === main.fa_class_id),
                  )}
                  value={main?.fa_subclass_id ?? null}
                  onPick={asset ? (v) => commit({ fa_subclass_id: Number(v) }) : undefined}
                  onClear={() => commit({ fa_subclass_id: null })}
                />
                <LookupField
                  label="FA Location Code"
                  display="code"
                  options={options(locations)}
                  value={main?.fa_location_id ?? null}
                  onPick={asset ? (v) => commit({ fa_location_id: Number(v) }) : undefined}
                  onClear={() => commit({ fa_location_id: null })}
                />
                <SwitchField
                  label="Budgeted Asset"
                  checked={asset?.budgeted_asset ?? false}
                  onChange={asset ? (v) => commit({ budgeted_asset: v }) : undefined}
                />
                <TextField
                  label="Main Asset/Component"
                  value={isMain ? "Main Asset" : mainOf ? "Component" : ""}
                  readOnly
                />
                <TextField label="Component of Main Asset" value={mainOf} readOnly />
              </>
            }
            right={
              <>
                <TextField
                  label="Responsible Employee"
                  value={text.responsible_employee}
                  onChange={(v) => setText({ ...text, responsible_employee: v })}
                  onCommit={() => commit({ responsible_employee: text.responsible_employee.trim() || null })}
                />
                <SwitchField
                  label="Inactive"
                  checked={main?.inactive ?? false}
                  onChange={asset ? (v) => commit({ inactive: v }) : undefined}
                />
                <SwitchField
                  label="Blocked"
                  checked={main?.blocked ?? false}
                  onChange={asset ? (v) => commit({ blocked: v }) : undefined}
                />
                <SwitchField label="Acquired" checked={main?.acquired ?? false} />
                <TextField label="Book Value" value={main ? amount(bookValue(main)) : ""} number readOnly strong />
              </>
            }
          />
        </FastTab>
        <FastTab title="Depreciation Books">
          {asset && (
            <Button
              appearance="subtle"
              icon={<AddRegular />}
              onClick={() => {
                setPendingClass(null);
                setDialog("new_book");
              }}
            >
              New Depreciation Book
            </Button>
          )}
          {asset && cards.length === 0 && !cardsLoaded.loading && (
            <MessageBar intent="info">
              <MessageBarBody>
                This fixed asset has no depreciation book yet. Add one before you acquire or depreciate it.
              </MessageBarBody>
            </MessageBar>
          )}
          <DataTable
            label="Depreciation Books"
            layoutKey="assets.card.depr-books"
            rows={cards}
            columns={columns}
            rowKey={(c) => c.book_id}
            selectedKey={current?.book_id ?? null}
            onSelect={(c) => setSelected(c.book_id)}
          />
        </FastTab>
      </CardPage>
      <ConfirmDialog
        open={dialog === "delete"}
        title="Delete Fixed Asset"
        busy={busy}
        onYes={remove}
        onNo={() => setDialog(null)}
      >
        {asset ? `Delete fixed asset ${asset.document_no} (${asset.name})?` : ""}
      </ConfirmDialog>
      <AcquireDialog
        book={book}
        open={dialog === "acquire"}
        asset={asset}
        onDone={toEntries}
        onClose={() => setDialog(null)}
      />
      <SetUpBookDialog
        book={book}
        open={dialog === "new_book"}
        asset={asset}
        classId={pendingClass}
        onDone={() => {
          setDialog(null);
          setPendingClass(null);
          setReload((n) => n + 1);
        }}
        onClose={() => {
          setDialog(null);
          setPendingClass(null);
        }}
      />
      <DepreciationDialog
        book={book}
        open={dialog === "depr"}
        asset={asset}
        onClose={() => setDialog(null)}
        onDone={(r) => {
          if (r.lines.length > 0) toEntries(r.lines[0].entry_id);
          else {
            setDialog(null);
            setMessage(skippedText(r));
            setReload((n) => n + 1);
          }
        }}
      />
      <DisposeDialog
        book={book}
        open={dialog === "dispose" || dialog === "sale"}
        asset={asset}
        sale={dialog === "sale"}
        onDone={toEntries}
        onClose={() => setDialog(null)}
      />
      <AdjustmentDialog
        key={`adj-${dialog}`}
        book={book}
        open={dialog === "appreciation" || dialog === "write_down"}
        kind={dialog === "write_down" ? "write_down" : "appreciation"}
        asset={asset}
        onDone={toEntries}
        onClose={() => setDialog(null)}
      />
      <CopyAssetDialog
        book={book}
        open={dialog === "copy"}
        asset={asset}
        onClose={() => setDialog(null)}
        onDone={(made) => {
          setDialog(null);
          navigate(`${bookPath}/assets/cards/${made.system_id}`);
        }}
      />
      <MainAssetComponentsDialog
        open={dialog === "components"}
        asset={asset}
        assets={assets}
        onClose={() => setDialog(null)}
        onOpen={(a) => {
          setDialog(null);
          navigate(`${bookPath}/assets/cards/${a.system_id}`);
        }}
      />
    </>
  );
}
