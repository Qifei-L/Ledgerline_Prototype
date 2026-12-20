import { useRef, useState } from "react";
import { useParams } from "react-router-dom";
import { MessageBar, MessageBarBody } from "@fluentui/react-components";
import {
  AddRegular,
  ArrowDownloadRegular,
  ArrowSyncRegular,
  CheckmarkCircleRegular,
  DeleteRegular,
  DocumentEditRegular,
  EyeRegular,
  PlayRegular,
} from "@fluentui/react-icons";
import { adminApi } from "../../api/admin";
import { book as bookPath, request, requestFile, type ApiFile, type Query } from "../../api/client";
import { templatesApi, type Builtin, type Format, type RunTarget, type Version } from "../../api/templates";
import { saveFile } from "../../lib/download";
import { DATE_TIME_COLUMN, bookDateTime, today } from "../../lib/period";
import { useLoad } from "../../lib/useLoad";
import { ListPage } from "../../templates/ListPage";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { ReadOnlyCheck, StyledText } from "../../templates/parts/Cells";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import type { FilterDef } from "../../templates/parts/FilterPane";
import { PrintPreviewDialog } from "../../templates/parts/PrintPreviewDialog";
import { RecordDialog, str, type Form, type SetupField } from "./SetupList";

const api = templatesApi;
const LIBRARY = "Library Default";
const BUILT_IN_HINT = "Built-in layouts can't be changed. Use New to make your own layout from it.";

const formatText = (f: Format) => (f === "pdf" ? "PDF" : "Excel");
const formatsOf = (b: Builtin): Format[] =>
  [b.supports_pdf && "pdf", b.supports_excel && "excel"].filter(Boolean) as Format[];

const layoutFile = (r: Row) =>
  `${r.builtin.key}-${r.layout}`.replace(/[^\w.-]+/g, "-") + (r.format === "pdf" ? ".typ" : ".json");

const pick = (row: unknown, path: string): string => {
  let v: unknown = row;
  for (const k of path.split(".")) v = v && typeof v === "object" ? (v as Record<string, unknown>)[k] : undefined;
  return v === undefined || v === null ? "" : String(v);
};

interface Row {
  key: string;
  builtin: Builtin;
  format: Format;
  layout: string;
  version: Version | null;
  isDefault: boolean;
  missing: boolean;
}

const rowKey = (template: string, format: Format, version: number | null) =>
  `${template}|${format}|${version ?? "library"}`;

function runTargets(r: Row): RunTarget[] {
  return r.format === "pdf" ? r.builtin.run_pdf : r.builtin.run_excel;
}

function runNote(r: Row): string | undefined {
  return (r.format === "pdf" ? r.builtin.run_note_pdf : r.builtin.run_note_excel) ?? undefined;
}

function runFields(targets: RunTarget[], lookups: Map<string, unknown[]>): SetupField[] {
  const many = targets.length > 1;
  const fields: SetupField[] = many
    ? [
        {
          key: "__report",
          label: "Report",
          kind: "choice",
          required: true,
          choices: targets.map((t, i) => ({ value: String(i), text: t.name })),
        },
      ]
    : [];
  const seen = new Map<string, { field: SetupField; in: Set<number> }>();
  targets.forEach((t, i) =>
    t.options.forEach((o) => {
      const known = seen.get(o.key);
      if (known) {
        known.in.add(i);
        return;
      }
      const inTargets = new Set([i]);
      const lookup = o.lookup;
      const field: SetupField = {
        key: o.key,
        label: o.label,
        kind: o.kind,
        required: o.required,
        choices: o.choices.map((c) => ({ value: c.key, text: c.value })),
        options: lookup
          ? (lookups.get(o.key) ?? []).map((row) => ({
              id: pick(row, lookup.value),
              code: pick(row, lookup.columns[0] ?? lookup.value),
              name: lookup.columns
                .slice(1)
                .map((c) => pick(row, c))
                .filter((x) => x !== "")
                .join(" · "),
            }))
          : undefined,
        when: many ? (f) => inTargets.has(Number(f.__report ?? "0")) : undefined,
      };
      seen.set(o.key, { field, in: inTargets });
      fields.push(field);
    }),
  );
  return fields;
}

function runInitial(targets: RunTarget[]): Form {
  const form: Form = { __report: "0" };
  for (const t of targets)
    for (const o of t.options) if (o.kind === "date" && o.required && !(o.key in form)) form[o.key] = today();
  return form;
}

