import { useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Link, MessageBar, MessageBarBody } from "@fluentui/react-components";
import { PlayRegular } from "@fluentui/react-icons";
import { glApi, type FxValuationTx } from "../../api/gl";
import { date } from "../../lib/format";
import { txText } from "../../lib/voucher";
import { today } from "../../lib/period";
import { useLoad } from "../../lib/useLoad";
import { ReportPage } from "../../templates/ReportPage";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FastTab } from "../../templates/parts/FastTab";
import { FieldGrid, TextField } from "../../templates/parts/Field";

export function RateAdjustmentPage() {
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const [keyDate, setKeyDate] = useState(today());
  const [tick, setTick] = useState(0);
  const [confirmOpen, setConfirmOpen] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [info, setInfo] = useState<string | null>(null);

  const loaded = useLoad(() => glApi.rateAdjustments(book), [book, tick]);
  const rows = loaded.data ?? [];

  const runAdjustment = async () => {
    setBusy(true);
    setError(null);
    setInfo(null);
    try {
      const res = await glApi.runRateAdjustment(book, keyDate);
      setInfo(`Exchange rate adjustment completed (${res.posted.length} transaction(s) posted).`);
      setConfirmOpen(false);
      setTick((t) => t + 1);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
      setConfirmOpen(false);
    } finally {
      setBusy(false);
    }
  };

  const columns: Column<FxValuationTx>[] = [
    {
      id: "tx",
      header: "Transaction",
      width: 120,
      render: (r) => {
        const id = txText(r.id);
        return <Link onClick={() => navigate(`${bookPath}/gl/vouchers/${encodeURIComponent(id)}`)}>{id}</Link>;
      },
    },
    { id: "date", header: "Posting Date", width: 120, render: (r) => date(r.date.date) },
    { id: "doc", header: "Document No.", width: 150, render: (r) => r.header.document_no },
    { id: "src", header: "Source Code", width: 120, render: (r) => r.header.source_code },
    { id: "desc", header: "Description", width: 260, render: (r) => r.description ?? "" },
    { id: "user", header: "User", width: 120, render: (r) => r.header.user },
  ];

  return (
    <ReportPage
      caption="Exch. Rate Adjustment"
      title="Exch. Rate Adjustment"
      onRecalculate={() => setTick((t) => t + 1)}
      reportTabLast
      groups={[
        {
          label: "Adjustment",
          actions: [
            {
              label: "Run Exchange Rate Adjustment",
              icon: <PlayRegular />,
              disabled: busy || !keyDate,
              onClick: () => setConfirmOpen(true),
            },
          ],
        },
      ]}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
      options={
        <FastTab title="Options" summary={[keyDate]}>
          <FieldGrid
            left={<TextField label="Key Date" required type="date" value={keyDate} onChange={setKeyDate} />}
            right={null}
          />
        </FastTab>
      }
    >
      {error && (
        <MessageBar intent="error">
          <MessageBarBody>{error}</MessageBarBody>
        </MessageBar>
      )}
      {info && (
        <MessageBar intent="success">
          <MessageBarBody>{info}</MessageBarBody>
        </MessageBar>
      )}
      <DataTable
        columns={columns}
        rows={rows}
        rowKey={(r) => txText(r.id)}
        label="Posted FX adjustment transactions"
      />
      <ConfirmDialog
        open={confirmOpen}
        title="Run Exchange Rate Adjustment"
        busy={busy}
        onNo={() => setConfirmOpen(false)}
        onYes={() => void runAdjustment()}
      >
        Post foreign currency revaluation for the month containing {keyDate}?
      </ConfirmDialog>
    </ReportPage>
  );
}
