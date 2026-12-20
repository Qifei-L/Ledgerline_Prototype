import { useEffect, useRef, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { MessageBar, MessageBarBody } from "@fluentui/react-components";
import {
  AddRegular,
  BoxRegular,
  CheckmarkCircleRegular,
  DeleteRegular,
  ListRegular,
  PrintRegular,
  TextBulletListSquareRegular,
} from "@fluentui/react-icons";
import { inventoryApi, type CountEntry, type CountSheet, type Item } from "../../api/inventory";
import { inventoryReportsApi } from "../../api/inventoryReports";
import { amount, amountRounded, date, decimalText, parseDecimal, subtractDecimals, type Decimal } from "../../lib/format";
import { withTrailingBlank } from "../../lib/lineKeys";
import { selectAfterPost } from "../../lib/selectAfterPost";
import { useLoad } from "../../lib/useLoad";
import { DocumentPage } from "../../templates/DocumentPage";
import { CellLookup, CellText, useNewCardList } from "../../templates/parts/Cells";
import { ConfirmDialog, PostedDialog, postQuestion } from "../../templates/parts/ConfirmDialog";
import { useRunAction } from "../../templates/parts/ErrorDialog";
import { LinesGrid, type LineColumn } from "../../templates/parts/LinesGrid";
import { FastTab } from "../../templates/parts/FastTab";
import { PrintPreviewDialog } from "../../templates/parts/PrintPreviewDialog";
import { FieldGrid, TextField } from "../../templates/parts/Field";
import type { SaveState } from "../../templates/parts/PageHeader";
import { isDecimal, normalizeNumberText } from "../../lib/decimal";
import { SAVE_DELAY_MS } from "../../lib/autosave";
import { useDeletePosted } from "../gl/DeletePostedDialog";


interface Row {
  key: string;
  line_no: number | null;
  item: number | null;
  location: number | null;
  qty_calculated: string;
  qty_counted: string;
  unit_cost: string;
}

const rowsOf = (c: CountSheet): Row[] =>
  c.lines.map((l) => ({
    key: String(l.line_no),
    line_no: l.line_no,
    item: l.item,
    location: l.location,
    qty_calculated: l.qty_calculated,
    qty_counted: l.qty_counted ?? "",
    unit_cost: l.unit_cost,
  }));

const isBlankRow = (r: Row) => r.line_no === null && r.item === null && r.qty_counted.trim() === "";

const blankRow = (location: number | null): Row => ({
  key: `new-${crypto.randomUUID()}`,
  line_no: null,
  item: null,
  location,
  qty_calculated: "0",
  qty_counted: "",
  unit_cost: "0",
});

function differenceOf(r: Row): Decimal | null {
  if (!isDecimal(r.qty_counted)) return null;
  return subtractDecimals(parseDecimal(r.qty_counted), parseDecimal(r.qty_calculated || "0"));
}

const absolute = (d: Decimal): Decimal => ({ units: d.units < 0n ? -d.units : d.units, scale: d.scale });

function entryType(r: Row): string {
  const d = differenceOf(r);
  if (d === null) return "";
  return d.units < 0n ? "Negative Adjmt." : "Positive Adjmt.";
}

function quantity(r: Row): string {
  const d = differenceOf(r);
  return d === null ? "" : decimalText(absolute(d));
}

function lineAmount(r: Row): string {
  const d = differenceOf(r);
  if (d === null || !isDecimal(r.unit_cost || "0")) return "";
  const q = absolute(d);
  const c = parseDecimal(r.unit_cost || "0");
  const units = q.units * c.units;
  const scale = q.scale + c.scale;
  if (scale <= 2) return decimalText({ units, scale });
  const div = 10n ** BigInt(scale - 2);
  const neg = units < 0n;
  const abs = neg ? -units : units;
  const rounded = (abs + div / 2n) / div;
  return decimalText({ units: neg ? -rounded : rounded, scale: 2 });
}

export function CountSheetPage() {
  const navigate = useNavigate();
  const { book = "", no = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const [reload, setReload] = useState(0);
  const del = useDeletePosted(book, () => navigate(`${bookPath}/inventory/counts/posted`, { replace: true }));
  const loaded = useLoad(
    () => Promise.all([inventoryApi.countSheet(book, no), inventoryApi.items(book), inventoryApi.locations(book)]),
    [book, no, reload],
  );
  const [sheet, setSheet] = useState<CountSheet | null>(null);
  const [rows, setRows] = useState<Row[]>([]);
  const [selected, setSelected] = useState<string | null>(null);
  const [save, setSave] = useState<SaveState>("saved");
  const [error, setError] = useState<string | null>(null);
  const [dialog, setDialog] = useState<"post" | "delete" | null>(null);
  const [posted, setPosted] = useState<string | null>(null);
  const [printing, setPrinting] = useState(false);
  const runner = useRunAction();
  const busy = runner.busy;
  const itemCards = useNewCardList<Item>(loaded.data?.[1], () => inventoryApi.items(book));
  const latest = useRef<Row[]>([]);
  const current = useRef<CountSheet | null>(null);
  const timer = useRef<number | undefined>(undefined);
  const queue = useRef<Promise<void>>(Promise.resolve());
  const dirty = useRef(false);

  const show = (c: CountSheet, keepNew: Row[] = [], keepLocal: Set<string> = new Set()) => {
    current.current = c;
    setSheet(c);
    const prev = new Map(latest.current.map((r) => [r.key, r]));
    const reuse = (r: Row) => {
      const old = prev.get(r.key);
      return old && (keepLocal.has(r.key) || JSON.stringify(old) === JSON.stringify(r)) ? old : r;
    };
    const all = [...rowsOf(c).map(reuse), ...keepNew];
    const next = c.status === "open" ? withTrailingBlank(all, isBlankRow, () => blankRow(c.location)) : all;
    latest.current = next;
    setRows(next);
  };
  useEffect(() => {
    if (loaded.data) show(loaded.data[0]);
  }, [loaded.data]);
  const saveNow = () => {
    window.clearTimeout(timer.current);
    queue.current = queue.current.then(async () => {
      dirty.current = false;
      const rs = latest.current;
      const c = current.current;
      if (!c) return;
      const counted = (r: Row) => normalizeNumberText(r.qty_counted) || null;
      const isBad = (r: Row) => r.qty_counted.trim() !== "" && !isDecimal(normalizeNumberText(r.qty_counted));
      const bad = rs.some(isBad);
      const before = new Map(c.lines.map((l) => [l.line_no, l.qty_counted ?? null]));
      const ready = rs.filter(
        (r) =>
          !isBad(r) &&
          (r.line_no !== null
            ? before.get(r.line_no) !== counted(r)
            : r.item !== null && r.location !== null && r.qty_counted.trim() !== ""),
      );
      const pending = rs.filter((r) => r.line_no === null && !ready.includes(r));
      const badText = bad ? "Qty. (Phys. Inventory) must be a number." : null;
      if (ready.length === 0) {
        setSave(latest.current === rs ? (bad ? "error" : "saved") : "saving");
        setError(badText);
        return;
      }
      const entries: CountEntry[] = ready.map((r) => ({
        line_no: r.line_no,
        qty_counted: counted(r),
        item: r.line_no === null ? r.item : null,
        location: r.line_no === null ? r.location : null,
        lot_no: null,
        serial_no: null,
        expiration_date: null,
      }));
      setSave("saving");
      try {
        const saved = await inventoryApi.saveCounts(book, c.no, { version: c.version, entries });
        const unchanged = latest.current === rs;
        if (unchanged) show(saved, pending, new Set(rs.filter(isBad).map((r) => r.key)));
        else {
          const before = new Set(c.lines.map((l) => l.line_no));
          const added = saved.lines.filter((l) => !before.has(l.line_no));
          const sentNew = ready.filter((r) => r.line_no === null);
          const assigned = new Map(sentNew.map((r, i) => [r.key, added[i]?.line_no ?? null]));
          current.current = saved;
          const next = latest.current.map((r) => {
            const n = assigned.get(r.key);
            return n === undefined || n === null ? r : { ...r, line_no: n, key: String(n) };
          });
          latest.current = next;
          setRows(next);
        }
        setSave(unchanged ? (bad ? "error" : "saved") : "saving");
        setError(badText);
      } catch (e) {
        setSave("error");
        setError(e instanceof Error ? e.message : String(e));
      }
    });
    return queue.current;
  };
  const flushOnLeave = useRef(saveNow);
  flushOnLeave.current = saveNow;
  useEffect(
    () => () => {
      if (dirty.current) void flushOnLeave.current();
      window.clearTimeout(timer.current);
    },
    [],
  );
  const change = (next: Row[]) => {
    dirty.current = true;
    latest.current = next;
    setRows(next);
    setSave("saving");
    window.clearTimeout(timer.current);
    timer.current = window.setTimeout(() => void saveNow(), SAVE_DELAY_MS);
  };

  const [, , locations = []] = loaded.data ?? [];
  const items = itemCards.list;
  if (!sheet) {
    return (
      <DocumentPage caption="Phys. Inventory Journal" title="" loading={!loaded.error} error={loaded.error} header={null} lines={null} />
    );
  }
  const open = sheet.status === "open";
  const itemById = new Map(items.map((i) => [i.id, i]));
  const locLabel = new Map(locations.map((l) => [l.id, l.code]));
  const itemOptions = items
    .filter((i) => !i.blocked)
    .map((i) => ({ id: i.id, code: i.code, name: i.name, extra: [i.base_uom] }));
  const locationOptions = locations
    .filter((l) => !l.blocked && !l.in_transit)
    .map((l) => ({ id: l.id, code: l.code, name: l.name }));
  const withBlank = (rs: Row[]) => withTrailingBlank(rs, isBlankRow, () => blankRow(sheet.location));
  const setRow = (key: string, patch: Partial<Row>) =>
    change(withBlank(latest.current.map((r) => (r.key === key ? { ...r, ...patch } : r))));
  const addRow = () => {
    const next = withBlank(rows);
    if (next !== rows) change(next);
    setSelected(next[next.length - 1].key);
  };
  const rowActive = (r: Row) => !isBlankRow(r) || r.key === selected;
  const selectedItem = rows.find((r) => r.key === selected)?.item ?? null;

  const columns: LineColumn<Row>[] = [
    { id: "date", header: "Posting Date", width: 100, render: (r) => (isBlankRow(r) ? "" : date(sheet.count_date)) },
    { id: "type", header: "Entry Type", width: 110, render: entryType },
    { id: "doc", header: "Document No.", width: 110, render: (r) => (isBlankRow(r) ? "" : sheet.no) },
    {
      id: "item",
      header: "Item No.",
      width: 120,
      render: (r) =>
        open && r.line_no === null ? (
          <CellLookup
            label="Item No."
            headers={["No.", "Description", "Base Unit of Measure"]}
            listTitle="Items"
            onNew={() => itemCards.openNew(`${bookPath}/inventory/items/new`)}
            required={rowActive(r) && r.item === null}
            options={itemOptions}
            value={r.item}
            onPick={(v) => setRow(r.key, { item: Number(v) })}
            onFocus={() => setSelected(r.key)}
          />
        ) : (
          (itemById.get(r.item ?? -1)?.code ?? "")
        ),
    },
    { id: "desc", header: "Description", width: 200, render: (r) => itemById.get(r.item ?? -1)?.name ?? "" },
    {
      id: "loc",
      header: "Location Code",
      width: 100,
      render: (r) =>
        open && r.line_no === null ? (
          <CellLookup
            label="Location Code"
            headers={["Code", "Name"]}
            listTitle="Locations"
            required={r.item !== null && r.location === null}
            options={locationOptions}
            value={r.location}
            onPick={(v) => setRow(r.key, { location: Number(v) })}
            onFocus={() => setSelected(r.key)}
          />
        ) : (
          (locLabel.get(r.location ?? -1) ?? "")
        ),
    },
    { id: "calc", header: "Qty. (Calculated)", width: 100, align: "end", render: (r) => (isBlankRow(r) ? "" : r.qty_calculated) },
    {
      id: "counted",
      header: "Qty. (Phys. Inventory)",
      width: 120,
      align: "end",
      render: (r) =>
        open ? (
          <CellText
            label="Qty. (Phys. Inventory)"
            value={r.qty_counted}
            number
            invalid={r.qty_counted.trim() !== "" && !isDecimal(normalizeNumberText(r.qty_counted))}
            onChange={(v) => setRow(r.key, { qty_counted: v })}
            onFocus={() => setSelected(r.key)}
          />
        ) : (
          r.qty_counted
        ),
    },
    { id: "qty", header: "Quantity", width: 90, align: "end", render: quantity },
    {
      id: "cost",
      header: "Unit Amount",
      width: 110,
      align: "end",
      render: (r) => (isBlankRow(r) ? "" : <span title={r.unit_cost}>{amountRounded(r.unit_cost, 2)}</span>),
    },
    { id: "amount", header: "Amount", width: 110, align: "end", render: (r) => amount(lineAmount(r)) },
  ];

  const post = () =>
    runner.run(async () => {
      setDialog(null);
      try {
        await saveNow();
        const c = current.current!;
        await inventoryApi.postCountSheet(book, c.no, {
          version: c.version,
          reason: null,
          dimensions: [],
          description: c.memo,
        });
        setPosted(c.no);
      } catch (e) {
        setReload((n) => n + 1);
        throw e;
      }
    }, "The phys. inventory journal can't be posted");
  const remove = () =>
    runner.run(async () => {
      setDialog(null);
      window.clearTimeout(timer.current);
      await inventoryApi.deleteCountSheet(book, sheet.no);
      navigate(`${bookPath}/inventory/counts`, { replace: true });
    }, "The phys. inventory journal can't be deleted");

  return (
    <>
      <DocumentPage
        caption={open ? "Phys. Inventory Journal" : "Posted Phys. Inventory"}
        title={sheet.no}
        save={open ? save : undefined}
        // BACKEND-GAP(missing): Calculate Inventory / Calculate Counting Period again on an existing sheet (a new
        // sheet calculates; both are on the journal list), Preview Posting, Test Report, Item Tracking Lines,
        // Bin Code (page 392): nothing in the backend.
        groups={
          open
            ? [
                {
                  label: "Process",
                  actions: [
                    { label: "Post", icon: <CheckmarkCircleRegular />, disabled: busy, onClick: () => setDialog("post") },
                    {
                      label: "Print",
                      icon: <PrintRegular />,
                      disabled: busy,
                      onClick: () => void saveNow().then(() => setPrinting(true)),
                    },
                  ],
                },
                {
                  label: "Item",
                  actions: [
                    {
                      label: "Card",
                      icon: <BoxRegular />,
                      disabled: selectedItem === null,
                      onClick: () => selectedItem !== null && navigate(`${bookPath}/inventory/items/${selectedItem}`),
                    },
                    {
                      label: "Ledger Entries",
                      icon: <ListRegular />,
                      disabled: selectedItem === null,
                      onClick: () => selectedItem !== null && navigate(`${bookPath}/inventory/item-entries?item=${selectedItem}`),
                    },
                  ],
                },
                {
                  label: "Manage",
                  actions: [{ label: "Delete", icon: <DeleteRegular />, disabled: busy, onClick: () => setDialog("delete") }],
                },
              ]
            : [
                {
                  label: "Process",
                  actions: [{ label: "Print", icon: <PrintRegular />, onClick: () => setPrinting(true) }],
                },
                {
                  label: "Manage",
                  actions: [
                    del.documentAction(sheet),
                  ],
                },
                {
                  label: "Related",
                  actions: [
                    {
                      label: "Find entries",
                      icon: <TextBulletListSquareRegular />,
                      onClick: () => navigate(`${bookPath}/gl/entries?document_no=${encodeURIComponent(sheet.no)}`),
                    },
                  ],
                },
              ]
        }
        loading={false}
        error={null}
        header={
          <>
            {error && (
              <MessageBar intent="error">
                <MessageBarBody>{error}</MessageBarBody>
              </MessageBar>
            )}
            <FastTab title="General" summary={[date(sheet.count_date)]}>
              <FieldGrid
                left={
                  <>
                    <TextField label="Document No." value={sheet.no} readOnly />
                    <TextField label="Location" value={locLabel.get(sheet.location ?? -1) ?? ""} readOnly />
                  </>
                }
                right={
                  <>
                    <TextField label="Posting Date" value={date(sheet.count_date)} readOnly />
                    <TextField label="Description" value={sheet.memo} readOnly />
                  </>
                }
              />
            </FastTab>
          </>
        }
        lineActions={
          open
            ? [
                {
                  label: "Manage",
                  actions: [
                    { label: "New Line", icon: <AddRegular />, onClick: addRow },
                  ],
                },
              ]
            : undefined
        }
        lines={
          <LinesGrid
            rows={rows}
            columns={columns}
            rowKey={(r) => r.key}
            selectedKey={selected}
            onSelect={(r) => setSelected(r.key)}
            rowDeps={[items, locations, open, sheet.count_date, sheet.no]}
            keys={
              open
                ? {
                    onCopyAbove: (idx, _c, aria) => {
                      const above = rows[idx - 1];
                      const target = rows[idx];
                      if (!above || !target) return;
                      const k = aria.toLowerCase();
                      if (k.includes("phys")) setRow(target.key, { qty_counted: above.qty_counted });
                      else if (k.includes("item") && target.line_no === null) setRow(target.key, { item: above.item });
                      else if (k.includes("location") && target.line_no === null) setRow(target.key, { location: above.location });
                    },
                    onAddRow: addRow,
                  }
                : undefined
            }
          />
        }
      />
      <ConfirmDialog open={dialog === "post"} title="Post" busy={busy} onYes={() => void post()} onNo={() => setDialog(null)}>
        {postQuestion("Phys. Inventory Journal", sheet.no)}
      </ConfirmDialog>
      <ConfirmDialog
        open={dialog === "delete"}
        title="Delete"
        busy={busy}
        onYes={() => void remove()}
        onNo={() => setDialog(null)}
      >
        {`Delete count sheet ${sheet.no}?`}
      </ConfirmDialog>
      <PostedDialog
        posted={posted !== null ? { number: posted } : null}
        noun="Phys. Inventory Journal"
        listName="Posted Phys. Inventory"
        onOpen={() => posted && navigate(`${bookPath}/inventory/counts/posted/${encodeURIComponent(posted)}`, { replace: true })}
        onClose={() => posted && navigate(`${bookPath}/inventory/counts/posted`, selectAfterPost(posted))}
      />
      {del.dialog}
      <PrintPreviewDialog
        open={printing}
        title={`Print ${sheet.no}`}
        loadPdf={() => inventoryReportsApi.countSheetPdf(book, sheet.no)}
        onClose={() => setPrinting(false)}
      />
      {runner.dialog}

    </>
  );
}
