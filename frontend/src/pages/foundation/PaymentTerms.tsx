import { useState } from "react";
import { useParams } from "react-router-dom";
import {
  discountDateCalculation,
  dueDateCalculation,
  foundationApi,
  type PaymentTerms,
  type PaymentTermsInput,
} from "../../api/foundation";
import { useLoad } from "../../lib/useLoad";
import { ReadOnlyCheck } from "../../templates/parts/Cells";
import type { Column } from "../../templates/parts/DataTable";
import { SetupList, bool, opt, str, type Form } from "../settings/SetupList";

const formula = (f: Form, k: string) => opt(f, k)?.toUpperCase() ?? null;

const toInput = (f: Form): PaymentTermsInput => ({
  document_no: str(f, "code").toUpperCase(),
  description: str(f, "desc"),
  due_date_formula: formula(f, "due"),
  discount_date_formula: formula(f, "disc"),
  discount_pct: opt(f, "pct") ?? "0",
  calc_pmt_disc_on_cr_memos: bool(f, "cr"),
});

export function PaymentTermsPage() {
  const { book = "" } = useParams();
  const [n, setN] = useState(0);
  const loaded = useLoad(() => foundationApi.paymentTerms(book), [book, n]);
  const columns: Column<PaymentTerms>[] = [
    { id: "code", header: "Code", width: 110, render: (r) => r.document_no },
    { id: "due", header: "Due Date Calculation", width: 150, render: dueDateCalculation },
    { id: "disc", header: "Discount Date Calculation", width: 170, render: discountDateCalculation },
    { id: "pct", header: "Discount %", width: 90, align: "end", render: (r) => r.discount_pct },
    {
      id: "cr",
      header: "Calc. Pmt. Disc. on Cr. Memos",
      width: 190,
      render: (r) => <ReadOnlyCheck checked={r.calc_pmt_disc_on_cr_memos} label="Calc. Pmt. Disc. on Cr. Memos" />,
    },
    { id: "desc", header: "Description", width: 260, render: (r) => r.description },
  ];
  return (
    <SetupList<PaymentTerms>
      title="Payment Terms"
      rows={loaded.data ?? []}
      rowKey={(r) => r.system_id}
      columns={columns}
      search={(r) => `${r.document_no} ${r.description}`}
      fields={[
        { key: "code", label: "Code", required: true },
        { key: "due", label: "Due Date Calculation" },
        { key: "disc", label: "Discount Date Calculation" },
        { key: "pct", label: "Discount %", kind: "decimal" },
        { key: "cr", label: "Calc. Pmt. Disc. on Cr. Memos", kind: "bool" },
        { key: "desc", label: "Description" },
      ]}
      toForm={(r) => ({
        code: r?.document_no ?? "",
        due: r ? dueDateCalculation(r) : "",
        disc: r ? discountDateCalculation(r) : "",
        pct: r?.discount_pct ?? "0",
        cr: r?.calc_pmt_disc_on_cr_memos ?? false,
        desc: r?.description ?? "",
      })}
      onCreate={(f) => foundationApi.createPaymentTerms(book, toInput(f))}
      onUpdate={(r, f) => foundationApi.updatePaymentTerms(book, r, toInput(f))}
      onDelete={(r) => foundationApi.deletePaymentTerms(book, r)}
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    />
  );
}
