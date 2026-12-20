import { useMemo, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Button, MessageBar, MessageBarBody, Text, makeStyles, tokens } from "@fluentui/react-components";
import { ArrowDownloadRegular, ChevronLeftRegular, ChevronRightRegular } from "@fluentui/react-icons";
import { adminApi, type AuditEvent, type AuditQuery } from "../../api/admin";
import type { FilterDef as FilterDefType } from "../../templates/parts/FilterPane";
import { saveFile } from "../../lib/download";
import { date, label } from "../../lib/format";
import { DATE_TIME_COLUMN, bookDateTime } from "../../lib/period";
import { useLoad } from "../../lib/useLoad";
import { ListPage } from "../../templates/ListPage";
import { CellLink } from "../../templates/parts/Cells";
import { DataTable, type Column } from "../../templates/parts/DataTable";

const PAGE_SIZE = 100;

const DELETE_POSTED = "data.delete_posted";
const DELETE_POSTED_TEXT = "Delete (reversal on original date)";

interface PostedRef {
  doc: string;
  tx: string;
}

function deleteTarget(e: AuditEvent): PostedRef | null {
  const parts = (e.target_name ?? "").split(" › ");
  return parts.length === 3 ? { doc: parts[1], tx: parts[2] } : null;
}

function deleteNewValue(e: AuditEvent): { original: PostedRef; reversal: PostedRef; date: string } | null {
  const m = /^(.+) ((?:TX|P)-\d+) → (.+) ((?:TX|P)-\d+) on (\S+)$/.exec(e.new_value ?? "");
  return m ? { original: { doc: m[1], tx: m[2] }, reversal: { doc: m[3], tx: m[4] }, date: m[5] } : null;
}

const useStyles = makeStyles({
  pager: {
    display: "flex",
    alignItems: "center",
    justifyContent: "flex-end",
    columnGap: tokens.spacingHorizontalS,
    paddingTop: tokens.spacingVerticalM,
  },
});

