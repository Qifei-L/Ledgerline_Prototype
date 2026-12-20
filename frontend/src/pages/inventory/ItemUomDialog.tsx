import { isDecimal } from "../../lib/decimal";
import { useEffect, useState } from "react";
import {
  Button,
  Dialog,
  DialogActions,
  DialogBody,
  DialogContent,
  DialogSurface,
  DialogTitle,
  MessageBar,
  MessageBarBody,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import { DeleteRegular } from "@fluentui/react-icons";
import { inventoryApi, type Item } from "../../api/inventory";
import { CellText } from "../../templates/parts/Cells";
import { DataTable, type Column } from "../../templates/parts/DataTable";

const useStyles = makeStyles({
  wide: { maxWidth: "640px", width: "92vw" },
  body: { display: "grid", rowGap: tokens.spacingVerticalM },
  addRow: {
    display: "grid",
    gridTemplateColumns: "minmax(120px, 1fr) minmax(160px, 1fr) auto",
    columnGap: tokens.spacingHorizontalS,
    alignItems: "center",
  },
});

interface UomRow {
  code: string;
  qty: string;
  base: boolean;
}

const positive = (v: string) => isDecimal(v) && !/^-|^0*(\.0*)?$/.test(v.trim());

export function ItemUomDialog(props: {
  book: string;
  item: Item | null;
  open: boolean;
  onClose: () => void;
  onChanged: () => void;
}) {
  const s = useStyles();
  const { book, item, open } = props;
  const [edits, setEdits] = useState<Record<string, string>>({});
  const [newCode, setNewCode] = useState("");
  const [newQty, setNewQty] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!open) return;
    setEdits({});
    setNewCode("");
    setNewQty("");
    setError(null);
  }, [open, item?.id]);

  const rows: UomRow[] = item
    ? [
        { code: item.base_uom, qty: "1", base: true },
        ...Object.entries(item.uom_conversions ?? {})
          .filter(([code]) => code !== item.base_uom)
          .map(([code, qty]) => ({ code, qty, base: false })),
      ]
    : [];

  const run = async (f: () => Promise<Item>) => {
    setBusy(true);
    setError(null);
    try {
      await f();
      setEdits({});
      props.onChanged();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  const save = (r: UomRow, v: string) => {
    if (!item || v.trim() === r.qty) return;
    if (!positive(v)) {
      setError(`Qty. per Unit of Measure for ${r.code} must be a number greater than 0.`);
      return;
    }
    void run(() => inventoryApi.setItemUomConversion(book, item.id, r.code, v.trim()));
  };

  const columns: Column<UomRow>[] = [
    { id: "code", header: "Code", width: 140, render: (r) => r.code },
    {
      id: "qty",
      header: "Qty. per Unit of Measure",
      width: 200,
      render: (r) => {
        if (r.base) return r.qty;
        const v = edits[r.code] ?? r.qty;
        return (
          <CellText
            label={`Qty. per Unit of Measure for ${r.code}`}
            value={v}
            number
            invalid={v.trim() !== "" && !positive(v)}
            onChange={(next) => setEdits({ ...edits, [r.code]: next })}
            onCommit={() => save(r, v)}
          />
        );
      },
    },
    {
      id: "del",
      header: "",
      width: 50,
      render: (r) =>
        r.base ? (
          ""
        ) : (
          <Button
            appearance="subtle"
            size="small"
            icon={<DeleteRegular />}
            aria-label={`Delete unit of measure ${r.code}`}
            disabled={busy}
            onClick={() => item && void run(() => inventoryApi.removeItemUomConversion(book, item.id, r.code))}
          />
        ),
    },
  ];

  const code = newCode.trim().toUpperCase();
  const canAdd = !!item && code !== "" && positive(newQty) && !rows.some((r) => r.code === code);

  return (
    <Dialog open={open} onOpenChange={(_, d) => !d.open && !busy && props.onClose()}>
      <DialogSurface className={s.wide}>
        <DialogBody>
          <DialogTitle>{`Item Units of Measure · ${item?.code ?? ""} - ${item?.name ?? ""}`}</DialogTitle>
          <DialogContent className={s.body}>
            {error && (
              <MessageBar intent="error">
                <MessageBarBody>{error}</MessageBarBody>
              </MessageBar>
            )}
            <DataTable
              label="Item Units of Measure"
              rows={rows}
              columns={columns}
              rowKey={(r) => r.code}
              selectedKey={null}
              onSelect={() => undefined}
              emptyTitle="This item has no units of measure."
            />
            <div className={s.addRow}>
              <CellText label="New unit of measure code" value={newCode} onChange={setNewCode} />
              <CellText
                label="New Qty. per Unit of Measure"
                value={newQty}
                number
                invalid={newQty.trim() !== "" && !positive(newQty)}
                onChange={setNewQty}
              />
              <Button
                disabled={busy || !canAdd}
                onClick={() =>
                  item &&
                  void run(async () => {
                    const updated = await inventoryApi.setItemUomConversion(book, item.id, code, newQty.trim());
                    setNewCode("");
                    setNewQty("");
                    return updated;
                  })
                }
              >
                Add
              </Button>
            </div>
          </DialogContent>
          <DialogActions>
            <Button appearance="primary" disabled={busy} onClick={props.onClose}>
              Close
            </Button>
          </DialogActions>
        </DialogBody>
      </DialogSurface>
    </Dialog>
  );
}
