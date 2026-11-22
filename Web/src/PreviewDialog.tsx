// What a posting would write (POST run with preview: true): one plain table per ledger; 「确认过账」 when it may post.
import Decimal from "decimal.js";
import { useEffect } from "react";
import { text, type Row } from "./api";
import { cellText, isMoney, isNumeric, fmtMoney, type Column } from "./desc";

export interface Dialog {
  title: string;
  message: string;
  busy: boolean;
  tables: { title: string; columns: Column[]; rows: Row[] }[];
  confirm?: () => void;
}

export function PreviewDialog({ dialog, onClose }: { dialog: Dialog; onClose: () => void }) {
  useEffect(() => {
    const esc = (e: KeyboardEvent) => { if (e.key === "Escape" && !dialog.busy) onClose(); };
    window.addEventListener("keydown", esc);
    return () => window.removeEventListener("keydown", esc);
  }, [dialog.busy, onClose]);

  return (
    <div className="shade">
      <div className="dialog" role="dialog" aria-label={dialog.title}>
        <h2>{dialog.title}</h2>
        <p>{dialog.message}</p>
        {dialog.tables.map((t) => (
          <section key={t.title}>
            <h3>{t.title}</h3>
            <table className="list">
              <thead><tr>{t.columns.map((c) => <th key={c.key} className={isNumeric(c) ? "num" : ""}>{c.title}</th>)}</tr></thead>
              <tbody>
                {t.rows.map((r, i) => (
                  <tr key={i}>{t.columns.map((c) => <td key={c.key} className={isNumeric(c) ? "num" : ""}>{cellText({ ...c, blankZero: true }, r)}</td>)}</tr>
                ))}
              </tbody>
              {t.columns.some(isMoney) && (
                <tfoot>
                  <tr>
                    {t.columns.map((c, j) => (
                      <td key={c.key} className={isNumeric(c) ? "num" : ""}>
                        {isMoney(c) ? fmtMoney(t.rows.reduce((s, r) => s.plus(text(r[c.key]) || 0), new Decimal(0))) : j === 0 ? "合计" : ""}
                      </td>
                    ))}
                  </tr>
                </tfoot>
              )}
            </table>
          </section>
        ))}
        <div className="buttons">
          {dialog.confirm && <button className="primary" disabled={dialog.busy} onClick={dialog.confirm}>确认过账</button>}
          <button disabled={dialog.busy} onClick={onClose}>{dialog.confirm ? "取消" : "关闭"}</button>
        </div>
      </div>
    </div>
  );
}
