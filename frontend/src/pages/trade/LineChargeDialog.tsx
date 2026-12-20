import { useEffect, useState } from "react";
import {
  Button,
  Checkbox,
  Dialog,
  DialogActions,
  DialogBody,
  DialogContent,
  DialogSurface,
  DialogTitle,
  Radio,
  RadioGroup,
  Text,
  makeStyles,
  mergeClasses,
  tokens,
} from "@fluentui/react-components";
import { ArrowDownloadRegular, DeleteRegular, WandRegular } from "@fluentui/react-icons";
import { inventoryApi, type Item, type ItemEntry, type Location } from "../../api/inventory";
import type { TradeSide } from "../../api/trade";
import { amount, date } from "../../lib/format";
import { yearStart } from "../../lib/period";
import { spreadCharge, type ChargeForm } from "../../lib/trade";
import { useLoad } from "../../lib/useLoad";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { ActionBar } from "../../templates/parts/ActionBar";
import { ChoiceField, SwitchField, TextField } from "../../templates/parts/Field";
import { lineAmount, subtractDecimals, isDecimal } from "../../lib/decimal";

const useStyles = makeStyles({
  surface: { maxWidth: "1100px", width: "92vw" },
  small: { maxWidth: "460px" },
  body: { display: "grid", rowGap: tokens.spacingVerticalM },
  totals: {
    display: "grid",
    gridTemplateColumns: "160px repeat(3, 140px)",
    columnGap: tokens.spacingHorizontalL,
    rowGap: tokens.spacingVerticalXS,
    alignItems: "baseline",
    paddingTop: tokens.spacingVerticalS,
    borderTop: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
  },
  totalHead: { color: tokens.colorNeutralForeground3, fontSize: tokens.fontSizeBase200, textAlign: "right" },
  num: { textAlign: "right", fontVariantNumeric: "tabular-nums" },
  due: { color: tokens.colorPaletteRedForeground1, fontWeight: tokens.fontWeightSemibold },
  question: { display: "grid", rowGap: tokens.spacingVerticalS },
  foot: { display: "flex", alignItems: "center", columnGap: tokens.spacingHorizontalL },
});

const METHODS: { value: ChargeForm["method"]; text: string }[] = [
  { value: "equally", text: "Equally" },
  { value: "by_amount", text: "By Amount" },
  { value: "by_quantity", text: "By Quantity" },
  { value: "by_weight", text: "By Weight" },
  { value: "by_volume", text: "By Volume" },
];

const abs = (v: string) => v.replace(/^-/, "");

interface Pick {
  on: boolean;
  weight: string;
  volume: string;
}

