import { useEffect, useRef, useState } from "react";
import { useNavigate, useParams, useSearchParams } from "react-router-dom";
import { MessageBar, MessageBarBody } from "@fluentui/react-components";
import {
  AddRegular,
  ArrowRoutingRegular,
  ArrowUndoRegular,
  CheckmarkCircleRegular,
  DeleteRegular,
  DismissRegular,
  LockClosedRegular,
  VehicleTruckProfileRegular,
} from "@fluentui/react-icons";
import {
  inventoryApi,
  type Item,
  type Location,
  type TransferOrder,
  type TransferOrderLine,
  type TransferOrderStatus,
} from "../../api/inventory";
import { date, decimalText, parseDecimal, subtractDecimals } from "../../lib/format";
import { withTrailingBlank } from "../../lib/lineKeys";
import { POSTING_DATE_INFO, today } from "../../lib/period";
import { useLoad } from "../../lib/useLoad";
import { txText } from "../../lib/voucher";
import { useDeletePosted } from "../gl/DeletePostedDialog";
import { DocumentPage } from "../../templates/DocumentPage";
import { CellLookup, CellText, useNewCardList } from "../../templates/parts/Cells";
import { ConfirmDialog, postQuestion } from "../../templates/parts/ConfirmDialog";
import { DocumentCheckFactBox, FactBoxPane, type DocumentIssue } from "../../templates/parts/FactBox";
import { FastTab } from "../../templates/parts/FastTab";
import { FieldGrid, LookupField, SwitchField, TextField } from "../../templates/parts/Field";
import { SeriesNoField } from "../../templates/parts/SeriesNoField";
import { LinesGrid, type LineColumn } from "../../templates/parts/LinesGrid";
import type { SaveState } from "../../templates/parts/PageHeader";
import { isDecimal } from "../../lib/decimal";
import { SAVE_DELAY_MS } from "../../lib/autosave";


interface LineForm {
  line_no: number;
  item: number | null;
  uom: string;
  quantity: string;
  qty_shipped: string;
  qty_received: string;
  qty_to_ship: string;
  qty_to_receive: string;
}

interface Form {
  order_no: string;
  from: number | null;
  to: number | null;
  transit: number | null;
  direct: boolean;
  shipment_date: string;
  receipt_date: string;
  posting_date: string;
  memo: string;
  lines: LineForm[];
}

const STATUS_TEXT: Record<TransferOrderStatus, string> = {
  open: "Open",
  released: "Released",
  shipped: "Shipped",
  partially_received: "Partially Received",
  received: "Received",
  cancelled: "Cancelled",
};

const zeroText = (v: string) => /^\s*0*(\.0*)?\s*$/.test(v);

const blankLine = (line_no: number): LineForm => ({
  line_no,
  item: null,
  uom: "",
  quantity: "",
  qty_shipped: "0",
  qty_received: "0",
  qty_to_ship: "",
  qty_to_receive: "",
});

const isBlankLine = (l: LineForm) => l.item === null && zeroText(l.quantity);

const nextLineNo = (lines: LineForm[]) => Math.max(0, ...lines.map((l) => l.line_no)) + 10000;

const withBlank = (lines: LineForm[]) =>
  withTrailingBlank(lines, isBlankLine, (ls) => blankLine(ls.length ? nextLineNo(ls) : 10000));

const lineForm = (l: TransferOrderLine): LineForm => ({
  line_no: l.line_no,
  item: l.item,
  uom: l.uom,
  quantity: l.quantity,
  qty_shipped: l.qty_shipped,
  qty_received: l.qty_received,
  qty_to_ship: l.qty_to_ship,
  qty_to_receive: l.qty_to_receive,
});

const formOf = (o: TransferOrder): Form => ({
  order_no: o.order_no,
  from: o.from_location,
  to: o.to_location,
  transit: o.in_transit_location,
  direct: o.direct_transfer,
  shipment_date: o.shipment_date,
  receipt_date: o.receipt_date,
  posting_date: o.posting_date ?? today(),
  memo: o.memo,
  lines: o.lines.map(lineForm),
});

const exceeds = (value: string, limit: string) => {
  try {
    return subtractDecimals(parseDecimal(limit), parseDecimal(value)).units < 0n;
  } catch {
    return false;
  }
};

