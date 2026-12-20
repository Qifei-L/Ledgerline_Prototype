import { useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { MessageBar, MessageBarBody } from "@fluentui/react-components";
import { noSeriesApi, type NoSeriesSetupRow } from "../../api/noSeries";
import { useLoad } from "../../lib/useLoad";
import { FastTab } from "../../templates/parts/FastTab";
import { FieldGrid, LookupField } from "../../templates/parts/Field";

export type NoSeriesArea = "general_ledger" | "sales" | "purchases" | "inventory" | "fixed_assets";

export function NumberSeriesTab(props: { area: NoSeriesArea }) {
  const { book = "" } = useParams();
  const navigate = useNavigate();
  const [n, setN] = useState(0);
  const setup = useLoad(() => noSeriesApi.setup(book), [book, n]);
  const series = useLoad(() => noSeriesApi.list(book), [book]);
  const [rows, setRows] = useState<NoSeriesSetupRow[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const all = rows ?? setup.data ?? [];
  const mine = all.filter((r) => r.area === props.area);
  if (mine.length === 0) return null;

  const options = (series.data ?? []).map((s) => ({
    id: s.code,
    code: s.code,
    name: s.description,
    extra: [s.next_no ?? ""],
  }));

  const link = async (usage: string, code: string | null) => {
    setRows(all.map((r) => (r.usage === usage ? { ...r, series_code: code } : r)));
    try {
      setRows(await noSeriesApi.saveSetup(book, [{ usage, series_code: code }]));
      setError(null);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
      setRows(null);
      setN((x) => x + 1);
    }
  };

  const field = (r: NoSeriesSetupRow) => (
    <LookupField
      key={r.usage}
      label={r.label}
      options={options}
      value={r.series_code}
      display="code"
      headers={["Code", "Description", "Next No."]}
      listTitle="No. Series"
      onPick={(id) => void link(r.usage, String(id))}
      onClear={() => void link(r.usage, null)}
      onNew={() => navigate(`/b/${encodeURIComponent(book)}/settings/no-series`)}
    />
  );
  const half = Math.ceil(mine.length / 2);
  return (
    <FastTab title="Number Series">
      {error && (
        <MessageBar intent="error">
          <MessageBarBody>{error}</MessageBarBody>
        </MessageBar>
      )}
      <FieldGrid left={<>{mine.slice(0, half).map(field)}</>} right={<>{mine.slice(half).map(field)}</>} />
    </FastTab>
  );
}