export function LineChargeDialog(props: {
  book: string;
  open: boolean;
  side: TradeSide;
  postingDate: string;
  lineAmount: string;
  description: string;
  charge: ChargeForm;
  items: Item[];
  locations: Location[];
  onOk: (charge: ChargeForm) => void;
  onClose: () => void;
}) {
  const s = useStyles();
  const kind = props.side === "purchase" ? "purchase_receipt" : "sale_shipment";
  const docWord = props.side === "purchase" ? "Receipt" : "Shipment";
  const [from, setFrom] = useState(yearStart(props.postingDate));
  const entries = useLoad(
    () =>
      props.open && from ? inventoryApi.entries(props.book, { kind, from }) : Promise.resolve([] as ItemEntry[]),
    [props.book, props.open, kind, from],
  );
  const [method, setMethod] = useState(props.charge.method);
  const [adjust, setAdjust] = useState(props.charge.run_adjust_cost);
  const [picks, setPicks] = useState<Map<number, Pick>>(new Map());
  const [getting, setGetting] = useState(false);
  const [getPicks, setGetPicks] = useState<Set<number>>(new Set());
  const [suggesting, setSuggesting] = useState(false);
  const [suggestMethod, setSuggestMethod] = useState(props.charge.method);
  const [selected, setSelected] = useState<number | null>(null);
  useEffect(() => {
    if (!props.open) return;
    setMethod(props.charge.method);
    setAdjust(props.charge.run_adjust_cost);
    setFrom(yearStart(props.postingDate));
    setPicks(
      new Map(
        props.charge.targets.map((t) => [
          t.inbound_entry,
          { on: true, weight: t.weight_basis ?? "", volume: t.volume_basis ?? "" },
        ]),
      ),
    );
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [props.open]);

  const itemById = new Map(props.items.map((i) => [i.id, i]));
  const locLabel = new Map(props.locations.map((l) => [l.id, l.code]));
  const rows = (entries.data ?? [])
    .filter((e) => (props.side === "purchase" ? !e.quantity.startsWith("-") : e.quantity.startsWith("-")))
    .sort((a, b) => b.entry_no - a.entry_no);
  const pick = (no: number) => picks.get(no) ?? { on: false, weight: "", volume: "" };
  const chosen = rows.filter((e) => pick(e.entry_no).on);
  const missing = [...picks].filter(([no, p]) => p.on && !rows.some((e) => e.entry_no === no)).length;

  const unitOf = (e: ItemEntry): string => {
    const item = itemById.get(e.item);
    const v = method === "by_volume" ? item?.unit_volume : item?.gross_weight;
    return v && isDecimal(v) ? v : "0";
  };
  const basis = (e: ItemEntry): string => {
    switch (method) {
      case "equally":
        return "1";
      case "by_amount":
        return abs(e.cost_actual);
      case "by_quantity":
        return abs(e.quantity);
      case "by_weight":
      case "by_volume":
        return lineAmount(abs(e.quantity), unitOf(e), "0", 5);
    }
  };
  const total = isDecimal(props.lineAmount) ? props.lineAmount : "0";
  const shares = spreadCharge(total, chosen.map(basis));
  const shareOf = new Map(chosen.map((e, i) => [e.entry_no, shares[i]]));
  const basisField = method === "by_weight" ? "weight" : method === "by_volume" ? "volume" : null;
  const ok =
    (chosen.length > 0 || missing > 0) &&
    (basisField === null || chosen.length === 0 || chosen.some((e) => !/^0*(\.0*)?$/.test(basis(e))));

  const getColumns: Column<ItemEntry>[] = [
    {
      id: "on",
      header: "",
      width: 40,
      render: (e) => (
        <Checkbox
          checked={getPicks.has(e.entry_no)}
          aria-label="Select line"
          onChange={(_, d) => {
            const next = new Set(getPicks);
            if (d.checked === true) next.add(e.entry_no);
            else next.delete(e.entry_no);
            setGetPicks(next);
          }}
        />
      ),
    },
    { id: "doc", header: "Doc. No.", width: 120, render: (e) => e.document_no },
    { id: "date", header: "Date", width: 100, render: (e) => date(e.posting_date) },
    { id: "item", header: "Item", width: 90, render: (e) => itemById.get(e.item)?.code ?? "" },
    { id: "desc", header: "Description", width: 220, render: (e) => itemById.get(e.item)?.name ?? "" },
    { id: "loc", header: "Location", width: 80, render: (e) => locLabel.get(e.location) ?? "" },
    { id: "qty", header: "Qty", width: 70, align: "end", render: (e) => abs(e.quantity) },
    { id: "cost", header: "Cost", width: 110, align: "end", render: (e) => amount(abs(e.cost_actual)) },
  ];

  const columns: Column<ItemEntry>[] = [
    { id: "type", header: "Doc. Type", width: 90, render: () => docWord },
    { id: "doc", header: "Doc. No.", width: 120, render: (e) => e.document_no },
    { id: "item", header: "Item", width: 90, render: (e) => itemById.get(e.item)?.code ?? "" },
    { id: "desc", header: "Description", width: 220, render: (e) => itemById.get(e.item)?.name ?? "" },
    { id: "qty", header: "Qty", width: 70, align: "end", render: (e) => abs(e.quantity) },
    { id: "cost", header: "Cost", width: 110, align: "end", render: (e) => amount(abs(e.cost_actual)) },
    ...(basisField
      ? [
          {
            id: "basis",
            header: basisField === "weight" ? "Gross Weight" : "Unit Volume",
            width: 100,
            align: "end" as const,
            render: (e: ItemEntry) => unitOf(e),
          },
        ]
      : []),
    {
      id: "assign",
      header: "Amount to Assign",
      width: 130,
      align: "end",
      render: (e) => amount(shareOf.get(e.entry_no) ?? "0"),
    },
  ];
  const toAssign = chosen.length > 0 || missing > 0 ? total : "0";
  const remaining = subtractDecimals(total, toAssign);
  const remainingDue = !/^-?0*(\.0*)?$/.test(remaining);
  const removeSelected = () => {
    if (selected === null) return;
    setPicks(new Map(picks).set(selected, { ...pick(selected), on: false }));
    setSelected(null);
  };
  const openGet = () => {
    setGetPicks(new Set(chosen.map((e) => e.entry_no)));
    setGetting(true);
  };
  const applyGet = () => {
    const next = new Map(picks);
    for (const e of rows) {
      const on = getPicks.has(e.entry_no);
      next.set(e.entry_no, { ...pick(e.entry_no), on });
    }
    setPicks(next);
    setGetting(false);
  };
  const sideTag = props.side === "purchase" ? "Purch" : "Sales";

  const done = () =>
    props.onOk({
      ...props.charge,
      method,
      run_adjust_cost: adjust,
      targets: [...picks]
        .filter(([, p]) => p.on)
        .map(([no, p]) => {
          const e = rows.find((r) => r.entry_no === no);
          const measured = e ? basis(e) : null;
          return {
            inbound_entry: no,
            amount_basis: null,
            weight_basis: method === "by_weight" ? (measured ?? (p.weight || null)) : null,
            volume_basis: method === "by_volume" ? (measured ?? (p.volume || null)) : null,
          };
        }),
    });

  return (
    <>
      <Dialog open={props.open} onOpenChange={(_, d) => !d.open && props.onClose()}>
        <DialogSurface className={s.surface}>
          <DialogBody>
            <DialogTitle>
              {`Item Charge Assignment (${sideTag}) - ${[props.charge.code, props.description].filter(Boolean).join(" ")}`}
            </DialogTitle>
            <DialogContent className={s.body}>
              <ActionBar
                part
                groups={[
                  {
                    label: "Manage",
                    actions: [
                      { label: "Delete Line", icon: <DeleteRegular />, disabled: selected === null, onClick: removeSelected },
                    ],
                  },
                  {
                    label: "Item Charge",
                    actions: [
                      { label: `Get ${docWord} Lines`, icon: <ArrowDownloadRegular />, onClick: openGet },
                      {
                        label: "Suggest Item Charge Assignment",
                        icon: <WandRegular />,
                        disabled: chosen.length === 0,
                        onClick: () => {
                          setSuggestMethod(method);
                          setSuggesting(true);
                        },
                      },
                    ],
                  },
                ]}
              />
              <DataTable
                label="Assignment Lines"
                rows={chosen}
                columns={columns}
                rowKey={(e) => e.entry_no}
                selectedKey={selected}
                onSelect={(e) => setSelected(e.entry_no)}
                grid={{ minRows: 4 }}
              />
              {missing > 0 && (
                <Text>{`${missing} assigned line(s) were received before ${date(from)}.`}</Text>
              )}
              <div className={s.totals}>
                <span />
                <span className={s.totalHead}>Assignable</span>
                <span className={s.totalHead}>To Assign</span>
                <span className={s.totalHead}>Rem. to Assign</span>
                <Text>Total (Amount)</Text>
                <Text className={s.num}>{amount(total)}</Text>
                <Text className={s.num}>{amount(toAssign)}</Text>
                <Text className={mergeClasses(s.num, remainingDue && s.due)}>{amount(remaining)}</Text>
              </div>
              <div className={s.foot}>
                <ChoiceField
                  label="Method"
                  value={method}
                  choices={METHODS.map((m) => ({ value: m.value, text: m.text }))}
                  onChange={(v) => setMethod(v as ChargeForm["method"])}
                />
                <SwitchField label="Adjust Cost" checked={adjust} onChange={setAdjust} />
              </div>
            </DialogContent>
            <DialogActions>
              <Button appearance="primary" disabled={!ok} onClick={done}>
                OK
              </Button>
              <Button onClick={props.onClose}>Cancel</Button>
            </DialogActions>
          </DialogBody>
        <Dialog open={getting} onOpenChange={(_, d) => !d.open && setGetting(false)}>
          <DialogSurface className={s.surface}>
            <DialogBody>
              <DialogTitle>{props.side === "purchase" ? "Purch. Receipt Lines" : "Sales Shipment Lines"}</DialogTitle>
              <DialogContent className={s.body}>
                <TextField label={`${docWord}s From`} type="date" value={from} onChange={setFrom} />
                <DataTable
                  label={`${docWord} Lines`}
                  rows={rows}
                  columns={getColumns}
                  rowKey={(e) => e.entry_no}
                  selectedKey={null}
                />
              </DialogContent>
              <DialogActions>
                <Button appearance="primary" onClick={applyGet}>
                  OK
                </Button>
                <Button onClick={() => setGetting(false)}>Cancel</Button>
              </DialogActions>
            </DialogBody>
          </DialogSurface>
        </Dialog>
        <Dialog open={suggesting} onOpenChange={(_, d) => !d.open && setSuggesting(false)}>
          <DialogSurface className={s.small}>
            <DialogBody>
              <DialogTitle>Suggest Item Charge Assignment</DialogTitle>
              <DialogContent className={s.question}>
                <Text>Select how to distribute the assigned item charge when the document has more than one line of type Item.</Text>
                <RadioGroup
                  value={suggestMethod}
                  onChange={(_, d) => setSuggestMethod(d.value as ChargeForm["method"])}
                >
                  {METHODS.map((m) => (
                    <Radio key={m.value} value={m.value} label={m.text} />
                  ))}
                </RadioGroup>
              </DialogContent>
              <DialogActions>
                <Button
                  appearance="primary"
                  onClick={() => {
                    setMethod(suggestMethod);
                    setSuggesting(false);
                  }}
                >
                  OK
                </Button>
                <Button onClick={() => setSuggesting(false)}>Cancel</Button>
              </DialogActions>
            </DialogBody>
          </DialogSurface>
        </Dialog>
        </DialogSurface>
      </Dialog>
    </>
  );
}