export function AuditLogPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const [filters, setFilters] = useState<Record<string, string>>({});
  const [cursors, setCursors] = useState<(string | undefined)[]>([undefined]);
  const page = cursors.length - 1;
  const [exporting, setExporting] = useState(false);
  const [exportError, setExportError] = useState<string | null>(null);

  const query: AuditQuery = useMemo(
    () => ({
      book: book || filters.book?.trim() || undefined,
      from: filters.from ? `${filters.from}T00:00:00Z` : undefined,
      to: filters.to ? `${filters.to}T23:59:59Z` : undefined,
      event: filters.event || undefined,
      actor: filters.actor || undefined,
      target: filters.target?.trim() || undefined,
      cursor: cursors[page],
      limit: PAGE_SIZE,
    }),
    [book, filters, cursors, page],
  );

  const loaded = useLoad(
    () => adminApi.auditPage(query),
    [query.book, query.from, query.to, query.event, query.actor, query.target, query.cursor],
  );
  const choices = useLoad(
    () =>
      Promise.all([
        adminApi.auditEventTypes(book || undefined).catch(() => [] as string[]),
        book
          ? adminApi
              .people(book)
              .then((p) => [
                ...p.organization_admins.map((u) => ({ id: u.id, name: u.name })),
                ...p.members.map((m) => ({ id: m.user_id, name: m.name })),
              ])
              .catch(() => [] as { id: string; name: string }[])
          : adminApi
              .orgMembers()
              .then((ms) => ms.map((m) => ({ id: m.user.id, name: m.user.name })))
              .catch(() => [] as { id: string; name: string }[]),
      ]),
    [book],
  );
  const [eventTypes = [], people = []] = choices.data ?? [];
  const actorChoices = [...new Map(people.map((p) => [p.id, p])).values()].sort((a, b) => a.name.localeCompare(b.name));

  const filterDefs: FilterDefType[] = [
    { key: "from", label: "From Date", kind: "date" },
    { key: "to", label: "To Date", kind: "date" },
    {
      key: "event",
      label: "Event",
      kind: "choice",
      choices: [{ value: "", text: "" }, ...eventTypes.map((e) => ({ value: e, text: e === DELETE_POSTED ? DELETE_POSTED_TEXT : label(e.replace(/\./g, "_")) }))],
    },
    {
      key: "actor",
      label: "User",
      kind: "choice",
      choices: [{ value: "", text: "" }, ...actorChoices.map((p) => ({ value: p.id, text: p.name }))],
    },
    { key: "target", label: "Target", kind: "text" },
    ...(!book ? [{ key: "book", label: "Book Code", kind: "text" as const }] : []),
  ];

  const refLinks = (e: AuditEvent, ref: PostedRef) => {
    const code = book || e.book_code;
    if (!code) return `${ref.doc} ${ref.tx}`;
    const bookPath = `/b/${encodeURIComponent(code)}`;
    return (
      <>
        <CellLink onClick={() => navigate(`${bookPath}/gl/entries?document_no=${encodeURIComponent(ref.doc)}&hide_withdrawn=false`)}>{ref.doc}</CellLink>{" "}
        <CellLink onClick={() => navigate(`${bookPath}/gl/vouchers/${encodeURIComponent(ref.tx)}`)}>{ref.tx}</CellLink>
      </>
    );
  };
  const targetCell = (e: AuditEvent) => {
    const ref = e.event === DELETE_POSTED ? deleteTarget(e) : null;
    return ref ? (
      <>
        {`${DELETE_POSTED_TEXT} › `}
        {refLinks(e, ref)}
      </>
    ) : (
      (e.target_name ?? "")
    );
  };
  const newValueCell = (e: AuditEvent) => {
    const v = e.event === DELETE_POSTED ? deleteNewValue(e) : null;
    return v ? (
      <>
        {refLinks(e, v.original)}
        {" → "}
        {refLinks(e, v.reversal)}
        {` on ${date(v.date)}`}
      </>
    ) : (
      (e.new_value ?? "")
    );
  };
  const eventText = (event: string) => (event === DELETE_POSTED ? DELETE_POSTED_TEXT : label(event));

  const columns: Column<AuditEvent>[] = [
    { id: "when", header: "Date and Time", ...DATE_TIME_COLUMN, sortValue: (e) => e.occurred_at ?? "", render: (e) => bookDateTime(e.occurred_at, book || e.book_code) },
    ...(!book ? [{ id: "book", header: "Book", width: 100, sortValue: (e: AuditEvent) => e.book_code ?? "", render: (e: AuditEvent) => e.book_code ?? "" }] : []),
    { id: "event", header: "Event", width: 180, sortValue: (e) => e.event, render: (e) => eventText(e.event) },
    { id: "actor", header: "User", width: 160, sortValue: (e) => e.actor_name ?? "", render: (e) => e.actor_name ?? "" },
    { id: "via", header: "Via", width: 120, render: (e) => label(e.via?.replace("+", "_")) },
    { id: "target", header: "Target", width: 220, sortValue: (e) => e.target_name ?? "", render: targetCell },
    { id: "email", header: "Email", width: 220, render: (e) => e.email ?? "" },
    { id: "old", header: "Old Value", width: 150, render: (e) => e.old_value ?? "" },
    { id: "new", header: "New Value", width: 150, render: newValueCell },
    { id: "role", header: "Role", width: 110, render: (e) => label(e.role) },
    { id: "outcome", header: "Outcome", width: 100, render: (e) => label(e.outcome?.replace(" ", "_")) },
    { id: "confirmed", header: "Confirmed By", width: 220, render: confirmedBy },
    { id: "ip", header: "Source IP", width: 140, render: (e) => e.source_ip ?? "" },
  ];

  const rows = loaded.data?.items ?? [];
  const total = loaded.data?.total ?? 0;
  const pages = Math.max(1, Math.ceil(total / PAGE_SIZE));
  const nextCursor = loaded.data?.next_cursor ?? null;

  const handleExportCsv = async () => {
    setExporting(true);
    setExportError(null);
    try {
      const f = await adminApi.auditCsv({
        book: query.book,
        from: query.from,
        to: query.to,
        event: query.event,
        actor: query.actor,
        target: query.target,
      });
      saveFile(f);
    } catch (e) {
      setExportError(e instanceof Error ? e.message : String(e));
    } finally {
      setExporting(false);
    }
  };

  return (
    <ListPage
      caption={book ? `Audit Log - ${book}` : "Audit Log"}
      title="Audit Log"
      filterDefs={filterDefs}
      filters={filters}
      onFiltersChange={(next) => {
        setFilters(next);
        setCursors([undefined]);
      }}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
      groups={[
        {
          label: "Report",
          actions: [
            {
              label: exporting ? "Exporting…" : "Export to CSV",
              icon: <ArrowDownloadRegular />,
              disabled: exporting,
              onClick: () => void handleExportCsv(),
            },
          ],
        },
      ]}
    >
      {exportError && (
        <MessageBar intent="error">
          <MessageBarBody>{exportError}</MessageBarBody>
        </MessageBar>
      )}
      <DataTable
        rows={rows}
        columns={columns}
        rowKey={(e) => e.id}
        selectedKey={rows[0]?.id ?? null}
        label="Audit Log"
      />
      <div className={s.pager}>
        <Button
          size="small"
          appearance="subtle"
          icon={<ChevronLeftRegular />}
          disabled={page === 0 || loaded.loading}
          onClick={() => setCursors((c) => (c.length > 1 ? c.slice(0, -1) : c))}
        >
          Previous
        </Button>
        <Text size={200}>
          Page {page + 1} of {pages} ({total} entries)
        </Text>
        <Button
          size="small"
          appearance="subtle"
          icon={<ChevronRightRegular />}
          iconPosition="after"
          disabled={!nextCursor || loaded.loading}
          onClick={() => nextCursor && setCursors((c) => [...c, nextCursor])}
        >
          Next
        </Button>
      </div>
    </ListPage>
  );
}

function confirmedBy(e: AuditEvent): string {
  if (e.confirmed_by === "write_mode") {
    return e.write_mode_since ? `AI write mode (on since ${bookDateTime(e.write_mode_since, e.book_code)})` : "AI write mode";
  }
  if (e.confirmed_by === "user") return e.via?.startsWith("ai+") ? "User (confirmed AI action)" : "User";
  return "";
}