const remaining = (total: string, done: string) => {
  try {
    const d = subtractDecimals(parseDecimal(total || "0"), parseDecimal(done || "0"));
    return d.units < 0n ? "0" : decimalText(d);
  } catch {
    return "0";
  }
};

interface Issue {
  text: string;
  line?: number;
  blocksSave?: boolean;
}

function formIssues(f: Form): Issue[] {
  const filled = f.lines.filter((l) => !isBlankLine(l));
  return [
    ...(f.from === null ? [{ text: "Transfer-from Code must have a value." }] : []),
    ...(f.to === null ? [{ text: "Transfer-to Code must have a value." }] : []),
    ...(f.from !== null && f.from === f.to ? [{ text: "Transfer-from Code and Transfer-to Code cannot be the same." }] : []),
    ...(!f.direct && f.transit === null ? [{ text: "In-Transit Code must have a value." }] : []),
    ...(f.shipment_date ? [] : [{ text: "Shipment Date must have a value.", blocksSave: true }]),
    ...(filled.length === 0 ? [{ text: "Add at least one line." }] : []),
    ...filled.flatMap((l, i): Issue[] => {
      const at = `Line ${i + 1}: `;
      return [
        ...(l.item === null ? [{ text: `${at}Item No. must have a value.`, line: l.line_no }] : []),
        ...(l.quantity.trim() !== "" && !isDecimal(l.quantity)
          ? [{ text: `${at}Quantity must be a number.`, line: l.line_no, blocksSave: true }]
          : zeroText(l.quantity)
            ? [{ text: `${at}Quantity must have a value.`, line: l.line_no }]
            : []),
      ];
    }),
  ];
}

function handlingIssues(f: Form, status: TransferOrderStatus): Issue[] {
  const shipping = status === "released" || status === "partially_received";
  const receiving = !f.direct && (status === "released" || status === "shipped" || status === "partially_received");
  return f.lines
    .filter((l) => !isBlankLine(l))
    .flatMap((l, i): Issue[] => {
      const at = `Line ${i + 1}: `;
      const toShip = remaining(l.quantity, l.qty_shipped);
      const toReceive = remaining(l.qty_shipped, l.qty_received);
      return [
        ...(shipping && l.qty_to_ship.trim() !== "" && !isDecimal(l.qty_to_ship)
          ? [{ text: `${at}Qty. to Ship must be a number.`, line: l.line_no }]
          : shipping && exceeds(l.qty_to_ship, toShip)
            ? [{ text: `${at}Qty. to Ship cannot be more than ${toShip}.`, line: l.line_no }]
            : []),
        ...(receiving && l.qty_to_receive.trim() !== "" && !isDecimal(l.qty_to_receive)
          ? [{ text: `${at}Qty. to Receive must be a number.`, line: l.line_no }]
          : receiving && exceeds(l.qty_to_receive, toReceive)
            ? [{ text: `${at}Qty. to Receive cannot be more than ${toReceive}.`, line: l.line_no }]
            : []),
      ];
    });
}

