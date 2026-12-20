import { useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { ListRegular } from "@fluentui/react-icons";
import { noSeriesApi, type NoSeries, type NoSeriesInput, type NoSeriesLine } from "../../api/noSeries";
import { date as formatDate } from "../../lib/format";
import { useLoad } from "../../lib/useLoad";
import type { Column } from "../../templates/parts/DataTable";
import { SetupList, bool, num, opt, str, type Form } from "./SetupList";

const yesNo = (v: boolean) => (v ? "Yes" : "No");

const input = (s: NoSeries, patch: Partial<NoSeriesInput>): NoSeriesInput => ({
  code: s.code,
  description: s.description,
  default_nos: s.default_nos,
  manual_nos: s.manual_nos,
  date_order: s.date_order,
  lines: s.lines,
  expected_version: s.version,
  ...patch,
});

export function NoSeriesPage() {
  const { book = "" } = useParams();
  const navigate = useNavigate();
  const [n, setN] = useState(0);
  const loaded = useLoad(() => noSeriesApi.list(book), [book, n]);
  const rows = loaded.data ?? [];
  const linesOf = (r: NoSeries) => navigate(`/b/${encodeURIComponent(book)}/settings/no-series/${encodeURIComponent(r.code)}`);
  const columns: Column<NoSeries>[] = [
    { id: "code", header: "Code", width: 120, sortValue: (r) => r.code, render: (r) => r.code },
    { id: "description", header: "Description", width: 220, sortValue: (r) => r.description, render: (r) => r.description },
    { id: "starting_date", header: "Starting Date", width: 110, render: (r) => (r.starting_date ? formatDate(r.starting_date) : "") },
    { id: "starting_no", header: "Starting No.", width: 130, render: (r) => r.starting_no },
    { id: "ending_no", header: "Ending No.", width: 130, render: (r) => r.ending_no },
    { id: "last_date_used", header: "Last Date Used", width: 120, render: (r) => (r.last_date_used ? formatDate(r.last_date_used) : "") },
    { id: "last_no_used", header: "Last No. Used", width: 130, render: (r) => r.last_no_used },
    { id: "default_nos", header: "Default Nos.", width: 100, render: (r) => yesNo(r.default_nos) },
    { id: "manual_nos", header: "Manual Nos.", width: 100, render: (r) => yesNo(r.manual_nos) },
    { id: "date_order", header: "Date Order", width: 100, render: (r) => yesNo(r.date_order) },
    { id: "used_for", header: "Used For", width: 260, render: (r) => r.used_for.join(", ") },
  ];
  return (
    <SetupList<NoSeries>
      title="No. Series"
      rows={rows}
      rowKey={(r) => r.code}
      columns={columns}
      search={(r) => `${r.code} ${r.description} ${r.starting_no} ${r.last_no_used} ${r.used_for.join(" ")}`}
      fields={[
        { key: "code", label: "Code", required: true },
        { key: "description", label: "Description" },
        { key: "starting_date", label: "Starting Date", kind: "date", newOnly: true },
        { key: "starting_no", label: "Starting No.", required: true, newOnly: true, info: "For example SI-000001. The digits at the end count up." },
        { key: "ending_no", label: "Ending No.", newOnly: true },
        { key: "increment_by", label: "Increment-by No.", kind: "integer", newOnly: true },
        { key: "default_nos", label: "Default Nos.", kind: "bool", info: "Documents get the next number from this series automatically." },
        { key: "manual_nos", label: "Manual Nos.", kind: "bool", info: "You can type your own number instead of the next one in the series." },
        { key: "date_order", label: "Date Order", kind: "bool", info: "Numbers must follow the order of the posting dates." },
      ]}
      toForm={(r) => ({
        code: r?.code ?? "",
        description: r?.description ?? "",
        starting_date: null,
        starting_no: "",
        ending_no: "",
        increment_by: "1",
        default_nos: r?.default_nos ?? true,
        manual_nos: r?.manual_nos ?? false,
        date_order: r?.date_order ?? false,
      })}
      onCreate={(f: Form) =>
        noSeriesApi.create(book, {
          code: str(f, "code").toUpperCase(),
          description: str(f, "description"),
          default_nos: bool(f, "default_nos"),
          manual_nos: bool(f, "manual_nos"),
          date_order: bool(f, "date_order"),
          lines: [
            {
              line_no: 10000,
              starting_date: opt(f, "starting_date"),
              starting_no: str(f, "starting_no").toUpperCase(),
              ending_no: str(f, "ending_no").toUpperCase(),
              warning_no: "",
              increment_by: num(f, "increment_by") ?? 1,
              last_no_used: "",
              last_date_used: null,
              open: true,
            },
          ],
          expected_version: null,
        })
      }
      onUpdate={(r, f) =>
        noSeriesApi.update(
          book,
          r.code,
          input(r, {
            code: str(f, "code").toUpperCase(),
            description: str(f, "description"),
            default_nos: bool(f, "default_nos"),
            manual_nos: bool(f, "manual_nos"),
            date_order: bool(f, "date_order"),
          }),
        )
      }
      onDelete={(r) => noSeriesApi.remove(book, r.code)}
      deleteText={(r) =>
        r.used_for.length > 0
          ? `${r.code} is used for ${r.used_for.join(", ")}. Choose another series in setup before you delete it.`
          : `Delete No. Series ${r.code}?`
      }
      groups={(current) => [
        {
          label: "Series",
          actions: [{ label: "Lines", icon: <ListRegular />, disabled: !current, onClick: () => current && linesOf(current) }],
        },
      ]}
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    />
  );
}

export function NoSeriesLinesPage() {
  const { book = "", code = "" } = useParams();
  const [n, setN] = useState(0);
  const loaded = useLoad(() => noSeriesApi.get(book, code), [book, code, n]);
  const series = loaded.data ?? null;
  const rows = series?.lines ?? [];
  const save = (lines: NoSeriesLine[]) => {
    if (!series) return Promise.resolve();
    return noSeriesApi.update(book, series.code, input(series, { lines }));
  };
  const fromForm = (f: Form, line_no: number): NoSeriesLine => ({
    line_no,
    starting_date: opt(f, "starting_date"),
    starting_no: str(f, "starting_no").toUpperCase(),
    ending_no: str(f, "ending_no").toUpperCase(),
    warning_no: str(f, "warning_no").toUpperCase(),
    increment_by: num(f, "increment_by") ?? 1,
    last_no_used: str(f, "last_no_used").toUpperCase(),
    last_date_used: opt(f, "last_date_used"),
    open: bool(f, "open"),
  });
  const columns: Column<NoSeriesLine>[] = [
    { id: "starting_date", header: "Starting Date", width: 110, render: (r) => (r.starting_date ? formatDate(r.starting_date) : "") },
    { id: "starting_no", header: "Starting No.", width: 130, render: (r) => r.starting_no },
    { id: "ending_no", header: "Ending No.", width: 130, render: (r) => r.ending_no },
    { id: "last_date_used", header: "Last Date Used", width: 120, render: (r) => (r.last_date_used ? formatDate(r.last_date_used) : "") },
    { id: "last_no_used", header: "Last No. Used", width: 130, render: (r) => r.last_no_used },
    { id: "warning_no", header: "Warning No.", width: 130, render: (r) => r.warning_no },
    { id: "increment_by", header: "Increment-by No.", width: 120, align: "end", render: (r) => String(r.increment_by) },
    { id: "open", header: "Open", width: 70, render: (r) => yesNo(r.open) },
  ];
  return (
    <SetupList<NoSeriesLine>
      caption={series ? `No. Series Lines - ${series.code}` : "No. Series Lines"}
      title="No. Series Lines"
      rows={rows}
      rowKey={(r) => r.line_no}
      columns={columns}
      search={(r) => `${r.starting_no} ${r.ending_no} ${r.last_no_used}`}
      fields={[
        { key: "starting_date", label: "Starting Date", kind: "date" },
        { key: "starting_no", label: "Starting No.", required: true },
        { key: "ending_no", label: "Ending No." },
        { key: "warning_no", label: "Warning No." },
        { key: "increment_by", label: "Increment-by No.", kind: "integer", required: true },
        { key: "last_no_used", label: "Last No. Used" },
        { key: "last_date_used", label: "Last Date Used", kind: "date" },
        { key: "open", label: "Open", kind: "bool" },
      ]}
      toForm={(r) => ({
        starting_date: r?.starting_date ?? null,
        starting_no: r?.starting_no ?? "",
        ending_no: r?.ending_no ?? "",
        warning_no: r?.warning_no ?? "",
        increment_by: String(r?.increment_by ?? 1),
        last_no_used: r?.last_no_used ?? "",
        last_date_used: r?.last_date_used ?? null,
        open: r?.open ?? true,
      })}
      onCreate={(f) => save([...rows, fromForm(f, Math.max(0, ...rows.map((l) => l.line_no)) + 10000)])}
      onUpdate={(r, f) => save(rows.map((l) => (l.line_no === r.line_no ? fromForm(f, r.line_no) : l)))}
      onDelete={(r) => save(rows.filter((l) => l.line_no !== r.line_no))}
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    />
  );
}
