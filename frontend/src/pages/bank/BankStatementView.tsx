import { useParams } from "react-router-dom";
import { bankApi, type StatementLine } from "../../api/bank";
import { amount, date } from "../../lib/format";
import { useLoad } from "../../lib/useLoad";
import { DocumentPage } from "../../templates/DocumentPage";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FastTab } from "../../templates/parts/FastTab";
import { FieldGrid, SwitchField, TextField } from "../../templates/parts/Field";

export function BankStatementViewPage() {
  const { book = "", no = "" } = useParams();
  const loaded = useLoad(
    () => Promise.all([bankApi.statement(book, Number(no)), bankApi.accounts(book)]),
    [book, no],
  );
  const [st, accounts] = loaded.data ?? [null, []];
  const account = accounts.find((a) => a.id === st?.bank_account);

  const columns: Column<StatementLine>[] = [
    { id: "date", header: "Transaction Date", width: 110, render: (l) => date(l.transaction_date) },
    { id: "doc", header: "Document No.", width: 120, render: (l) => l.reference },
    { id: "desc", header: "Description", width: 280, render: (l) => l.description },
    { id: "amount", header: "Statement Amount", width: 130, align: "end", render: (l) => amount(l.signed_amount) },
    { id: "n", header: "Applied Entries", width: 100, align: "end", render: (l) => String(l.matched_entries.length) },
  ];

  return (
    <DocumentPage
      caption="Bank Account Statement"
      title={st && account ? `${account.code} · ${st.document_no}` : ""}
      // BACKEND-GAP(missing): Print (page 383): no statement print in the backend. Undo is on the list.
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
      header={
        st && (
          <FastTab title="General">
            <FieldGrid
              left={
                <>
                  <TextField label="Bank Account No." value={account ? `${account.code} ${account.name}` : ""} readOnly />
                  <TextField label="Statement No." value={st.document_no} readOnly />
                  <TextField label="Statement Date" value={date(st.statement_date)} readOnly />
                </>
              }
              right={
                <>
                  <TextField label="Balance Last Statement" value={amount(st.opening_balance)} readOnly number />
                  <TextField label="Statement Ending Balance" value={amount(st.ending_balance)} readOnly number />
                  <SwitchField label="Undone" checked={st.undone} />
                </>
              }
            />
          </FastTab>
        )
      }
      linesTitle="Bank Account Statement Lines"
      lines={st && <DataTable label="Statement lines" rows={st.lines} columns={columns} rowKey={(l) => l.line_no} />}
    />
  );
}