export function TransferOrderPage() {
  const navigate = useNavigate();
  const { book = "", no = "new" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const isNew = no === "new";
  const [tick, setTick] = useState(0);
  const [params] = useSearchParams();
  const fromParam = params.get("from") ? Number(params.get("from")) : null;

  const loaded = useLoad(
    () =>
      Promise.all([
        isNew ? Promise.resolve(null) : inventoryApi.transferOrder(book, no),
        inventoryApi.locations(book),
        inventoryApi.items(book),
        inventoryApi.transferRoutes(book).catch(() => []),
      ]),
    [book, no, tick],
  );

  const [order, setOrder] = useState<TransferOrder | null>(null);
  const [form, setForm] = useState<Form | null>(null);
  const [selected, setSelected] = useState<number | null>(null);
  const [save, setSave] = useState<SaveState>("saved");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [actionDialog, setActionDialog] = useState<"ship" | "receive" | "direct" | "delete" | "cancel" | null>(null);
  const del = useDeletePosted(book, () => setTick((n) => n + 1));
  const postedTx = loaded.data?.[0]?.gl_tx ?? null;
  const latest = useRef<Form | null>(null);
  const current = useRef<TransferOrder | null>(null);
  const keepForm = useRef(false);
  const timer = useRef<number | undefined>(undefined);
  const queue = useRef<Promise<void>>(Promise.resolve());
  const dirty = useRef(false);
  const left = useRef(false);
  const flushOnLeave = useRef<() => Promise<void>>(() => Promise.resolve());
  useEffect(
    () => () => {
      left.current = true;
      if (dirty.current) void flushOnLeave.current();
      window.clearTimeout(timer.current);
    },
    [],
  );
  const itemCards = useNewCardList<Item>(loaded.data?.[2], () => inventoryApi.items(book));

  useEffect(() => {
    if (!loaded.data) return;
    const [existing, locs] = loaded.data;
    if (existing) {
      current.current = existing;
      setOrder(existing);
      if (keepForm.current && latest.current) {
        keepForm.current = false;
        return;
      }
      const f0 = formOf(existing);
      const f = existing.status === "open" ? { ...f0, lines: withBlank(f0.lines) } : f0;
      latest.current = f;
      setForm(f);
      setSelected(f.lines[0]?.line_no ?? null);
    } else if (!latest.current) {
      const normal = locs.filter((l) => !l.in_transit && !l.blocked);
      const transit = locs.find((l) => l.in_transit && !l.blocked);
      const from = normal.find((l) => l.id === fromParam) ?? normal[0];
      const f: Form = {
        order_no: "",
        from: from?.id ?? null,
        to: normal.find((l) => l.id !== from?.id)?.id ?? null,
        transit: transit?.id ?? null,
        direct: !transit,
        shipment_date: today(),
        receipt_date: today(),
        posting_date: today(),
        memo: "",
        lines: [blankLine(10000)],
      };
      latest.current = f;
      setForm(f);
      setSelected(10000);
    }
  }, [loaded.data]);

  const bodyOf = (f: Form, version?: number) => ({
    order_no: f.order_no.trim(),
    posting_date: f.posting_date || null,
    ...(version === undefined ? {} : { expected_version: version }),
    from_location: f.from!,
    in_transit_location: f.direct ? null : f.transit,
    to_location: f.to!,
    shipment_date: f.shipment_date,
    receipt_date: f.receipt_date || null,
    direct_transfer: f.direct,
    memo: f.memo,
    lines: f.lines
      .filter((l) => !isBlankLine(l))
      .map((l) => ({
        line_no: l.line_no,
        item: l.item!,
        uom: l.uom || "PCS",
        quantity: l.quantity.trim(),
        qty_shipped: "0",
        qty_received: "0",
        qty_to_ship: l.quantity.trim(),
        qty_to_receive: "0",
      })),
  });

  const saveNow = () => {
    window.clearTimeout(timer.current);
    queue.current = queue.current.then(async () => {
      dirty.current = false;
      const f = latest.current;
      if (!f) return;
      const saved0 = current.current;
      if (saved0 && saved0.status !== "open") {
        if (saved0.status === "received" || saved0.status === "cancelled") return;
        if (handlingIssues(f, saved0.status).length > 0) return;
        setSave("saving");
        try {
          const saved = await inventoryApi.setTransferOrderHandling(book, saved0.order_no, {
            expected_version: saved0.version,
            posting_date: f.posting_date || null,
            lines: Object.fromEntries(
              f.lines
                .filter((l) => l.item !== null)
                .map((l) => [l.line_no, { qty_to_ship: l.qty_to_ship.trim() || "0", qty_to_receive: l.qty_to_receive.trim() || "0" }]),
            ),
          });
          current.current = saved;
          setOrder(saved);
          setSave(latest.current === f ? "saved" : "saving");
          setError(null);
        } catch (e) {
          setSave("error");
          setError(e instanceof Error ? e.message : String(e));
        }
        return;
      }
      const all = formIssues(f);
      const blocking = all.find((i) => i.blocksSave);
      if (blocking) {
        setSave("error");
        setError(blocking.text);
        return;
      }
      if (all.length > 0) {
        if (saved0) {
          setSave("error");
          setError(all[0].text);
        }
        return;
      }
      setSave("saving");
      try {
        const saved = saved0
          ? await inventoryApi.updateTransferOrder(book, saved0.order_no, bodyOf(f, saved0.version))
          : await inventoryApi.createTransferOrder(book, bodyOf(f));
        current.current = saved;
        setOrder(saved);
        setSave(latest.current === f ? "saved" : "saving");
        setError(null);
        if (!saved0 && !left.current) {
          keepForm.current = true;
          navigate(`${bookPath}/inventory/transfers/${encodeURIComponent(saved.order_no)}`, { replace: true });
        }
      } catch (e) {
        setSave("error");
        setError(e instanceof Error ? e.message : String(e));
      }
    });
    return queue.current;
  };

  flushOnLeave.current = saveNow;
  const change = (next: Form) => {
    dirty.current = true;
    latest.current = next;
    setForm(next);
    if (current.current) setSave("saving");
    window.clearTimeout(timer.current);
    timer.current = window.setTimeout(() => void saveNow(), SAVE_DELAY_MS);
  };

  const runAction = async (fn: () => Promise<boolean | void>) => {
    setBusy(true);
    setError(null);
    try {
      await saveNow();
      const left = await fn();
      setActionDialog(null);
      if (left === true) return;
      setTick((t) => t + 1);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
      setActionDialog(null);
      setTick((t) => t + 1);
    } finally {
      setBusy(false);
    }
  };

  const locations = loaded.data?.[1] ?? [];
  const routes = loaded.data?.[3] ?? [];
  const items = itemCards.list;
  if (!form) {
    return (
      <DocumentPage
        caption="Transfer Order"
        title=""
        loading={!loaded.error}
        error={loaded.error}
        header={null}
        lines={null}
      />
    );
  }

  const status: TransferOrderStatus = order?.status ?? "open";
  const editable = status === "open";
  const shipping = !!order && (status === "released" || status === "partially_received");
  const receiving = !!order && !form.direct && (status === "released" || status === "shipped" || status === "partially_received");
  const itemById = new Map(items.map((i) => [i.id, i]));
  const locCode = (id: number | null) => locations.find((l: Location) => l.id === id)?.code ?? "";
  const normalLocs = locations
    .filter((l: Location) => !l.in_transit && !l.blocked)
    .map((l) => ({ id: l.id, code: l.code, name: l.name }));
  const transitLocs = locations
    .filter((l: Location) => l.in_transit && !l.blocked)
    .map((l) => ({ id: l.id, code: l.code, name: l.name }));
  const itemOptions = items
    .filter((i: Item) => !i.blocked)
    .map((i) => ({ id: i.id, code: i.code, name: i.name, extra: [i.base_uom] }));

  const withRoute = (f: Form): Form => {
    const route = routes.find((r) => r.from_location === f.from && r.to_location === f.to);
    if (!route) return f;
    return route.in_transit_location !== null
      ? { ...f, transit: route.in_transit_location, direct: false }
      : f;
  };
  const setLine = (lineNo: number, patch: Partial<LineForm>) => {
    const lines = form.lines.map((l) => (l.line_no === lineNo ? { ...l, ...patch } : l));
    change({ ...form, lines: editable ? withBlank(lines) : lines });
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

  const qtyIssues = handlingIssues(form, status);
  const allIssues = editable ? formIssues(form) : qtyIssues;
  const issues: DocumentIssue[] = allIssues.map((i) => ({
    text: i.text,
    onOpen: i.line !== undefined ? () => setSelected(i.line!) : undefined,
  }));

  const quantities = (pick: (l: LineForm) => string) =>
    Object.fromEntries(form.lines.filter((l) => l.item !== null).map((l) => [l.line_no, pick(l).trim() || "0"]));

  const postingDate = form.posting_date || today();
  const leaveIfDeleted = async (orderNo: string, to: string): Promise<boolean> => {
    const open = await inventoryApi.transferOrders(book);
    if (open.some((o) => o.order_no === orderNo)) return false;
    window.clearTimeout(timer.current);
    current.current = null;
    navigate(`${bookPath}/${to}`, { replace: true });
    return true;
  };

  const editQty = (l: LineForm, key: "qty_to_ship" | "qty_to_receive", label: string, on: boolean) =>
    on && l.item !== null ? (
      <CellText
        label={label}
        value={l[key]}
        number
        invalid={l[key].trim() !== "" && !isDecimal(l[key])}
        onChange={(v) => setLine(l.line_no, { [key]: v })}
        onFocus={() => setSelected(l.line_no)}
      />
    ) : l.item === null ? (
      ""
    ) : (
      l[key]
    );

  const columns: LineColumn<LineForm>[] = [
    {
      id: "item",
      header: "Item No.",
      width: 130,
      render: (l) =>
        editable ? (
          <CellLookup
            label="Item No."
            headers={["No.", "Description", "Base Unit of Measure"]}
            listTitle="Items"
            onNew={() => itemCards.openNew(`${bookPath}/inventory/items/new`)}
            required={lineActive(l) && l.item === null}
            options={itemOptions}
            value={l.item}
            onPick={(v) => {
              const it = itemById.get(Number(v));
              setLine(l.line_no, { item: Number(v), uom: it?.base_uom ?? l.uom });
            }}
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
        editable ? (
          <CellText
            label="Quantity"
            value={l.quantity}
            number
            required={l.item !== null && zeroText(l.quantity)}
            invalid={l.quantity.trim() !== "" && !isDecimal(l.quantity)}
            onChange={(v) => setLine(l.line_no, { quantity: v })}
            onFocus={() => setSelected(l.line_no)}
          />
        ) : (
          l.quantity
        ),
    },
    {
      id: "uom",
      header: "Unit of Measure Code",
      width: 100,
      render: (l) =>
        editable && l.item !== null ? (
          <CellText
            label="Unit of Measure Code"
            value={l.uom}
            onChange={(v) => setLine(l.line_no, { uom: v })}
            onFocus={() => setSelected(l.line_no)}
          />
        ) : (
          l.uom
        ),
    },
    {
      id: "toShip",
      header: "Qty. to Ship",
      width: 100,
      align: "end",
      render: (l) => (editable ? (l.item === null ? "" : l.quantity) : editQty(l, "qty_to_ship", "Qty. to Ship", shipping)),
    },
    { id: "shipped", header: "Quantity Shipped", width: 100, align: "end", render: (l) => (l.item === null ? "" : l.qty_shipped) },
    {
      id: "toReceive",
      header: "Qty. to Receive",
      width: 100,
      align: "end",
      render: (l) =>
        editable ? (l.item === null ? "" : "0") : editQty(l, "qty_to_receive", "Qty. to Receive", receiving),
    },
    { id: "received", header: "Quantity Received", width: 100, align: "end", render: (l) => (l.item === null ? "" : l.qty_received) },
    { id: "shipDate", header: "Shipment Date", width: 110, render: (l) => (l.item === null ? "" : date(form.shipment_date)) },
    { id: "recvDate", header: "Receipt Date", width: 110, render: (l) => (l.item === null ? "" : date(form.receipt_date)) },
  ];

  const openOrReleased = status === "open" || status === "released";

  return (
    <>
      <DocumentPage
        caption="Transfer Order"
        title={order ? order.order_no : "New Transfer Order"}
        save={order && editable ? save : undefined}
        // BACKEND-GAP(missing): Print, Statistics, Shipments / Receipts lists (only single posted documents by number).
        groups={[
          {
            label: "Process",
            actions: [
              {
                label: "Post Direct Transfer",
                icon: <CheckmarkCircleRegular />,
                disabled: busy || !order || !form.direct || !openOrReleased,
                onClick: () => setActionDialog("direct"),
              },
              {
                label: "Post Shipment",
                icon: <VehicleTruckProfileRegular />,
                disabled: busy || !shipping || form.direct,
                onClick: () => setActionDialog("ship"),
              },
              {
                label: "Post Receipt",
                icon: <CheckmarkCircleRegular />,
                disabled: busy || !order || form.direct || (status !== "shipped" && status !== "partially_received"),
                onClick: () => setActionDialog("receive"),
              },
              {
                label: "Release",
                icon: <LockClosedRegular />,
                disabled: busy || !order || status !== "open",
                onClick: () =>
                  order &&
                  void runAction(async () => {
                    await inventoryApi.releaseTransferOrder(book, order.order_no);
                  }),
              },
              {
                label: "Reopen",
                icon: <ArrowUndoRegular />,
                disabled: busy || !order || status !== "released",
                onClick: () =>
                  order &&
                  void runAction(async () => {
                    await inventoryApi.reopenTransferOrder(book, order.order_no);
                  }),
              },
            ],
          },
          {
            label: "Warehouse",
            actions: [
              {
                label: "Transfer Routes",
                icon: <ArrowRoutingRegular />,
                onClick: () =>
                  navigate(`${bookPath}/inventory/transfer-routes${form.from !== null ? `?from=${form.from}` : ""}`),
              },
            ],
          },
          {
            label: "Manage",
            actions: [
              {
                label: "Cancel Order",
                icon: <DismissRegular />,
                disabled: busy || !order || !openOrReleased,
                onClick: () => setActionDialog("cancel"),
              },
              {
                label: "Delete",
                icon: <DeleteRegular />,
                disabled: busy || !order || status !== "open",
                onClick: () => setActionDialog("delete"),
              },
              {
                ...del.action(
                  postedTx ? txText(postedTx) : null,
                  order?.order_no,
                  order && !postedTx ? "Nothing has been posted from this transfer order." : null,
                ),
                label: "Delete Posted",
              },
            ],
          },
        ]}
        loading={false}
        error={null}
        factbox={
          <FactBoxPane>
            <DocumentCheckFactBox issues={issues} />
          </FactBoxPane>
        }
        header={
          <>
            {error && (
              <MessageBar intent="error">
                <MessageBarBody>{error}</MessageBarBody>
              </MessageBar>
            )}
            <FastTab title="General" summary={[locCode(form.from), locCode(form.to), STATUS_TEXT[status]]}>
              <FieldGrid
                left={
                  <>
                    {order ? (
                      <TextField label="No." value={form.order_no} readOnly />
                    ) : (
                      <SeriesNoField
                        usage="transfer_order"
                        date={form.shipment_date}
                        value={form.order_no}
                        onChange={(v) => change({ ...form, order_no: v })}
                      />
                    )}
                    <LookupField
                      label="Transfer-from Code"
                      required
                      options={normalLocs}
                      value={form.from}
                      onPick={
                        editable
                          ? (v) => {
                              const from = Number(v);
                              change(withRoute({ ...form, from, to: form.to === from ? null : form.to }));
                            }
                          : undefined
                      }
                    />
                    <LookupField
                      label="Transfer-to Code"
                      required
                      options={normalLocs.filter((l) => l.id !== form.from)}
                      value={form.to}
                      onPick={editable ? (v) => change(withRoute({ ...form, to: Number(v) })) : undefined}
                    />
                    <SwitchField
                      label="Direct Transfer"
                      checked={form.direct}
                      onChange={editable ? (v) => change({ ...form, direct: v }) : undefined}
                    />
                    <LookupField
                      label="In-Transit Code"
                      required={!form.direct}
                      options={transitLocs}
                      value={form.direct ? null : form.transit}
                      onPick={editable && !form.direct ? (v) => change({ ...form, transit: Number(v) }) : undefined}
                    />
                  </>
                }
                right={
                  <>
                    <TextField
                      label="Posting Date"
                      type="date"
                      value={form.posting_date}
                      readOnly={status === "received" || status === "cancelled"}
                      onChange={(v) => change({ ...form, posting_date: v })}
                      info={POSTING_DATE_INFO}
                    />
                    <TextField label="Status" value={STATUS_TEXT[status]} readOnly />
                    <TextField
                      label="Memo"
                      value={form.memo}
                      readOnly={!editable}
                      onChange={(v) => change({ ...form, memo: v })}
                    />
                  </>
                }
              />
            </FastTab>
            <FastTab title="Shipment" summary={[date(form.shipment_date), date(form.receipt_date)]}>
              <FieldGrid
                left={
                  <TextField
                    label="Shipment Date"
                    type="date"
                    required
                    value={form.shipment_date}
                    readOnly={!editable}
                    onChange={(v) => change({ ...form, shipment_date: v })}
                  />
                }
                right={
                  <TextField
                    label="Receipt Date"
                    type="date"
                    value={form.receipt_date}
                    readOnly={!editable}
                    onChange={(v) => change({ ...form, receipt_date: v })}
                  />
                }
              />
            </FastTab>
          </>
        }
        lineActions={
          editable
            ? [
                {
                  label: "Manage",
                  actions: [
                    { label: "New Line", icon: <AddRegular />, onClick: addLine },
                    { label: "Delete Line", icon: <DeleteRegular />, disabled: selected === null, onClick: () => deleteLine() },
                  ],
                },
              ]
            : undefined
        }
        lines={
          <LinesGrid
            label="Transfer order lines"
            rows={form.lines}
            columns={columns}
            rowKey={(l) => l.line_no}
            selectedKey={selected}
            onSelect={(l) => setSelected(l.line_no)}
            keys={
              editable
                ? {
                    onCopyAbove: (idx, _c, aria) => {
                      const above = form.lines[idx - 1];
                      const target = form.lines[idx];
                      if (!above || !target) return;
                      const k = aria.toLowerCase();
                      if (k.includes("item")) setLine(target.line_no, { item: above.item, uom: above.uom });
                      else if (k.includes("unit of measure")) setLine(target.line_no, { uom: above.uom });
                      else if (k.includes("quantity")) setLine(target.line_no, { quantity: above.quantity });
                    },
                    onDuplicateRow: (idx) => {
                      const src = form.lines[idx];
                      if (!src) return;
                      const nextNo = nextLineNo(form.lines);
                      change({
                        ...form,
                        lines: withBlank([
                          ...form.lines.filter((l) => !isBlankLine(l)),
                          { ...src, line_no: nextNo, qty_shipped: "0", qty_received: "0" },
                        ]),
                      });
                      setSelected(nextNo);
                    },
                    onDeleteRow: (idx) => deleteLine(form.lines[idx]?.line_no ?? null),
                    onAddRow: addLine,
                  }
                : undefined
            }
          />
        }
      />
      <ConfirmDialog
        open={actionDialog === "ship"}
        title="Post Shipment"
        busy={busy}
        canConfirm={qtyIssues.length === 0}
        onNo={() => setActionDialog(null)}
        onYes={() =>
          order &&
          void runAction(async () => {
            await inventoryApi.shipTransferOrder(book, order.order_no, {
              posting_date: postingDate,
              memo: form.memo,
              line_quantities: quantities((l) => l.qty_to_ship),
            });
          })
        }
      >
        {postQuestion("the shipment of Transfer Order", order?.order_no, date(postingDate))}
      </ConfirmDialog>
      <ConfirmDialog
        open={actionDialog === "receive"}
        title="Post Receipt"
        busy={busy}
        canConfirm={qtyIssues.length === 0}
        onNo={() => setActionDialog(null)}
        onYes={() =>
          order &&
          void runAction(async () => {
            await inventoryApi.receiveTransferOrder(book, order.order_no, {
              posting_date: postingDate,
              memo: form.memo,
              line_quantities: quantities((l) => l.qty_to_receive),
            });
            return leaveIfDeleted(order.order_no, "inventory/transfer-receipts");
          })
        }
      >
        {postQuestion("the receipt of Transfer Order", order?.order_no, date(postingDate))}
      </ConfirmDialog>
      <ConfirmDialog
        open={actionDialog === "direct"}
        title="Post Direct Transfer"
        busy={busy}
        canConfirm={qtyIssues.length === 0}
        onNo={() => setActionDialog(null)}
        onYes={() =>
          order &&
          void runAction(async () => {
            const wasOpen = order.status === "open";
            if (wasOpen) await inventoryApi.releaseTransferOrder(book, order.order_no);
            await inventoryApi.postDirectTransferOrder(book, order.order_no, {
              posting_date: postingDate,
              memo: form.memo,
              ...(wasOpen ? {} : { line_quantities: quantities((l) => l.qty_to_ship) }),
            });
            return leaveIfDeleted(order.order_no, "inventory/transfers");
          })
        }
      >
        {postQuestion("Direct Transfer", order?.order_no, date(postingDate))}
      </ConfirmDialog>
      <ConfirmDialog
        open={actionDialog === "cancel"}
        title="Cancel Order"
        busy={busy}
        onNo={() => setActionDialog(null)}
        onYes={() =>
          order &&
          void runAction(async () => {
            await inventoryApi.cancelTransferOrder(book, order.order_no);
          })
        }
      >
        {`Cancel transfer order ${order?.order_no}?`}
      </ConfirmDialog>
      <ConfirmDialog
        open={actionDialog === "delete"}
        title="Delete"
        busy={busy}
        onNo={() => setActionDialog(null)}
        onYes={async () => {
          if (!order) return;
          setBusy(true);
          window.clearTimeout(timer.current);
          try {
            await inventoryApi.deleteTransferOrder(book, order.order_no);
            navigate(`${bookPath}/inventory/transfers`, { replace: true });
          } catch (e) {
            setError(e instanceof Error ? e.message : String(e));
            setActionDialog(null);
          } finally {
            setBusy(false);
          }
        }}
      >
        {`Delete transfer order ${order?.order_no}?`}
      </ConfirmDialog>
      {del.dialog}
    </>
  );
}