function runRequest(book: string, r: Row, form: Form): { path: string; query: Query; target: RunTarget } {
  const targets = runTargets(r);
  const target = targets[Number(form.__report ?? "0")] ?? targets[0];
  let path = (r.format === "pdf" ? target.pdf : target.excel) ?? "";
  const query: Query = {};
  for (const p of target.fixed) query[p.key] = p.value;
  for (const o of target.options) {
    const v = form[o.key];
    const text = typeof v === "boolean" ? (v ? "true" : "") : v === null || v === undefined ? "" : String(v).trim();
    if (path.includes(`{${o.key}}`)) path = path.replace(`{${o.key}}`, encodeURIComponent(text));
    else if (text !== "") query[o.key] = text;
  }
  query.version_id = r.version?.id ?? 0;
  return { path: `${bookPath(book)}/${path}`, query, target };
}

export function TemplatesPage() {
  const { book = "" } = useParams();
  const [n, setN] = useState(0);
  const loaded = useLoad(() => Promise.all([api.overview(book), adminApi.members(book)]), [book, n]);
  const [overview, members] = loaded.data ?? [null, []];
  const [query, setQuery] = useState("");
  const [view, setView] = useState("all");
  const [filters, setFilters] = useState<Record<string, string>>({});
  const [selected, setSelected] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [info, setInfo] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [creating, setCreating] = useState<Row | null>(null);
  const [editing, setEditing] = useState<Row | null>(null);
  const [deleting, setDeleting] = useState(false);
  const [running, setRunning] = useState<Row | null>(null);
  const [preview, setPreview] = useState<{ title: string; load: () => Promise<ApiFile> } | null>(null);
  const picker = useRef<HTMLInputElement>(null);
  const userName = new Map(members.map((m) => [m.user_id, m.name]));
  const builtins = overview?.builtin ?? [];

  const runLookups = running ? runTargets(running).flatMap((t) => t.options).filter((o) => o.lookup) : [];
  const lookups = useLoad(
    () =>
      Promise.all(
        runLookups.map(async (o) => {
          const l = o.lookup!;
          const q: Query = { limit: 500 };
          for (const p of l.query) q[p.key] = p.value;
          return [o.key, await request<unknown[]>(`${bookPath(book)}/${l.path}`, { query: q })] as const;
        }),
      ).then((pairs) => new Map<string, unknown[]>(pairs)),
    [book, running?.key],
  );

  const rows: Row[] = [];
  for (const b of builtins) {
    for (const f of formatsOf(b)) {
      const chosen = overview?.choices.find((c) => c.template === b.key && c.format === f);
      rows.push({
        key: rowKey(b.key, f, null),
        builtin: b,
        format: f,
        layout: LIBRARY,
        version: null,
        isDefault: !chosen,
        missing: !(f === "pdf" ? b.library_pdf : b.library_excel),
      });
      for (const v of (overview?.versions ?? []).filter((v) => v.template === b.key && v.format === f))
        rows.push({
          key: rowKey(b.key, f, v.id),
          builtin: b,
          format: f,
          layout: v.name,
          version: v,
          isDefault: chosen?.version === v.id,
          missing: false,
        });
    }
  }
  const q = query.trim().toLowerCase();
  const shown = rows.filter(
    (r) =>
      (view !== "user" || r.version) &&
      (view !== "builtin" || !r.version) &&
      (!filters.area || r.builtin.area === filters.area) &&
      (!filters.format || r.format === filters.format) &&
      (q === "" ||
        `${r.builtin.key} ${r.builtin.name} ${r.layout} ${r.version?.description ?? ""}`.toLowerCase().includes(q)),
  );
  const current = shown.find((r) => r.key === selected) ?? shown[0] ?? null;

  const act = async (f: () => Promise<unknown>, done?: string) => {
    setBusy(true);
    try {
      await f();
      setError(null);
      setInfo(done ?? null);
      setN((x) => x + 1);
    } catch (e) {
      setInfo(null);
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  const exportLayout = (r: Row) =>
    act(async () => {
      const content = r.version ? r.version.content : (await api.builtin(book, r.builtin.key, r.format)).content;
      saveFile({ blob: new Blob([content], { type: "text/plain" }), name: layoutFile(r) });
    });

  const filterDefs: FilterDef[] = [
    {
      key: "area",
      label: "Area",
      kind: "choice",
      choices: [...new Set(builtins.map((b) => b.area))].map((a) => ({ value: a, text: a })),
    },
    {
      key: "format",
      label: "Type",
      kind: "choice",
      choices: [
        { value: "pdf", text: "PDF" },
        { value: "excel", text: "Excel" },
      ],
    },
  ];

  const columns: Column<Row>[] = [
    { id: "report", header: "Report Name", width: 250, render: (r) => r.builtin.name },
    { id: "code", header: "Report Code", width: 230, defaultHidden: true, render: (r) => r.builtin.key },
    { id: "layout", header: "Layout Name", width: 160, render: (r) => r.layout },
    { id: "description", header: "Description", width: 170, render: (r) => r.version?.description ?? "" },
    {
      id: "default",
      header: "Default",
      width: 64,
      render: (r) => <ReadOnlyCheck checked={r.isDefault} label="Default" />,
    },
    { id: "format", header: "Type", width: 56, render: (r) => formatText(r.format) },
    {
      id: "user",
      header: "User Defined",
      width: 84,
      render: (r) => <ReadOnlyCheck checked={r.version !== null} label="User Defined" />,
    },
    {
      id: "status",
      header: "Layout Status",
      width: 96,
      render: (r) =>
        r.missing ? <StyledText look="unfavorable">Missing</StyledText> : "Approved",
    },
    { id: "area", header: "Area", width: 170, render: (r) => r.builtin.area },
    {
      id: "at",
      header: "Last Modified Date",
      ...DATE_TIME_COLUMN,
      render: (r) => (r.version ? bookDateTime(r.version.changed_at, book) : ""),
    },
    {
      id: "by",
      header: "Last Modified By",
      width: 120,
      defaultHidden: true,
      render: (r) => (r.version ? (userName.get(r.version.changed_by) ?? "") : ""),
    },
  ];

  const newFields: SetupField[] = [
    {
      key: "report",
      label: "Report",
      kind: "choice",
      required: true,
      choices: builtins.map((b) => ({ value: b.key, text: b.name })),
      derive: (v) => {
        const b = builtins.find((x) => x.key === v);
        return { format: b ? formatsOf(b)[0] : "pdf", copy_from: "0" };
      },
    },
    { key: "name", label: "Layout Name", required: true },
    { key: "description", label: "Description" },
    {
      key: "format",
      label: "Type",
      kind: "choice",
      required: true,
      choices: (f) => {
        const b = builtins.find((x) => x.key === f.report);
        return (b ? formatsOf(b) : []).map((x) => ({ value: x, text: formatText(x) }));
      },
      derive: () => ({ copy_from: "0" }),
    },
    {
      key: "copy_from",
      label: "Copy From",
      kind: "choice",
      required: true,
      choices: (f) => [
        { value: "0", text: LIBRARY },
        ...(overview?.versions ?? [])
          .filter((v) => v.template === f.report && v.format === f.format)
          .map((v) => ({ value: String(v.id), text: v.name })),
      ],
    },
  ];

  const runFieldsNow = running ? runFields(runTargets(running), lookups.data ?? new Map()) : [];

  return (
    <>
      <ListPage
        caption="Report Layouts"
        title="Report Layouts"
        search={{ value: query, onChange: setQuery }}
        views={[
          { id: "all", label: "All" },
          { id: "user", label: "User-Defined" },
          { id: "builtin", label: "Built-in" },
        ]}
        activeView={view}
        onSelectView={setView}
        filterDefs={filterDefs}
        filters={filters}
        onFiltersChange={setFilters}
        quick={[
          {
            label: "New",
            icon: <AddRegular />,
            disabled: builtins.length === 0 || busy,
            onClick: () => setCreating(current ?? rows[0] ?? null),
          },
          {
            label: "Edit info",
            icon: <DocumentEditRegular />,
            disabled: !current?.version,
            hint: current && !current.version ? BUILT_IN_HINT : undefined,
            onClick: () => current?.version && setEditing(current),
          },
          {
            label: "Run report",
            icon: <PlayRegular />,
            disabled: !current || runTargets(current).length === 0 || busy,
            hint: current ? runNote(current) : undefined,
            onClick: () => current && setRunning(current),
          },
          {
            label: "Export layout",
            icon: <ArrowDownloadRegular />,
            disabled: !current || current.missing || busy,
            onClick: () => current && void exportLayout(current),
          },
          {
            label: "Replace layout",
            icon: <ArrowSyncRegular />,
            disabled: !current?.version || busy,
            hint: current && !current.version ? BUILT_IN_HINT : undefined,
            onClick: () => picker.current?.click(),
          },
          {
            label: "Delete",
            icon: <DeleteRegular />,
            disabled: !current?.version || busy,
            hint: current && !current.version ? BUILT_IN_HINT : undefined,
            onClick: () => setDeleting(true),
          },
        ]}
        groups={[
          {
            label: "Layout",
            actions: [
              {
                label: "Set as default",
                icon: <CheckmarkCircleRegular />,
                disabled: !current || current.isDefault || busy,
                onClick: () =>
                  current &&
                  act(() =>
                    api.choose(book, {
                      template: current.builtin.key,
                      format: current.format,
                      version_id: current.version?.id ?? null,
                    }),
                  ),
              },
              {
                label: "Preview with sample data",
                icon: <EyeRegular />,
                disabled: !current || current.format !== "pdf",
                onClick: () =>
                  current &&
                  setPreview({
                    title: `Preview Layout - ${current.builtin.name} (${current.layout})`,
                    load: () =>
                      api.previewPdf(book, {
                        template_id: current.builtin.key,
                        format: "pdf",
                        version_id: current.version?.id ?? 0,
                      }),
                  }),
              },
            ],
          },
        ]}
        loading={loaded.loading && !loaded.data}
        error={loaded.error}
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
        {overview?.library_error && (
          <MessageBar intent="warning">
            <MessageBarBody>{`The template library can't be read: ${overview.library_error}`}</MessageBarBody>
          </MessageBar>
        )}
        <DataTable
          label="Report Layouts"
          rows={shown}
          columns={columns}
          rowKey={(r) => r.key}
          selectedKey={current?.key ?? null}
          onSelect={(r) => setSelected(r.key)}
          onOpen={(r) => {
            setSelected(r.key);
            if (r.version) setEditing(r);
          }}
        />
        {/* BACKEND-GAP(missing): Obsolete, Created Date / Created By and Validate layout; the VAT Statement has no print route, so its layout can't be run. */}
      </ListPage>
      <input
        ref={picker}
        type="file"
        accept={current?.format === "excel" ? ".json,application/json" : ".typ,text/plain"}
        hidden
        onChange={(e) => {
          const file = e.target.files?.[0];
          e.target.value = "";
          const v = current?.version;
          if (!file || !v) return;
          void act(async () => {
            await api.update(book, v.id, { content: await file.text() });
          }, `Layout ${v.name} was replaced with ${file.name}.`);
        }}
      />
      <RecordDialog
        open={creating !== null}
        title="Add New Layout for a Report"
        editing={false}
        singleColumn
        initial={{
          report: creating?.builtin.key ?? "",
          format: creating?.format ?? "pdf",
          name: "",
          description: "",
          copy_from: String(creating?.version?.id ?? 0),
        }}
        fields={newFields}
        onClose={() => setCreating(null)}
        onSave={async (f) => {
          const template = str(f, "report");
          const format = (str(f, "format") || "pdf") as Format;
          const name = str(f, "name");
          const description = str(f, "description");
          const from = Number(str(f, "copy_from") || "0");
          const created =
            from > 0
              ? await api.saveAs(book, from, { name, description })
              : await api.create(book, {
                  template,
                  format,
                  name,
                  description,
                  content: (await api.builtin(book, template, format)).content,
                });
          setCreating(null);
          setError(null);
          setInfo(null);
          if (view === "builtin") setView("all");
          setSelected(rowKey(created.template, created.format, created.id));
          setN((x) => x + 1);
        }}
      />
      <RecordDialog
        open={editing !== null}
        title={`Edit Layout Info - ${editing?.builtin.name ?? ""}`}
        editing
        singleColumn
        initial={{ name: editing?.version?.name ?? "", description: editing?.version?.description ?? "" }}
        fields={[
          { key: "name", label: "Layout Name", required: true },
          { key: "description", label: "Description" },
        ]}
        onClose={() => setEditing(null)}
        onSave={async (f) => {
          const v = editing?.version;
          if (!v) return;
          await api.update(book, v.id, { name: str(f, "name"), description: str(f, "description") });
          setEditing(null);
          setError(null);
          setN((x) => x + 1);
        }}
      />
      <RecordDialog
        open={running !== null}
        title={`Run Report - ${running?.builtin.name ?? ""} (${running?.layout ?? ""})`}
        editing={false}
        singleColumn
        yesLabel={running?.format === "excel" ? "Download" : "Preview"}
        initial={running ? runInitial(runTargets(running)) : {}}
        fields={runFieldsNow}
        onClose={() => setRunning(null)}
        onSave={async (f) => {
          const r = running;
          if (!r) return;
          if (lookups.error) throw new Error(lookups.error);
          const { path, query: q, target } = runRequest(book, r, f);
          const file = await requestFile(path, q);
          setRunning(null);
          setError(null);
          if (r.format === "excel") {
            saveFile(file);
            setInfo(`${target.name} was downloaded with the layout ${r.layout}.`);
          } else {
            setInfo(null);
            setPreview({ title: `${target.name} - ${r.layout}`, load: () => Promise.resolve(file) });
          }
        }}
      />
      <ConfirmDialog
        open={deleting}
        title="Delete Layout"
        busy={busy}
        onYes={() =>
          current?.version &&
          act(async () => {
            await api.remove(book, current.version!.id);
            setDeleting(false);
          })
        }
        onNo={() => setDeleting(false)}
      >
        {`Do you want to delete the layout ${current?.layout ?? ""}?`}
      </ConfirmDialog>
      <PrintPreviewDialog
        open={preview !== null}
        title={preview?.title ?? "Preview"}
        loadPdf={() => preview!.load()}
        onClose={() => setPreview(null)}
      />
    </>
  );
}
