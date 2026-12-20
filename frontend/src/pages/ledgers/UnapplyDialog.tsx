import { useEffect, useState } from "react";
import { MessageBar, MessageBarBody, makeStyles, tokens } from "@fluentui/react-components";
import { arApApi, type ApplicationRecord, type CvEntry } from "../../api/arAp";
import { amount, date, documentType } from "../../lib/format";
import { useNotify } from "../../lib/notify";
import { useLoad } from "../../lib/useLoad";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { TextField } from "../../templates/parts/Field";

const useStyles = makeStyles({
  body: {
    display: "grid",
    rowGap: tokens.spacingVerticalS,
    marginTop: tokens.spacingVerticalM,
  },
});

export function UnapplyDialog(props: { book: string; entry: CvEntry | null; onDone: () => void; onClose: () => void }) {
  const s = useStyles();
  const notify = useNotify();
  const [asking, setAsking] = useState(false);
  const [shown, setShown] = useState(props.entry);
  useEffect(() => {
    if (props.entry) setShown(props.entry);
  }, [props.entry]);
  const e = props.entry ?? shown;
  const loaded = useLoad(async () => {
    if (!e)
      return {
        apps: [] as ApplicationRecord[],
        all: [] as ApplicationRecord[],
        entries: new Map<number, CvEntry>(),
      };
    const appsOf = (id: number) => arApApi.applications(props.book, e.party_kind, { kind: e.party_kind, entry_id: id, active: true });
    const apps = (await appsOf(e.system_id)).sort((x, y) => y.system_id - x.system_id);
    const others = [...new Set(apps.flatMap((a) => [a.target_entry_id, a.applying_entry_id]))].filter((id) => id !== e.system_id);
    const touching = new Map<number, ApplicationRecord>(apps.map((a) => [a.system_id, a]));
    for (const list of await Promise.all(others.map(appsOf))) for (const a of list) touching.set(a.system_id, a);
    const all = [...touching.values()];
    const ids = [...new Set(all.flatMap((a) => [a.target_entry_id, a.applying_entry_id]))];
    const page =
      ids.length > 0
        ? await arApApi.entriesPage(props.book, e.party_kind, {
            kind: e.party_kind,
            ids: ids.join(","),
            hide_withdrawn: "false",
            limit: String(ids.length),
          })
        : { rows: [] as CvEntry[] };
    return { apps, all, entries: new Map(page.rows.map((x) => [x.system_id, x])) };
  }, [props.book, e?.system_id]);
  const [picked, setPicked] = useState<number | null>(null);
  const [when, setWhen] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const apps = loaded.data?.apps ?? [];
  const entries = loaded.data?.entries ?? new Map<number, CvEntry>();

  useEffect(() => {
    setPicked(null);
    setError(null);
    setWhen(props.entry?.posting_date ?? "");
  }, [props.entry]);

  const current = apps.find((a) => a.system_id === picked) ?? apps[0] ?? null;
  const all = loaded.data?.all ?? [];
  const laterOf = (a: ApplicationRecord) =>
    all
      .filter(
        (b) =>
          b.system_id > a.system_id &&
          [b.target_entry_id, b.applying_entry_id].some((id) => id === a.target_entry_id || id === a.applying_entry_id),
      )
      .sort((x, y) => x.system_id - y.system_id)[0];
  const docOf = (id: number) => entries.get(id)?.document_no ?? `#${id}`;
  const blocker = current ? laterOf(current) : undefined;
  const blockedWhy = blocker
    ? `Unapply the later application between ${docOf(blocker.applying_entry_id)} and ${docOf(blocker.target_entry_id)} first.`
    : null;
  const yes = async () => {
    if (!current) return;
    setBusy(true);
    setError(null);
    try {
      await arApApi.unapply(props.book, current.party_kind, {
        application_id: current.system_id,
        unapply_date: when,
      });
      props.onDone();
      notify.success("The entries were successfully unapplied.");
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };

  const other = (a: ApplicationRecord) =>
    entries.get(a.applying_entry_id === e?.system_id ? a.target_entry_id : a.applying_entry_id);
  const columns: Column<ApplicationRecord>[] = [
    {
      id: "date",
      header: "Posting Date",
      width: 100,
      render: (a) => date(a.posting_date),
    },
    {
      id: "type",
      header: "Document Type",
      width: 110,
      render: (a) => {
        const o = other(a);
        return o?.doc_type ? documentType(o.doc_type) : "";
      },
    },
    {
      id: "doc",
      header: "Document No.",
      width: 130,
      render: (a) => other(a)?.document_no ?? "",
    },
    {
      id: "cur",
      header: "Currency Code",
      width: 80,
      render: (a) => a.currency,
    },
    {
      id: "amount",
      header: "Amount",
      width: 110,
      align: "end",
      render: (a) => amount(a.applied_foreign),
    },
  ];

  const loading = loaded.loading && !loaded.data;
  const none = !loading && !loaded.error && apps.length === 0;

  return (
    <>
      <ConfirmDialog
        open={asking}
        title="Unapply Entries"
        busy={busy}
        onYes={() => {
          setAsking(false);
          void yes();
        }}
        onNo={() => setAsking(false)}
      >
        {"To unapply these entries, correcting entries will be posted.\nDo you want to unapply the entries?"}
      </ConfirmDialog>
      <ConfirmDialog
        open={props.entry !== null}
        title={e?.party_kind === "vendor" ? "Unapply Vendor Entries" : "Unapply Customer Entries"}
        busy={busy}
        wide
        yesLabel="Unapply"
        noLabel="Cancel"
        canConfirm={current !== null && when !== "" && blocker === undefined}
        onYes={() => setAsking(true)}
        onNo={props.onClose}
      >
        <div className={s.body}>
          {(error || loaded.error) && (
            <MessageBar intent="error">
              <MessageBarBody>{error ?? loaded.error}</MessageBarBody>
            </MessageBar>
          )}
          {blockedWhy && (
            <MessageBar intent="warning">
              <MessageBarBody>{blockedWhy}</MessageBarBody>
            </MessageBar>
          )}
          {none && (
            <MessageBar intent="info">
              <MessageBarBody>{`No applied entries have been found for ${e?.document_no ?? ""}.`}</MessageBarBody>
            </MessageBar>
          )}
          <TextField
            label="Document No."
            value={e ? `${e.doc_type ? documentType(e.doc_type) : ""} ${e.document_no}`.trim() : ""}
            readOnly
          />
          <TextField label="Posting Date" type="date" value={when} onChange={setWhen} />
          <DataTable
            label="Applied Entries"
            rows={apps}
            columns={columns}
            rowKey={(a) => a.system_id}
            selectedKey={current?.system_id ?? null}
            onSelect={(a) => setPicked(a.system_id)}
          />
        </div>
      </ConfirmDialog>
    </>
  );
}
