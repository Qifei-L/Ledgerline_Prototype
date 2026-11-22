// A read-only list from its description: filters, 「列…」, columns as wide as the description says (columns.tsx), only
// the rows in view drawn, a total row for `sum` columns, the row count. The description's actions show (disabled until the web can run them).
import Decimal from "decimal.js";
import { useEffect, useMemo, useState } from "react";
import {
  makeStyles, mergeClasses, MessageBar, MessageBarBody, Table, TableBody, TableCell, TableHeader, TableRow, Text, tokens,
} from "@fluentui/react-components";
import { getData, text, type Row } from "../api";
import { Actions } from "../Actions";
import { ColumnDnd, ColumnsMenu, HeaderCell, useGrid, useRowWindow } from "../columns";
import { PageHead } from "../PageHead";
import { cellText, fill, fmtMoney, isNumeric, type Column, type Page } from "../desc";
import { FactBoxPane, PaneToggle, usePaneOpen } from "../FactBoxes";
import { filterQuery, Filters, initialValues, type Values } from "../Filters";

const ROW_H = 24;
const HEAD_H = 24;
const FOOT_H = 24;

const useStyles = makeStyles({
  table: { tableLayout: "fixed" },
  // One line, cut with an ellipsis; fixed row height (the rows in view are worked out from it).
  cell: { padding: "0 6px", whiteSpace: "nowrap", overflow: "hidden", textOverflow: "ellipsis" },
  row: { height: `${ROW_H}px` },
  head: { height: `${HEAD_H}px`, fontWeight: tokens.fontWeightSemibold, textAlign: "left" },
  num: { textAlign: "right", "& .fui-TableHeaderCell__button": { justifyContent: "flex-end" } },
  muted: { color: tokens.colorNeutralForeground4 },
  total: {
    fontWeight: tokens.fontWeightSemibold, ":hover": { backgroundColor: "transparent" },
    "& td": { position: "sticky", bottom: 0, zIndex: 2, backgroundColor: tokens.colorNeutralBackground2 },
  },
});


export function ListPage({ page }: { page: Page }) {
  const s = useStyles();
  const cls = (c: Column) => mergeClasses(s.cell, isNumeric(c) && s.num);
  const [paneOpen, setPaneOpen] = usePaneOpen();
  const [values, setValues] = useState<Values>(() => initialValues(page.filters));
  const [rows, setRows] = useState<Row[] | null>(null);
  const [error, setError] = useState("");
  const client = page.source.paging !== "server";
  const searchKey = page.filters?.find((f) => f.kind === "search")?.key;

  useEffect(() => {
    let live = true;
    const q = { ...fill(page.source.params, values), ...filterQuery(page.filters, values, client) };
    getData(page.source.name, q).then(
      (j) => { if (live) { setRows(j.rows ?? []); setError(""); } },
      (e) => { if (live) { setRows([]); setError(e.message); } },
    );
    return () => { live = false; };
    // The search box filters the rows already here.
  }, [page, JSON.stringify(filterQuery(page.filters, values, client))]);

  const grid = useGrid(page);
  const cols = grid.cols;

  const shown = useMemo(() => {
    const s = (searchKey && client ? values[searchKey] ?? "" : "").trim().toLowerCase();
    if (!rows || !s) return rows ?? [];
    return rows.filter((r) => page.columns.some((c) => cellText(c, r).toLowerCase().includes(s)));
  }, [rows, values, searchKey]);

  const win = useRowWindow(grid.el, shown.length, ROW_H, HEAD_H, FOOT_H);
  const sums = cols.map((c) => (c.sum ? shown.reduce((a, r) => a.plus(text(r[c.key]) || 0), new Decimal(0)) : null));

  return (
    <div className="page">
      <PageHead page={page}>
        <Actions acts={(page.actions ?? []).map((a) => ({ action: a, enabled: false }))} />
      </PageHead>
      <div className="with-pane">
        <div className="page-main">
          <div className="bar">
            <Filters filters={page.filters ?? []} values={values} onChange={setValues} />
            <span className="grow" />
            <Text className="count">{rows === null ? "" : `共 ${shown.length} 条`}</Text>
            {!!page.factboxes?.length && <PaneToggle open={paneOpen} set={setPaneOpen} />}
            <ColumnsMenu page={page} grid={grid} />
          </div>
          <div className="scroll grid-scroll" ref={grid.ref}>
            <ColumnDnd grid={grid}>
              <Table size="extra-small" className={s.table} style={{ width: grid.width }}>
                <colgroup>{cols.map((c, j) => <col key={c.key} style={{ width: grid.widths[j] }} />)}</colgroup>
                <TableHeader>
                  <TableRow>
                    {grid.headers.map((h, j) => <HeaderCell key={h.id} h={h} className={mergeClasses(s.head, cls(cols[j]))} title={cols[j].hint}>{cols[j].title}</HeaderCell>)}
                  </TableRow>
                </TableHeader>
                <TableBody>
                  {win.top > 0 && <tr className="spacer" style={{ height: win.top }}><td colSpan={cols.length} /></tr>}
                  {win.items.map(({ index }) => {
                    const r = shown[index];
                    return (
                      <TableRow key={text(r.entryNo) || index} className={mergeClasses(s.row, page.rowStyle?.muted && r[page.rowStyle.muted] ? s.muted : undefined)}>
                        {cols.map((c) => {
                          const t = cellText(c, r);
                          return <TableCell key={c.key} className={cls(c)} title={t}>{t}</TableCell>;
                        })}
                      </TableRow>
                    );
                  })}
                  {win.bottom > 0 && <tr className="spacer" style={{ height: win.bottom }}><td colSpan={cols.length} /></tr>}
                </TableBody>
                {sums.some((x) => x) && shown.length > 0 && (
                  <tfoot>
                    <TableRow className={mergeClasses(s.row, s.total)}>
                      {cols.map((c, j) => <TableCell key={c.key} className={cls(c)}>{j === 0 ? "合计" : sums[j] ? fmtMoney(sums[j]) : ""}</TableCell>)}
                    </TableRow>
                  </tfoot>
                )}
              </Table>
            </ColumnDnd>
          </div>
          {error ? <MessageBar intent="error"><MessageBarBody>{error}</MessageBarBody></MessageBar>
            : <Text className="status">{rows === null ? "正在读取…" : shown.length === 0 ? page.empty ?? "没有数据。" : ""}</Text>}
        </div>
        <FactBoxPane page={page} ctx={values} open={paneOpen} setOpen={setPaneOpen} />
      </div>
    </div>
  );
}
