import { useEffect, useMemo, useRef, useState } from "react";
import { useLocation, useNavigate, useParams, useSearchParams } from "react-router-dom";
import { ApiError } from "../../api/client";
import {
  Badge,
  Button,
  Checkbox,
  Dialog,
  DialogActions,
  DialogBody,
  DialogContent,
  DialogSurface,
  DialogTitle,
  Input,
  MessageBar,
  MessageBarBody,
  Spinner,
  Text,
} from "@fluentui/react-components";
import {
  AddRegular,
  ArrowUndoRegular,
  CheckmarkCircleRegular,
  DeleteRegular,
  DocumentEditRegular,
  LightbulbRegular,
  LinkRegular,
  PrintRegular,
  DocumentTableArrowRightRegular,
  DocumentSettingsRegular,
  PreviewLinkRegular,
} from "@fluentui/react-icons";
import { PostingPreviewDialog } from "../gl/PostingPreviewDialog";
import { WorkingDialog } from "../../templates/parts/WorkingDialog";
import {
  arApApi,
  type CvEntry,
  type Party,
  type PaymentApplicationTarget,
  type PaymentDirection,
  type PaymentVoucher,
  type PaymentVoucherLine,
  type VoucherVoidPreview,
} from "../../api/arAp";
import { bankApi } from "../../api/bank";
import { setupApi, type RatePair } from "../../api/setup";
import { translate } from "../../lib/fx";
import {
  amountProblem,
  applyAmountProblem,
  isDecimal,
  isPositiveDecimal,
  scaleOfCurrency,
  subtractDecimals,
  sumDecimals,
} from "../../lib/decimal";
import { amount, money, date } from "../../lib/format";
import { withTrailingBlank } from "../../lib/lineKeys";
import { POSTING_DATE_INFO, today } from "../../lib/period";
import { selectAfterPost } from "../../lib/selectAfterPost";
import { txText } from "../../lib/voucher";
import { notifyDataChanged } from "../../lib/dataChanged";
import { useDeletePosted } from "../gl/DeletePostedDialog";
import { PartyDetailsFactBox, usePartyBalance } from "./PartyStatistics";
import { useLoad } from "../../lib/useLoad";
import { useLeaveGuard } from "../../lib/useLeaveGuard";
import { openFile, saveFile } from "../../lib/download";
import { reportLayoutsPath, usePrintTemplates } from "../../lib/printTemplates";
import { useSession } from "../../session";
import { DocumentPage } from "../../templates/DocumentPage";
import { CellLink, CellLookup, CellText, useNewCardList } from "../../templates/parts/Cells";
import { ConfirmDialog, PostedDialog, postQuestion } from "../../templates/parts/ConfirmDialog";
import { DataTable } from "../../templates/parts/DataTable";
import { useRunAction } from "../../templates/parts/ErrorDialog";
import { DocumentCheckFactBox, FactBox, FactBoxPane, FactRows, type DocumentIssue } from "../../templates/parts/FactBox";
import { LinesGrid, type LineColumn } from "../../templates/parts/LinesGrid";
import { FastTab } from "../../templates/parts/FastTab";
import { FieldGrid, LookupField, TextField } from "../../templates/parts/Field";
import { SeriesNoField, useNextNo } from "../../templates/parts/SeriesNoField";
import type { SaveState } from "../../templates/parts/PageHeader";

interface LineDraft {
  line_no: number;
  party_id: number | null;
  amount: string;
  amount_base: string;
  memo: string;
  applies_to: PaymentApplicationTarget[];
}

const blankLine = (line_no: number): LineDraft => ({ line_no, party_id: null, amount: "", amount_base: "", memo: "", applies_to: [] });
const isBlank = (l: LineDraft) =>
  l.party_id === null && l.amount.trim() === "" && l.amount_base.trim() === "" && l.memo.trim() === "" && l.applies_to.length === 0;
const nextLineNo = (lines: LineDraft[]) => Math.max(0, ...lines.map((l) => l.line_no)) + 10000;
const withBlank = (lines: LineDraft[]) => withTrailingBlank(lines, isBlank, (ls) => blankLine(ls.length ? nextLineNo(ls) : 10000));

const RECEIPT_TEMPLATE = "ar_ap.official-receipt";

