import { useEffect, useRef, useState } from "react";
import { useNavigate, useParams, useSearchParams } from "react-router-dom";
import { Button, Link, MessageBar, MessageBarActions, MessageBarBody, Text, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import {
  AddRegular,
  AppsListDetailRegular,
  ArrowResetRegular,
  CheckmarkCircleRegular,
  CopyRegular,
  DataBarVerticalRegular,
  FlowRegular,
  MailCheckmarkRegular,
  MailDismissRegular,
  TagPercentRegular,
  DeleteRegular,
  DocumentAddRegular,
  DocumentCopyRegular,
  TagMultipleRegular,
  VehicleTruckProfileRegular,
  PersonRegular,
  PreviewLinkRegular,
  PrintRegular,
  DocumentRegular,
  DocumentSettingsRegular,
  TagRegular,
  ClipboardTaskListLtrRegular,
  ArrowSwapRegular,
  BranchForkRegular,
  MailRegular,
  AttachRegular,
  DocumentTableArrowRightRegular,
  FlashRegular,
  TextBulletListRegular,
  BoxMultipleRegular,
  InfoRegular,
  CommentRegular,
  BarcodeScannerRegular,
  CalendarRegular,
} from "@fluentui/react-icons";
import { arApApi, type CvDocType, type Party } from "../../api/arAp";
import { assetsApi } from "../../api/assets";
import { glApi, type GlAccount } from "../../api/gl";
import { setupApi, type RatePair, type RatesList } from "../../api/setup";
import { inventoryApi, type Item } from "../../api/inventory";
import { inventoryReportsApi } from "../../api/inventoryReports";
import { subtractDecimals, isDecimal } from "../../lib/decimal";
import { LineChargeDialog } from "./LineChargeDialog";
import { WorkingDialog } from "../../templates/parts/WorkingDialog";
import { taxApi } from "../../api/tax";
import {
  tradeApi,
  type DraftRow,
  type PrePostTestReport,
  type TradeDocument as TradeDoc,
  type TaxTypeTotal,
  type TradePreview,
} from "../../api/trade";
import { TestReportDialog } from "./TestReportDialog";
import { DocumentStatisticsDialog } from "./DocumentStatisticsDialog";
import { ApprovalsDialog } from "./ApprovalsDialog";
import { EmailDialog } from "./EmailDialog";
import { approvalsApi, type ApprovalDocKind } from "../../api/approvals";
import { filesApi } from "../../api/files";
import { saveFile } from "../../lib/download";
import { ACCOUNT_LOOKUP_HEADERS, ACCT_CLASSES, accountOptions as filterAccountOptions, filterAccounts, withAccountColumns } from "../../lib/accountFilter";
import { lineAmount, percentAmount, percentOf, scaleByRatio, sumDecimals } from "../../lib/decimal";
import {
  basePerForeign,
  foreignPerBase,
  formatScaled,
  rateFromBasePerForeign,
  rateFromForeignPerBase,
  translate,
} from "../../lib/fx";
import { amount } from "../../lib/format";
import { withTrailingBlank as trailingBlank } from "../../lib/lineKeys";
import {
  PRO_FORMA_TEMPLATE,
  layoutChoices,
  reportLayoutsPath,
  tradeTemplateKey,
  usePrintTemplates,
} from "../../lib/printTemplates";
import { POSTING_DATE_INFO, today } from "../../lib/period";
import { selectAfterPost } from "../../lib/selectAfterPost";
import { glAdvancedApi } from "../../api/glAdvanced";
import {
  changeLineType,
  formOf,
  formProblem,
  lineProblem,
  formIssues,
  postProblem,
  chargeUnassigned,
  inputOf,
  isBlankLine,
  withSavedLineDiscounts,
  itemUomOptions,
  newForm,
  newCharge,
  newFixedAssetTarget,
  newLine,
  nextLineNo,
  postedPath,
  PARTY_DEFAULTED,
  type DocExtra,
  type DocForm,
  type DocType,
  type LineForm,
} from "../../lib/trade";
import { useLoad } from "../../lib/useLoad";
import { notifyDataChanged } from "../../lib/dataChanged";
import { DocumentPage } from "../../templates/DocumentPage";
import { PrintPreviewDialog, type InvoicePrintKind } from "../../templates/parts/PrintPreviewDialog";
import { CellChoice, CellLookup, CellText, useNewCardList } from "../../templates/parts/Cells";
import type { Action } from "../../templates/parts/ActionBar";
import { ConfirmDialog, PostedDialog, postQuestion } from "../../templates/parts/ConfirmDialog";
import { useRunAction } from "../../templates/parts/ErrorDialog";
import { CueTiles, DocumentCheckFactBox, FactBox, FactBoxPane } from "../../templates/parts/FactBox";
import { LinesGrid, useMoreColumns, type LineColumn } from "../../templates/parts/LinesGrid";
import { FastTab } from "../../templates/parts/FastTab";
import { ChoiceField, FieldGrid, LookupField, SwitchField, TextField } from "../../templates/parts/Field";
import { SeriesNoField } from "../../templates/parts/SeriesNoField";
import type { SaveState } from "../../templates/parts/PageHeader";
import { greyed } from "../gl/accountActions";
import { PartyDetailsFactBox, usePartyBalance } from "../ledgers/PartyStatistics";
import { PostingPreviewDialog, type PostingPreview } from "../gl/PostingPreviewDialog";
import { CopyDocumentDialog } from "./CopyDocumentDialog";
import { SelectItemsDialog, type SelectedItemPick } from "./SelectItemsDialog";
import { foundationApi } from "../../api/foundation";
import { SAVE_DELAY_MS, useIdleCheck } from "../../lib/autosave";

const useStyles = makeStyles({
  detail: {
    display: "grid",
    gridTemplateColumns: "auto 1fr",
    columnGap: tokens.spacingHorizontalL,
    rowGap: tokens.spacingVerticalXS,
    fontSize: tokens.fontSizeBase300,
  },
  detailLabel: { color: tokens.colorNeutralForeground2 },
  rateHint: { color: tokens.colorNeutralForeground3, whiteSpace: "nowrap" },
  detailValue: { textAlign: "right" },
  unfavorable: { color: tokens.colorPaletteRedForeground1, fontWeight: tokens.fontWeightSemibold },
  assignCell: { display: "block", width: "100%", textAlign: "right", paddingRight: tokens.spacingHorizontalS },
});

export function tradePostingPreview(p: TradePreview, partyLedger: string): PostingPreview {
  const related = [
    { table: "G/L Entry", count: p.gl_effects.lines.length },
    { table: partyLedger, count: 1 },
    { table: "VAT Entry", count: p.posted.vat_entry_ids.length },
    { table: "Item Ledger Entry", count: p.posted.item_entries.length },
  ].filter((r) => r.count > 0);
  return { effects: p.gl_effects, related };
}

export function TradeDocumentPage(props: { type: DocType }) {
  const t = props.type;
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "", no = "new" } = useParams();
  const [searchParams] = useSearchParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const isNew = no === "new";
  const partyKind = t.side === "sales" ? "customer" : "vendor";

  const loaded = useLoad(
    () =>
      Promise.all([
        isNew ? Promise.resolve(null) : tradeApi.draft(book, t.side, Number(no)),
        arApApi.parties(book, partyKind),
        glApi.accounts(book),
        inventoryApi.items(book).catch(() => []),
        inventoryApi.locations(book).catch(() => []),
        taxApi.vatGroups(book, "prod").catch(() => []),
        taxApi.vatGroups(book, "bus").catch(() => []),
        glApi.currencies(book),
        foundationApi.reasonCodes(book).catch(() => []),
        inventoryApi.chargeTypes(book).catch(() => []),
      ]),
    [book, no],
  );

  const [draftNo, setDraftNo] = useState<number | null>(isNew ? null : Number(no));
  const [form, setForm] = useState<DocForm | null>(null);
  const [selected, setSelected] = useState<number | null>(null);
  const [save, setSave] = useState<SaveState | undefined>(isNew ? undefined : "saved");
  const [problem, setProblem] = useState<string | null>(null);
  const [totalsError, setTotalsError] = useState<string | null>(null);
  const [postedDone, setPostedDone] = useState<{ posted_no: number; document_no: string } | null>(null);
  const postedAway = useRef(false);
  const pendingPrice = useRef<Map<number, string>>(new Map());
  const [error, setError] = useState<string | null>(null);
  const [totals, setTotals] = useState<TradePreview | null>(null);
  const [discountPctDraft, setDiscountPctDraft] = useState<string | null>(null);
  const savedDoc = useRef<TradeDoc | null>(null);
  const [statsOpen, setStatsOpen] = useState(false);
  const [confirm, setConfirm] = useState<"post" | "postNew" | "delete" | "preview" | "selectItems" | null>(null);
  const [vatSwitch, setVatSwitch] = useState<boolean | null>(null);
  const moreCols = useMoreColumns("trade");
  const runner = useRunAction();
  const busy = runner.busy;
  const [working, setWorking] = useState<string[] | null>(null);
  const [copying, setCopying] = useState(false);
  const [assigning, setAssigning] = useState<number | null>(null);
  const [printing, setPrinting] = useState<"draft" | "pro_forma" | null>(null);
  const layouts = usePrintTemplates(book);
  const masters = useLoad(
    () =>
      Promise.all([
        foundationApi.paymentTerms(book).catch(() => []),
        arApApi.paymentMethods(book).catch(() => []),
        arApApi.postingGroups(book, partyKind).catch(() => []),
        tradeApi.shipping(book, t.side).catch(() => null),
        foundationApi.returnReasons(book).catch(() => []),
      ]),
    [book],
  );
  const faMasters = useLoad(
    () => Promise.all([assetsApi.assets(book).catch(() => []), assetsApi.deprBooks(book).catch(() => [])]),
    [book],
  );
  const [testReport, setTestReport] = useState<PrePostTestReport | null>(null);
  const [moveTo, setMoveTo] = useState<string | null>(null);
  const [moved, setMoved] = useState<number | null>(null);
  const [showApprovals, setShowApprovals] = useState(false);
  const [emailing, setEmailing] = useState(false);
  const [factKey, setFactKey] = useState(0);
  const [notice, setNotice] = useState<string | null>(null);
  const timer = useRef<number | undefined>(undefined);
  const queue = useRef<Promise<void>>(Promise.resolve());
  const latest = useRef<DocForm | null>(null);
  const savedNo = useRef<number | null>(draftNo);
  const draftVersion = useRef<number | undefined>(undefined);
  const savedLines = useRef<Map<number, LineForm>>(new Map());
  const dirty = useRef(false);
  const submitted = useRef<DocForm | null>(null);
  const [totalsTick, setTotalsTick] = useState(0);

  useEffect(() => {
    if (!loaded.data) return;
    const [draft, partyList, , , locationList, , , currencies] = loaded.data;
    const usable = locationList.filter((x) => !x.blocked && !x.in_transit);
    const firstLocation = usable.length === 1 ? usable[0].id : null;
    if (draft && (draft.document.status === "posted" || draft.document.status === "cancelled")) {
      postedAway.current = true;
      const no = draft.draft_no;
      void tradeApi
        .posted(book, t.side, t.kind)
        .then((rows) => rows.find((r) => r.source_draft === no))
        .catch(() => undefined)
        .then((hit) =>
          navigate(
            hit ? `${bookPath}/${postedPath(t)}/${hit.posted_no}` : `${bookPath}/${postedPath(t)}`,
            { replace: true },
          ),
        );
      return;
    }
    const f = draft ? formOf(draft.document) : newForm(t.side, t.kind, today(), currencies.base_currency);
    if (!draft) {
      const qParty = searchParams.get("party");
      if (qParty) {
        const p = partyList.find((x) => x.system_id === Number(qParty));
        if (p) {
          f.party = p.system_id;
          if (p.default_currency) f.currency = p.default_currency;
          f.extra = { ...f.extra, salesperson_code: activeSalesperson(p.salesperson_code), contact: p.contact ?? null };
        }
      }
    }
    if (f.lines.length === 0) f.lines = [newLine(10000)];
    else if (!isBlankLine(f.lines[f.lines.length - 1]))
      f.lines = [...f.lines, changeLineType(newLine(nextLineNo(f.lines)), f.lines[f.lines.length - 1].type, firstLocation)];
    latest.current = f;
    setForm(f);
    setSelected(f.lines[0]?.line_no ?? null);
    savedLines.current = new Map(f.lines.filter((l) => !isBlankLine(l)).map((l) => [l.line_no, l]));
    submitted.current = draft ? f : null;
    if (draft) {
      draftVersion.current = draft.version;
      savedDoc.current = draft.document;
      void refreshTotals(f, draft.document);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [loaded.data]);

  const refreshTotals = async (f: DocForm, saved?: TradeDoc) => {
    if (postedAway.current || formProblem(f, t.party) !== null) return;
    if (inputOf(f).lines.length === 0) {
      setTotals(null);
      setTotalsError(null);
      return;
    }
    try {
      setTotals(await tradeApi.preview(book, t.side, withSavedLineDiscounts(inputOf(f), saved ?? savedDoc.current), savedNo.current));
      setTotalsError(null);
    } catch (e) {
      setTotals(null);
      setTotalsError(e instanceof Error ? e.message : String(e));
    }
  };

  const saveNow = () => {
    window.clearTimeout(timer.current);
    queue.current = queue.current.then(async () => {
      dirty.current = false;
      const f0 = latest.current;
      if (!f0) return;
      const heldLines = f0.lines.filter((l) => !isBlankLine(l) && lineProblem(l) !== null);
      const f: DocForm =
        heldLines.length === 0
          ? f0
          : {
              ...f0,
              lines: f0.lines.flatMap((l) => {
                if (isBlankLine(l) || lineProblem(l) === null) return [l];
                const kept = savedLines.current.get(l.line_no);
                return kept ? [kept] : [];
              }),
            };
      const held = heldLines.length > 0;
      const why = formProblem(f, t.party);
      setProblem(why ?? (held ? `Line ${heldLines[0].line_no}: ${lineProblem(heldLines[0])}` : null));
      if (why) {
        setSave("error");
        return;
      }
      setSave("saving");
      try {
        const body = inputOf(f);
        if (savedNo.current === null && body.lines.length === 0 && !held) {
          setSave("saved");
          return;
        }
        let row: DraftRow;
        let created = false;
        if (savedNo.current === null) {
          row = await tradeApi.createDraft(book, t.side, body);
          if (t.kind === "invoice") row = await tradeApi.applyPaymentTerms(book, t.side, row.draft_no);
          created = true;
          savedNo.current = row.draft_no;
          draftVersion.current = row.version;
          setDraftNo(row.draft_no);
          if (window.location.pathname === `${bookPath}/${t.path}/new`)
            window.history.replaceState(window.history.state, "", `${bookPath}/${t.path}/${row.draft_no}`);
        } else {
          row = await tradeApi.updateDraft(book, t.side, savedNo.current, {
            ...body,
            ...(draftVersion.current !== undefined ? { expected_version: draftVersion.current } : {}),
          });
          draftVersion.current = row.version;
        }
        if (body.manual_invoice_discount) {
          row = (await tradeApi.manualInvoiceDiscount(book, t.side, row.draft_no, body.manual_invoice_discount)).draft;
          draftVersion.current = row.version;
        }
        savedDoc.current = row.document;
        savedLines.current = new Map(f.lines.filter((l) => !isBlankLine(l)).map((l) => [l.line_no, l]));
        submitted.current = f;
        const settled = held ? "error" : "saved";
        const current = latest.current;
        const serverDue = created && current && current.due_date === f.due_date && row.document.due_date !== f.due_date;
        if (current && (current.document_no.trim() === "" || serverDue)) {
          const numbered = {
            ...current,
            document_no: current.document_no.trim() === "" ? row.document.document_no : current.document_no,
            due_date: serverDue ? row.document.due_date : current.due_date,
          };
          latest.current = numbered;
          setForm(numbered);
          setSave(current === f0 ? settled : "saving");
        } else {
          setSave(latest.current === f0 ? settled : "saving");
        }
        setError(null);
        setTotalsTick((n) => n + 1);
        for (const [no, price] of [...pendingPrice.current]) {
          const now = latest.current?.lines.find((x) => x.line_no === no);
          if (!now || now.unit_price !== price) pendingPrice.current.delete(no);
          else if (savedLines.current.has(no)) window.setTimeout(() => priceFromServer(no), 0);
        }
      } catch (e) {
        setSave("error");
        setError(e instanceof Error ? e.message : String(e));
      }
    });
    return queue.current;
  };

  const repriceForVat = async () => {
    const v = vatSwitch;
    setVatSwitch(null);
    if (v === null) return;
    try {
      await saveNow();
      const no = savedNo.current;
      const base = latest.current;
      if (no === null || !base) return;
      const calc = await tradeApi.calculate(book, t.side, no);
      const byLine = new Map(calc.lines.map((l) => [l.line_no, l.amounts]));
      const lines = base.lines.map((l) => {
        const a = byLine.get(l.line_no);
        if (!a || l.type === "comment" || !isDecimal(l.unit_price) || !isDecimal(a.net) || !isDecimal(a.vat)) return l;
        if (/^-?0*(\.0*)?$/.test(a.net) || /^-?0*(\.0*)?$/.test(a.vat)) return l;
        const gross = sumDecimals([a.net, a.vat]);
        const unit_price = v ? scaleByRatio(l.unit_price, gross, a.net) : scaleByRatio(l.unit_price, a.net, gross);
        return { ...l, unit_price };
      });
      change({ ...base, prices_include_vat: v, lines });
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    }
  };

  const change = (next: DocForm) => {
    dirty.current = true;
    latest.current = next;
    setForm(next);
    setSave("saving");
    window.clearTimeout(timer.current);
    timer.current = window.setTimeout(() => void saveNow(), SAVE_DELAY_MS);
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
  useIdleCheck(
    () => {
      const f = submitted.current;
      if (f) void refreshTotals(f, savedDoc.current ?? undefined);
    },
    save !== "saving" && totalsTick > 0,
    [totalsTick],
  );

  const tradeSetup = useLoad(() => setupApi.tradeSetup(book, t.side).catch(() => null), [book, t.side]);
  const company = useLoad(() => setupApi.company(book).catch(() => null), [book]);
  const [taxCalc, setTaxCalc] = useState<{ lines: TaxTypeTotal[] | null; error: string | null }>({ lines: null, error: null });
  useEffect(() => {
    if (!statsOpen || draftNo === null) return;
    let alive = true;
    tradeApi
      .calculate(book, t.side, draftNo)
      .then((c) => alive && setTaxCalc({ lines: c.tax_totals, error: null }))
      .catch((e: unknown) => alive && setTaxCalc({ lines: null, error: e instanceof Error ? e.message : String(e) }));
    return () => {
      alive = false;
    };
  }, [book, statsOpen, draftNo, totals]);

  const partyId = form?.party ?? null;
  const balance = usePartyBalance(book, partyKind, partyId);

  const salespeople = useLoad(() => arApApi.salespeople(book).catch(() => []), [book]);
  const activeSalesperson = (code: string | null | undefined) => {
    if (!code) return null;
    if (!salespeople.data) return code;
    const sp = salespeople.data.find((x) => x.code === code);
    return sp && !sp.blocked ? code : null;
  };

  const openEntries = useLoad(
    () =>
      partyId === null || t.kind !== "credit_memo"
        ? Promise.resolve([])
        : arApApi.entries(book, partyKind, { kind: partyKind, party_id: partyId, open: true }).catch(() => []),
    [book, partyId, t.kind, partyKind],
  );

  const stock = useLoad(
    () => inventoryReportsApi.availability(book).catch(() => []),
    [book],
  );
  const lineItemId = (() => {
    const l = form?.lines.find((x) => x.line_no === selected);
    return l?.type === "item" ? l.item : null;
  })();
  const lineStats = useLoad(
    () => (lineItemId === null ? Promise.resolve(null) : inventoryApi.itemStats(book, lineItemId).catch(() => null)),
    [book, lineItemId],
  );
  const history = useLoad(async () => {
    if (partyId === null) return null;
    const count = async (p: Promise<{ party?: number; document?: { party: number } }[]>) => {
      try {
        return (await p).filter((d) => (d.document?.party ?? d.party) === partyId).length;
      } catch {
        return null;
      }
    };
    const [inv, cm, pinv, pcm] = await Promise.all([
      count(tradeApi.drafts(book, t.side, "invoice")),
      count(tradeApi.drafts(book, t.side, "credit_memo")),
      count(tradeApi.posted(book, t.side, "invoice")),
      count(tradeApi.posted(book, t.side, "credit_memo")),
    ]);
    return { inv, cm, pinv, pcm };
  }, [book, partyId, t.side]);
  const baseCurrency = loaded.data?.[7].base_currency ?? null;
  const parallels = useLoad(() => glApi.parallelCurrencies(book), [book]);
  const parallel = parallels.data?.parallel[0] ?? null;
  const parallelDate =
    parallel?.date === "document_date" ? form?.document_date || form?.posting_date : form?.posting_date;
  const parallelBoard = useLoad<RatesList | null>(
    () => (parallel && parallelDate ? setupApi.rates(book, parallelDate) : Promise.resolve(null)),
    [book, parallel?.currency, parallelDate],
  );
  const docForeign = form !== null && baseCurrency !== null && form.currency !== baseCurrency;
  const docBoard = useLoad<RatesList | null>(
    () => (docForeign && form?.posting_date ? setupApi.rates(book, form.posting_date) : Promise.resolve(null)),
    [book, docForeign, form?.posting_date],
  );
  const [rateTyping, setRateTyping] = useState<Record<string, string>>({});

  const [, , , , locations = [], vatProdGroups = [], vatBusGroups = [], , reasons = [], chargeTypes = []] = loaded.data ?? [];
  const partyCards = useNewCardList<Party>(loaded.data?.[1], () => arApApi.parties(book, partyKind));
  const accountCards = useNewCardList<GlAccount>(loaded.data?.[2], () => glApi.accounts(book));
  const itemCards = useNewCardList<Item>(loaded.data?.[3], () => inventoryApi.items(book));
  const parties = partyCards.list;
  const [paymentTerms = [], paymentMethods = [], postingGroupList = [], shippingCatalog = null, returnReasons = []] =
    masters.data ?? [];
  const partyPostingGroups = postingGroupList.filter((g) => g.kind === partyKind);
  const deferralTemplates = useLoad(() => glAdvancedApi.deferralTemplates(book).catch(() => []), [book]).data ?? [];
  const controlText = (accId: number | null | undefined) => {
    const a = accounts.find((x) => x.id === accId);
    return a ? `${a.code} · ${a.name}` : "";
  };
  const vatBusChoices = vatBusGroups
    .filter((g) => !g.blocked)
    .map((g) => ({ value: g.code, text: g.description ? `${g.code} · ${g.description}` : g.code }));
  const shippingAgents = shippingCatalog ? Object.values(shippingCatalog.agents) : [];
  const agentServices = (agent: string | null | undefined) =>
    agent && shippingCatalog?.services[agent] ? Object.values(shippingCatalog.services[agent]) : [];
  const accounts = accountCards.list;
  const items = itemCards.list;

  const newParty = () => partyCards.openNew(`${bookPath}/${t.side === "sales" ? "customers/new" : "vendors/new"}`);
  const newAccount = () => accountCards.openNew(`${bookPath}/gl/accounts/new`);
  const newItem = () => itemCards.openNew(`${bookPath}/inventory/items/new`);
  const partyById = new Map<number, Party>(parties.map((p) => [p.system_id, p]));
  const tableRate = (board: RatesList | null, currency: string) => board?.rates.find((r) => r.currency === currency);
  const postable = filterAccounts(accounts);
  const directAll = filterAccountOptions(accounts, { directOnly: true });
  const glClassFiltered = filterAccountOptions(accounts, {
    directOnly: true,
    classes: t.side === "sales" ? ACCT_CLASSES.salesLine : ACCT_CLASSES.purchaseLine,
  });
  const accountHeaders = ACCOUNT_LOOKUP_HEADERS;
  const glLineAccountOptions = withAccountColumns(glClassFiltered.length > 0 ? glClassFiltered : directAll, accounts);
  const itemClassFiltered = filterAccountOptions(accounts, {
    classes: t.side === "sales" ? ACCT_CLASSES.revenue : ACCT_CLASSES.purchaseLine,
  });
  const itemAccountOptions = withAccountColumns(
    itemClassFiltered.length > 0 ? itemClassFiltered : filterAccountOptions(accounts),
    accounts,
  );
  const itemOptions = items
    .filter((i) => !i.blocked)
    .map((i) => ({
      id: i.id,
      code: i.code,
      name: i.name,
      extra: [i.base_uom, amount(t.side === "sales" ? (i.unit_price ?? "0") : i.standard_cost)],
    }));
  const itemHeaders = ["No.", "Description", "Base Unit of Measure", t.side === "sales" ? "Unit Price" : "Unit Cost"];
  const locationOptions = locations
    .filter((l) => !l.blocked && !l.in_transit)
    .map((l) => ({ id: l.id, code: l.code, name: l.name }));
  const vatOptions = [
    { id: "", code: "", name: "" },
    ...vatProdGroups.filter((g) => !g.blocked).map((g) => ({ id: g.code, code: g.code, name: g.description })),
  ];

  if (!form) {
    return (
      <DocumentPage
        caption={t.card}
        title=""
        loading={loaded.loading || !loaded.error}
        error={loaded.error}
        header={null}
        lines={null}
      />
    );
  }

  const party = form.party !== null ? partyById.get(form.party) : undefined;
  const usableLocs = locations.filter((x) => !x.blocked && !x.in_transit);
  const companyLoc = company.data?.default_location ?? null;
  const defaultLocId =
    companyLoc !== null && usableLocs.some((x) => x.id === companyLoc)
      ? companyLoc
      : usableLocs.length === 1
        ? usableLocs[0].id
        : null;

  const rateField = (currency: string, kind: "parallel" | "document") => {
    const row = tableRate((kind === "parallel" ? parallelBoard.data : docBoard.data) ?? null, currency);
    const fixed = form.rates[currency];
    const show = kind === "parallel" ? foreignPerBase : basePerForeign;
    const parse = kind === "parallel" ? rateFromForeignPerBase : rateFromBasePerForeign;
    const typing = rateTyping[currency];
    const tableText = row ? show(row.rate) : "";
    const withoutFixed = () => {
      const rest = { ...form.rates };
      delete rest[currency];
      return rest;
    };
    return (
      <TextField
        key={`rate-${currency}`}
        label={`Exchange Rate (${currency})`}
        title={kind === "parallel" ? `${currency} per 1 ${baseCurrency}` : `${baseCurrency} per 1 ${currency}`}
        number
        value={typing ?? (fixed ? show(fixed) : tableText)}
        invalid={typing !== undefined && typing.trim() !== "" && parse(typing) === null}
        onChange={(v) => {
          setRateTyping((m) => ({ ...m, [currency]: v }));
          const pair = parse(v);
          if (pair) change({ ...form, rates: { ...form.rates, [currency]: pair } });
        }}
        onCommit={() => {
          if (typing !== undefined && typing.trim() === "" && fixed) change({ ...form, rates: withoutFixed() });
          setRateTyping((m) => {
            const rest = { ...m };
            delete rest[currency];
            return rest;
          });
        }}
        contentAfter={
          fixed ? (
            <Button
              appearance="transparent"
              size="small"
              icon={<ArrowResetRegular />}
              title={row ? `Use the rate table: ${tableText} (from ${row.valid_from})` : "Use the rate table"}
              onClick={() => change({ ...form, rates: withoutFixed() })}
            >
              Manual
            </Button>
          ) : (
            <Text
              size={200}
              className={s.rateHint}
              title={
                row
                  ? `Rate table, valid from ${row.valid_from} (${typeof row.source === "string" ? row.source : "downloaded"})`
                  : undefined
              }
            >
              {row ? "Rate table" : "No rate"}
            </Text>
          )
        }
      />
    );
  };
  const appliesTypes: { value: CvDocType | ""; text: string }[] = [
    { value: "", text: "" },
    { value: "payment", text: "Payment" },
    { value: "invoice", text: "Invoice" },
    { value: "credit_memo", text: "Credit Memo" },
    { value: "finance_charge_memo", text: "Finance Charge Memo" },
    { value: "reminder", text: "Reminder" },
    { value: "refund", text: "Refund" },
  ];
  const appliesTypeText = (v: CvDocType | null | undefined) => appliesTypes.find((x) => x.value === (v ?? ""))?.text ?? "";
  const appliesType = (form.extra.applies_to_doc_type ?? null) as CvDocType | null;
  const appliesNo = (form.extra.applies_to_doc_no ?? null) as string | null;
  const appliesOptions = (openEntries.data ?? [])
    .filter((e) => e.doc_type !== null && (appliesType === null || e.doc_type === appliesType))
    .map((e) => ({
      id: `${e.doc_type}|${e.document_no}`,
      code: e.document_no,
      name: appliesTypeText(e.doc_type),
      extra: [e.posting_date, e.due_date ?? "", e.original_foreign.currency, amount(e.remaining_foreign)],
    }));
  const appliesFields = () => (
    <>
      <ChoiceField
        label="Applies-to Doc. Type"
        value={appliesType ?? ""}
        choices={appliesTypes}
        onChange={(v) => setExtra({ applies_to_doc_type: v === "" ? null : (v as CvDocType), applies_to_doc_no: null })}
      />
      <LookupField
        label="Applies-to Doc. No."
        display="code"
        headers={["Document No.", "Document Type", "Posting Date", "Due Date", "Currency Code", "Remaining Amount"]}
        listTitle={`Apply ${t.party} Entries`}
        options={appliesOptions}
        value={appliesType && appliesNo ? `${appliesType}|${appliesNo}` : null}
        onPick={(id) => {
          const [type, ...rest] = String(id).split("|");
          setExtra({ applies_to_doc_type: type as CvDocType, applies_to_doc_no: rest.join("|") });
        }}
        onClear={() => setExtra({ applies_to_doc_no: null })}
      />
    </>
  );
  const effectiveRate = (currency: string, board: RatesList | null): RatePair | null =>
    form.rates[currency] ?? tableRate(board, currency)?.rate ?? null;
  const parallelShown = parallel !== null && parallel.currency !== form.currency;
  const parallelRate = parallelShown ? effectiveRate(parallel.currency, parallelBoard.data ?? null) : null;
  const docRate = docForeign ? effectiveRate(form.currency, docBoard.data ?? null) : null;
  const inParallel = (value: string | undefined) =>
    parallel && parallelRate && value !== undefined && (!docForeign || docRate)
      ? translate(value, docRate, parallelRate, parallel.decimals)
      : null;
  const subtotal = sumDecimals(
    form.lines.filter((l) => !isBlankLine(l)).map((l) => lineAmount(l.quantity || "0", l.unit_price || "0", l.discount_pct || "0")),
  );
  const discountPct =
    discountPctDraft ??
    (form.invoice_discount.trim() !== "" && isDecimal(form.invoice_discount)
      ? percentOf(form.invoice_discount, subtotal)
      : "0");
  const parallelNet = inParallel(totals?.total_net);
  const parallelVat = inParallel(totals?.total_vat);
  const defaultItemAccountId =
    postable.find((a) => (t.side === "sales" ? a.class === "revenue" : a.class === "expense"))?.id ??
    postable[0]?.id ??
    null;

  const withTrailingBlank = (lines: LineForm[]): LineForm[] =>
    trailingBlank(lines, isBlankLine, (ls) =>
      ls.length === 0 ? newLine(10000) : changeLineType(newLine(nextLineNo(ls)), ls[ls.length - 1].type, defaultLocId),
    );
  const defaultPrice = (item: Item | undefined): string | undefined =>
    t.side === "purchase" ? item?.standard_cost || undefined : item?.unit_price || undefined;

  const live = () => latest.current ?? form;
  const setLine = (lineNo: number, patch: Partial<LineForm>) => {
    const cur = live();
    const nextLines = cur.lines.map((l) => (l.line_no === lineNo ? { ...l, ...patch } : l));
    change({ ...cur, lines: withTrailingBlank(nextLines) });
  };
  const addLine = () => {
    const lines = withTrailingBlank(form.lines);
    if (lines !== form.lines) change({ ...form, lines });
    setSelected(lines[lines.length - 1].line_no);
  };
  const duplicateLine = (rowIndex?: number) => {
    const src = rowIndex !== undefined ? form.lines[rowIndex] : form.lines.find((l) => l.line_no === selected);
    if (!src) return;
    const n = nextLineNo(form.lines);
    const copy: LineForm = { ...src, line_no: n };
    const nonBlank = form.lines.filter((l, i) => !(i === form.lines.length - 1 && isBlankLine(l)));
    change({ ...form, lines: withTrailingBlank([...nonBlank, copy]) });
    setSelected(n);
  };
  const deleteLine = (rowIndex?: number) => {
    const targetNo = rowIndex !== undefined ? form.lines[rowIndex]?.line_no ?? null : selected;
    if (targetNo === null) return;
    const lines = form.lines.filter((l) => l.line_no !== targetNo);
    const kept = lines.length ? lines : [newLine(10000)];
    change({ ...form, lines: kept });
    setSelected(kept[0]?.line_no ?? null);
  };
  const pickParty = (id: number) => {
    const p = partyById.get(id);
    const next = {
      ...form,
      party: id,
      extra: {
        ...Object.fromEntries(Object.entries(form.extra).filter(([k]) => !PARTY_DEFAULTED.includes(k as never))),
        contact: p?.contact?.trim() || null,
        salesperson_code: activeSalesperson(p?.salesperson_code),
        phone: p?.phone_no?.trim() || null,
        email: p?.email?.trim() || null,
      },
      currency: p?.default_currency ?? form.currency,
    };
    change(next);
    dueFromServer(next);
  };
  const itemUomList = (itemId: number | null) => {
    const item = itemId !== null ? items.find((i) => i.id === itemId) : undefined;
    return item ? itemUomOptions(item) : [];
  };
  const pickItem = (l: LineForm, id: number) => {
    const item = items.find((i) => i.id === id);
    const prevAccount = live().lines.find((x) => x.account !== null)?.account ?? defaultItemAccountId;
    const measure = (v: string | undefined) => (v && !/^-?0*(\.0*)?$/.test(v) ? v : null);
    setLine(l.line_no, {
      item: id,
      ...(id !== l.item && item
        ? {
            extra: {
              ...l.extra,
              gross_weight: measure(item.gross_weight),
              net_weight: measure(item.net_weight),
              unit_volume: measure(item.unit_volume),
            },
          }
        : {}),
      uom: item?.base_uom ?? l.uom,
      description: id === l.item ? l.description : (item?.name ?? ""),
      location: l.location ?? defaultLocId,
      vat_prod_group: id !== l.item && item ? (item.vat_prod_group ?? null) : l.vat_prod_group,
      account: l.account ?? prevAccount,
      unit_price:
        id !== l.item && (l.unit_price === "0" || l.unit_price === "") ? (defaultPrice(item) ?? l.unit_price) : l.unit_price,
    });
    if (id !== l.item) priceFromServer(l.line_no);
  };
  const priceFromServer = (lineNo: number) => {
    const cur = live();
    const line = cur.lines.find((x) => x.line_no === lineNo);
    if (!line) return;
    if (formProblem(cur, t.party) !== null || lineProblem(line) !== null) {
      pendingPrice.current.set(lineNo, line.unit_price);
      return;
    }
    pendingPrice.current.delete(lineNo);
    void run(async () => {
      const n = await savedDraft();
      refreshFrom((await tradeApi.applyPricing(book, t.side, n, lineNo)).draft);
    }, "The price can't be found");
  };
  const chargeOptions = chargeTypes.filter((c) => !c.blocked).map((c) => ({ id: c.code, code: c.code, name: c.name }));
  const pickCharge = (l: LineForm, code: string) => {
    const ct = chargeTypes.find((c) => c.code === code);
    const prevAccount =
      live().lines.find((x) => x.type === "charge_item" && x.account !== null)?.account ?? defaultItemAccountId;
    setLine(l.line_no, {
      charge: { ...(l.charge ?? newCharge()), code },
      description: code === l.charge?.code ? l.description : (ct?.name ?? l.description),
      account: l.account ?? prevAccount,
    });
  };
  const pickGlAccount = (l: LineForm, id: number) => {
    const acc = postable.find((a) => a.id === id);
    setLine(l.line_no, {
      account: id,
      description: id === l.account ? l.description : (acc?.name ?? ""),
      vat_prod_group: id !== l.account && acc?.vat_prod_group ? acc.vat_prod_group : l.vat_prod_group,
    });
  };
  const addSelectedItems = (picks: SelectedItemPick[]) => {
    if (picks.length === 0) return;
    const existing = form.lines.filter((l) => !isBlankLine(l));
    let nextNo = nextLineNo(existing);
    const prevAccount = existing.find((x) => x.account !== null)?.account ?? defaultItemAccountId;
    const added: LineForm[] = picks.map(({ item, quantity }) => {
      const row: LineForm = {
        ...newLine(nextNo),
        type: "item",
        item: item.id,
        uom: item.base_uom,
        description: item.name,
        location: defaultLocId,
        quantity,
        unit_price: defaultPrice(item) ?? "0",
        vat_prod_group: item.vat_prod_group ?? null,
        account: prevAccount,
      };
      nextNo += 10000;
      return row;
    });
    change({ ...form, lines: withTrailingBlank([...existing, ...added]) });
    setSelected(added[0].line_no);
  };
  const copyCellAbove = (rowIndex: number, _colIndex: number, ariaLabel: string) => {
    const above = form.lines[rowIndex - 1];
    const target = form.lines[rowIndex];
    if (!above || !target) return;
    const key = ariaLabel.toLowerCase();
    if (key.includes("type")) setLine(target.line_no, { type: above.type });
    else if (key === "no.") {
      if (above.type === "item" && above.item !== null) pickItem({ ...target, type: "item" }, above.item);
      else if (above.type === "gl_account" && above.account !== null) pickGlAccount({ ...target, type: "gl_account" }, above.account);
    } else if (key.includes("description")) setLine(target.line_no, { description: above.description });
    else if (key.includes("location")) setLine(target.line_no, { location: above.location });
    else if (key.includes("quantity")) setLine(target.line_no, { quantity: above.quantity });
    else if (key.includes("unit of measure")) setLine(target.line_no, { uom: above.uom });
    else if (key.includes("price") || key.includes("cost")) setLine(target.line_no, { unit_price: above.unit_price });
    else if (key.includes("discount")) setLine(target.line_no, { discount_pct: above.discount_pct });
    else if (key.includes("vat")) setLine(target.line_no, { vat_prod_group: above.vat_prod_group });
    else if (key.includes("g/l account")) setLine(target.line_no, { account: above.account });
  };
  const refreshFrom = (row: DraftRow) => {
    const refreshed = formOf(row.document);
    draftVersion.current = row.version;
    latest.current = refreshed;
    savedDoc.current = row.document;
    savedLines.current = new Map(refreshed.lines.map((l) => [l.line_no, l]));
    submitted.current = refreshed;
    setForm({ ...refreshed, lines: withTrailingBlank(refreshed.lines) });
    void refreshTotals(refreshed, row.document);
  };
  const savedDraft = async (): Promise<number> => {
    await saveNow();
    await queue.current;
    if (savedNo.current === null) {
      const f = latest.current;
      const why = f ? formProblem(f, t.party) : null;
      throw new Error(why ?? "Add at least one line first.");
    }
    return savedNo.current;
  };
  const calcInvoiceDiscount = () =>
    run(async () => {
      const n = await savedDraft();
      const res = await tradeApi.applyInvoiceDiscount(book, t.side, n);
      refreshFrom(res.draft);
      const d = res.discount;
      setNotice(
        /[1-9]/.test(d.discount_amount)
          ? `Invoice discount ${d.discount_pct}% on ${amount(d.eligible_base)} = ${amount(d.discount_amount)}.`
          : `No invoice discount applies to this ${t.party.toLowerCase()} for ${amount(d.eligible_base)}.`,
      );
    }, "The invoice discount can't be calculated");
  const getPrice = () =>
    run(async () => {
      const n = await savedDraft();
      refreshFrom((await tradeApi.applyPricing(book, t.side, n)).draft);
      setNotice("Prices and line discounts were updated from the price lists.");
    }, "Prices can't be updated");
  const runTestReport = () =>
    run(async () => {
      const n = await savedDraft();
      setTestReport(await tradeApi.testPost(book, t.side, n));
    }, "The test report can't be run");
  const explodeBom = () =>
    run(async () => {
      if (!selectedLine || selectedLine.type !== "item" || selectedLine.item === null) throw new Error("Select an item line first.");
      const n = await savedDraft();
      refreshFrom((await tradeApi.explodeBom(book, t.side, n, selectedLine.line_no)).draft);
    }, "The BOM can't be exploded");
  const moveNegativeLines = (docNo: string) =>
    run(async () => {
      const n = await savedDraft();
      const res = await tradeApi.moveNegativeLines(book, t.side, n, docNo.trim());
      refreshFrom(await tradeApi.draft(book, t.side, n));
      setMoveTo(null);
      setMoved(res.target_draft_no);
    }, "The negative lines can't be moved");
  const approvalDoc = `${t.side === "sales" ? "sales" : "purchase"}_${t.kind}` as ApprovalDocKind;
  const sendApproval = () =>
    run(async () => {
      await savedDraft();
      await approvalsApi
        .submit(book, {
          doc_type: approvalDoc,
          doc_no: form.document_no.trim(),
          amount: totals?.total_gross ?? "0",
          currency: form.currency,
          due_date: form.due_date || null,
        })
        .catch((e: unknown) => {
          if (e instanceof Error && /no enabled approval workflow/i.test(e.message))
            throw new Error("No approval workflow for this record type is enabled. Set one up in Approval Workflows first.");
          throw e;
        });
      setNotice("An approval request has been sent.");
    }, "The approval request can't be sent");
  const cancelApproval = () =>
    run(async () => {
      await approvalsApi.cancel(book, { doc_type: approvalDoc, doc_no: form.document_no.trim() });
      setNotice("The approval request has been canceled.");
    }, "The approval request can't be canceled");
  const draftPdfName = () => `${noun.replace(" ", "")}-${form.document_no.trim() || "draft"}.pdf`;
  const attachPdf = () =>
    run(async () => {
      const n = await savedDraft();
      const f = await tradeApi.draftPdf(book, n);
      await filesApi.uploadAttachment(book, { trade: { draft: n } }, new File([f.blob], draftPdfName(), { type: "application/pdf" }));
      setFactKey((k) => k + 1);
      setNotice(`${draftPdfName()} has been attached to the document.`);
    }, "The PDF can't be attached");
  const openEmail = () =>
    run(async () => {
      await savedDraft();
      setEmailing(true);
    });
  const setExtra = (patch: DocExtra) => change({ ...form, extra: { ...form.extra, ...patch } });
  const changeDocumentDate = (v: string) => {
    const next = { ...form, document_date: v };
    change(next);
    if (v) dueFromServer(next);
  };
  const parallelOnDocDate = parallel?.date === "document_date";
  const dateInfo = {
    posting: `${POSTING_DATE_INFO}${
      docForeign ? ` The ${form.currency} exchange rate is taken on this date.` : ""
    }${parallel && !parallelOnDocDate ? ` The ${parallel.currency} rate is taken on this date (General Ledger Setup › Rate Date).` : ""} Its default on a new document comes from ${
      t.side === "sales" ? "Sales & Receivables Setup" : "Purchases & Payables Setup"
    } › Default Posting Date.`,
    document: `The date printed on the ${t.kind === "invoice" ? "invoice" : "credit memo"}.${
      t.kind === "invoice" ? " The Due Date is counted from it by the Payment Terms." : ""
    }${parallel && parallelOnDocDate ? ` The ${parallel.currency} rate is taken on this date (General Ledger Setup › Rate Date).` : ""} It does not decide the accounting period.`,
    vat: "The date the VAT is reported on. It decides the VAT return period. It follows the Posting Date unless you change it.",
    due: "The date the payment is due. It is counted from the Document Date by the Payment Terms. You can change it by hand.",
  };
  const dueFromServer = (next: typeof form) => {
    if (t.kind !== "invoice") return;
    if (formProblem(next, t.party) !== null || (savedNo.current === null && next.lines.every(isBlankLine))) return;
    void run(async () => {
      const n = await savedDraft();
      refreshFrom(await tradeApi.applyPaymentTerms(book, t.side, n));
    }, "The due date can't be calculated");
  };
  const pickTerms = (id: number | null) => {
    const next = { ...form, extra: { ...form.extra, payment_terms_id: id } };
    change(next);
    dueFromServer(next);
  };
  const loadRecurringLines = () =>
    run(async () => {
      await saveNow();
      if (savedNo.current === null) throw new Error("Save the draft with a customer or vendor first.");
      const res = await tradeApi.getRecurringLines(book, t.side, savedNo.current);
      if (res.draft) {
        const refreshed = formOf(res.draft.document);
        draftVersion.current = res.draft.version;
        latest.current = refreshed;
        setForm({ ...refreshed, lines: withTrailingBlank(refreshed.lines) });
      }
    });

  const run = (what: () => Promise<void>, failTitle?: string) => {
    setError(null);
    setNotice(null);
    return runner.run(what, failTitle).finally(() => setConfirm(null));
  };
  const post = (andNew: boolean) =>
    run(async () => {
      await saveNow();
      const blocked = latest.current ? postProblem(latest.current, t.party) : null;
      if (blocked) throw new Error(blocked);
      if (savedNo.current === null) throw new Error(problem ?? "The document is not saved yet.");
      const steps = [
        `${noun} ${form?.document_no ?? ""}`.trim(),
        `Posting lines ${form?.lines.filter((l) => !isBlankLine(l)).length ?? 0}`,
        `Posting to ${t.side === "sales" ? "customer" : "vendor"}`,
        "Posting to G/L",
      ];
      setWorking(steps);
      let posted;
      try {
        posted = await tradeApi.postDraft(book, t.side, savedNo.current);
        postedAway.current = !andNew;
      } finally {
        setWorking(null);
      }
      if (andNew) navigate(`${bookPath}/${t.path}/new`, { replace: true });
      else setPostedDone({ posted_no: posted.posted_no, document_no: posted.document_no });
    }, `The ${noun.toLowerCase()} can't be posted`);
  const remove = () =>
    run(async () => {
      window.clearTimeout(timer.current);
      await queue.current;
      if (savedNo.current !== null) await tradeApi.deleteDraft(book, t.side, savedNo.current);
      navigate(`${bookPath}/${t.path}`, { replace: true });
    }, `The ${noun.toLowerCase()} can't be deleted`);
  const printDraft = (which: "draft" | "pro_forma") =>
    run(async () => {
      await saveNow();
      if (savedNo.current === null) throw new Error(problem ?? "The document is not saved yet.");
      setPrinting(which);
    });

  const ready = problem === null && formProblem(form, t.party) === null;
  const ledger = t.side === "sales" ? "Cust. Ledger Entry" : "Vendor Ledger Entry";

  const lineHasNo = (l: LineForm) =>
    l.type === "gl_account"
      ? l.account !== null
      : l.type === "item"
        ? l.item !== null
        : l.type === "fixed_asset"
          ? Boolean(l.fa?.asset_id)
          : Boolean(l.charge?.code);
  const [faAssets, faBooks] = faMasters.data ?? [[], []];
  const faOptions = faAssets
    .filter((a) => !a.budgeted_asset)
    .map((a) => ({ id: a.system_id, code: a.document_no, name: a.name }));
  const faBookOptions = faBooks.map((b) => ({ id: b.system_id, code: b.document_no, name: b.description }));
  const faPostingTypes =
    t.side === "sales"
      ? [{ value: "disposal", text: "Disposal" }]
      : [
          { value: "acquisition_cost", text: "Acquisition Cost" },
          { value: "maintenance", text: "Maintenance" },
        ];
  const pickAsset = (l: LineForm, id: number) => {
    const a = faAssets.find((x) => x.system_id === id);
    const fa = l.fa ?? newFixedAssetTarget(t.side === "sales" ? "disposal" : "acquisition_cost");
    setLine(l.line_no, {
      fa: { ...fa, asset_id: id },
      description: a && (id !== fa.asset_id || l.description.trim() === "") ? a.name : l.description,
    });
  };
  const discProblem = (v: string) =>
    v.trim() !== "" && (v.trim().startsWith("-") || subtractDecimals("100", v).startsWith("-"))
      ? "Line Discount % must be between 0 and 100."
      : null;
  const lineActive = (l: LineForm) => !isBlankLine(l) || l.line_no === selected;
  const zeroText = (v: string) => /^\s*0*(\.0*)?\s*$/.test(v);
  const req = {
    no: (l: LineForm) => l.type !== "comment" && lineActive(l) && !lineHasNo(l),
    desc: (l: LineForm) => lineActive(l) && !lineHasNo(l) && l.description.trim() === "",
    qty: (l: LineForm) => lineHasNo(l) && zeroText(l.quantity),
    price: (l: LineForm) => lineHasNo(l) && zeroText(l.unit_price),
  };
  const columns: LineColumn<LineForm>[] = [
    {
      id: "type",
      header: "Type",
      width: 96,
      render: (l) => (
        <CellChoice
          label="Type"
          value={l.type}
          choices={[
            { value: "comment", text: "Comment" },
            { value: "gl_account", text: "G/L Account" },
            { value: "item", text: "Item" },
            { value: "resource", text: "Resource", disabled: true, hint: "Not available yet" },
            { value: "fixed_asset", text: "Fixed Asset" },
            { value: "charge_item", text: "Charge (Item)" },
            { value: "allocation_account", text: "Allocation Account", disabled: true, hint: "Not available yet" },
          ]}
          onChange={(v) => {
            const next = changeLineType(
              l,
              v as LineForm["type"],
              defaultLocId,
              t.side === "sales" ? "disposal" : "acquisition_cost",
            );
            const itemAcc = live().lines.find((x) => x.type !== "gl_account" && x.account !== null)?.account;
            setLine(l.line_no, v === "charge_item" ? { ...next, account: itemAcc ?? defaultItemAccountId } : next);
          }}
          onFocus={() => setSelected(l.line_no)}
        />
      ),
    },
    {
      id: "no",
      header: "No.",
      width: 116,
      render: (l) =>
        l.type === "fixed_asset" ? (
          <CellLookup
            label="No."
            required={req.no(l)}
            headers={["No.", "Description"]}
            options={faOptions}
            listTitle="Fixed Assets"
            value={l.fa?.asset_id || null}
            onPick={(id) => pickAsset(l, Number(id))}
            onFocus={() => setSelected(l.line_no)}
          />
        ) : l.type === "charge_item" ? (
          <CellLookup
            label="No."
            required={req.no(l)}
            headers={["No.", "Description"]}
            options={chargeOptions}
            value={l.charge?.code ?? null}
            onPick={(id) => pickCharge(l, String(id))}
            onFocus={() => setSelected(l.line_no)}
          />
        ) : l.type === "item" ? (
          <CellLookup
            label="No."
            required={req.no(l)}
            headers={itemHeaders}
            options={itemOptions}
            listTitle="Items"
            onNew={newItem}
            value={l.item}
            onPick={(id) => pickItem(l, Number(id))}
            onFocus={() => setSelected(l.line_no)}
          />
        ) : (
          <CellLookup
            label="No."
            required={req.no(l)}
            headers={accountHeaders}
            options={glLineAccountOptions}
            listTitle="G/L Accounts"
            onNew={newAccount}
            value={l.account}
            onPick={(id) => pickGlAccount(l, Number(id))}
            onFocus={() => setSelected(l.line_no)}
          />
        ),
    },
    {
      id: "desc",
      header: "Description",
      width: 190,
      render: (l) => (
        <CellText
          label="Description"
          required={req.desc(l)}
          value={l.description}
          onChange={(v) => setLine(l.line_no, { description: v })}
          onFocus={() => setSelected(l.line_no)}
        />
      ),
    },
    {
      id: "desc2",
      header: "Description 2",
      width: 150,
      render: (l) => (
        <CellText
          label="Description 2"
          value={String(l.extra?.description_2 ?? "")}
          onChange={(v) => setLine(l.line_no, { extra: { ...l.extra, description_2: v === "" ? null : v } })}
          onFocus={() => setSelected(l.line_no)}
        />
      ),
    },
    {
      id: "loc",
      header: "Location",
      width: 84,
      render: (l) =>
        l.type === "item" ? (
          <CellLookup
            label="Location Code"
            options={locationOptions}
            value={l.location}
            onPick={(id) => setLine(l.line_no, { location: Number(id) })}
            onFocus={() => setSelected(l.line_no)}
          />
        ) : null,
    },
    {
      id: "fa_type",
      header: "FA Posting Type",
      width: 130,
      render: (l) =>
        l.type === "fixed_asset" && l.fa ? (
          <CellChoice
            label="FA Posting Type"
            value={l.fa.posting_type}
            choices={faPostingTypes}
            onChange={(v) =>
              l.fa &&
              setLine(l.line_no, { fa: { ...l.fa, posting_type: v as NonNullable<LineForm["fa"]>["posting_type"] } })
            }
            onFocus={() => setSelected(l.line_no)}
          />
        ) : null,
    },
    {
      id: "fa_book",
      header: "Depreciation Book Code",
      width: 120,
      render: (l) =>
        l.type === "fixed_asset" && l.fa ? (
          <CellLookup
            label="Depreciation Book Code"
            headers={["Code", "Description"]}
            options={faBookOptions}
            value={l.fa.book_id ?? faBooks.find((b) => b.default_book)?.system_id ?? null}
            onPick={(id) => l.fa && setLine(l.line_no, { fa: { ...l.fa, book_id: Number(id) } })}
            onFocus={() => setSelected(l.line_no)}
          />
        ) : null,
    },
    {
      id: "qty",
      header: "Qty",
      width: 72,
      align: "end",
      render: (l) => (
        <CellText
          label="Quantity"
          required={req.qty(l)}
          number
          value={l.quantity}
          invalid={!isDecimal(l.quantity)}
          onChange={(v) => setLine(l.line_no, { quantity: v })}
          onFocus={() => setSelected(l.line_no)}
        />
      ),
    },
    {
      id: "toassign",
      header: "Qty. to Assign",
      width: 96,
      align: "end",
      render: (l) =>
        l.type === "charge_item" && !isBlankLine(l) ? (
          <Link
            className={mergeClasses(s.assignCell, chargeUnassigned(form, l) && s.unfavorable)}
            title={chargeUnassigned(form, l) ? "Not assigned. Select to open Item Charge Assignment." : "Open Item Charge Assignment"}
            onClick={() => {
              setSelected(l.line_no);
              setAssigning(l.line_no);
            }}
          >
            {chargeUnassigned(form, l) ? "0" : l.quantity}
          </Link>
        ) : (
          ""
        ),
    },
    {
      id: "uom",
      header: "Unit",
      width: 84,
      render: (l) =>
        l.type === "item" ? (
          <CellLookup
            label="Unit of Measure Code"
            headers={["Code", "Qty. per Unit of Measure"]}
            options={itemUomList(l.item)}
            value={l.uom || null}
            onPick={(code) => setLine(l.line_no, { uom: String(code) })}
            onFocus={() => setSelected(l.line_no)}
          />
        ) : null,
    },
    {
      id: "price",
      header: t.side === "sales" ? "Rate" : "Cost",
      width: 96,
      align: "end",
      render: (l) => (
        <CellText
          label={`${t.side === "sales" ? "Unit Price" : "Direct Unit Cost"} ${form.prices_include_vat ? "Incl." : "Excl."} VAT`}
          required={req.price(l)}
          amount
          value={l.unit_price}
          onChange={(v) => setLine(l.line_no, { unit_price: v })}
          onFocus={() => setSelected(l.line_no)}
        />
      ),
    },
    {
      id: "disc",
      header: "Disc. %",
      width: 80,
      align: "end",
      render: (l) => (
        <CellText
          label="Line Discount %"
          number
          problem={discProblem(l.discount_pct)}
          value={l.discount_pct}
          onChange={(v) => setLine(l.line_no, { discount_pct: v })}
          onFocus={() => setSelected(l.line_no)}
        />
      ),
    },
    {
      id: "vat",
      header: "VAT",
      width: 104,
      render: (l) => (
        <CellLookup
          label="VAT Prod. Posting Group"
          options={vatOptions}
          value={l.vat_prod_group ?? ""}
          onPick={(id) => setLine(l.line_no, { vat_prod_group: String(id) || null })}
          onFocus={() => setSelected(l.line_no)}
        />
      ),
    },
    {
      id: "deferral",
      header: "Deferral Code",
      width: 120,
      render: (l) =>
        l.type === "gl_account" || l.type === "item" ? (
          <CellChoice
            label="Deferral Code"
            value={String(l.extra?.deferral_code ?? "")}
            choices={[
              { value: "", text: "" },
              ...deferralTemplates.map((d) => ({ value: d.code, text: `${d.code} · ${d.description}` })),
            ]}
            onChange={(v) => setLine(l.line_no, { extra: { ...l.extra, deferral_code: v || null, deferral_plan: null } })}
            onFocus={() => setSelected(l.line_no)}
          />
        ) : null,
    },
    ...(t.kind === "credit_memo"
      ? [
          {
            id: "rr",
            header: "Return Reason",
            width: 150,
            render: (l: LineForm) => (
              <CellChoice
                label="Return Reason Code"
                value={String(l.extra?.return_reason_code ?? "")}
                choices={[{ value: "", text: "" }, ...returnReasons.map((r) => ({ value: r.code, text: `${r.code} · ${r.description}` }))]}
                onChange={(v) => setLine(l.line_no, { extra: { ...l.extra, return_reason_code: v || null } })}
                onFocus={() => setSelected(l.line_no)}
              />
            ),
          } satisfies LineColumn<LineForm>,
        ]
      : []),
    {
      id: "aid",
      header: "Inv. Disc.",
      width: 90,
      render: (l) => (
        <CellChoice
          label="Allow Invoice Disc."
          value={l.extra?.allow_invoice_disc === false ? "no" : "yes"}
          choices={[
            { value: "yes", text: "Yes" },
            { value: "no", text: "No" },
          ]}
          onChange={(v) => setLine(l.line_no, { extra: { ...l.extra, allow_invoice_disc: v === "yes" } })}
          onFocus={() => setSelected(l.line_no)}
        />
      ),
    },
    {
      id: "acc",
      header: "Account",
      width: 190,
      render: (l) =>
        l.type === "item" || l.type === "charge_item" ? (
          <CellLookup
            label="G/L Account No."
            headers={accountHeaders}
            options={itemAccountOptions}
            listTitle="G/L Accounts"
            onNew={newAccount}
            value={l.account}
            onPick={(id) => setLine(l.line_no, { account: Number(id) })}
            onFocus={() => setSelected(l.line_no)}
          />
        ) : null,
    },
    {
      id: "gross_weight",
      header: "Gross Weight",
      width: 96,
      align: "end",
      render: (l) => {
        const v = String(l.extra?.gross_weight ?? "");
        return (
          <CellText
            label="Gross Weight"
            number
            value={v}
            invalid={v !== "" && !isDecimal(v)}
            onChange={(x) => setLine(l.line_no, { extra: { ...l.extra, gross_weight: x.trim() === "" ? null : x.trim() } })}
            onFocus={() => setSelected(l.line_no)}
          />
        );
      },
    },
    {
      id: "net_weight",
      header: "Net Weight",
      width: 96,
      align: "end",
      render: (l) => {
        const v = String(l.extra?.net_weight ?? "");
        return (
          <CellText
            label="Net Weight"
            number
            value={v}
            invalid={v !== "" && !isDecimal(v)}
            onChange={(x) => setLine(l.line_no, { extra: { ...l.extra, net_weight: x.trim() === "" ? null : x.trim() } })}
            onFocus={() => setSelected(l.line_no)}
          />
        );
      },
    },
    {
      id: "unit_volume",
      header: "Unit Volume",
      width: 96,
      align: "end",
      render: (l) => {
        const v = String(l.extra?.unit_volume ?? "");
        return (
          <CellText
            label="Unit Volume"
            number
            value={v}
            invalid={v !== "" && !isDecimal(v)}
            onChange={(x) => setLine(l.line_no, { extra: { ...l.extra, unit_volume: x.trim() === "" ? null : x.trim() } })}
            onFocus={() => setSelected(l.line_no)}
          />
        );
      },
    },
    {
      id: "line_amount",
      header: "Amount",
      width: 104,
      align: "end",
      render: (l) => (l.account !== null || l.item !== null || l.charge?.code || l.fa?.asset_id ? amount(lineAmount(l.quantity, l.unit_price, l.discount_pct)) : ""),
    },
  ];
  const hasCharge = form.lines.some((l) => l.type === "charge_item");
  const hasFa = form.lines.some((l) => l.type === "fixed_asset");
  const moreOnly = [
    "aid",
    "desc2",
    "gross_weight",
    "net_weight",
    "unit_volume",
    ...(hasCharge ? [] : ["acc", "toassign"]),
    ...(hasFa ? [] : ["fa_type", "fa_book"]),
  ];
  const lineColumns: LineColumn<LineForm>[] = columns.map((c) => ({
    ...c,
    more: moreOnly.includes(c.id),
    ...(c.id === "type" || c.id === "desc" ? {} : { render: (l: LineForm) => (l.type === "comment" ? null : c.render(l)) }),
  }));
  const localIssues = formIssues(form, t.party).filter((i) => i.kind !== "header" || form.lines.some((l) => !isBlankLine(l)));
  const issues: typeof localIssues =
    localIssues.length === 0 && totalsError && form.lines.some((l) => !isBlankLine(l))
      ? [{ kind: "header", text: totalsError }]
      : localIssues;

  const selectedLine = form.lines.find((l) => l.line_no === selected) ?? null;
  const assigningLine = form.lines.find((l) => l.line_no === assigning) ?? null;

  const title = [form.document_no, party?.name].filter(Boolean).join(" · ");
  const partyNoLabel = `${t.party} No.`;
  const externalLabel =
    t.side === "sales" ? "External Document No." : t.kind === "invoice" ? "Vendor Invoice No." : "Vendor Cr. Memo No.";
  const noun = t.kind === "invoice" ? "Invoice" : "Credit Memo";

  const postAction: Action = {
    label: "Post",
    icon: <CheckmarkCircleRegular />,
    split: true,
    disabled: busy || !ready,
    onClick: () => setConfirm("post"),
    menu: [
      {
        label: "Post",
        icon: <CheckmarkCircleRegular />,
        disabled: busy || !ready,
        onClick: () => setConfirm("post"),
      },
      {
        label: "Preview Posting",
        icon: <PreviewLinkRegular />,
        disabled: busy || !ready,
        onClick: () => setConfirm("preview"),
      },
      {
        label: "Post and New",
        icon: <DocumentAddRegular />,
        disabled: busy || !ready,
        onClick: () => setConfirm("postNew"),
      },
    ],
  };
  const copyAction: Action = {
    label: "Copy Document...",
    icon: <DocumentCopyRegular />,
    disabled: busy || save === "saving",
    onClick: () => setCopying(true),
  };
  const draftKinds: InvoicePrintKind[] = t.side === "sales" && t.kind === "invoice" ? ["tax", "commercial", "state_charge"] : ["tax"];
  const draftBlocks = draftKinds.map((k) => layouts.block(tradeTemplateKey(t.side, t.kind, k)));
  const draftBlocked = draftBlocks.every((b) => b !== null) ? draftBlocks[0] : null;
  const printAction: Action = {
    label: t.kind === "invoice" ? "Draft Invoice" : "Draft Credit Memo",
    icon: <PrintRegular />,
    disabled: busy || !ready || draftBlocked !== null,
    hint: draftBlocked ?? undefined,
    onClick: () => void printDraft("draft"),
  };
  const proFormaBlocked = layouts.block(PRO_FORMA_TEMPLATE);
  const proFormaAction: Action = {
    label: "Pro Forma Invoice",
    icon: <DocumentRegular />,
    disabled: busy || !ready || proFormaBlocked !== null,
    hint: proFormaBlocked ?? undefined,
    onClick: () => void printDraft("pro_forma"),
  };
  const layoutsAction: Action = {
    label: "Report Layouts",
    icon: <DocumentSettingsRegular />,
    onClick: () => navigate(reportLayoutsPath(book)),
  };

  const partyAction: Action = {
    label: t.party,
    icon: <PersonRegular />,
    disabled: form.party === null,
    onClick: () => navigate(`${bookPath}/${t.side === "sales" ? "customers" : "vendors"}/${form.party}`),
  };
  const calcDiscountAction: Action = {
    label: "Calculate Invoice Discount",
    icon: <TagPercentRegular />,
    disabled: busy || !ready,
    onClick: () => void calcInvoiceDiscount(),
  };
  const getPriceAction: Action = {
    label: "Get Price",
    icon: <TagRegular />,
    disabled: busy || !ready,
    onClick: () => void getPrice(),
  };
  const testReportAction: Action = {
    label: "Test Report",
    icon: <ClipboardTaskListLtrRegular />,
    disabled: busy || !ready,
    onClick: () => void runTestReport(),
  };
  const moveNegativeAction: Action = {
    label: "Move Negative Lines",
    icon: <ArrowSwapRegular />,
    disabled: busy || !ready || t.kind !== "invoice",
    hint: t.kind !== "invoice" ? "Only on invoices" : undefined,
    onClick: () => setMoveTo(""),
  };
  const approvalActions: Action[] = [
    { label: "Send Approval Request", icon: <MailCheckmarkRegular />, disabled: busy || !ready, onClick: () => void sendApproval() },
    { label: "Cancel Approval Request", icon: <MailDismissRegular />, disabled: busy || draftNo === null, onClick: () => void cancelApproval() },
  ];
  const approvalsAction: Action = {
    label: "Approvals",
    icon: <MailCheckmarkRegular />,
    disabled: form.document_no.trim() === "",
    onClick: () => setShowApprovals(true),
  };
  const emailAction: Action = {
    label: "Send by Email...",
    icon: <MailRegular />,
    disabled: busy || !ready,
    onClick: () => void openEmail(),
  };
  const attachPdfAction: Action = {
    label: "Attach as PDF",
    icon: <AttachRegular />,
    disabled: busy || !ready,
    onClick: () => void attachPdf(),
  };
  const isSalesInvoice = t.side === "sales" && t.kind === "invoice";
  const excelKinds: { kind: "tax" | "state_charge"; label: string }[] = [
    { kind: "tax", label: "Tax Invoice" },
    { kind: "state_charge", label: "State-Charge Invoice" },
  ];
  const excelBlocks = excelKinds.map((k) => layouts.block(tradeTemplateKey("sales", "invoice", k.kind), "excel"));
  const exportExcel = (kind: "tax" | "state_charge") =>
    run(async () => {
      await saveNow();
      if (savedNo.current === null) throw new Error(problem ?? "The document is not saved yet.");
      saveFile(await tradeApi.draftXlsx(book, savedNo.current, { kind }));
    }, "The invoice can't be exported to Excel");
  const excelAction: Action = {
    label: "Export to Excel",
    icon: <DocumentTableArrowRightRegular />,
    disabled: busy || !ready || excelBlocks.every((b) => b !== null),
    hint: excelBlocks.every((b) => b !== null) ? excelBlocks[0] ?? undefined : undefined,
    onClick: () => void exportExcel(excelBlocks[0] === null ? "tax" : "state_charge"),
    menu: excelKinds.map((k, i) => ({
      label: k.label,
      disabled: excelBlocks[i] !== null,
      hint: excelBlocks[i] ?? undefined,
      onClick: () => void exportExcel(k.kind),
    })),
  };
  const printSendActions: Action[] = [
    printAction,
    ...(isSalesInvoice ? [proFormaAction, excelAction] : []),
    emailAction,
    attachPdfAction,
    ...(draftBlocked !== null || (isSalesInvoice && proFormaBlocked !== null) ? [layoutsAction] : []),
  ];

  return (
    <>
      <DocumentPage
        caption={t.card}
        title={title}
        save={save}
        // BACKEND-GAP(missing): left out because the backend has nothing for them: Post and Send
        // (Posting); Release / Reopen (a draft has no release); Get Recurring Lines, Calculate
        // Invoice Discount, Move Negative Lines (Prepare); Pro Forma Invoice (Print/Send);
        // Statistics, Comments ({noun}).
        // Not built yet; endpoints exist: Approve / Request Approval (approvals/*), Incoming
        // Document and Attachments (files/items/{id}/link). Dimensions: greyed until the owner decides.
        headerIcons={[
          { label: "New", icon: <AddRegular />, onClick: () => navigate(`${bookPath}/${t.path}/new`) },
          { label: "Delete", icon: <DeleteRegular />, disabled: busy, onClick: () => setConfirm("delete") },
        ]}
        groups={[
          { label: "Home", actions: [postAction, copyAction, printAction] },
          { label: "Posting", actions: [postAction, testReportAction] },
          { label: "Prepare", actions: [copyAction, calcDiscountAction, getPriceAction] },
          { label: "Print/Send", actions: printSendActions },
          { label: "Request Approval", actions: approvalActions },
          { label: noun, actions: [partyAction, { label: "Statistics", icon: <DataBarVerticalRegular />, onClick: () => setStatsOpen(true) }, greyed("Dimensions", <TagMultipleRegular />)] },
        ]}
        menus={[
          {
            label: "Actions",
            groups: [
              { label: "Posting", actions: [...(postAction.menu ?? []), testReportAction] },
              { label: "Functions", actions: [copyAction, calcDiscountAction, getPriceAction, moveNegativeAction] },
              { label: "Request Approval", actions: approvalActions },
              { label: "Print/Send", actions: printSendActions },
            ],
          },
          {
            label: "Related",
            groups: [
              { label: noun, actions: [partyAction, { label: "Statistics", icon: <DataBarVerticalRegular />, onClick: () => setStatsOpen(true) }, greyed("Dimensions", <TagMultipleRegular />), approvalsAction] },
            ],
          },
          {
            label: "Automate",
            groups: [{ label: "Power Automate", actions: [greyed("Create a flow", <FlowRegular />), greyed("See my flows", <FlowRegular />)] }],
          },
        ]}
        loading={false}
        error={null}
        header={
          <>
            {notice && (
              <MessageBar intent="success">
                <MessageBarBody>{notice}</MessageBarBody>
                <MessageBarActions
                  containerAction={
                    <Button appearance="transparent" size="small" aria-label="Dismiss" onClick={() => setNotice(null)}>
                      ×
                    </Button>
                  }
                />
              </MessageBar>
            )}
            {(error || (save === "error" && problem)) && (
              <MessageBar intent={error ? "error" : "warning"}>
                <MessageBarBody>{error ?? problem}</MessageBarBody>
              </MessageBar>
            )}
            {!error && !(save === "error" && problem) && totalsError && (
              <MessageBar intent="warning">
                <MessageBarBody>{`Totals can't be calculated: ${totalsError}`}</MessageBarBody>
              </MessageBar>
            )}
            <FastTab title="General">
              {(more) => (
              <FieldGrid
                left={
                  <>
                    {draftNo === null ? (
                      <SeriesNoField
                        usage={`${form.side}_${form.kind}`}
                        date={form.posting_date}
                        value={form.document_no}
                        onChange={(v) => change({ ...form, document_no: v })}
                      />
                    ) : (
                      <TextField
                        label="No."
                        value={form.document_no}
                        onChange={(v) => change({ ...form, document_no: v })}
                      />
                    )}
                    <LookupField
                      label={`${t.party} Name`}
                      required
                      display="name"
                      headers={["No.", "Name", "City", "Phone No.", "Currency"]}
                      listTitle={t.side === "sales" ? "Customers" : "Vendors"}
                      onNew={newParty}
                      options={parties
                        .filter((p) => !p.blocked)
                        .map((p) => ({
                          id: p.system_id,
                          code: p.document_no,
                          name: p.name,
                          localName: p.local_name?.trim() || undefined,
                          extra: [p.city ?? "", p.phone_no ?? "", p.default_currency ?? ""],
                        }))}
                      value={form.party}
                      onPick={(id) => pickParty(Number(id))}
                    />
                    {more && <TextField label={partyNoLabel} value={party?.document_no ?? ""} readOnly />}
                    {more && (
                      <TextField
                        label="Posting Description"
                        value={form.description}
                        onChange={(v) => change({ ...form, description: v })}
                      />
                    )}
                    {more && (
                      <TextField
                        label="Phone No."
                        value={String(form.extra.phone ?? "")}
                        onChange={(v) => setExtra({ phone: v === "" ? null : v })}
                      />
                    )}
                    {more && (
                      <TextField
                        label="Email"
                        value={String(form.extra.email ?? "")}
                        onChange={(v) => setExtra({ email: v === "" ? null : v })}
                      />
                    )}
                    <TextField
                      label="Contact"
                      value={String(form.extra.contact ?? "")}
                      onChange={(v) => setExtra({ contact: v === "" ? null : v })}
                    />
                    {more && (
                      <LookupField
                        label={t.side === "sales" ? "Salesperson Code" : "Purchaser Code"}
                        listTitle="Salespeople/Purchasers"
                        headers={["Code", "Name"]}
                        display="code"
                        options={(salespeople.data ?? [])
                          .filter((sp) => !sp.blocked || sp.code === form.extra.salesperson_code)
                          .map((sp) => ({ id: sp.code, code: sp.code, name: sp.name }))}
                        value={form.extra.salesperson_code ?? null}
                        onPick={(v) => setExtra({ salesperson_code: String(v) })}
                        onClear={() => setExtra({ salesperson_code: null })}
                      />
                    )}
                    {more && t.side === "sales" && t.kind === "credit_memo" && appliesFields()}
                    {more && t.side === "sales" && (
                      <TextField
                        label="Your Reference"
                        value={String(form.extra.your_reference ?? "")}
                        onChange={(v) => setExtra({ your_reference: v === "" ? null : v })}
                      />
                    )}
                  </>
                }
                right={
                  <>
                    <TextField
                      label="Document Date"
                      type="date"
                      value={form.document_date}
                      onChange={changeDocumentDate}
                      info={dateInfo.document}
                    />
                    <TextField
                      label="Posting Date"
                      type="date"
                      value={form.posting_date}
                      onChange={(v) => change({ ...form, posting_date: v })}
                      info={dateInfo.posting}
                    />
                    <TextField
                      label="VAT Date"
                      info={dateInfo.vat}
                      type="date"
                      value={form.extra.vat_date ?? form.posting_date}
                      onChange={(v) => setExtra({ vat_date: v && v !== form.posting_date ? v : null })}
                    />
                    {t.kind === "invoice" ? (
                      <TextField
                        label="Due Date"
                        type="date"
                        value={form.due_date}
                        onChange={(v) => change({ ...form, due_date: v })}
                        info={dateInfo.due}
                      />
                    ) : (
                      <ChoiceField
                        label="Reason Code"
                        value={form.reason}
                        choices={[
                          { value: "", text: "" },
                          ...reasons.map((r) => ({ value: r.code, text: `${r.code} · ${r.description}` })),
                        ]}
                        onChange={(v) => change({ ...form, reason: v })}
                      />
                    )}
                    <TextField
                      label={externalLabel}
                      value={form.external_document_no}
                      onChange={(v) => change({ ...form, external_document_no: v })}
                    />
                  </>
                }
              />
              )}
            </FastTab>
            <FastTab title={`${noun} Details`} summary={[form.currency]}>
              <FieldGrid
                left={
                  <>
                    <ChoiceField
                      label="Currency Code"
                      value={form.currency}
                      choices={
                        loaded.data
                          ? [loaded.data[7].base_currency, ...loaded.data[7].currencies.map((c) => c.code)]
                              .filter((c, i, all) => all.indexOf(c) === i)
                              .map((c) => ({ value: c, text: c }))
                          : []
                      }
                      onChange={(v) => change({ ...form, currency: v })}
                    />
                    <SwitchField
                      label="Prices Including VAT"
                      checked={form.prices_include_vat}
                      onChange={(v) => {
                        const priced = form.lines.some((l) => l.type !== "comment" && isDecimal(l.unit_price) && !/^-?0*(\.0*)?$/.test(l.unit_price.trim()));
                        if (priced && draftNo !== null) setVatSwitch(v);
                        else change({ ...form, prices_include_vat: v });
                      }}
                    />
                    <ChoiceField
                      label="VAT Bus. Posting Group"
                      value={form.extra.vat_bus_group ?? ""}
                      choices={[{ value: "", text: `(from ${t.party.toLowerCase()} card)` }, ...vatBusChoices]}
                      onChange={(v) => setExtra({ vat_bus_group: v || null })}
                    />
                    <ChoiceField
                      label="Payment Terms Code"
                      value={form.extra.payment_terms_id != null ? String(form.extra.payment_terms_id) : ""}
                      choices={[
                        { value: "", text: `(from ${t.party.toLowerCase()} card)` },
                        ...paymentTerms.map((x) => ({ value: String(x.system_id), text: `${x.document_no} · ${x.description}` })),
                      ]}
                      onChange={(v) => pickTerms(v ? Number(v) : null)}
                    />
                    <ChoiceField
                      label="Payment Method Code"
                      value={form.extra.payment_method_id != null ? String(form.extra.payment_method_id) : ""}
                      choices={[
                        { value: "", text: `(from ${t.party.toLowerCase()} card)` },
                        ...paymentMethods.map((x) => ({ value: String(x.system_id), text: `${x.document_no} · ${x.description}` })),
                      ]}
                      onChange={(v) => setExtra({ payment_method_id: v ? Number(v) : null })}
                    />
                  </>
                }
                right={
                  <>
                    <LookupField
                      label={`${t.party} Posting Group`}
                      headers={["Code", "Description", t.side === "sales" ? "Receivables Account" : "Payables Account"]}
                      options={partyPostingGroups.map((x) => ({
                        id: x.system_id,
                        code: x.document_no,
                        name: x.description,
                        extra: [controlText(x.control_account)],
                      }))}
                      value={form.extra.posting_group_id ?? party?.posting_group_id ?? null}
                      onPick={(v) => setExtra({ posting_group_id: Number(v) === party?.posting_group_id ? null : Number(v) })}
                    />
                    <TextField
                      label={t.side === "sales" ? "Receivables Account" : "Payables Account"}
                      value={controlText(
                        partyPostingGroups.find((x) => x.system_id === (form.extra.posting_group_id ?? party?.posting_group_id))
                          ?.control_account,
                      )}
                      readOnly
                    />
                    {t.kind === "invoice" ? (
                      <ChoiceField
                        label="Reason Code"
                        value={form.reason}
                        choices={[
                          { value: "", text: "" },
                          ...reasons.map((r) => ({ value: r.code, text: `${r.code} · ${r.description}` })),
                        ]}
                        onChange={(v) => change({ ...form, reason: v })}
                      />
                    ) : (
                      <TextField
                        label="Due Date"
                        type="date"
                        value={form.due_date}
                        onChange={(v) => change({ ...form, due_date: v })}
                      />
                    )}
                    {docForeign && rateField(form.currency, "document")}
                    {parallelShown && rateField(parallel.currency, "parallel")}
                  </>
                }
              />
            </FastTab>
            <FastTab
              title={t.side === "sales" ? "Shipping and Billing" : "Shipping and Payment"}
              summary={[
                form.extra.bill_or_pay_party != null && form.extra.bill_or_pay_party !== form.party
                  ? partyById.get(form.extra.bill_or_pay_party)?.name ?? ""
                  : "",
                form.extra.shipment_date ?? "",
              ].filter(Boolean)}
            >
              <FieldGrid
                left={
                  <>
                    <LookupField
                      label={t.side === "sales" ? "Bill-to Customer" : "Pay-to Vendor"}
                      display="name"
                      headers={["No.", "Name", "City", "Phone No.", "Currency"]}
                      listTitle={t.side === "sales" ? "Customers" : "Vendors"}
                      options={parties
                        .filter((p) => !p.blocked)
                        .map((p) => ({
                          id: p.system_id,
                          code: p.document_no,
                          name: p.name,
                          localName: p.local_name?.trim() || undefined,
                          extra: [p.city ?? "", p.phone_no ?? "", p.default_currency ?? ""],
                        }))}
                      value={form.extra.bill_or_pay_party ?? form.party}
                      onPick={(id) => setExtra({ bill_or_pay_party: Number(id) === form.party ? null : Number(id) })}
                    />
                  </>
                }
                right={
                  t.side === "sales" ? (
                    <>
                      <TextField
                        label="Shipment Date"
                        type="date"
                        value={form.extra.shipment_date ?? ""}
                        onChange={(v) => setExtra({ shipment_date: v || null })}
                      />
                      <ChoiceField
                        label="Shipping Agent Code"
                        value={form.extra.shipping_agent_code ?? ""}
                        choices={[{ value: "", text: "" }, ...shippingAgents.map((a) => ({ value: a.code, text: `${a.code} · ${a.name}` }))]}
                        onChange={(v) => setExtra({ shipping_agent_code: v || null, shipping_agent_service_code: null })}
                      />
                      <ChoiceField
                        label="Shipping Agent Service"
                        value={form.extra.shipping_agent_service_code ?? ""}
                        choices={[
                          { value: "", text: "" },
                          ...agentServices(form.extra.shipping_agent_code).map((x) => ({ value: x.code, text: `${x.code} · ${x.description}` })),
                        ]}
                        onChange={(v) => setExtra({ shipping_agent_service_code: v || null })}
                      />
                    </>
                  ) : undefined
                }
              />
            </FastTab>
            {t.side === "purchase" && t.kind === "credit_memo" && (
              <FastTab
                title="Application"
                summary={appliesNo ? [`${appliesTypeText(appliesType)} ${appliesNo}`] : []}
              >
                <FieldGrid left={appliesFields()} />
              </FastTab>
            )}
          </>
        }
        lineActions={[
          {
            label: "Manage",
            actions: [
              { label: "New Line", icon: <AddRegular />, onClick: addLine },
              {
                label: "Duplicate Line",
                icon: <CopyRegular />,
                disabled: selected === null,
                onClick: () => duplicateLine(),
              },
              { label: "Delete Line", icon: <DeleteRegular />, disabled: selected === null, onClick: () => deleteLine() },
              {
                label: "Select Items...",
                icon: <AppsListDetailRegular />,
                disabled: items.length === 0,
                onClick: () => setConfirm("selectItems"),
              },
              ...(t.kind === "invoice"
                ? [
                    {
                      label: "Get Recurring Lines",
                      icon: <DocumentCopyRegular />,
                      disabled: form.party === null || busy,
                      hint: form.party === null ? `Select a ${t.party.toLowerCase()} first` : undefined,
                      onClick: () => void loadRecurringLines(),
                    },
                  ]
                : [
                    {
                      label: "Copy from Posted Invoice...",
                      icon: <DocumentCopyRegular />,
                      disabled: busy || save === "saving",
                      onClick: () => setCopying(true),
                    },
                  ]),
            ],
          },
          {
            label: "Line",
            actions: [
              // BACKEND-GAP(missing): Item Tracking Lines, line Comments, line Attachments, Deferral Schedule, Availability by Event/Period/Variant/BOM Level/Lot — see docs/backend-gaps.md
              {
                label: "Functions",
                icon: <FlashRegular />,
                onClick: () => undefined,
                menu: [
                  { label: "Get Price", icon: <TagRegular />, disabled: busy || !ready, onClick: () => void getPrice() },
                  {
                    label: "Explode BOM",
                    icon: <BranchForkRegular />,
                    disabled: busy || selectedLine?.type !== "item" || selectedLine.item === null,
                    hint: selectedLine?.type !== "item" ? "Select an item line first" : undefined,
                    onClick: () => void explodeBom(),
                  },
                  { ...greyed("Insert Ext. Texts", <TextBulletListRegular />), hint: "Extended texts are not available yet" },
                ],
              },
              {
                label: "Item Availability by",
                icon: <BoxMultipleRegular />,
                onClick: () => undefined,
                menu: [
                  {
                    label: "Location",
                    icon: <BoxMultipleRegular />,
                    disabled: selectedLine?.type !== "item" || selectedLine.item === null,
                    hint: selectedLine?.type !== "item" ? "Select an item line first" : undefined,
                    onClick: () =>
                      selectedLine?.item != null &&
                      navigate(`${bookPath}/inventory/reports/availability?item=${selectedLine.item}`),
                  },
                  ...["Event", "Period", "Variant", "BOM Level", "Lot"].map((x) => ({
                    ...greyed(x, <BoxMultipleRegular />),
                    hint: "Not available yet",
                  })),
                ],
              },
              {
                label: "Related Information",
                icon: <InfoRegular />,
                onClick: () => undefined,
                menu: [
                  { ...greyed("Dimensions", <TagMultipleRegular />), hint: "Dimensions on documents are not decided yet" },
                  { ...greyed("Comments", <CommentRegular />), hint: "Line comments are not available yet" },
                  {
                    label: "Item Charge Assignment",
                    icon: <VehicleTruckProfileRegular />,
                    disabled: selectedLine?.type !== "charge_item",
                    hint: selectedLine?.type !== "charge_item" ? "Select a Charge (Item) line first" : undefined,
                    onClick: () => selectedLine && setAssigning(selectedLine.line_no),
                  },
                  { ...greyed("Item Tracking Lines", <BarcodeScannerRegular />), hint: "Lot and serial numbers are not available yet" },
                  { ...greyed("Deferral Schedule", <CalendarRegular />), hint: "Not available yet" },
                  { ...greyed("Attachments", <AttachRegular />), hint: "Attach files to the document instead (Attachments tab on the right)" },
                ],
              },
            ],
          },
        ]}
        moreColumns={moreCols}
        lines={
          <LinesGrid
            rows={form.lines}
            columns={lineColumns}
            moreColumns={moreCols.more}
            rowKey={(l) => l.line_no}
            selectedKey={selected}
            onSelect={(l) => setSelected(l.line_no)}
            rowDeps={[
              items,
              accounts,
              locations,
              vatProdGroups,
              chargeTypes,
              faAssets,
              faBooks,
              returnReasons,
              defaultItemAccountId,
              form.lines.some((x) => x.type === "item" && !isBlankLine(x)),
            ]}
            keys={{
              onCopyAbove: copyCellAbove,
              onDuplicateRow: (idx) => duplicateLine(idx),
              onDeleteRow: (idx) => deleteLine(idx),
              onAddRow: addLine,
            }}
          />
        }
        totals={
          <FieldGrid
            left={
              <>
                <TextField
                  label={`${form.prices_include_vat ? "Subtotal Incl. VAT" : "Subtotal Excl. VAT"} (${form.currency})`}
                  value={amount(subtotal)}
                  readOnly
                  number
                />
                <TextField
                  label={`Inv. Discount Amount (${form.currency})`}
                  value={form.invoice_discount}
                  onChange={(v) => {
                    setDiscountPctDraft(null);
                    change({ ...form, invoice_discount: v });
                  }}
                  number
                />
                <TextField
                  label="Invoice Discount %"
                  value={discountPct}
                  onChange={(v) => {
                    setDiscountPctDraft(v);
                    if (isDecimal(v)) change({ ...form, invoice_discount: percentAmount(subtotal, v) });
                    else if (v.trim() === "") change({ ...form, invoice_discount: "" });
                  }}
                  number
                />
              </>
            }
            right={
              <>
                <TextField label={`Total Excl. VAT (${form.currency})`} value={amount(totals?.total_net)} readOnly number />
                <TextField label={`Total VAT (${form.currency})`} value={amount(totals?.total_vat)} readOnly number />
                <TextField
                  label={`Total Incl. VAT (${form.currency})`}
                  value={amount(totals?.total_gross)}
                  readOnly
                  number
                  strong
                />
                {totals?.total_wht !== undefined && (
                  <TextField label={`Withholding Tax (${form.currency})`} value={amount(totals.total_wht)} readOnly number />
                )}
                {parallel && parallelNet !== null && parallelVat !== null && (
                  <>
                    <TextField
                      label={`Total Excl. VAT (${parallel.currency})`}
                      value={formatScaled(parallelNet, parallel.decimals)}
                      readOnly
                      number
                    />
                    <TextField
                      label={`Total VAT (${parallel.currency})`}
                      value={formatScaled(parallelVat, parallel.decimals)}
                      readOnly
                      number
                    />
                    <TextField
                      label={`Total Incl. VAT (${parallel.currency})`}
                      value={formatScaled(sumDecimals([parallelNet, parallelVat], 0), parallel.decimals)}
                      readOnly
                      number
                      strong
                    />
                  </>
                )}
              </>
            }
          />
        }
        factbox={
          <FactBoxPane key={factKey} book={book} recordKey={draftNo !== null ? { trade: { draft: draftNo } } : null}>
            <DocumentCheckFactBox
              issues={issues.map((i) => ({
                text: i.text,
                onOpen:
                  i.line !== undefined
                    ? () => {
                        setSelected(i.line!);
                        if (i.kind === "charge") setAssigning(i.line!);
                      }
                    : undefined,
              }))}
            />
            {party && (
              <FactBox title={t.side === "sales" ? "Sell-to Customer Sales History" : "Buy-from Vendor History"}>
                <CueTiles
                  tiles={(() => {
                    const side = t.side === "sales" ? "Sales" : "Purchase";
                    const h = history.data;
                    const go = (path: string) => () => navigate(`${bookPath}/${path}`);
                    return [
                      { label: `Ongoing ${side} Quotes`, count: null },
                      { label: `Ongoing ${side} Orders`, count: null },
                      { label: `Ongoing ${side} Invoices`, count: h?.inv ?? null, onOpen: go(`${t.path.split("/")[0]}/invoices`) },
                      { label: `Ongoing ${side} Credit Memos`, count: h?.cm ?? null, onOpen: go(`${t.path.split("/")[0]}/credit-memos`) },
                      { label: t.side === "sales" ? "Posted Sales Shipments" : "Posted Purchase Receipts", count: null },
                      { label: `Posted ${side} Invoices`, count: h?.pinv ?? null, onOpen: go(`${t.path.split("/")[0]}/posted-invoices`) },
                      { label: `Posted ${side} Credit Memos`, count: h?.pcm ?? null, onOpen: go(`${t.path.split("/")[0]}/posted-credit-memos`) },
                    ];
                  })()}
                />
              </FactBox>
            )}
            <PartyDetailsFactBox
              kind={partyKind}
              party={party}
              balance={balance.data}
              onOpenParty={partyAction.onClick}
              onOpenBalance={
                party ? () => navigate(`${bookPath}/${t.side === "sales" ? "sales/customer-entries" : "purchases/vendor-entries"}?party=${party.system_id}`) : undefined
              }
            />
            {party && (
              <FactBox title={`${t.party} Statistics`}>
                {(() => {
                  const bal = balance.data?.balance ?? null;
                  const thisDoc = totals?.total_gross ?? "0";
                  const inBase = !docForeign;
                  const total =
                    bal === null || !inBase
                      ? null
                      : t.kind === "credit_memo"
                        ? subtractDecimals(bal, thisDoc)
                        : sumDecimals([bal, thisDoc]);
                  const limit = party.credit_limit;
                  const limitSet = limit !== null && limit !== undefined && /[1-9]/.test(String(limit));
                  const available = total !== null && limitSet ? subtractDecimals(String(limit), total) : null;
                  const over = available !== null && available.startsWith("-");
                  return (
                    <div className={s.detail}>
                      <Text className={s.detailLabel}>Balance (LCY)</Text>
                      <Text className={s.detailValue}>{bal !== null ? amount(bal) : "—"}</Text>
                      <Text className={s.detailLabel}>{`This ${noun} (${form.currency})`}</Text>
                      <Text className={s.detailValue}>{amount(thisDoc)}</Text>
                      <Text className={s.detailLabel}>Total (LCY)</Text>
                      <Text className={s.detailValue}>{total !== null ? amount(total) : "—"}</Text>
                      {t.side === "sales" && (
                        <>
                          <Text className={s.detailLabel}>Credit Limit (LCY)</Text>
                          <Text className={s.detailValue}>{limitSet ? amount(String(limit)) : "No limit"}</Text>
                          <Text className={s.detailLabel}>Available Credit (LCY)</Text>
                          <Text
                            className={s.detailValue}
                            style={over ? { color: tokens.colorPaletteRedForeground1, fontWeight: tokens.fontWeightSemibold } : undefined}
                          >
                            {available !== null ? amount(available) : "—"}
                          </Text>
                        </>
                      )}
                    </div>
                  );
                })()}
              </FactBox>
            )}
            {lineItemId !== null && (
              <FactBox title={t.side === "sales" ? "Sales Line Details" : "Purchase Line Details"}>
                {(() => {
                  const l = form.lines.find((x) => x.line_no === selected);
                  const it = items.find((x) => x.id === lineItemId);
                  const here = (stock.data ?? []).find((a) => a.item === lineItemId && a.location === l?.location);
                  const all = (stock.data ?? []).filter((a) => a.item === lineItemId).map((a) => a.on_hand_qty);
                  const st = lineStats.data;
                  return (
                    <div className={s.detail}>
                      <Text className={s.detailLabel}>Item No.</Text>
                      <Link className={s.detailValue} onClick={() => navigate(`${bookPath}/inventory/items/${lineItemId}`)}>
                        {it?.code ?? String(lineItemId)}
                      </Link>
                      <Text className={s.detailLabel}>Inventory at Location</Text>
                      <Text className={s.detailValue}>{here ? amount(here.on_hand_qty) : "0.00"}</Text>
                      <Text className={s.detailLabel}>Inventory (all locations)</Text>
                      <Text className={s.detailValue}>{amount(all.length ? sumDecimals(all) : "0")}</Text>
                      <Text className={s.detailLabel}>Unit Cost</Text>
                      <Text className={s.detailValue}>{st ? amount(st.unit_cost) : "—"}</Text>
                      <Text className={s.detailLabel}>Last Direct Cost</Text>
                      <Text className={s.detailValue}>{st ? amount(st.last_direct_cost) : "—"}</Text>
                      {t.side === "sales" && (
                        <>
                          <Text className={s.detailLabel}>Margin %</Text>
                          <Text className={s.detailValue}>{st ? st.margin_pct : "—"}</Text>
                        </>
                      )}
                    </div>
                  );
                })()}
              </FactBox>
            )}
          </FactBoxPane>
        }
      />
      <PostingPreviewDialog
        open={confirm === "preview"}
        load={async () => {
          await saveNow();
          const f = latest.current!;
          const blocked = postProblem(f, t.party);
          if (blocked) throw new Error(blocked);
          return tradePostingPreview(
            await tradeApi.preview(book, t.side, withSavedLineDiscounts(inputOf(f), savedDoc.current), savedNo.current),
            ledger,
          );
        }}
        canPost={ready}
        busy={busy}
        onPost={() => void post(false)}
        onClose={() => setConfirm(null)}
      />
      <PrintPreviewDialog
        open={printing !== null}
        title={printing === "pro_forma" ? `Pro Forma Invoice ${form.document_no}` : `Print ${form.document_no || noun}`}
        showInvoiceKind={printing === "draft" && t.side === "sales" && t.kind === "invoice"}
        defaultKind={party?.vat_registration_no || party?.tax_id ? "tax" : "commercial"}
        versions={(kind) =>
          layouts.overview
            ? layoutChoices(layouts.overview, printing === "pro_forma" ? PRO_FORMA_TEMPLATE : tradeTemplateKey(t.side, t.kind, kind))
            : []
        }
        loadPdf={(opts) =>
          printing === "pro_forma"
            ? tradeApi.proFormaPdf(book, savedNo.current!, { version_id: opts.version_id })
            : tradeApi.draftPdf(book, savedNo.current!, opts)
        }
        layoutsPath={reportLayoutsPath(book)}
        onClose={() => setPrinting(null)}
      />
      <ConfirmDialog
        open={vatSwitch !== null}
        title="Prices Including VAT"
        onYes={() => void repriceForVat()}
        onNo={() => {
          const v = vatSwitch;
          setVatSwitch(null);
          if (v !== null) change({ ...form, prices_include_vat: v });
        }}
      >
        You have modified the Prices Including VAT field. The recalculation of VAT may cause penny differences, so you
        must check the amounts afterward. Do you want to update the Unit Price field on the lines to reflect the new
        value of Prices Including VAT?
      </ConfirmDialog>
      <ConfirmDialog
        open={confirm === "post" || confirm === "postNew"}
        title="Post"
        busy={busy}
        onYes={() => void post(confirm === "postNew")}
        onNo={() => setConfirm(null)}
      >
        {postQuestion(t.card, form.document_no)}
      </ConfirmDialog>
      <CopyDocumentDialog
        book={book}
        open={copying}
        type={t}
        target={{
          draft_no: draftNo,
          document_no: form.document_no,
          posting_date: form.posting_date,
          due_date: form.due_date,
          party: form.party,
        }}
        onDone={(no) => {
          window.clearTimeout(timer.current);
          setCopying(false);
          if (no === draftNo) notifyDataChanged();
          else navigate(`${bookPath}/${t.path}/${no}`, { replace: true });
        }}
        onClose={() => setCopying(false)}
      />
      <LineChargeDialog
        book={book}
        open={assigningLine !== null}
        side={t.side}
        postingDate={form.posting_date}
        lineAmount={assigningLine ? lineAmount(assigningLine.quantity, assigningLine.unit_price, assigningLine.discount_pct) : "0"}
        description={assigningLine?.description ?? ""}
        charge={assigningLine?.charge ?? newCharge()}
        items={items}
        locations={locations}
        onOk={(charge) => {
          if (assigningLine) setLine(assigningLine.line_no, { charge });
          setAssigning(null);
        }}
        onClose={() => setAssigning(null)}
      />
      <SelectItemsDialog
        open={confirm === "selectItems"}
        items={items}
        onAdd={addSelectedItems}
        onClose={() => setConfirm(null)}
      />
      {runner.dialog}
      <WorkingDialog open={working !== null} lines={working ?? []} />
      <TestReportDialog title={title || noun} report={testReport} onClose={() => setTestReport(null)} />
      <DocumentStatisticsDialog
        open={statsOpen}
        book={book}
        title={`${t.card} Statistics - ${title || noun}`}
        side={t.side}
        party={t.party}
        currency={form.currency}
        lines={form.lines
          .filter((l) => !isBlankLine(l) && l.type !== "comment")
          .map((l) => ({
            item: l.type === "item" ? l.item : null,
            quantity: l.quantity,
            unit_price: l.unit_price,
            discount_pct: l.discount_pct,
            net_weight: l.extra?.net_weight == null ? null : String(l.extra.net_weight),
            gross_weight: l.extra?.gross_weight == null ? null : String(l.extra.gross_weight),
            unit_volume: l.extra?.unit_volume == null ? null : String(l.extra.unit_volume),
          }))}
        invoiceDiscount={form.invoice_discount}
        totalNet={totals?.total_net ?? null}
        totalVat={totals?.total_vat ?? null}
        totalGross={totals?.total_gross ?? null}
        toLcy={(v) => (!docForeign ? v : docRate ? translate(v, docRate, { units: "1", base_units: "1" }, 2) : null)}
        balance={balance.data?.balance ?? null}
        creditLimit={party?.credit_limit ?? null}
        taxLines={taxCalc.lines}
        taxError={taxCalc.error}
        allowVatDifference={
          tradeSetup.data?.allow_vat_difference ?? false
        }
        onVatAmount={(taxType, diff) =>
          change({
            ...form,
            extra: {
              ...form.extra,
              vat_differences: { ...((form.extra.vat_differences as Record<string, string> | undefined) ?? {}), [taxType]: diff },
            },
          })
        }
        onClose={() => setStatsOpen(false)}
      />
      <ApprovalsDialog
        book={book}
        open={showApprovals}
        docType={approvalDoc}
        docNo={form.document_no.trim()}
        onClose={() => setShowApprovals(false)}
      />
      <EmailDialog
        book={book}
        open={emailing}
        to={party?.email ?? ""}
        subject={`${noun} ${form.document_no.trim()}`}
        body={`Dear ${party?.name ?? ""},\n\nPlease find attached ${noun.toLowerCase()} ${form.document_no.trim()}.\n\nKind regards`}
        attachmentName={draftPdfName()}
        loadAttachment={async () => (await tradeApi.draftPdf(book, savedNo.current ?? 0)).blob}
        recordKind="trade_draft"
        recordId={String(savedNo.current ?? "")}
        onClose={() => setEmailing(false)}
        onSent={() => {
          setEmailing(false);
          setNotice("The email has been sent.");
        }}
      />
      <ConfirmDialog
        open={moveTo !== null}
        title="Move Negative Lines"
        busy={busy}
        canConfirm={(moveTo ?? "").trim() !== ""}
        yesLabel="OK"
        noLabel="Cancel"
        onYes={() => void moveNegativeLines(moveTo ?? "")}
        onNo={() => setMoveTo(null)}
      >
        <TextField
          label="No. of the new credit memo"
          value={moveTo ?? ""}
          onChange={(v) => setMoveTo(v)}
        />
      </ConfirmDialog>
      <ConfirmDialog
        open={moved !== null}
        title="Negative lines moved"
        yesLabel="Open"
        noLabel="Close"
        onYes={() => {
          const target = moved;
          setMoved(null);
          navigate(`${bookPath}/${t.path.split("/")[0]}/credit-memos/${target}`);
        }}
        onNo={() => setMoved(null)}
      >
        The negative lines were moved to a new credit memo. Do you want to open it?
      </ConfirmDialog>
      <PostedDialog
        posted={postedDone && { number: postedDone.document_no }}
        noun={noun}
        listName={t.postedList}
        onOpen={() => postedDone && navigate(`${bookPath}/${postedPath(t)}/${postedDone.posted_no}`, { replace: true })}
        onClose={() =>
          postedDone &&
          navigate(`${bookPath}/${postedPath(t)}`, selectAfterPost(String(postedDone.posted_no)))
        }
      />

      <ConfirmDialog
        open={confirm === "delete"}
        title="Delete"
        busy={busy}
        onYes={() => void remove()}
        onNo={() => setConfirm(null)}
      >
        {`Do you want to delete the ${noun.toLowerCase()}?`}
      </ConfirmDialog>
    </>
  );
}
