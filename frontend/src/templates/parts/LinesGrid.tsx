import { useState } from "react";
import { handleLineGridKeyDown, type LineGridKeyOpts } from "../../lib/lineKeys";
import { DataTable, type Column } from "./DataTable";

export type LineColumn<T> = Column<T> & { more?: boolean };

export function useMoreColumns(storageKey: string): { more: boolean; toggle: () => void } {
  const key = `ll.${storageKey}.moreColumns`;
  const [more, setMore] = useState<boolean>(() => localStorage.getItem(key) === "true");
  const toggle = () =>
    setMore((prev) => {
      const next = !prev;
      localStorage.setItem(key, String(next));
      return next;
    });
  return { more, toggle };
}

export function LinesGrid<T>(props: {
  label?: string;
  rows: T[];
  columns: LineColumn<T>[];
  rowKey: (row: T) => string | number;
  selectedKey: string | number | null;
  onSelect: (row: T) => void;
  keys?: LineGridKeyOpts;
  moreColumns?: boolean;
  minRows?: number;
  rowStrong?: (row: T) => boolean;
  rowDeps?: unknown[];
}) {
  const columns = props.moreColumns === false ? props.columns.filter((c) => !c.more) : props.columns;
  return (
    <div onKeyDown={props.keys ? (e) => handleLineGridKeyDown(e, props.keys!) : undefined}>
      <DataTable
        label={props.label ?? "Lines"}
        rows={props.rows}
        columns={columns}
        rowKey={props.rowKey}
        selectedKey={props.selectedKey}
        onSelect={props.onSelect}
        rowStrong={props.rowStrong}
        rowDeps={props.rowDeps}
        grid={{ minRows: props.minRows ?? 5 }}
        hideEmpty
      />
    </div>
  );
}
