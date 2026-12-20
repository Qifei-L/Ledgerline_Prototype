import { useEffect, useRef, useState } from "react";
import { tradeApi, type DraftRow } from "../api/trade";
import { formProblem, inputOf, type DocForm } from "../lib/trade";

export type SaveState = "idle" | "saving" | "saved" | "error";

const SAVE_DELAY_MS = 800;

export function useDraftAutosave(opts: {
  book: string;
  draftNo: number | null;
  version: number | undefined;
  selfPath: string;
  onSaved?: (f: DocForm, row: DraftRow) => void;
}) {
  const [saveState, setSaveState] = useState<SaveState>("idle");
  const [saveError, setSaveError] = useState<string | null>(null);
  const [draftNo, setDraftNo] = useState<number | null>(opts.draftNo);
  const no = useRef<number | null>(opts.draftNo);
  const version = useRef<number | undefined>(opts.version);
  const latest = useRef<DocForm | null>(null);
  const saved = useRef<DocForm | null>(null);
  const timer = useRef<number | undefined>(undefined);
  const pending = useRef(false);
  const queue = useRef<Promise<void>>(Promise.resolve());
  const onSaved = useRef(opts.onSaved);
  onSaved.current = opts.onSaved;

  useEffect(() => {
    if (no.current !== null && opts.draftNo === null) return;
    no.current = opts.draftNo;
    if (version.current === undefined || (opts.version !== undefined && opts.version > version.current)) version.current = opts.version;
    setDraftNo(opts.draftNo);
  }, [opts.draftNo, opts.version]);

  const isSaved = () => latest.current === null || latest.current === saved.current;

  const saveNow = (): Promise<void> => {
    window.clearTimeout(timer.current);
    pending.current = false;
    queue.current = queue.current.then(async () => {
      const f = latest.current;
      if (!f) return;
      const body = inputOf(f);
      if (formProblem(f, "Customer") !== null || body.lines.length === 0) {
        setSaveState(no.current === null ? "idle" : "error");
        return;
      }
      setSaveState("saving");
      try {
        let row: DraftRow;
        if (no.current === null) {
          row = await tradeApi.createDraft(opts.book, "sales", body);
          no.current = row.draft_no;
          version.current = row.version;
          setDraftNo(row.draft_no);
          window.history.replaceState(window.history.state, "", `${opts.selfPath}/${row.draft_no}`);
        } else {
          row = await tradeApi.updateDraft(opts.book, "sales", no.current, {
            ...body,
            ...(version.current !== undefined ? { expected_version: version.current } : {}),
          });
          version.current = row.version;
        }
        if (body.manual_invoice_discount) {
          row = (await tradeApi.manualInvoiceDiscount(opts.book, "sales", row.draft_no, body.manual_invoice_discount)).draft;
          if (row.version !== undefined) version.current = row.version;
        }
        saved.current = f;
        setSaveError(null);
        setSaveState(latest.current === f ? "saved" : "saving");
        onSaved.current?.(f, row);
      } catch (e) {
        setSaveState("error");
        setSaveError(e instanceof Error ? e.message : String(e));
      }
    });
    return queue.current;
  };

  const schedule = (f: DocForm) => {
    latest.current = f;
    setSaveState("saving");
    window.clearTimeout(timer.current);
    pending.current = true;
    timer.current = window.setTimeout(() => void saveNow(), SAVE_DELAY_MS);
  };

  const flush = async (): Promise<boolean> => {
    if (pending.current) await saveNow();
    else await queue.current;
    return isSaved();
  };

  const saveNowRef = useRef(saveNow);
  saveNowRef.current = saveNow;
  useEffect(() => {
    const warn = (e: BeforeUnloadEvent) => {
      if (isSaved()) return;
      if (pending.current) void saveNowRef.current();
      e.preventDefault();
    };
    window.addEventListener("beforeunload", warn);
    return () => {
      window.removeEventListener("beforeunload", warn);
      window.clearTimeout(timer.current);
      if (pending.current) void saveNowRef.current();
    };
  }, []);

  const adopt = (row: DraftRow) => {
    window.clearTimeout(timer.current);
    pending.current = false;
    latest.current = null;
    saved.current = null;
    no.current = row.draft_no;
    if (row.version !== undefined) version.current = row.version;
    setDraftNo(row.draft_no);
    setSaveError(null);
    setSaveState("saved");
  };

  const withDraft = async (fn: (draftNo: number) => Promise<DraftRow>): Promise<DraftRow> => {
    const ok = await flush();
    if (!ok || no.current === null)
      throw new Error("Save the draft first: fill in the customer, No., dates and at least one complete line.");
    const n = no.current;
    const run = queue.current.then(() => fn(n));
    queue.current = run.then(
      () => undefined,
      () => undefined,
    );
    const row = await run;
    adopt(row);
    return row;
  };

  const discard = async () => {
    window.clearTimeout(timer.current);
    pending.current = false;
    latest.current = null;
    saved.current = null;
    await queue.current;
    if (no.current !== null) await tradeApi.deleteDraft(opts.book, "sales", no.current);
  };

  return {
    saveState,
    saveError,
    draftNo,
    schedule,
    flush,
    discard,
    isSaved,
    adopt,
    withDraft,
    draftNoRef: no,
  };
}