export function PaymentVoucherPage(props: { direction: PaymentDirection }) {
  const navigate = useNavigate();
  const { book = "", id = "new" } = useParams();
  const [searchParams] = useSearchParams();
  const { bookPreferences } = useSession();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const isReceipt = props.direction === "receipt";
  const partyKind = isReceipt ? "customer" : "vendor";
  const basePath = isReceipt ? "sales/receipts" : "purchases/payments";
  const caption = isReceipt ? "Customer Receipt" : "Vendor Payment";
  const isNew = id === "new";

  const loaded = useLoad(
    () =>
      Promise.all([
        isNew ? Promise.resolve(null) : arApApi.paymentVoucher(book, partyKind, Number(id)),
        bankApi.accounts(book),
        arApApi.parties(book, partyKind),
        setupApi.currencies(book),
      ]),
    [book, id, partyKind],
  );
  const [voucher, banks] = loaded.data ?? [null, []];
  const partyCards = useNewCardList<Party>(loaded.data?.[2], () => arApApi.parties(book, partyKind));
  const parties = partyCards.list;
  const runner = useRunAction();
  const layouts = usePrintTemplates(book);
  const del = useDeletePosted(book, () => {
    setRec(null);
    notifyDataChanged();
  });
  const [posted, setPosted] = useState<PaymentVoucher | null>(null);
  const [rec, setRec] = useState<PaymentVoucher | null>(null);
  const active = rec ?? voucher;
  const readOnly = active !== null && active.status !== "draft";
  const loadingExisting = !isNew && active === null;
  useEffect(() => {
    if (navState?.posted && voucher?.status === "posted") {
      setPosted(voucher);
      navigate(location.pathname, { replace: true });
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [voucher]);
  const correctsId = active?.corrects ?? null;
  const correctedLoad = useLoad(
    () => (correctsId === null ? Promise.resolve(null) : arApApi.paymentVoucher(book, partyKind, correctsId)),
    [book, correctsId],
  );
  const corrected = correctsId === null ? null : correctedLoad.data;
  const correctedNo = corrected?.document_no ?? (correctsId === null ? "" : `#${correctsId}`);

  const [docNo, setDocNo] = useState("");
  const [extDocNo, setExtDocNo] = useState("");
  const [postingDate, setPostingDate] = useState(() => bookPreferences?.work_date ?? today());
  const nextNo = useNextNo(isReceipt ? "customer_payment" : "vendor_payment", postingDate);
  const [bankId, setBankId] = useState<number | null>(() => {
    const qBank = searchParams.get("bank");
    return qBank ? Number(qBank) : null;
  });
  const [description, setDescription] = useState("");
  const [lines, setLines] = useState<LineDraft[]>(() => withBlank([
    {
      line_no: 10000,
      party_id: searchParams.get("party") ? Number(searchParams.get("party")) : null,
      amount: searchParams.get("apply") ? (searchParams.get("amount") ?? "").replace(/^-/, "") : "",
      amount_base: "",
      memo: "",
      applies_to: searchParams.get("apply")
        ? [
            {
              target_entry_id: Number(searchParams.get("apply")),
              applied_foreign: (searchParams.get("amount") ?? "").replace(/^-/, ""),
              payment_discount_foreign: "0",
              payment_discount_tolerance_foreign: "0",
              payment_tolerance_foreign: "0",
            },
          ]
        : [],
    },
  ]));
  const [selectedLine, setSelectedLine] = useState<number | null>(10000);
  const [save, setSave] = useState<SaveState>("saved");
  const [savingDraft, setSavingDraft] = useState(false);
  const busy = savingDraft || runner.busy;
  const [error, setError] = useState<string | null>(null);
  const [confirmDelete, setConfirmDelete] = useState(false);
  const [confirmPost, setConfirmPost] = useState<"post" | "new" | null>(null);
  const location = useLocation();
  const navState = location.state as { posted?: boolean; notice?: string } | null;
  const [postingSteps, setPostingSteps] = useState<string[] | null>(null);
  const [previewing, setPreviewing] = useState(false);
  const previewSave = useRef<Promise<PaymentVoucher> | null>(null);
  const [voidDialog, setVoidDialog] = useState<{ mode: "reverse"; date: string; preview: VoucherVoidPreview | null } | null>(null);
  const [applyLineNo, setApplyLineNo] = useState<number | null>(null);
  const [openEntries, setOpenEntries] = useState<CvEntry[]>([]);
  const [applyDraft, setApplyDraft] = useState<Record<number, string>>({});
  const [applyError, setApplyError] = useState<string | null>(null);
  const [applyFreed, setApplyFreed] = useState<Record<number, string>>({});
  const [currencyNotice, setCurrencyNotice] = useState<string | null>(null);

  const syncSnap = useRef(false);
  const blockAuto = useRef(false);
  const showVoucher = (v: PaymentVoucher) => {
    syncSnap.current = true;
    setRec(v);
    setDocNo(v.document_no);
    setExtDocNo(v.external_document_no ?? "");
    setPostingDate(v.posting_date);
    setBankId(v.bank_account);
    setDescription(v.description);
    const shown = v.lines.map((l) => ({
      line_no: l.line_no,
      party_id: l.party_id,
      amount: l.amount,
      amount_base: l.amount_base ?? "",
      memo: l.memo,
      applies_to: l.applies_to ?? [],
    }));
    setLines(v.status === "draft" ? withBlank(shown) : shown);
    setSelectedLine(v.lines[0]?.line_no ?? null);
  };

  useEffect(() => {
    if (!loaded.data) return;
    const [v, bankList] = loaded.data;
    if (v) {
      showVoucher(v);
    } else if (!bankId && bankList.length > 0) {
      setBankId(bankList.find((b) => !b.blocked)?.id ?? bankList[0].id);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [loaded.data]);

  const postedEntryIds = active?.status === "posted" ? active.posted_cv_entry_ids : [];
  const appliedLoad = useLoad(
    () =>
      Promise.all(
        postedEntryIds.map((entryId) =>
          arApApi.applications(book, partyKind, { kind: partyKind, entry_id: entryId, active: true }).then((apps) =>
            apps.map((a) => (a.applying_entry_id === entryId ? a.target_entry_id : a.applying_entry_id)),
          ),
        ),
      ),
    [book, partyKind, postedEntryIds.join(",")],
  );
  const appliedOf = (lineIndex: number): number[] | null =>
    postedEntryIds.length > 0 && appliedLoad.data ? (appliedLoad.data[lineIndex] ?? []) : null;
  const openApplied = (ids: number[]) =>
    navigate(
      `${bookPath}/${isReceipt ? "sales/customer-entries" : "purchases/vendor-entries"}?ids=${ids.join(",")}&applied_to=${encodeURIComponent(active?.document_no ?? "")}`,
    );

  const selectedBank = banks.find((b) => b.id === bankId) ?? null;
  const currency = (readOnly ? active?.currency : (selectedBank?.currency ?? active?.currency)) ?? "";
  const baseCurrency = loaded.data?.[3]?.base_currency ?? "";
  const foreign = currency !== "" && baseCurrency !== "" && currency !== baseCurrency;
  const rates = useLoad(
    () => (readOnly || postingDate === "" ? Promise.resolve(null) : setupApi.rates(book, postingDate).catch(() => null)),
    [book, postingDate, readOnly],
  );
  const rateOf = (cur: string): RatePair | null | undefined =>
    cur === baseCurrency ? null : rates.data?.rates.find((r) => r.currency === cur)?.rate;
  const convert = (value: string, from: string, to: string): string | null => {
    if (from === to) return value;
    const fromRate = rateOf(from);
    const toRate = rateOf(to);
    const scale = scaleOfCurrency(loaded.data?.[3], to);
    if (fromRate === undefined || toRate === undefined || scale === undefined || !isDecimal(value)) return null;
    return translate(value, fromRate, toRate ?? { units: "1", base_units: "1" }, scale);
  };
  const postedParties = active?.status === "posted" && foreign ? [...new Set(active.lines.map((l) => l.party_id))] : [];
  const postedBase = useLoad(
    () =>
      Promise.all(postedParties.map((p) => arApApi.entries(book, partyKind, { kind: partyKind, party_id: p }))).then((all) => {
        const map = new Map<number, string>();
        for (const e of all.flat()) map.set(e.system_id, absDecimal(e.original_base.amount));
        return map;
      }),
    [book, partyKind, postedParties.join(","), postedEntryIds.join(",")],
  );
  const lcyOf = (l: LineDraft): string => {
    if (l.amount_base.trim() !== "") return l.amount_base;
    if (readOnly) {
      const entryId = postedEntryIds[lines.indexOf(l)];
      return entryId === undefined ? "" : (postedBase.data?.get(entryId) ?? "");
    }
    return isPositiveDecimal(l.amount) ? (convert(l.amount.trim(), currency, baseCurrency) ?? "") : "";
  };
  const totalAmount = sumDecimals(lines.map((l) => (isDecimal(l.amount) ? l.amount : "")));

  const partyOptions = useMemo(
    () =>
      parties
        .filter((p) => !p.blocked)
        .map((p) => ({
          id: p.system_id,
          code: p.document_no,
          name: p.name,
          localName: p.local_name?.trim() || undefined,
          extra: [p.city ?? "", p.phone_no ?? "", p.default_currency ?? ""],
        })),
    [parties],
  );

  const buildReq = () => {
    if (!bankId) throw new Error("Choose a bank account.");
    if (active && !docNo.trim()) throw new Error("Document No. is required.");
    if (!currency) throw new Error("Bank account has no currency.");
    lines
      .filter((l) => !isBlank(l))
      .forEach((l, i) => {
        const problem = amountProblem("Amount", l.amount, "positive") ?? (foreign ? amountProblem("Amount (LCY)", l.amount_base, "positive") : null);
        if (problem) throw new Error(`Line ${i + 1}: ${problem}`);
      });
    const validLines: PaymentVoucherLine[] = lines
      .filter((l) => l.party_id !== null && isPositiveDecimal(l.amount))
      .map((l, idx) => ({
        line_no: (idx + 1) * 10000,
        party_kind: partyKind,
        party_id: l.party_id!,
        doc_type: "payment",
        amount: l.amount.trim(),
        amount_base: foreign && l.amount_base.trim() !== "" ? l.amount_base.trim() : null,
        applies_to: l.applies_to,
        memo: l.memo.trim(),
      }));
    if (validLines.length === 0) throw new Error("Add at least one line with a party and positive amount.");
    return {
      direction: props.direction,
      document_no: docNo.trim(),
      external_document_no: extDocNo.trim() || null,
      posting_date: postingDate,
      bank_account: bankId,
      currency,
      description: description.trim(),
      lines: validLines,
    };
  };

  const current = useRef<PaymentVoucher | null>(null);
  if (active && (current.current === null || current.current.system_id !== active.system_id || active.version >= current.current.version))
    current.current = active;
  const saveQueue = useRef<Promise<unknown>>(Promise.resolve());
  const inFlight = useRef(0);
  const snapshot = JSON.stringify([docNo, extDocNo, postingDate, bankId, description, lines.filter((l) => !isBlank(l))]);
  const savedSnap = useRef<string | null>(null);
  if (syncSnap.current) {
    syncSnap.current = false;
    savedSnap.current = snapshot;
  }
  const saveDraft = (openCreated = true): Promise<PaymentVoucher> => {
    const req = buildReq();
    const snap = snapshot;
    inFlight.current += 1;
    const run = saveQueue.current
      .catch(() => undefined)
      .then(async () => {
        const base = current.current;
        setSave("saving");
        if (!base) {
          const created = await arApApi.createPaymentVoucher(book, partyKind, req);
          current.current = created;
          savedSnap.current = JSON.stringify([created.document_no, ...(JSON.parse(snap) as unknown[]).slice(1)]);
          setRec(created);
          setDocNo(created.document_no);
          setSave("saved");
          if (openCreated) {
            leaving.current = true;
            guard.allowNext();
            navigate(`${bookPath}/${basePath}/${created.system_id}`, { replace: true });
          }
          return created;
        }
        const updated = await arApApi.updatePaymentVoucher(book, partyKind, base.system_id, {
          ...req,
          document_no: req.document_no || base.document_no,
          expected_version: base.version,
        });
        current.current = updated;
        savedSnap.current = snap;
        setRec(updated);
        setSave("saved");
        return updated;
      });
    saveQueue.current = run;
    void run.then(
      () => (inFlight.current -= 1),
      () => (inFlight.current -= 1),
    );
    return run;
  };
  const dirty = !readOnly && !loadingExisting && savedSnap.current !== null && snapshot !== savedSnap.current;
  const newFilled = !readOnly && isNew && current.current === null && (lines.some((l) => !isBlank(l)) || description.trim() !== "" || extDocNo.trim() !== "");
  const leaving = useRef(false);
  const lastSnap = useRef(snapshot);
  lastSnap.current = snapshot;
  const autoSave = useRef<(openCreated: boolean) => void>(() => undefined);
  autoSave.current = (openCreated) => {
    if (blockAuto.current || (current.current !== null && current.current.status !== "draft")) return;
    try {
      buildReq();
    } catch (e) {
      setSave("error");
      setError(e instanceof Error ? e.message : String(e));
      return;
    }
    setError(null);
    void saveDraft(openCreated).catch(async (e: unknown) => {
      const base = current.current;
      if (e instanceof ApiError && e.status === 409 && base) {
        const latest = await arApApi.paymentVoucher(book, partyKind, base.system_id).catch(() => null);
        if (latest) {
          current.current = latest;
          showVoucher(latest);
          setSave("saved");
          setError(
            `${caption} ${latest.document_no} was changed in another window, so your change was not saved. The page now shows the latest version; make your change again if you still need it.`,
          );
          return;
        }
      }
      setSave("error");
      setError(e instanceof Error ? e.message : String(e));
    });
  };
  useEffect(() => {
    if (!dirty && !newFilled) {
      if (inFlight.current === 0) setSave((p) => (p === "saving" ? "saved" : p));
      return;
    }
    if (isNew && current.current === null && !lines.some((l) => l.party_id !== null && isPositiveDecimal(l.amount))) return;
    setSave("saving");
    const t = window.setTimeout(() => autoSave.current(true), 800);
    return () => window.clearTimeout(t);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [snapshot]);
  const unsavedOnLeave = useRef(false);
  unsavedOnLeave.current = !readOnly && !loadingExisting && (current.current !== null || lines.some((l) => l.party_id !== null && isPositiveDecimal(l.amount)));
  useEffect(
    () => () => {
      if (leaving.current || !unsavedOnLeave.current || lastSnap.current === savedSnap.current) return;
      autoSave.current(false);
    },
    [],
  );
  const guard = useLeaveGuard(dirty || newFilled || save === "saving");
  const [leaveError, setLeaveError] = useState<string | null>(null);
  useEffect(() => {
    if (!guard.asking) return;
    setLeaveError(null);
    void (async () => {
      try {
        await saveDraft(false);
        await saveQueue.current;
        guard.allowNext();
        guard.leave();
      } catch (e) {
        setLeaveError(e instanceof Error ? e.message : String(e));
      }
    })();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [guard.asking]);

  const handleSave = async () => {
    setSavingDraft(true);
    setError(null);
    try {
      await saveDraft();
    } catch (e) {
      setSave("error");
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setSavingDraft(false);
    }
  };

  const handlePost = (andNew: boolean) =>
    runner.run(async () => {
      setError(null);
      blockAuto.current = true;
      let saved: PaymentVoucher;
      try {
        saved = await saveDraft(false);
      } catch (e) {
        blockAuto.current = false;
        throw e;
      }
      setPostingSteps([
        `${caption} ${saved.document_no}`.trim(),
        ...(correctsId !== null ? [`Voiding ${correctedNo}`] : []),
        "Posting to the G/L, bank and customer/vendor ledgers",
      ]);
      let done: PaymentVoucher;
      try {
        done = await arApApi.postPaymentVoucher(book, partyKind, saved.system_id);
      } catch (e) {
        blockAuto.current = false;
        throw e;
      } finally {
        setPostingSteps(null);
      }
      guard.allowNext();
      notifyDataChanged();
      if (andNew)
        navigate(`${bookPath}/${basePath}/new?bank=${saved.bank_account}`, { replace: true, state: { fresh: crypto.randomUUID() } });
      else if (isNew) navigate(`${bookPath}/${basePath}/${done.system_id}`, { replace: true, state: { posted: true } });
      else {
        showVoucher(done);
        setPosted(done);
      }
    }, `The ${caption.toLowerCase()} can't be posted`);

  const handleDeleteDraft = () =>
    runner.run(async () => {
      if (!active) return;
      setConfirmDelete(false);
      blockAuto.current = true;
      await arApApi.deletePaymentVoucher(book, partyKind, active.system_id).catch((e: unknown) => {
        blockAuto.current = false;
        throw e;
      });
      savedSnap.current = snapshot;
      guard.allowNext();
      navigate(`${bookPath}/${basePath}`, { replace: true });
    }, `The ${caption.toLowerCase()} can't be deleted`);

  const [voidError, setVoidError] = useState<string | null>(null);
  const openVoidDialog = async () => {
    if (!active) return;
    const mode = "reverse" as const;
    setVoidError(null);
    const defaultDate = bookPreferences?.work_date ?? today();
    setVoidDialog({ mode, date: defaultDate, preview: null });
    try {
      const preview = await arApApi.previewVoidPaymentVoucher(book, partyKind, active.system_id, { date: defaultDate, mode });
      setVoidDialog({ mode, date: defaultDate, preview });
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
      setVoidDialog(null);
    }
  };

  const executeVoid = async () => {
    if (!active || !voidDialog) return;
    setSavingDraft(true);
    setVoidError(null);
    try {
      const voided = await arApApi.voidPaymentVoucher(book, partyKind, active.system_id, {
        void_date: voidDialog.date,
        mode: voidDialog.mode,
      });
      setRec(voided);
      setVoidDialog(null);
      setRec(await arApApi.paymentVoucher(book, partyKind, active.system_id).catch(() => voided));
      notifyDataChanged();
    } catch (e) {
      setVoidError(e instanceof Error ? e.message : String(e));
    } finally {
      setSavingDraft(false);
    }
  };

  const [correcting, setCorrecting] = useState<{ date: string; preview: VoucherVoidPreview | null } | null>(null);
  const openCorrect = async () => {
    if (!active) return;
    const when = bookPreferences?.work_date ?? today();
    setError(null);
    setCorrecting({ date: when, preview: null });
    try {
      const drafts = await arApApi.paymentVouchers(book, partyKind, { direction: props.direction, status: "draft" });
      const open = drafts.find((d) => d.corrects === active.system_id && !d.withdrawn);
      if (open) {
        setCorrecting(null);
        navigate(`${bookPath}/${basePath}/${open.system_id}`, {
          state: {
            notice: `Correction draft ${open.document_no} of ${active.document_no} already exists, so it is opened. Delete it to start the correction again.`,
          },
        });
        return;
      }
      const preview = await arApApi.previewVoidPaymentVoucher(book, partyKind, active.system_id, { date: when, mode: "reverse" });
      setCorrecting({ date: when, preview });
    } catch (e) {
      setCorrecting(null);
      setError(e instanceof Error ? e.message : String(e));
    }
  };
  const handleCorrect = () =>
    runner.run(async () => {
      if (!active || !correcting) return;
      setError(null);
      const when = correcting.date;
      setCorrecting(null);
      const out = await arApApi.correctPaymentVoucher(book, partyKind, active.system_id, { new_posting_date: when });
      navigate(`${bookPath}/${basePath}/${out.draft.system_id}`, out.notice ? { state: { notice: out.notice } } : undefined);
    }, `The ${caption.toLowerCase()} can't be corrected`);
  const correctQuestion = (() => {
    const p = correcting?.preview;
    if (!active || !p) return "";
    if (p.blockers.length > 0) return p.blockers.join(" ");
    const unapply =
      p.applications.length > 0 ? ` and its ${p.applications.length} application(s) to invoices are undone` : "";
    return `A correction draft of the posted ${caption.toLowerCase()} ${active.document_no} will be created. ${active.document_no} stays posted until you post the draft: posting the draft voids ${active.document_no} on the draft's posting date${unapply}, in the same step. If you delete the draft, the correction is cancelled and ${active.document_no} stays as it is.\n\nDo you want to continue?`;
  })();

  const openApplyPicker = async (line: LineDraft) => {
    if (!line.party_id) {
      setError(`Choose a ${partyKind} first.`);
      return;
    }
    setApplyLineNo(line.line_no);
    setApplyError(null);
    try {
      const entries = await arApApi.entries(book, partyKind, { kind: partyKind, party_id: line.party_id, open: true });
      let list = entries.filter((e) => e.doc_type === "invoice" || e.doc_type === "finance_charge_memo" || e.doc_type === "reminder");
      const freed: Record<number, string> = {};
      const correctedIds = corrected?.status === "posted" ? corrected.posted_cv_entry_ids : [];
      if (correctedIds.length > 0) {
        const apps = (
          await Promise.all(correctedIds.map((entryId) => arApApi.applications(book, partyKind, { kind: partyKind, entry_id: entryId, active: true })))
        ).flat();
        const seen = new Set<number>();
        for (const a of apps) {
          if (seen.has(a.system_id) || !correctedIds.includes(a.applying_entry_id)) continue;
          seen.add(a.system_id);
          freed[a.target_entry_id] = sumDecimals([freed[a.target_entry_id] ?? "0", a.applied_foreign]);
        }
      }
      const wanted = [...line.applies_to.map((a) => a.target_entry_id), ...Object.keys(freed).map(Number)];
      const missing = wanted.filter((entryId) => !list.some((e) => e.system_id === entryId));
      if (missing.length > 0) {
        const all = await arApApi.entries(book, partyKind, { kind: partyKind, party_id: line.party_id });
        list = [...list, ...all.filter((e) => missing.includes(e.system_id) && !list.some((x) => x.system_id === e.system_id))];
      }
      setApplyFreed(freed);
      setOpenEntries(list);
      const map: Record<number, string> = {};
      for (const a of line.applies_to) map[a.target_entry_id] = a.applied_foreign;
      setApplyDraft(map);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    }
  };

  const applyLine = lines.find((l) => l.line_no === applyLineNo) ?? null;
  const paymentAmount = applyLine && isPositiveDecimal(applyLine.amount) ? applyLine.amount.trim() : null;
  const entryCurrency = (e: CvEntry) => e.original_foreign.currency;
  const remainingOwn = (e: CvEntry) => sumDecimals([absDecimal(e.remaining_foreign), applyFreed[e.system_id] ?? "0"]);
  const remainingInPayment = (e: CvEntry) => convert(remainingOwn(e), entryCurrency(e), currency);
  const crossEntries = openEntries.some((e) => entryCurrency(e) !== currency);
  const noRate = (e: CvEntry) =>
    `There is no exchange rate for ${[entryCurrency(e), currency].filter((c) => c !== baseCurrency).join(" and ")} on ${date(postingDate)}, so the remaining amount of ${e.document_no} can't be shown in ${currency}. Enter the exchange rate first.`;
  const defaultToApply = (entry: CvEntry, draft: Record<number, string>): string => {
    const rem = remainingInPayment(entry);
    if (rem === null) return "";
    if (paymentAmount === null) return rem;
    const others = Object.entries(draft)
      .filter(([k, v]) => Number(k) !== entry.system_id && isDecimal(v))
      .map(([, v]) => v);
    const left = subtractDecimals(paymentAmount, sumDecimals(others));
    return isPositiveDecimal(left) ? smallerDecimal(rem, left) : "0";
  };

  const applyScale = scaleOfCurrency(loaded.data?.[3], currency);
  const applyProblem = (entryId: number, v: string) => {
    const entry = openEntries.find((x) => x.system_id === entryId);
    if (!entry) return `This invoice is no longer open for ${partyKind} applications. Clear it and choose again.`;
    const rem = remainingInPayment(entry);
    if (rem === null) return noRate(entry);
    return applyAmountProblem(v, applyScale, rem);
  };
  const entryName = (entryId: number) => openEntries.find((x) => x.system_id === entryId)?.document_no ?? `Entry ${entryId}`;
  const liveApplyProblem =
    Object.entries(applyDraft)
      .map(([id, v]) => {
        const p = applyProblem(Number(id), v);
        return p ? `${entryName(Number(id))}: ${p}` : null;
      })
      .find((p) => p !== null) ?? null;
  const commitApplications = () => {
    if (applyLineNo === null) return;
    for (const [entryId, v] of Object.entries(applyDraft)) {
      const p = applyProblem(Number(entryId), v);
      if (p) return setApplyError(`${entryName(Number(entryId))}: ${p}`);
    }
    const picked = Object.values(applyDraft).filter((v) => isPositiveDecimal(v));
    if (paymentAmount !== null && lessDecimal(paymentAmount, sumDecimals(picked)))
      return setApplyError(
        `The total Amount to Apply (${amount(sumDecimals(picked), currency)}) is more than the payment amount (${amount(paymentAmount, currency)}).`,
      );
    setApplyError(null);
    const targets: PaymentApplicationTarget[] = Object.entries(applyDraft)
      .filter(([, v]) => isPositiveDecimal(v))
      .map(([entryId, v]) => ({
        target_entry_id: Number(entryId),
        applied_foreign: v.trim(),
        payment_discount_foreign: "0",
        payment_discount_tolerance_foreign: "0",
        payment_tolerance_foreign: "0",
      }));
    const appliedSum = sumDecimals(targets.map((t) => t.applied_foreign));
    setLines((prev) =>
      prev.map((l) =>
        l.line_no === applyLineNo
          ? { ...l, applies_to: targets, amount: l.amount.trim() ? l.amount : appliedSum }
          : l,
      ),
    );
    setApplyLineNo(null);
  };

  const patchLine = (lineNo: number, patch: Partial<LineDraft>) =>
    setLines((prev) => withBlank(prev.map((l) => (l.line_no === lineNo ? { ...l, ...patch } : l))));
  const addLine = () => {
    const next = withBlank(lines);
    setLines(next);
    setSelectedLine(next[next.length - 1].line_no);
  };
  const lineActive = (l: LineDraft) => !isBlank(l) || l.line_no === selectedLine;
  const positive = (v: string) => isPositiveDecimal(v);

  const columns: LineColumn<LineDraft>[] = [
    {
      id: "party",
      header: isReceipt ? "Customer No." : "Vendor No.",
      width: 160,
      render: (l) =>
        readOnly ? (
          parties.find((p) => p.system_id === l.party_id)?.document_no ?? ""
        ) : (
          <CellLookup
            label={isReceipt ? "Customer" : "Vendor"}
            headers={["No.", "Name", "City", "Phone No.", "Currency"]}
            listTitle={isReceipt ? "Customers" : "Vendors"}
            onNew={() => partyCards.openNew(`${bookPath}/${isReceipt ? "customers" : "vendors"}/new`)}
            required={lineActive(l) && l.party_id === null}
            options={partyOptions}
            value={l.party_id}
            onPick={(v) => patchLine(l.line_no, { party_id: Number(v), applies_to: [] })}
            onFocus={() => setSelectedLine(l.line_no)}
          />
        ),
    },
    {
      id: "name",
      header: "Name",
      width: 200,
      render: (l) => parties.find((p) => p.system_id === l.party_id)?.name ?? "",
    },
    {
      id: "amount",
      header: currency ? `Amount (${currency})` : "Amount",
      width: 140,
      align: "end",
      render: (l) =>
        readOnly ? (
          amount(l.amount, currency)
        ) : (
          <CellText
            label="Amount"
            amount
            currency={currency}
            required={l.party_id !== null && !positive(l.amount)}
            invalid={l.amount.trim() !== "" && !isDecimal(l.amount)}
            value={l.amount}
            onChange={(v) => {
              setCurrencyNotice(null);
              patchLine(l.line_no, { amount: v });
            }}
            onFocus={() => setSelectedLine(l.line_no)}
          />
        ),
    },
    ...(foreign
      ? [
          {
            id: "amount_base",
            header: baseCurrency ? `Amount (LCY, ${baseCurrency})` : "Amount (LCY)",
            width: 150,
            align: "end" as const,
            render: (l: LineDraft) =>
              readOnly ? (
                amount(lcyOf(l), baseCurrency)
              ) : (
                <CellText
                  label="Amount (LCY)"
                  amount
                  currency={baseCurrency}
                  invalid={amountProblem("Amount (LCY)", l.amount_base, "positive") !== null}
                  value={lcyOf(l)}
                  onChange={(v) => patchLine(l.line_no, { amount_base: v })}
                  onFocus={() => setSelectedLine(l.line_no)}
                />
              ),
          },
        ]
      : []),
    {
      id: "applies",
      header: readOnly ? "Applied Entries" : "Applied Invoices",
      width: 170,
      render: (l) => {
        if (readOnly) {
          const ids = appliedOf(lines.indexOf(l));
          if (ids === null) return active?.status === "posted" ? "" : `${l.applies_to.length} invoice(s)`;
          return ids.length > 0 ? <CellLink onClick={() => openApplied(ids)}>{String(ids.length)}</CellLink> : "0";
        }
        return (
          <Button
            size="small"
            appearance="subtle"
            icon={<LinkRegular fontSize={14} />}
            disabled={!l.party_id}
            onFocus={() => setSelectedLine(l.line_no)}
            onClick={() => void openApplyPicker(l)}
          >
            {l.applies_to.length > 0 ? `${l.applies_to.length} applied` : "Apply..."}
          </Button>
        );
      },
    },
    {
      id: "memo",
      header: "Description",
      width: 240,
      render: (l) =>
        readOnly ? (
          l.memo
        ) : (
          <CellText
            label="Memo"
            value={l.memo}
            onChange={(v) => patchLine(l.line_no, { memo: v })}
            onFocus={() => setSelectedLine(l.line_no)}
          />
        ),
    },
  ];

  const linePartyId = lines.find((l) => l.line_no === selectedLine)?.party_id ?? lines[0]?.party_id ?? null;
  const lineParty = parties.find((p) => p.system_id === linePartyId) ?? null;
  const balance = usePartyBalance(book, partyKind, linePartyId);
  const filled = lines.filter((l) => !isBlank(l));
  const partyWord = isReceipt ? "customer" : "vendor";
  const issues: DocumentIssue[] =
    readOnly || filled.length === 0
      ? []
      : [
          ...(active && docNo.trim() === "" ? [{ text: "Document No. must have a value." }] : []),
          ...(bankId === null ? [{ text: "Bank Account must have a value." }] : []),
          ...(selectedBank?.blocked ? [{ text: `Bank Account ${selectedBank.code} is blocked. Choose another bank account.` }] : []),
          ...filled.flatMap((l, i) => {
            const open = () => setSelectedLine(l.line_no);
            return [
              ...(l.party_id === null ? [{ text: `Line ${i + 1}: Choose a ${partyWord}.`, onOpen: open }] : []),
              ...[
                amountProblem("Amount", l.amount, "positive") ?? (positive(l.amount) ? null : "Amount must be greater than zero."),
                foreign ? amountProblem("Amount (LCY)", l.amount_base, "positive") : null,
              ]
                .filter((p): p is string => p !== null)
                .map((p) => ({ text: `Line ${i + 1}: ${p}`, onOpen: open })),
            ];
          }),
        ];

  const factbox = (
    <FactBoxPane
      book={book}
      recordKey={active ? { ar_ap: { payment_voucher: active.system_id } } : null}
    >
      {!readOnly && <DocumentCheckFactBox issues={issues} />}
      <FactBox title="Voucher Summary">
        <FactRows
          rows={[
            [
              "Status",
              <Badge
                key="st"
                appearance="tint"
                color={active?.withdrawn ? "subtle" : active?.status === "posted" ? "success" : active?.status === "voided" ? "subtle" : "warning"}
              >
                {active?.withdrawn ? "Reversed" : active?.status === "posted" ? "Posted" : active?.status === "voided" ? "Voided" : "Draft"}
              </Badge>,
            ],
            ["Bank Account", selectedBank ? `${selectedBank.code} · ${selectedBank.name}` : "—"],
            ["Currency", currency || "—"],
            ["Lines", String(filled.length)],
            ["Total", money(totalAmount, currency)],
          ]}
        />
      </FactBox>
      <PartyDetailsFactBox
        kind={partyKind}
        party={lineParty}
        balance={balance.data}
        onOpenParty={lineParty ? () => navigate(`${bookPath}/${isReceipt ? "customers" : "vendors"}/${lineParty.system_id}`) : undefined}
        onOpenBalance={
          lineParty
            ? () => navigate(`${bookPath}/${isReceipt ? "sales/customer-entries" : "purchases/vendor-entries"}?party=${lineParty.system_id}`)
            : undefined
        }
      />
    </FactBoxPane>
  );

  return (
    <>
      <DocumentPage
        caption={caption}
        title={
          active
            ? correctsId !== null
              ? `${active.document_no} · Correction of ${correctedNo}`
              : `${active.document_no} · ${active.description || caption}`
            : isNew
              ? `${caption} (new)`
              : ""
        }
        save={readOnly || (current.current === null && save === "saved") ? undefined : save}
        groups={[
          {
            label: "Posting",
            actions: readOnly
              ? [
                  del.action(
                    active?.status === "posted" && active.gl_tx ? txText(active.gl_tx) : null,
                    active?.document_no,
                    active?.withdrawn
                      ? "This voucher has already been deleted."
                      : active?.status !== "posted"
                        ? "Only posted vouchers can be deleted."
                        : null,
                  ),
                  {
                    label: "Void / Reverse",
                    icon: <ArrowUndoRegular />,
                    disabled: busy || active?.status !== "posted" || !!active.withdrawn,
                    onClick: () => void openVoidDialog(),
                  },
                  {
                    label: "Correct",
                    icon: <DocumentEditRegular />,
                    disabled: busy || active?.status !== "posted" || !!active.withdrawn,
                    onClick: () => void openCorrect(),
                  },
                ]
              : [
                  {
                    label: "Post",
                    icon: <CheckmarkCircleRegular />,
                    split: true,
                    disabled: busy || loadingExisting,
                    onClick: () => setConfirmPost("post"),
                    menu: [
                      { label: "Post", icon: <CheckmarkCircleRegular />, onClick: () => setConfirmPost("post") },
                      { label: "Post and New", icon: <AddRegular />, onClick: () => setConfirmPost("new") },
                      {
                        label: "Preview Posting",
                        icon: <PreviewLinkRegular />,
                        disabled: busy || loadingExisting,
                        onClick: () => {
                          previewSave.current = null;
                          setPreviewing(true);
                        },
                      },
                    ],
                  },
                  {
                    label: "Save Draft",
                    disabled: busy || loadingExisting,
                    onClick: () => void handleSave(),
                  },
                  {
                    label: "Delete Draft",
                    icon: <DeleteRegular />,
                    disabled: busy || !active,
                    onClick: () => setConfirmDelete(true),
                  },
                ],
          },
          ...(isReceipt && active?.status === "posted"
            ? [
                {
                  label: "Print/Send",
                  actions: [
                    {
                      label: "Print Receipt",
                      icon: <PrintRegular />,
                      disabled: busy || layouts.block(RECEIPT_TEMPLATE) !== null,
                      hint: layouts.block(RECEIPT_TEMPLATE) ?? undefined,
                      onClick: () =>
                        void runner.run(async () => openFile(await arApApi.receiptPdf(book, active.system_id)), "The receipt can't be printed"),
                    },
                    {
                      label: "Export to Excel",
                      icon: <DocumentTableArrowRightRegular />,
                      disabled: busy || layouts.block(RECEIPT_TEMPLATE, "excel") !== null,
                      hint: layouts.block(RECEIPT_TEMPLATE, "excel") ?? undefined,
                      onClick: () =>
                        void runner.run(async () => saveFile(await arApApi.receiptXlsx(book, active.system_id)), "The receipt can't be exported to Excel"),
                    },
                    { label: "Report Layouts", icon: <DocumentSettingsRegular />, onClick: () => navigate(reportLayoutsPath(book)) },
                  ],
                },
              ]
            : []),
          ...(readOnly || isReceipt
            ? []
            : [
                {
                  label: "Prepare",
                  actions: [
                    {
                      label: "Suggest Vendor Payments",
                      icon: <LightbulbRegular />,
                      onClick: () => navigate(`${bookPath}/purchases/suggest-payments`),
                    },
                  ],
                },
              ]),
        ]}
        loading={loaded.loading && !loaded.data}
        error={loaded.error}
        header={
          <>
            {navState?.notice && (
              <MessageBar intent="info" layout="multiline">
                <MessageBarBody>{navState.notice}</MessageBarBody>
              </MessageBar>
            )}
            {error && (
              <MessageBar intent="error">
                <MessageBarBody>
                  {/reload the list/i.test(error)
                    ? `${caption} ${docNo} is no longer a draft. It was posted or deleted in another window, so your change was not saved.`
                    : error}
                </MessageBarBody>
              </MessageBar>
            )}
            {currencyNotice && !readOnly && (
              <MessageBar intent="warning" layout="multiline">
                <MessageBarBody>{currencyNotice}</MessageBarBody>
              </MessageBar>
            )}
            <FastTab title="General" summary={[docNo, postingDate, currency]}>
              <FieldGrid
                left={
                  <>
                    {active ? (
                      <TextField label="Document No." required readOnly={readOnly} value={docNo} onChange={setDocNo} />
                    ) : (
                      <SeriesNoField
                        label="Document No."
                        usage={isReceipt ? "customer_payment" : "vendor_payment"}
                        date={postingDate}
                        value={docNo}
                        onChange={setDocNo}
                      />
                    )}
                    <LookupField
                      label="Bank Account"
                      required
                      options={banks
                        .filter((b) => !b.blocked || b.id === bankId)
                        .map((b) => ({ id: b.id, code: b.code, name: `${b.name} (${b.currency})` }))}
                      value={bankId}
                      onPick={
                        readOnly
                          ? undefined
                          : (v) => {
                              const next = banks.find((b) => b.id === Number(v));
                              setCurrencyNotice(
                                next && currency !== "" && next.currency !== currency && isPositiveDecimal(totalAmount)
                                  ? `The currency is now ${next.currency} because of the bank account. The amounts stay as entered and are now in ${next.currency}: ${money(totalAmount, next.currency)} (was ${money(totalAmount, currency)}). Check the amounts${lines.some((l) => l.applies_to.length > 0) ? " and the applied invoices" : ""}.`
                                  : null,
                              );
                              setBankId(Number(v));
                            }
                      }
                    />
                    <TextField label="Description" readOnly={readOnly} value={description} onChange={setDescription} />
                  </>
                }
                right={
                  <>
                    {correctsId !== null && (
                      <TextField
                        label={isReceipt ? "Corrected Receipt No." : "Corrected Payment No."}
                        value={correctedNo}
                        readOnly
                      />
                    )}
                    {correctsId !== null && (active?.correction_memo ?? "") !== "" && (
                      <TextField label="Correction Reason" value={active?.correction_memo ?? ""} readOnly />
                    )}
                    <TextField
                      label="Posting Date"
                      required
                      type="date"
                      readOnly={readOnly}
                      value={postingDate}
                      onChange={setPostingDate}
                      info={readOnly ? undefined : POSTING_DATE_INFO}
                    />
                    <TextField label="Currency Code" value={currency} readOnly />
                    <TextField
                      label="External Document No."
                      readOnly={readOnly}
                      value={extDocNo}
                      onChange={setExtDocNo}
                    />
                  </>
                }
              />
            </FastTab>
          </>
        }
        lineActions={
          readOnly
            ? undefined
            : [
                {
                  label: "Manage",
                  actions: [
                    { label: "New Line", icon: <AddRegular />, onClick: addLine },
                    {
                      label: "Delete Line",
                      icon: <DeleteRegular />,
                      disabled: lines.length <= 1 || selectedLine === null,
                      onClick: () =>
                        selectedLine !== null && setLines((prev) => withBlank(prev.filter((l) => l.line_no !== selectedLine))),
                    },
                  ],
                },
              ]
        }
        lines={
          <LinesGrid
            rows={lines}
            columns={columns}
            rowKey={(l) => l.line_no}
            selectedKey={selectedLine}
            onSelect={(l) => setSelectedLine(l.line_no)}
            keys={
              readOnly
                ? undefined
                : {
                onCopyAbove: (idx, _c, aria) => {
                  const above = lines[idx - 1];
                  const target = lines[idx];
                  if (!above || !target) return;
                  const k = aria.toLowerCase();
                  if (k.includes("customer") || k.includes("vendor")) patchLine(target.line_no, { party_id: above.party_id, applies_to: [] });
                  else if (k.includes("amount")) patchLine(target.line_no, { amount: above.amount });
                  else if (k.includes("memo")) patchLine(target.line_no, { memo: above.memo });
                },
                onDuplicateRow: (idx) => {
                  const src = lines[idx];
                  if (!src) return;
                  const nextNo = nextLineNo(lines);
                  setLines((prev) => withBlank([...prev.filter((l) => !isBlank(l)), { ...src, line_no: nextNo, applies_to: [] }]));
                  setSelectedLine(nextNo);
                },
                onDeleteRow: (idx) => {
                  if (lines.length <= 1) return;
                  const targetNo = lines[idx]?.line_no;
                  if (targetNo !== undefined) setLines((prev) => withBlank(prev.filter((l) => l.line_no !== targetNo)));
                },
                onAddRow: addLine,
              }
            }
          />
        }
        totals={
          <FieldGrid
            left={null}
            right={<TextField label={currency ? `Total (${currency})` : "Total"} value={amount(totalAmount, currency)} number strong readOnly />}
          />
        }
        factbox={factbox}
      />

      <PostedDialog
        posted={posted && { number: posted.document_no }}
        noun={caption}
        listName={isReceipt ? "Customer Receipts" : "Vendor Payments"}
        onOpen={() => {
          if (posted) showVoucher(posted);
          setPosted(null);
        }}
        onClose={() => posted && navigate(`${bookPath}/${basePath}`, selectAfterPost(String(posted.system_id)))}
      />
      {runner.dialog}
      <WorkingDialog open={postingSteps !== null} lines={postingSteps ?? []} />
      <PostingPreviewDialog
        open={previewing}
        load={async () => {
          previewSave.current ??= saveDraft(false);
          const saved = await previewSave.current;
          const p = await arApApi.previewPostPaymentVoucher(book, partyKind, saved.system_id);
          const count = p.gl_effects.lines.length;
          return {
            effects: p.gl_effects,
            related: count ? [{ table: "G/L Entry", count }] : [],
            note: p.corrects
              ? `This draft corrects ${p.corrects}. The preview also shows the entries that undo the applications of ${p.corrects} and reverse it, posted in the same step.`
              : undefined,
          };
        }}
        canPost={!loadingExisting}
        busy={busy}
        onPost={() => {
          setPreviewing(false);
          void handlePost(false);
        }}
        onClose={() => setPreviewing(false)}
      />
      {del.dialog}
      <ConfirmDialog
        open={leaveError !== null}
        title={caption}
        onYes={() => {
          setLeaveError(null);
          guard.allowNext();
          guard.leave();
        }}
        onNo={() => {
          setLeaveError(null);
          guard.stay();
        }}
        yesLabel="Leave"
        noLabel="Stay"
      >
        {`Your changes can't be saved: ${leaveError ?? ""}\n\nDo you want to leave without saving them?`}
      </ConfirmDialog>
      <ConfirmDialog
        open={confirmPost !== null}
        title={`Post ${caption}`}
        busy={busy}
        onYes={() => {
          const andNew = confirmPost === "new";
          setConfirmPost(null);
          void handlePost(andNew);
        }}
        onNo={() => setConfirmPost(null)}
      >
        {postQuestion(caption, active?.document_no || docNo || nextNo?.next_no) +
          (correctsId !== null
            ? `\n\nThis draft corrects ${correctedNo}. Posting it voids the posted ${caption.toLowerCase()} ${correctedNo} on ${date(postingDate)} and undoes its applications to invoices, in the same step.`
            : "")}
      </ConfirmDialog>
      <ConfirmDialog
        open={correcting !== null && correcting.preview !== null}
        title={`Correct ${caption}`}
        busy={busy}
        canConfirm={(correcting?.preview?.blockers.length ?? 0) === 0}
        onYes={() => void handleCorrect()}
        onNo={() => setCorrecting(null)}
      >
        {correctQuestion}
      </ConfirmDialog>
      <ConfirmDialog
        open={confirmDelete}

        title={`Delete ${caption}`}
        busy={busy}
        onYes={() => void handleDeleteDraft()}
        onNo={() => setConfirmDelete(false)}
      >
        {correctsId !== null
          ? `Delete correction draft ${active?.document_no ?? ""}? The correction is cancelled and the posted ${caption.toLowerCase()} ${correctedNo} stays as it is.`
          : `Delete draft ${active?.document_no ?? ""}?`}
      </ConfirmDialog>

      <Dialog open={applyLineNo !== null} onOpenChange={(_, d) => !d.open && setApplyLineNo(null)}>
        <DialogSurface style={{ maxWidth: crossEntries ? "960px" : "820px", width: "92vw" }}>
          <DialogBody>
            <DialogTitle>Apply to Open Invoices</DialogTitle>
            <DialogContent>
              {(applyError ?? liveApplyProblem) && (
                <MessageBar intent="error">
                  <MessageBarBody>{applyError ?? liveApplyProblem}</MessageBarBody>
                </MessageBar>
              )}
              {Object.keys(applyFreed).length > 0 && (
                <MessageBar intent="info" layout="multiline">
                  <MessageBarBody>
                    {`Remaining includes what ${correctedNo} applies to these invoices now: posting this correction undoes those applications first.`}
                  </MessageBarBody>
                </MessageBar>
              )}
              {openEntries.length === 0 ? (
                <Text>No open invoices found for this {partyKind}.</Text>
              ) : (
                <DataTable
                  label="Open Invoices"
                  rows={openEntries}
                  rowKey={(e) => e.system_id}
                  columns={[
                    {
                      id: "pick",
                      header: "",
                      width: 40,
                      render: (e) => (
                        <Checkbox
                          checked={Boolean(applyDraft[e.system_id])}
                          onChange={(_, d) =>
                            setApplyDraft((prev) => {
                              const next = { ...prev };
                              if (d.checked) next[e.system_id] = defaultToApply(e, prev);
                              else delete next[e.system_id];
                              return next;
                            })
                          }
                        />
                      ),
                    },
                    { id: "doc", header: "Document No.", width: 130, render: (e) => e.document_no },
                    { id: "ext", header: "External Document No.", width: 130, render: (e) => e.external_document_no ?? "" },
                    { id: "date", header: "Posting Date", width: 100, render: (e) => date(e.posting_date) },
                    { id: "due", header: "Due Date", width: 100, render: (e) => date(e.due_date) },
                    {
                      id: "rem",
                      header: "Remaining",
                      width: 120,
                      align: "end",
                      render: (e) => (crossEntries ? money(remainingOwn(e), entryCurrency(e)) : amount(remainingOwn(e), entryCurrency(e))),
                    },
                    ...(crossEntries
                      ? [
                          {
                            id: "remPay",
                            header: `Remaining (${currency})`,
                            width: 130,
                            align: "end" as const,
                            render: (e: CvEntry) => {
                              const r = remainingInPayment(e);
                              return r === null ? "No exchange rate" : amount(r, currency);
                            },
                          },
                        ]
                      : []),
                    {
                      id: "apply",
                      header: currency ? `Amount to Apply (${currency})` : "Amount to Apply",
                      width: 150,
                      align: "end",
                      render: (e) => (
                        <Input
                          size="small"
                          style={{ width: "100%", minWidth: 0 }}
                          aria-label={`Amount to Apply on ${e.document_no}`}
                          aria-invalid={applyProblem(e.system_id, applyDraft[e.system_id] ?? "") !== null || undefined}
                          title={applyProblem(e.system_id, applyDraft[e.system_id] ?? "") ?? undefined}
                          value={applyDraft[e.system_id] ?? ""}
                          onChange={(_, d) =>
                            setApplyDraft((prev) => ({ ...prev, [e.system_id]: d.value }))
                          }
                        />
                      ),
                    },
                  ]}
                />
              )}
            </DialogContent>
            <DialogActions>
              <Button appearance="secondary" onClick={() => setApplyLineNo(null)}>
                Cancel
              </Button>
              <Button appearance="primary" onClick={commitApplications}>
                OK
              </Button>
            </DialogActions>
          </DialogBody>
        </DialogSurface>
      </Dialog>

      <Dialog open={voidDialog !== null} onOpenChange={(_, d) => !d.open && setVoidDialog(null)}>
        <DialogSurface>
          <DialogBody>
            <DialogTitle>Void / Reverse Voucher</DialogTitle>
            <DialogContent>
              {voidDialog && (
                <div style={{ display: "flex", flexDirection: "column", rowGap: 12 }}>
                  {(
                    <TextField
                      label="Reversal Date"
                      type="date"
                      value={voidDialog.date}
                      onChange={(d) => {
                        setVoidDialog((prev) => (prev ? { ...prev, date: d } : null));
                        if (active && d) {
                          void arApApi
                            .previewVoidPaymentVoucher(book, partyKind, active.system_id, { date: d, mode: "reverse" })
                            .then((preview) => setVoidDialog((prev) => (prev ? { ...prev, preview } : null)))
                            .catch(() => undefined);
                        }
                      }}
                    />
                  )}
                  {voidError && (
                    <MessageBar intent="error">
                      <MessageBarBody style={{ overflowWrap: "anywhere", whiteSpace: "normal" }}>{voidError}</MessageBarBody>
                    </MessageBar>
                  )}
                  {voidDialog.preview?.blockers && voidDialog.preview.blockers.length > 0 && (
                    <MessageBar intent="error">
                      <MessageBarBody>{voidDialog.preview.blockers.join(" ")}</MessageBarBody>
                    </MessageBar>
                  )}
                  {!voidDialog.preview && !voidError && <Spinner size="tiny" labelPosition="after" label="Checking the voucher..." />}
                  {voidDialog.preview && voidDialog.preview.blockers.length === 0 && (
                    <Text>
                      {`This will reverse voucher ${active?.document_no ?? ""} on ${date(voidDialog.preview.effective_date)}. The reversing entries keep document no. ${active?.document_no ?? ""} with the description "Void voucher ${active?.document_no ?? ""}".${
                        voidDialog.preview.applications.length > 0
                          ? ` Its ${voidDialog.preview.applications.length} application(s) to invoices are undone first.`
                          : ""
                      }`}
                    </Text>
                  )}
                </div>
              )}
            </DialogContent>
            <DialogActions>
              <Button appearance="secondary" disabled={busy} onClick={() => setVoidDialog(null)}>
                Cancel
              </Button>
              <Button
                appearance="primary"
                disabled={busy || !voidDialog?.preview || voidDialog.preview.blockers.length > 0}
                onClick={() => void executeVoid()}
              >
                Confirm
              </Button>
            </DialogActions>
          </DialogBody>
        </DialogSurface>
      </Dialog>
    </>
  );
}

function absDecimal(v: string): string {
  const t = v.trim();
  return t.startsWith("-") ? t.slice(1) : t;
}

function lessDecimal(a: string, b: string): boolean {
  return subtractDecimals(a, b).startsWith("-");
}

function smallerDecimal(a: string, b: string): string {
  return lessDecimal(b, a) ? b : a;
}
