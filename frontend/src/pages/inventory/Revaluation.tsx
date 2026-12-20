import { isDecimal, normalizeNumberText } from "../../lib/decimal";
import { SAVE_DELAY_MS } from "../../lib/autosave";
import { useEffect, useRef, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { MessageBar, MessageBarBody } from "@fluentui/react-components";
import { CheckmarkCircleRegular, DeleteRegular, TextBulletListSquareRegular } from "@fluentui/react-icons";
import { inventoryApi, type RevalDraft, type RevalLine } from "../../api/inventory";
import { amount, date } from "../../lib/format";
import { selectAfterPost } from "../../lib/selectAfterPost";
import { useLoad } from "../../lib/useLoad";
import { txText } from "../../lib/voucher";
import { useDeletePosted } from "../gl/DeletePostedDialog";
import { DocumentPage } from "../../templates/DocumentPage";
import { CellText } from "../../templates/parts/Cells";
import { ConfirmDialog, PostedDialog, postQuestion } from "../../templates/parts/ConfirmDialog";
import { useRunAction } from "../../templates/parts/ErrorDialog";
import { LinesGrid, type LineColumn } from "../../templates/parts/LinesGrid";
import { FastTab } from "../../templates/parts/FastTab";
import { FieldGrid, TextField } from "../../templates/parts/Field";
import type { SaveState } from "../../templates/parts/PageHeader";
import { SCOPE_TEXT } from "./Revaluations";

interface Edit {
  field: "new_unit_cost" | "new_value";
  text: string;
}

type Row = RevalLine & { edit?: Edit };

export function RevaluationPage() {
  const navigate = useNavigate();
  const { book = "", no = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const [reload, setReload] = useState(0);
  const loaded = useLoad(
    () => Promise.all([inventoryApi.revaluation(book, no), inventoryApi.items(book), inventoryApi.locations(book)]),
    [book, no, reload],
  );
  const [draft, setDraft] = useState<RevalDraft | null>(null);
  const [edits, setEdits] = useState<Map<number, Edit>>(new Map());
  const [selected, setSelected] = useState<number | null>(null);
  const [save, setSave] = useState<SaveState>("saved");
  const [error, setError] = useState<string | null>(null);
  const [dialog, setDialog] = useState<"post" | "delete" | null>(null);
  const [posted, setPosted] = useState<string | null>(null);
  const del = useDeletePosted(book, () => navigate(`${bookPath}/inventory/revaluations/posted`, { replace: true }));
  const runner = useRunAction();
  const busy = runner.busy;
  const latest = useRef<Map<number, Edit>>(new Map());
  const current = useRef<RevalDraft | null>(null);
  const timer = useRef<number | undefined>(undefined);
  const queue = useRef<Promise<void>>(Promise.resolve());
  const dirty = useRef(false);
  const rowCache = useRef<Map<number, { line: RevalLine; edit: Edit | undefined; row: Row }>>(new Map());

  const show = (fresh: RevalDraft) => {
    const prev = new Map((current.current?.lines ?? []).map((l) => [l.line_no, l]));
    const d: RevalDraft = {
      ...fresh,
      lines: fresh.lines.map((l) => {
        const old = prev.get(l.line_no);
        return old && JSON.stringify(old) === JSON.stringify(l) ? old : l;
      }),
    };
    current.current = d;
    setDraft(d);
  };
  useEffect(() => {
    if (loaded.data) show(loaded.data[0]);
  }, [loaded.data]);
  const saveNow = () => {
    window.clearTimeout(timer.current);
    queue.current = queue.current.then(async () => {
      dirty.current = false;
      const es = latest.current;
      const d = current.current;
      if (!d || es.size === 0) return;
      const good = [...es.entries()].filter(([, e]) => isDecimal(normalizeNumberText(e.text)));
      const badText =
        good.length < es.size ? "Unit Cost (Revalued) and Inventory Value (Revalued) must be numbers." : null;
      if (good.length === 0) {
        setSave("error");
        setError(badText);
        return;
      }
      setSave("saving");
      try {
        const saved = await inventoryApi.saveRevaluationLines(book, d.no, {
          version: d.version,
          entries: good.map(([line_no, e]) => ({
            line_no,
            new_unit_cost: e.field === "new_unit_cost" ? normalizeNumberText(e.text) : null,
            new_value: e.field === "new_value" ? normalizeNumberText(e.text) : null,
          })),
        });
        show(saved);
        const rest = new Map(latest.current);
        for (const [line_no, e] of good) if (rest.get(line_no) === e) rest.delete(line_no);
        latest.current = rest;
        setEdits(rest);
        setSave(dirty.current ? "saving" : badText ? "error" : "saved");
        setError(badText);
      } catch (e) {
        setSave("error");
        setError(e instanceof Error ? e.message : String(e));
      }
    });
    return queue.current;
  };
  const flushOnLeave = useRef(saveNow);
  flushOnLeave.current = saveNow;
  useEffect(
    () => () => {
      if (dirty.current) void flushOnLeave.current();
      window.clearTimeout(timer.current);
    },
    [],
  );
  const edit = (lineNo: number, e: Edit) => {
    dirty.current = true;
    const next = new Map(latest.current);
    next.set(lineNo, e);
    latest.current = next;
    setEdits(next);
    setSave("saving");
    window.clearTimeout(timer.current);
    timer.current = window.setTimeout(() => void saveNow(), SAVE_DELAY_MS);
  };

  const [, items = [], locations = []] = loaded.data ?? [];
  if (!draft) {
    return <DocumentPage caption="Revaluation Journal" title="" loading={!loaded.error} error={loaded.error} header={null} lines={null} />;
  }
  const open = draft.status === "open";
  const itemById = new Map(items.map((i) => [i.id, i]));
  const locLabel = new Map(locations.map((l) => [l.id, l.code]));
  const rows: Row[] = draft.lines.map((l) => {
    const e = edits.get(l.line_no);
    const c = rowCache.current.get(l.line_no);
    if (c && c.line === l && c.edit === e) return c.row;
    const row: Row = e ? { ...l, edit: e } : l;
    rowCache.current.set(l.line_no, { line: l, edit: e, row });
    return row;
  });
  const cell = (l: Row, field: Edit["field"], caption: string) => {
    const e = l.edit;
    const text = e?.field === field ? e.text : l[field];
    return open ? (
      <CellText
        label={caption}
        value={text}
        amount
        invalid={!isDecimal(normalizeNumberText(text))}

        onChange={(v) => edit(l.line_no, { field, text: v })}
        onFocus={() => setSelected(l.line_no)}
      />
    ) : (
      amount(text)
    );
  };

  const columns: LineColumn<Row>[] = [
    { id: "date", header: "Posting Date", width: 100, render: () => date(draft.posting_date) },
    { id: "doc", header: "Document No.", width: 110, render: () => draft.no },
    { id: "item", header: "Item No.", width: 100, render: (l) => itemById.get(l.item)?.code ?? "" },
    { id: "desc", header: "Description", width: 180, render: (l) => itemById.get(l.item)?.name ?? "" },
    { id: "loc", header: "Location Code", width: 90, render: (l) => locLabel.get(l.location) ?? "" },
    { id: "qty", header: "Quantity", width: 80, align: "end", render: (l) => l.remaining_qty },
    { id: "amount", header: "Amount", width: 100, align: "end", render: (l) => amount(l.reval_delta) },
    { id: "oldcost", header: "Unit Cost (Calculated)", width: 110, align: "end", render: (l) => amount(l.old_unit_cost) },
    { id: "oldval", header: "Inventory Value (Calculated)", width: 130, align: "end", render: (l) => amount(l.old_value) },
    { id: "newcost", header: "Unit Cost (Revalued)", width: 130, align: "end", render: (l) => cell(l, "new_unit_cost", "Unit Cost (Revalued)") },
    { id: "newval", header: "Inventory Value (Revalued)", width: 140, align: "end", render: (l) => cell(l, "new_value", "Inventory Value (Revalued)") },
    {
      id: "applies",
      header: "Applies-to Entry",
      width: 90,
      align: "end",
      render: (l) => (l.inbound_entry === null ? "" : String(l.inbound_entry)),
    },
  ];

  const post = () =>
    runner.run(async () => {
      setDialog(null);
      try {
        await saveNow();
        const d = current.current!;
        await inventoryApi.postRevaluation(book, d.no, {
          version: d.version,
          reason: null,
          dimensions: [],
          description: d.memo,
        });
        setPosted(d.no);
      } catch (e) {
        setReload((n) => n + 1);
        throw e;
      }
    }, "The revaluation journal can't be posted");
  const remove = () =>
    runner.run(async () => {
      setDialog(null);
      window.clearTimeout(timer.current);
      await inventoryApi.deleteRevaluation(book, draft.no);
      navigate(`${bookPath}/inventory/revaluations`, { replace: true });
    }, "The revaluation journal can't be deleted");

  return (
    <>
      <DocumentPage
        caption={open ? "Revaluation Journal" : "Posted Revaluation"}
        title={draft.no}
        save={open ? save : undefined}
        // BACKEND-GAP(missing): Calculate Inventory Value again on an existing revaluation (a new
        // one calculates), Dimensions, Print (page 5803): nothing in the backend.
        groups={
          open
            ? [
                {
                  label: "Posting",
                  actions: [{ label: "Post", icon: <CheckmarkCircleRegular />, disabled: busy, onClick: () => setDialog("post") }],
                },
                {
                  label: "Manage",
                  actions: [{ label: "Delete", icon: <DeleteRegular />, disabled: busy, onClick: () => setDialog("delete") }],
                },
              ]
            : [
                {
                  label: "Manage",
                  actions: [
                    del.action(
                      draft.gl_tx ? txText(draft.gl_tx) : null,
                      draft.no,
                      draft.reverses !== null ? "This revaluation is itself a reversal." : null,
                    ),
                  ],
                },
                {
                  label: "Related",
                  actions: [
                    {
                      label: "Find entries",
                      icon: <TextBulletListSquareRegular />,
                      onClick: () => navigate(`${bookPath}/gl/entries?document_no=${encodeURIComponent(draft.no)}`),
                    },
                  ],
                },
              ]
        }
        loading={false}
        error={null}
        header={
          <>
            {error && (
              <MessageBar intent="error">
                <MessageBarBody>{error}</MessageBarBody>
              </MessageBar>
            )}
            <FastTab title="General" summary={[date(draft.posting_date)]}>
              <FieldGrid
                left={
                  <>
                    <TextField label="Document No." value={draft.no} readOnly />
                    <TextField label="Calculate Per" value={SCOPE_TEXT[draft.scope] ?? draft.scope} readOnly />
                    <TextField label="Location" value={locLabel.get(draft.location ?? -1) ?? ""} readOnly />
                  </>
                }
                right={
                  <>
                    <TextField label="Posting Date" value={date(draft.posting_date)} readOnly />
                    <TextField label="Description" value={draft.memo} readOnly />
                    {draft.reverses && <TextField label="Reverses" value={draft.reverses} readOnly />}
                  </>
                }
              />
            </FastTab>
          </>
        }
        lines={
          <LinesGrid
            rows={rows}
            columns={columns}
            rowKey={(l) => l.line_no}
            selectedKey={selected}
            onSelect={(l) => setSelected(l.line_no)}
            rowDeps={[items, locations, open, draft.posting_date, draft.no]}
            keys={
              open
                ? {
                    onCopyAbove: (idx, _c, aria) => {
                      const above = draft.lines[idx - 1];
                      const target = draft.lines[idx];
                      if (!above || !target) return;
                      const field: Edit["field"] = aria.toLowerCase().includes("unit cost") ? "new_unit_cost" : "new_value";
                      const e = edits.get(above.line_no);
                      edit(target.line_no, { field, text: e?.field === field ? e.text : above[field] });
                    },
                  }
                : undefined
            }
          />
        }
      />
      <ConfirmDialog open={dialog === "post"} title="Post" busy={busy} onYes={() => void post()} onNo={() => setDialog(null)}>
        {postQuestion("Revaluation Journal", draft.no)}
      </ConfirmDialog>
      <ConfirmDialog
        open={dialog === "delete"}
        title="Delete"
        busy={busy}
        onYes={() => void remove()}
        onNo={() => setDialog(null)}
      >
        {`Delete revaluation ${draft.no}?`}
      </ConfirmDialog>
      <PostedDialog
        posted={posted !== null ? { number: posted } : null}
        noun="Revaluation Journal"
        listName="Posted Revaluations"
        onOpen={() =>
          posted && navigate(`${bookPath}/inventory/revaluations/posted/${encodeURIComponent(posted)}`, { replace: true })
        }
        onClose={() => posted && navigate(`${bookPath}/inventory/revaluations/posted`, selectAfterPost(posted))}
      />
      {runner.dialog}
      {del.dialog}
    </>
  );
}
