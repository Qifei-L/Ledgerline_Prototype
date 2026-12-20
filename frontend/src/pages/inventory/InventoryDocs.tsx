import { useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Link, MessageBar, MessageBarBody, makeStyles, tokens } from "@fluentui/react-components";
import { AddRegular, ArchiveRegular, EditRegular, TextBulletListSquareRegular } from "@fluentui/react-icons";
import { inventoryApi, type InvDoc, type InvDocKind } from "../../api/inventory";
import { date } from "../../lib/format";
import { today } from "../../lib/period";
import { useSelectAfterPost } from "../../lib/selectAfterPost";
import { useLoad } from "../../lib/useLoad";
import { usePagedList } from "../../lib/usePagedList";
import { ListPage } from "../../templates/ListPage";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import type { FilterDef } from "../../templates/parts/FilterPane";
import { LookupField, TextField } from "../../templates/parts/Field";
import { SeriesNoField } from "../../templates/parts/SeriesNoField";
import { useWithdrawn } from "../../templates/parts/Withdrawn";
import { useDeletePosted } from "../gl/DeletePostedDialog";
import { INV_DOC_TEXT } from "./InventoryDocument";

const useStyles = makeStyles({
  link: { fontWeight: "inherit" },
  body: { display: "grid", rowGap: tokens.spacingVerticalS, marginTop: tokens.spacingVerticalM },
});

const USAGE: Record<InvDocKind, string> = { receipt: "inventory_receipt", shipment: "inventory_shipment" };

export function InventoryDocsPage(props: { kind: InvDocKind; posted: boolean }) {
  const t = INV_DOC_TEXT[props.kind];
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const withdrawn = useWithdrawn(`inventory.documents.${props.kind}`);
  const del = useDeletePosted(book);
  const list = usePagedList(
    (q) =>
      inventoryApi.documentsPage(book, {
        kind: props.kind,
        status: props.posted ? "posted" : "open",
        ...(props.posted ? withdrawn.query : {}),
        ...q,
      }),
    [book, props.kind, props.posted, withdrawn.show],
  );
  const loaded = useLoad(() => inventoryApi.locations(book), [book]);
  const [selected, setSelected] = useState<string | null>(useSelectAfterPost());
  const [creating, setCreating] = useState(false);
  const [form, setForm] = useState({ no: "", location: null as number | null, posting_date: today() });
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const locations = loaded.data ?? [];
  const locCode = new Map(locations.map((l) => [l.id, l.code]));
  const rows = list.rows;
  const filterDefs: FilterDef[] = [
    { key: "from", label: "Posting Date from", kind: "date" },
    { key: "to", label: "Posting Date to", kind: "date" },
    { key: "document_no", label: "No.", kind: "text" },
    {
      key: "location",
      label: "Location Code",
      kind: "choice",
      choices: locations.map((l) => ({ value: String(l.id), text: `${l.code} · ${l.name}` })),
    },
  ];
  const current = rows.find((d) => d.no === selected) ?? rows[0] ?? null;
  const path = props.posted ? `${t.path}/posted` : t.path;
  const open = (d: InvDoc) => navigate(`${bookPath}/${path}/${encodeURIComponent(d.no)}`);

  const columns: Column<InvDoc>[] = [
    {
      id: "no",
      header: "No.",
      width: 120,
      render: (d) => (
        <Link className={s.link} onClick={() => open(d)}>
          {d.no}
        </Link>
      ),
    },
    { id: "memo", header: "Posting Description", width: 260, render: (d) => d.memo },
    { id: "loc", header: "Location Code", width: 110, render: (d) => locCode.get(d.location) ?? "" },
    { id: "date", header: "Posting Date", width: 110, render: (d) => date(d.posted_on ?? d.posting_date) },
    { id: "reason", header: "Reason Code", width: 100, render: (d) => d.reason ?? "" },
  ];

  const locationOptions = locations.filter((l) => !l.blocked && !l.in_transit).map((l) => ({ id: l.id, code: l.code, name: l.name }));

  return (
    <>
      <ListPage
        caption={props.posted ? t.posted : t.list}
        title={props.posted ? t.posted : t.list}
        list={list}
        filterDefs={filterDefs}
        quick={
          props.posted
            ? [
                { label: "View", icon: <EditRegular />, disabled: !current, onClick: () => current && open(current) },
                del.documentAction(current),
                withdrawn.action,
              ]
            : [
                {
                  label: "New",
                  icon: <AddRegular />,
                  onClick: () => {
                    setForm({ no: "", location: locationOptions[0]?.id ?? null, posting_date: today() });
                    setCreating(true);
                  },
                },
                { label: "Edit", icon: <EditRegular />, disabled: !current, onClick: () => current && open(current) },
              ]
        }
        groups={[
          {
            label: "Related",
            actions: props.posted
              ? [
                  {
                    label: "Find entries",
                    icon: <TextBulletListSquareRegular />,
                    disabled: !current,
                    onClick: () =>
                      current && navigate(`${bookPath}/gl/entries?document_no=${encodeURIComponent(current.no)}`),
                  },
                ]
              : [
                  {
                    label: t.posted,
                    icon: <ArchiveRegular />,
                    onClick: () => navigate(`${bookPath}/${t.path}/posted`),
                  },
                ],
          },
        ]}
        error={list.error ?? loaded.error}
      >
        {error && (
          <MessageBar intent="error">
            <MessageBarBody>{error}</MessageBarBody>
          </MessageBar>
        )}
        <DataTable
          label={t.list}
          rows={rows}
          columns={columns}
          rowKey={(d) => d.no}
          selectedKey={current?.no ?? null}
          onSelect={(d) => setSelected(d.no)}
          paging={list}
        />
      </ListPage>
      {del.dialog}
      <ConfirmDialog
        open={creating}
        title={t.card}
        busy={busy}
        canConfirm={form.location !== null && form.posting_date !== ""}
        onYes={async () => {
          if (form.location === null) return;
          setBusy(true);
          try {
            const made = await inventoryApi.createDocument(book, {
              no: form.no.trim(),
              kind: props.kind,
              posting_date: form.posting_date,
              location: form.location,
              reason: null,
              memo: "",
              status: "open",
              posted_on: null,
              lines: [],
              version: 0,
            });
            navigate(`${bookPath}/${t.path}/${encodeURIComponent(made.no)}`);
          } catch (e) {
            setError(e instanceof Error ? e.message : String(e));
            setCreating(false);
          } finally {
            setBusy(false);
          }
        }}
        onNo={() => setCreating(false)}
      >
        <div className={s.body}>
          <SeriesNoField
            usage={USAGE[props.kind]}
            date={form.posting_date}
            value={form.no}
            onChange={(v) => setForm({ ...form, no: v })}
          />
          <LookupField
            label="Location Code"
            options={locationOptions}
            value={form.location}
            onPick={(v) => setForm({ ...form, location: Number(v) })}
          />
          <TextField
            label="Posting Date"
            type="date"
            value={form.posting_date}
            onChange={(v) => setForm({ ...form, posting_date: v })}
          />
        </div>
      </ConfirmDialog>
    </>
  );
}
