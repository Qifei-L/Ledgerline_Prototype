// A read-only list from its description: filters, columns, a total row for `sum` columns, the row count.
import Decimal from "decimal.js";
import { useEffect, useMemo, useState } from "react";
import { getData, text, type Row } from "../api";
import { PageHead } from "../PageHead";
import { cellText, fill, fmtMoney, isNumeric, shownColumns, widthOf, type Page } from "../desc";
import { filterQuery, Filters, initialValues, type Values } from "../Filters";

export function ListPage({ page }: { page: Page }) {
  const [values, setValues] = useState<Values>(() => initialValues(page.filters));
  const [rows, setRows] = useState<Row[] | null>(null);
  const [error, setError] = useState("");
  const client = page.source.paging !== "server";
  const cols = shownColumns(page);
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

  const shown = useMemo(() => {
    const s = (searchKey && client ? values[searchKey] ?? "" : "").trim().toLowerCase();
    if (!rows || !s) return rows ?? [];
    return rows.filter((r) => cols.some((c) => cellText(c, r).toLowerCase().includes(s)));
  }, [rows, values, searchKey]);

  const sums = cols.map((c) => (c.sum ? shown.reduce((a, r) => a.plus(text(r[c.key]) || 0), new Decimal(0)) : null));

  return (
    <div className="page">
      <PageHead page={page} />
      <Filters filters={page.filters ?? []} values={values} onChange={setValues} />
      <div className="scroll">
        <table className="list" style={{ width: "100%", minWidth: cols.reduce((w, c) => w + widthOf(c), 0) }}>
          <colgroup>{cols.map((c) => <col key={c.key} style={{ width: widthOf(c) }} />)}</colgroup>
          <thead>
            <tr>{cols.map((c) => <th key={c.key} className={isNumeric(c) ? "num" : ""} title={c.hint}>{c.title}</th>)}</tr>
          </thead>
          <tbody>
            {shown.map((r, i) => (
              <tr key={text(r.entryNo) || i} className={page.rowStyle?.muted && r[page.rowStyle.muted] ? "muted" : ""}>
                {cols.map((c) => {
                  const t = cellText(c, r);
                  return <td key={c.key} className={isNumeric(c) ? "num" : ""} title={t}>{t}</td>;
                })}
              </tr>
            ))}
          </tbody>
          {sums.some((s) => s) && shown.length > 0 && (
            <tfoot>
              <tr>{cols.map((c, j) => <td key={c.key} className={isNumeric(c) ? "num" : ""}>{j === 0 ? "合计" : sums[j] ? fmtMoney(sums[j]) : ""}</td>)}</tr>
            </tfoot>
          )}
        </table>
      </div>
      <div className="status">
        {error ? <span className="err">{error}</span> : rows === null ? "正在读取…" : shown.length === 0 ? page.empty ?? "没有数据。" : `共 ${shown.length} 条`}
      </div>
    </div>
  );
}
