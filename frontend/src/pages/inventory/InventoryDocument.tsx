import { useEffect, useRef, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { MessageBar, MessageBarBody, makeStyles, tokens } from "@fluentui/react-components";
import {
  AddRegular,
  BoxSearchRegular,
  CheckmarkCircleRegular,
  CopyRegular,
  DeleteRegular,
  MoneyRegular,
  PrintRegular,
  TextBulletListSquareRegular,
} from "@fluentui/react-icons";
import { foundationApi } from "../../api/foundation";
import { inventoryApi, type InvDoc, type InvDocKind, type InvDocLine, type Item } from "../../api/inventory";
import { inventoryReportsApi } from "../../api/inventoryReports";
import { lineAmount, isDecimal, normalizeNumberText } from "../../lib/decimal";
import { SAVE_DELAY_MS, lineChanges } from "../../lib/autosave";
import { amount, date } from "../../lib/format";
import { withTrailingBlank } from "../../lib/lineKeys";
import { POSTING_DATE_INFO } from "../../lib/period";
import { selectAfterPost } from "../../lib/selectAfterPost";
import { useLoad } from "../../lib/useLoad";
import { useDeletePosted } from "../gl/DeletePostedDialog";
import { DocumentPage } from "../../templates/DocumentPage";
import { CellLookup, CellText, useNewCardList } from "../../templates/parts/Cells";
import { ConfirmDialog, PostedDialog, postQuestion } from "../../templates/parts/ConfirmDialog";
import { useRunAction } from "../../templates/parts/ErrorDialog";
import { DocumentCheckFactBox, FactBoxPane, type DocumentIssue } from "../../templates/parts/FactBox";
import { LinesGrid, type LineColumn } from "../../templates/parts/LinesGrid";
import { FastTab } from "../../templates/parts/FastTab";
import { PrintPreviewDialog } from "../../templates/parts/PrintPreviewDialog";
import { ChoiceField, FieldGrid, LookupField, SwitchField, TextField } from "../../templates/parts/Field";
import type { SaveState } from "../../templates/parts/PageHeader";

const lineOut = (l: LineForm, kind: InvDocKind): InvDocLine => ({
  line_no: l.line_no,
  item: l.item,
  quantity: normalizeNumberText(l.quantity) || "0",
  unit_cost: kind === "receipt" ? normalizeNumberText(l.unit_cost) || null : null,
  lot_no: l.lot_no.trim() || null,
  serial_no: l.serial_no.trim() || null,
  expiration_date: l.expiration_date || null,
});

interface LineForm {
  line_no: number;
  item: number | null;
  quantity: string;
  unit_cost: string;
  lot_no: string;
  serial_no: string;
  expiration_date: string;
}

interface Form {
  location: number;
  posting_date: string;
  reason: string;
  memo: string;
  lines: LineForm[];
}

export const INV_DOC_TEXT: Record<InvDocKind, { card: string; list: string; posted: string; postedCard: string; path: string }> = {
  receipt: {
    card: "Inventory Receipt",
    list: "Inventory Receipts",
    posted: "Posted Invt. Receipts",
    postedCard: "Posted Invt. Receipt",
    path: "inventory/receipts",
  },
  shipment: {
    card: "Inventory Shipment",
    list: "Inventory Shipments",
    posted: "Posted Invt. Shipments",
    postedCard: "Posted Invt. Shipment",
    path: "inventory/shipments",
  },
};

const lineForm = (l: InvDocLine): LineForm => ({
  line_no: l.line_no,
  item: l.item,
  quantity: l.quantity,
  unit_cost: l.unit_cost ?? "",
  lot_no: l.lot_no ?? "",
  serial_no: l.serial_no ?? "",
  expiration_date: l.expiration_date ?? "",
});

const formOf = (d: InvDoc): Form => ({
  location: d.location,
  posting_date: d.posting_date,
  reason: d.reason ?? "",
  memo: d.memo,
  lines: d.lines.map(lineForm),
});

const zeroText = (v: string) => /^\s*0*(\.0*)?\s*$/.test(v);

const blankLine = (line_no: number): LineForm => ({
  line_no,
  item: null,
  quantity: "",
  unit_cost: "",
  lot_no: "",
  serial_no: "",
  expiration_date: "",
});

const isBlankLine = (l: LineForm) =>
  l.item === null && zeroText(l.quantity) && l.unit_cost.trim() === "" && l.lot_no === "" && l.serial_no === "" && l.expiration_date === "";

const nextLineNo = (lines: LineForm[]) => Math.max(0, ...lines.map((l) => l.line_no)) + 10000;

const withBlank = (lines: LineForm[]) => withTrailingBlank(lines, isBlankLine, (ls) => blankLine(ls.length ? nextLineNo(ls) : 10000));

interface Issue {
  text: string;
  line?: number;
  blocksSave?: boolean;
}

function lineIssues(f: Form): Issue[] {
  const filled = f.lines.filter((l) => !isBlankLine(l));
  return [
    ...(f.posting_date ? [] : [{ text: "Posting Date must have a value.", blocksSave: true }]),
    ...filled.flatMap((l, i): Issue[] => {
      const at = `Line ${i + 1}: `;
      return [
        ...(l.item === null ? [{ text: `${at}Item No. must have a value.`, line: l.line_no }] : []),
        ...(l.quantity.trim() !== "" && !isDecimal(normalizeNumberText(l.quantity))
          ? [{ text: `${at}Quantity must be a number.`, line: l.line_no, blocksSave: true }]
          : zeroText(l.quantity)
            ? [{ text: `${at}Quantity must have a value.`, line: l.line_no }]
            : []),
        ...(l.unit_cost.trim() !== "" && !isDecimal(normalizeNumberText(l.unit_cost))
          ? [{ text: `${at}Unit Cost must be a number.`, line: l.line_no, blocksSave: true }]
          : []),
        ...(l.expiration_date !== "" && !/^\d{4}-\d{2}-\d{2}$/.test(l.expiration_date)
          ? [{ text: `${at}Expiration Date must be a date (YYYY-MM-DD).`, line: l.line_no, blocksSave: true }]
          : []),
      ];
    }),
  ];
}



export function InventoryDocumentPage(props: { kind: InvDocKind }) {
  const t = INV_DOC_TEXT[props.kind];
  const navigate = useNavigate();
  const { book = "", no = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const [reload, setReload] = useState(0);
  const loaded = useLoad(
    () =>
      Promise.all([
        inventoryApi.document(book, no),
        inventoryApi.items(book),
        inventoryApi.locations(book),
        foundationApi.reasonCodes(book),
      ]),
    [book, no, reload],
  );
  const [doc, setDoc] = useState<InvDoc | null>(null);
  const [form, setForm] = useState<Form | null>(null);
  const [selected, setSelected] = useState<number | null>(null);
  const [save, setSave] = useState<SaveState>("saved");
  const [error, setError] = useState<string | null>(null);
  const [dialog, setDialog] = useState<"post" | "delete" | null>(null);
  const del = useDeletePosted(book, () => navigate(`${bookPath}/${t.path}/posted`, { replace: true }));
  const [copying, setCopying] = useState<CopyForm | null>(null);
  const [posted, setPosted] = useState<string | null>(null);
  const [printing, setPrinting] = useState(false);
  const runner = useRunAction();
  const busy = runner.busy;
  const itemCards = useNewCardList<Item>(loaded.data?.[1], () => inventoryApi.items(book));
  const latest = useRef<Form | null>(null);
  const current = useRef<InvDoc | null>(null);
  const timer = useRef<number | undefined>(undefined);
  const queue = useRef<Promise<void>>(Promise.resolve());
  const dirty = useRef(false);
  const serverLines = useRef<InvDocLine[]>([]);
  const [rejected, setRejected] = useState<Map<number, string>>(new Map());

  useEffect(() => {
    const d = loaded.data?.[0];
    if (!d) return;
    const f = d.status === "open" ? { ...formOf(d), lines: withBlank(formOf(d).lines) } : formOf(d);
    current.current = d;
    serverLines.current = d.lines.map((l) => lineOut(lineForm(l), d.kind));
    latest.current = f;
    setDoc(d);
    setForm(f);
    setSelected(f.lines[0]?.line_no ?? null);
  }, [loaded.data]);
  const saveNow = () => {
    window.clearTimeout(timer.current);
    queue.current = queue.current.then(async () => {
      dirty.current = false;
      const f = latest.current;
      const d = current.current;
      if (!f || !d || d.status !== "open") return;
      const issues = lineIssues(f).filter((i) => i.blocksSave);
      const heldNos = new Set(issues.flatMap((i) => (i.line !== undefined ? [i.line] : [])));
      const headerReady = f.posting_date !== "";
      const active = f.lines.filter((l) => !isBlankLine(l));
      const ready = active.filter((l) => !heldNos.has(l.line_no)).map((l) => lineOut(l, props.kind));
      const kept = serverLines.current.filter((l) => heldNos.has(l.line_no));
      const changes = lineChanges(serverLines.current, [...ready, ...kept], (l) => l.line_no);
      const header = {
        kind: d.kind,
        posting_date: f.posting_date,
        location: f.location,
        reason: f.reason || null,
        memo: f.memo,
      };
      const sendHeader =
        headerReady &&
        (header.posting_date !== d.posting_date ||
          header.location !== d.location ||
          header.reason !== (d.reason || null) ||
          header.memo !== d.memo);
      const held = issues.length > 0;
      if (!sendHeader && changes.upsert.length === 0 && changes.delete.length === 0) {
        setSave(latest.current === f ? (held ? "error" : "saved") : "saving");
        setError(held ? issues[0].text : null);
        return;
      }
      setSave("saving");
      try {
        const res = await inventoryApi.patchDocument(book, d.no, {
          ...(sendHeader ? { header } : {}),
          upsert: changes.upsert,
          delete: changes.delete,
          version: d.version,
        });
        const refused = new Map<number, string>();
        for (const r of res.rejected) if (r.line_no !== null) refused.set(r.line_no, r.message);
        const byNo = new Map(serverLines.current.map((l) => [l.line_no, l]));
        for (const n of changes.delete) byNo.delete(n);
        for (const l of changes.upsert) if (!refused.has(l.line_no)) byNo.set(l.line_no, l);
        serverLines.current = [...byNo.values()].sort((a, b) => a.line_no - b.line_no);
        const saved: InvDoc = {
          ...d,
          ...(sendHeader ? { posting_date: header.posting_date, location: header.location, reason: header.reason, memo: header.memo } : {}),
          lines: serverLines.current,
          version: res.version,
        };
        current.current = saved;
        setDoc(saved);
        setRejected((prev) =>
          prev.size === refused.size && [...refused].every(([k, v]) => prev.get(k) === v) ? prev : refused,
        );
        const stillHeld = held || refused.size > 0;
        setSave(latest.current === f ? (stillHeld ? "error" : "saved") : "saving");
        setError(held ? issues[0].text : refused.size > 0 ? [...refused.values()][0] : null);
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
  const change = (next: Form) => {
    dirty.current = true;
    latest.current = next;
    setForm(next);
    setSave("saving");
    window.clearTimeout(timer.current);
    timer.current = window.setTimeout(() => void saveNow(), SAVE_DELAY_MS);
  };

  const [, , locations = [], reasons = []] = loaded.data ?? [];
  const items = itemCards.list;
  if (!form || !doc) {
    return <DocumentPage caption={t.card} title="" loading={!loaded.error} error={loaded.error} header={null} lines={null} />;
  }

  const open = doc.status === "open";
  const itemById = new Map(items.map((i) => [i.id, i]));
  const itemOptions = items
    .filter((i) => !i.blocked)
    .map((i) => ({ id: i.id, code: i.code, name: i.name, extra: [i.base_uom] }));
  const locationOptions = locations
    .filter((l) => !l.blocked && !l.in_transit)
    .map((l) => ({ id: l.id, code: l.code, name: l.name }));
  const locCode = locations.find((l) => l.id === form.location)?.code ?? "";
  const live = () => latest.current ?? form;
  const setLine = (lineNo: number, patch: Partial<LineForm>) => {
    const cur = live();
    change({ ...cur, lines: withBlank(cur.lines.map((l) => (l.line_no === lineNo ? { ...l, ...patch } : l))) });
  };
  const addLine = () => {
    const lines = withBlank(form.lines);
    if (lines !== form.lines) change({ ...form, lines });
    setSelected(lines[lines.length - 1].line_no);
  };
  const deleteLine = (lineNo: number | null = selected) => {
    if (lineNo === null) return;
    const lines = withBlank(form.lines.filter((l) => l.line_no !== lineNo));
    change({ ...form, lines });
    setSelected(lines[0]?.line_no ?? null);
  };
  const lineActive = (l: LineForm) => !isBlankLine(l) || l.line_no === selected;
  const issues: DocumentIssue[] = form.lines.some((l) => !isBlankLine(l))
    ? lineIssues(form).map((i) => ({
        text: i.text,
        onOpen: i.line !== undefined ? () => setSelected(i.line!) : undefined,
      }))
    : [];
  const selectedItem = form.lines.find((l) => l.line_no === selected)?.item ?? null;
  const lineAmountText = (l: LineForm) =>
    l.item !== null && isDecimal(l.quantity) && isDecimal(l.unit_cost)
      ? amount(lineAmount(l.quantity, l.unit_cost))
      : "";
  const tracked = (id: number | null) => {
    const tr = id === null ? "none" : (itemById.get(id)?.tracking ?? "none");
    return { lot: typeof tr === "object", serial: tr === "serial" };
  };

  const columns: LineColumn<LineForm>[] = [
    {
      id: "item",
      header: "Item No.",
      width: 130,
      render: (l) =>
        open ? (
          <CellLookup
            label="Item No."
            headers={["No.", "Description", "Base Unit of Measure"]}
            listTitle="Items"
            onNew={() => itemCards.openNew(`${bookPath}/inventory/items/new`)}
            required={lineActive(l) && l.item === null}
            options={itemOptions}
            value={l.item}
            onPick={(v) => setLine(l.line_no, { item: Number(v) })}
            onFocus={() => setSelected(l.line_no)}
          />
        ) : (
          (itemById.get(l.item ?? -1)?.code ?? "")
        ),
    },
    { id: "desc", header: "Description", width: 220, render: (l) => itemById.get(l.item ?? -1)?.name ?? "" },
    {
      id: "qty",
      header: "Quantity",
      width: 100,
      align: "end",
      render: (l) =>
        open ? (
          <CellText
            label="Quantity"
            value={l.quantity}
            number
            required={l.item !== null && zeroText(l.quantity)}
            invalid={l.quantity.trim() !== "" && !isDecimal(normalizeNumberText(l.quantity))}
            problem={rejected.get(l.line_no)}
            onChange={(v) => setLine(l.line_no, { quantity: v })}
            onFocus={() => setSelected(l.line_no)}
          />
        ) : (
          l.quantity
        ),
    },
    ...(props.kind === "receipt"
      ? [
          {
            id: "cost",
            header: "Unit Cost",
            width: 110,
            align: "end" as const,
            render: (l: LineForm) =>
              open ? (
                <CellText
                  label="Unit Cost"
                  value={l.unit_cost}
                  amount
                  invalid={l.unit_cost.trim() !== "" && !isDecimal(normalizeNumberText(l.unit_cost))}
                  onChange={(v) => setLine(l.line_no, { unit_cost: v })}
                  onFocus={() => setSelected(l.line_no)}
                />
              ) : (
                l.unit_cost
              ),
          },
          {
            id: "amount",
            header: "Amount",
            width: 120,
            align: "end" as const,
            render: (l: LineForm) => lineAmountText(l),
          },
        ]
      : []),
    { id: "uom", header: "Unit of Measure Code", width: 90, render: (l) => itemById.get(l.item ?? -1)?.base_uom ?? "" },
    {
      id: "lot",
      header: "Lot No.",
      width: 110,
      render: (l) =>
        open && tracked(l.item).lot ? (
          <CellText
            label="Lot No."
            value={l.lot_no}
            onChange={(v) => setLine(l.line_no, { lot_no: v })}
            onFocus={() => setSelected(l.line_no)}
          />
        ) : (
          l.lot_no
        ),
    },
    {
      id: "serial",
      header: "Serial No.",
      width: 110,
      render: (l) =>
        open && tracked(l.item).serial ? (
          <CellText
            label="Serial No."
            value={l.serial_no}
            onChange={(v) => setLine(l.line_no, { serial_no: v })}
            onFocus={() => setSelected(l.line_no)}
          />
        ) : (
          l.serial_no
        ),
    },
    {
      id: "exp",
      header: "Expiration Date",
      width: 120,
      render: (l) =>
        open && props.kind === "receipt" && tracked(l.item).lot ? (
          <CellText
            label="Expiration Date"
            value={l.expiration_date}
            onChange={(v) => setLine(l.line_no, { expiration_date: v })}
            onFocus={() => setSelected(l.line_no)}
          />
        ) : (
          date(l.expiration_date)
        ),
    },
  ];

  const post = () =>
    runner.run(async () => {
      setDialog(null);
      try {
        await saveNow();
        const blocking = latest.current ? lineIssues(latest.current).find((i) => i.blocksSave) : undefined;
        if (blocking) throw new Error(blocking.text);
        const d = current.current!;
        await inventoryApi.postDocument(book, d.no, {
          version: d.version,
          reason: d.reason,
          dimensions: [],
          description: d.memo,
        });
        setPosted(d.no);
      } catch (e) {
        setReload((n) => n + 1);
        throw e;
      }
    }, `The ${t.card.toLowerCase()} can't be posted`);
  const remove = () =>
    runner.run(async () => {
      setDialog(null);
      window.clearTimeout(timer.current);
      await inventoryApi.deleteDocument(book, doc.no);
      navigate(`${bookPath}/${t.path}`, { replace: true });
    }, `The ${t.card.toLowerCase()} can't be deleted`);

  return (
    <>
      <DocumentPage
        caption={open ? t.card : t.postedCard}
        title={doc.no}
        save={open ? save : undefined}
        // BACKEND-GAP(missing): Release/Reopen, Preview Posting, Dimensions, Item Tracking Lines page, Bin
        // Code, Salesperson, External Document No. (pages 6562/6572): nothing in the backend.
        groups={
          open
            ? [
                {
                  label: "Process",
                  actions: [
                    {
                      label: "Post",
                      icon: <CheckmarkCircleRegular />,
                      disabled: busy || !form.lines.some((l) => !isBlankLine(l)),
                      onClick: () => setDialog("post"),
                    },
                    {
                      label: "Print",
                      icon: <PrintRegular />,
                      disabled: busy,
                      onClick: () => void saveNow().then(() => setPrinting(true)),
                    },
                  ],
                },
                {
                  label: "Prepare",
                  actions: [
                    {
                      label: "Copy Document...",
                      icon: <CopyRegular />,
                      disabled: busy,
                      onClick: () =>
                        setCopying({ type: `${props.kind}:posted`, no: "", includeHeader: false }),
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
                  actions: [
                    { label: "Print", icon: <PrintRegular />, onClick: () => setPrinting(true) },
                    del.documentAction(doc),
                  ],
                },
                {
                  label: "Document",
                  actions: [
                    {
                      label: "Find entries",
                      icon: <TextBulletListSquareRegular />,
                      onClick: () => navigate(`${bookPath}/gl/entries?document_no=${encodeURIComponent(doc.no)}`),
                    },
                    {
                      label: "Value Entries",
                      icon: <MoneyRegular />,
                      onClick: () =>
                        navigate(`${bookPath}/inventory/value-entries?document_no=${encodeURIComponent(doc.no)}`),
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
            <FastTab title="General" summary={[locCode, date(form.posting_date)]}>
              <FieldGrid
                left={
                  <>
                    <TextField label="No." value={doc.no} readOnly />
                    <TextField
                      label="Posting Description"
                      value={form.memo}
                      readOnly={!open}
                      onChange={(v) => change({ ...form, memo: v })}
                    />
                    {open ? (
                      <LookupField
                        label="Location Code"
                        options={locationOptions}
                        value={form.location}
                        onPick={(v) => change({ ...form, location: Number(v) })}
                      />
                    ) : (
                      <TextField label="Location Code" value={locCode} readOnly />
                    )}
                  </>
                }
                right={
                  <>
                    {open ? (
                      <TextField
                        label="Posting Date"
                        required
                        type="date"
                        value={form.posting_date}
                        onChange={(v) => change({ ...form, posting_date: v })}
                        info={POSTING_DATE_INFO}
                      />
                    ) : (
                      <TextField label="Posting Date" value={date(doc.posted_on ?? doc.posting_date)} readOnly />
                    )}
                    {open ? (
                      <ChoiceField
                        label="Reason Code"
                        value={form.reason}
                        choices={[{ value: "", text: "" }, ...reasons.map((r) => ({ value: r.code, text: `${r.code} ${r.description}` }))]}
                        onChange={(v) => change({ ...form, reason: v })}
                      />
                    ) : (
                      <TextField label="Reason Code" value={form.reason} readOnly />
                    )}
                  </>
                }
              />
            </FastTab>
          </>
        }
        lineActions={[
          ...(open
            ? [
                {
                  label: "Manage",
                  actions: [
                    { label: "New Line", icon: <AddRegular />, onClick: addLine },
                    { label: "Delete Line", icon: <DeleteRegular />, disabled: selected === null, onClick: () => deleteLine() },
                  ],
                },
              ]
            : []),
          {
            label: "Line",
            actions: [
              {
                label: "Item Availability by",
                icon: <BoxSearchRegular />,
                disabled: selectedItem === null,
                onClick: () => undefined,
                menu: [
                  {
                    label: "Location",
                    onClick: () =>
                      selectedItem !== null &&
                      navigate(`${bookPath}/inventory/reports/availability?item=${selectedItem}`),
                  },
                ],
              },
            ],
          },
        ]}
        lines={
          <LinesGrid
            rows={form.lines}
            columns={columns}
            rowKey={(l) => l.line_no}
            selectedKey={selected}
            onSelect={(l) => setSelected(l.line_no)}
            rowDeps={[items, open, rejected]}
            keys={
              open
                ? {
                    onCopyAbove: (idx, _c, aria) => {
                      const above = form.lines[idx - 1];
                      const target = form.lines[idx];
                      if (!above || !target) return;
                      const k = aria.toLowerCase();
                      if (k.includes("item")) setLine(target.line_no, { item: above.item });
                      else if (k.includes("quantity")) setLine(target.line_no, { quantity: above.quantity });
                      else if (k.includes("cost")) setLine(target.line_no, { unit_cost: above.unit_cost });
                    },
                    onDuplicateRow: (idx) => {
                      const src = form.lines[idx];
                      if (!src) return;
                      const nextNo = nextLineNo(form.lines);
                      change({ ...form, lines: withBlank([...form.lines.filter((l) => !isBlankLine(l)), { ...src, line_no: nextNo }]) });
                      setSelected(nextNo);
                    },
                    onDeleteRow: (idx) => deleteLine(form.lines[idx]?.line_no ?? null),
                    onAddRow: addLine,
                  }
                : undefined
            }
          />
        }
        factbox={
          open ? (
            <FactBoxPane>
              <DocumentCheckFactBox issues={issues} />
            </FactBoxPane>
          ) : undefined
        }
      />
      <CopyDocumentDialog
        book={book}
        kind={props.kind}
        self={doc.no}
        form={copying}
        onChange={setCopying}
        onClose={() => setCopying(null)}
        onCopy={async (no, includeHeader) => {
          setCopying(null);
          let src: InvDoc;
          try {
            src = await inventoryApi.document(book, no);
          } catch (e) {
            setError(e instanceof Error ? e.message : String(e));
            return;
          }
          const now = latest.current ?? form;
          const base = includeHeader ? [] : now.lines.filter((l) => !isBlankLine(l));
          const first = base.length ? nextLineNo(base) : 10000;
          const lines = [
            ...base,
            ...src.lines.map((l, i) => ({
              ...lineForm(l),
              unit_cost: props.kind === "receipt" ? (l.unit_cost ?? "") : "",
              line_no: first + i * 10000,
            })),
          ];
          const next: Form = includeHeader
            ? { ...now, location: src.location, reason: src.reason ?? "", memo: src.memo, lines: withBlank(lines) }
            : { ...now, lines: withBlank(lines) };
          change(next);
        }}
      />
      <ConfirmDialog
        open={dialog === "post"}
        title="Post"
        busy={busy}
        onYes={() => void post()}
        onNo={() => setDialog(null)}
      >
        {postQuestion(t.card, doc.no)}
      </ConfirmDialog>
      <ConfirmDialog
        open={dialog === "delete"}
        title="Delete"
        busy={busy}
        onYes={() => void remove()}
        onNo={() => setDialog(null)}
      >
        {`Delete ${t.card.toLowerCase()} ${doc.no}?`}
      </ConfirmDialog>
      <PostedDialog
        posted={posted !== null ? { number: posted } : null}
        noun={t.card}
        listName={t.posted}
        onOpen={() => posted && navigate(`${bookPath}/${t.path}/posted/${encodeURIComponent(posted)}`, { replace: true })}
        onClose={() => posted && navigate(`${bookPath}/${t.path}/posted`, selectAfterPost(posted))}
      />
      <PrintPreviewDialog
        open={printing}
        title={`Print ${doc.no}`}
        loadPdf={() => inventoryReportsApi.documentPdf(book, doc.no)}
        onClose={() => setPrinting(false)}
      />
      {runner.dialog}
      {del.dialog}
    </>
  );
}

const useCopyStyles = makeStyles({
  body: { display: "grid", rowGap: tokens.spacingVerticalS, marginTop: tokens.spacingVerticalM },
});

interface CopyForm {
  type: string;
  no: string;
  includeHeader: boolean;
}

const COPY_TYPES: { value: string; text: string }[] = [
  { value: "receipt:open", text: "Receipt" },
  { value: "receipt:posted", text: "Posted Receipt" },
  { value: "shipment:open", text: "Shipment" },
  { value: "shipment:posted", text: "Posted Shipment" },
];

function CopyDocumentDialog(props: {
  book: string;
  kind: InvDocKind;
  self: string;
  form: CopyForm | null;
  onChange: (f: CopyForm) => void;
  onClose: () => void;
  onCopy: (no: string, includeHeader: boolean) => void;
}) {
  const s = useCopyStyles();
  const { book, form } = props;
  const open = form !== null;
  const docs = useLoad(() => (open ? inventoryApi.documents(book) : Promise.resolve([] as InvDoc[])), [book, open]);
  const [kind, status] = (form?.type ?? "receipt:posted").split(":");
  const choices = (docs.data ?? [])
    .filter((d) => d.kind === kind && d.status === status && d.no !== props.self)
    .sort((a, b) => b.no.localeCompare(a.no));
  const src = choices.find((d) => d.no === form?.no) ?? null;
  return (
    <ConfirmDialog
      open={open}
      title="Copy Document"
      yesLabel="OK"
      noLabel="Cancel"
      canConfirm={src !== null}
      onNo={props.onClose}
      onYes={() => src && props.onCopy(src.no, form?.includeHeader ?? false)}
    >
      <div className={s.body}>
        {docs.error && (
          <MessageBar intent="error">
            <MessageBarBody>{docs.error}</MessageBarBody>
          </MessageBar>
        )}
        {form && (
          <>
            <ChoiceField
              label="Document Type"
              value={form.type}
              choices={COPY_TYPES}
              onChange={(v) => props.onChange({ ...form, type: v, no: "" })}
            />
            <LookupField
              label="Document No."
              options={choices.map((d) => ({
                id: d.no,
                code: d.no,
                name: d.memo,
                extra: [date(d.posted_on ?? d.posting_date)],
              }))}
              headers={["No.", "Posting Description", "Posting Date"]}
              listTitle="Documents"
              value={form.no || null}
              onPick={(v) => props.onChange({ ...form, no: String(v) })}
            />
            <SwitchField
              label="Include Header"
              checked={form.includeHeader}
              onChange={(v) => props.onChange({ ...form, includeHeader: v })}
            />
          </>
        )}
      </div>
    </ConfirmDialog>
  );
}
