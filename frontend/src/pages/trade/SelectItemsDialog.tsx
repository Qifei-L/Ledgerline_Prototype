import { useMemo, useState } from "react";
import { Checkbox, Input, makeStyles, tokens } from "@fluentui/react-components";
import { SearchRegular } from "@fluentui/react-icons";
import type { Item } from "../../api/inventory";
import { amount } from "../../lib/format";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { isDecimal } from "../../lib/decimal";

const useStyles = makeStyles({
  body: { display: "flex", flexDirection: "column", rowGap: tokens.spacingVerticalM, minWidth: 0 },
  search: { maxWidth: "320px" },
  qty: { width: "100%", minWidth: 0, "& input": { textAlign: "right" } },
});

export interface SelectedItemPick {
  item: Item;
  quantity: string;
}

export function SelectItemsDialog(props: {
  open: boolean;
  items: Item[];
  onAdd: (picks: SelectedItemPick[]) => void;
  onClose: () => void;
}) {
  const s = useStyles();
  const [query, setQuery] = useState("");
  const [picked, setPicked] = useState<Record<number, string>>({});
  const [wasOpen, setWasOpen] = useState(false);

  if (props.open !== wasOpen) {
    setWasOpen(props.open);
    if (props.open) {
      setQuery("");
      setPicked({});
    }
  }

  const activeItems = useMemo(() => props.items.filter((i) => !i.blocked), [props.items]);
  const q = query.trim().toLowerCase();
  const rows = useMemo(
    () =>
      activeItems.filter(
        (i) => q === "" || i.code.toLowerCase().includes(q) || i.name.toLowerCase().includes(q),
      ),
    [activeItems, q],
  );

  const chosenList: SelectedItemPick[] = activeItems
    .filter((i) => picked[i.id] !== undefined)
    .map((item) => ({ item, quantity: picked[item.id] || "1" }));

  const valid =
    chosenList.length > 0 && chosenList.every((c) => isDecimal(c.quantity) && Number(c.quantity) > 0);

  const columns: Column<Item>[] = [
    {
      id: "pick",
      header: "",
      width: 40,
      render: (i) => (
        <Checkbox
          aria-label={`Select ${i.code}`}
          checked={picked[i.id] !== undefined}
          onChange={(_, d) =>
            setPicked((prev) => {
              const next = { ...prev };
              if (d.checked) next[i.id] = "1";
              else delete next[i.id];
              return next;
            })
          }
        />
      ),
    },
    { id: "code", header: "No.", width: 130, render: (i) => i.code },
    { id: "name", header: "Description", width: 260, render: (i) => i.name },
    { id: "uom", header: "Base UoM", width: 90, render: (i) => i.base_uom },
    { id: "cost", header: "Unit Cost", width: 110, align: "end", render: (i) => amount(i.standard_cost) },
    {
      id: "qty",
      header: "Quantity",
      width: 110,
      align: "end",
      render: (i) => (
        <Input
          className={s.qty}
          size="small"
          aria-label={`Quantity for ${i.code}`}
          inputMode="decimal"
          value={picked[i.id] ?? ""}
          placeholder="1"
          onChange={(_, d) =>
            setPicked((prev) => ({
              ...prev,
              [i.id]: d.value,
            }))
          }
        />
      ),
    },
  ];

  return (
    <ConfirmDialog
      open={props.open}
      wide
      title="Select Items"
      yesLabel={`Add Selected (${chosenList.length})`}
      noLabel="Cancel"
      canConfirm={valid}
      onYes={() => {
        props.onAdd(chosenList);
        props.onClose();
      }}
      onNo={props.onClose}
    >
      <div className={s.body}>
        <Input
          className={s.search}
          size="small"
          contentBefore={<SearchRegular />}
          placeholder="Filter by item code or name..."
          value={query}
          onChange={(_, d) => setQuery(d.value)}
        />
        <DataTable label="Available Items" rows={rows} columns={columns} rowKey={(i) => i.id} />
      </div>
    </ConfirmDialog>
  );
}
