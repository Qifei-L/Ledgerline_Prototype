import { useEffect, useMemo, useRef, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import {
  MessageBar,
  MessageBarBody,
  Text,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import {
  AddRegular,
  ArrowNextRegular,
  ArrowPreviousRegular,
  CalculatorRegular,
  CardUiRegular,
  CheckmarkCircleRegular,
  CopyRegular,
  DeleteRegular,
  DocumentAddRegular,
  DocumentCopyRegular,
  DocumentTextRegular,
  ErrorCircleRegular,
  PreviewLinkRegular,
  PrintRegular,
  TagMultipleRegular,
} from "@fluentui/react-icons";
import { arApApi, type Party } from "../../api/arAp";
import { bankApi, type BankAccount } from "../../api/bank";
import { glApi, type Currencies, type GlAccount, type VoucherDraft, type VoucherDraftLine } from "../../api/gl";
import { getBookWorkDate } from "../../api/client";
import { setupApi, type VoucherTemplate } from "../../api/setup";
import { taxApi, type VatGroup } from "../../api/tax";
import { ACCOUNT_LOOKUP_HEADERS, accountOptions, withAccountColumns } from "../../lib/accountFilter";
import { amount, money, decimalText, isZero, subtractDecimals, sumDecimals } from "../../lib/format";
import { withTrailingBlank } from "../../lib/lineKeys";
import { POSTING_DATE_INFO, today } from "../../lib/period";
import { lineChanges, useAutosave, useIdleCheck, type SaveOutcome } from "../../lib/autosave";
import { selectAfterPost } from "../../lib/selectAfterPost";
import { useBankGroupAccounts } from "../../lib/useBankGroupAccounts";
import { useLoad } from "../../lib/useLoad";
import {
  VOUCHER_ACCOUNT_TYPES,
  amountProblemOf,
  amountText,
  canPost,
  draftTotals,
  heldLineProblem,
  lineProblem,
  newDraftLine,
  normalizedDraftLine,
} from "../../lib/voucher";
import { DocumentPage } from "../../templates/DocumentPage";
import { ConfirmDialog, PostedDialog, postQuestion } from "../../templates/parts/ConfirmDialog";
import { greyed } from "./accountActions";
import { PostingPreviewDialog, voucherPreview } from "./PostingPreviewDialog";
import { CellChoice, CellLookup, CellText, useNewCardList, type LookupOption, type LookupSource } from "../../templates/parts/Cells";
import { DataTable } from "../../templates/parts/DataTable";
import { useRunAction } from "../../templates/parts/ErrorDialog";
import { FactBox, FactBoxPane, JournalCheckFactBox, NothingToShow, type JournalIssue } from "../../templates/parts/FactBox";
import { FastTab } from "../../templates/parts/FastTab";
import { FieldGrid, TextField } from "../../templates/parts/Field";
import { SeriesNoField } from "../../templates/parts/SeriesNoField";
import { LinesGrid, type LineColumn } from "../../templates/parts/LinesGrid";
import { WorkingDialog } from "../../templates/parts/WorkingDialog";

const useStyles = makeStyles({
  detail: {
    display: "grid",
    gridTemplateColumns: "auto 1fr",
    columnGap: tokens.spacingHorizontalL,
    rowGap: tokens.spacingVerticalXS,
    fontSize: tokens.fontSizeBase300,
  },
  detailLabel: { color: tokens.colorNeutralForeground2 },
  detailValue: { textAlign: "right" },
  lineProblem: {
    color: tokens.colorPaletteRedForeground1,
    overflow: "hidden",
    textOverflow: "ellipsis",
    whiteSpace: "nowrap",
    display: "block",
  },
});

const isEmptyDraftLine = (l: VoucherDraftLine) =>
  l.account_id === null && l.description.trim() === "" && l.debit.trim() === "" && l.credit.trim() === "";

interface LineRecord {
  code: string;
  name: string;
  balance: string | null;
  card: string;
}

const PARTY_HEADERS = ["No.", "Name", "City", "Phone No.", "Currency"];

const partyOption = (p: Party): LookupOption => ({
  id: p.system_id,
  code: p.document_no,
  name: p.name,
  localName: p.local_name?.trim() || undefined,
  extra: [p.city ?? "", p.phone_no ?? "", p.default_currency ?? ""],
});

const GEN_POSTING_TYPES = [
  { value: "", text: " " },
  { value: "purchase", text: "Purchase" },
  { value: "sale", text: "Sale" },
];

const groupChoices = (groups: VatGroup[]) => [
  { value: "", text: " " },
  ...groups.filter((g) => !g.blocked).map((g) => ({ value: g.code, text: g.code, hint: g.description })),
];

const nextNo = (lines: VoucherDraftLine[]) => Math.max(0, ...lines.map((l) => l.line_no)) + 1;

const withBlank = (lines: VoucherDraftLine[], first = 1) =>
  withTrailingBlank(lines, isEmptyDraftLine, (ls) => newDraftLine(ls.length === 0 ? first : nextNo(ls)));

const headerOf = (f: VoucherDraft) => ({
  document_no: f.document_no,
  posting_date: f.posting_date,
  description: f.description,
  vat_date: f.vat_date || null,
});

const sameHeader = (a: ReturnType<typeof headerOf>, b: ReturnType<typeof headerOf>) =>
  a.document_no === b.document_no &&
  a.posting_date === b.posting_date &&
  a.description === b.description &&
  a.vat_date === b.vat_date;

const blankDraft = (postingDate: string): VoucherDraft => ({
  id: 0,
  document_no: "",
  posting_date: postingDate,
  description: "",
  lines: [],
  next_line_no: 1,
  version: 0,
  vat_date: null,
});

export function VoucherEditPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "", id = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const isNew = id === "new";
  const draftId = isNew ? 0 : Number(id);
  const loaded = useLoad(
    () =>
      Promise.all([
        isNew ? Promise.resolve(blankDraft(getBookWorkDate(book) ?? today())) : glApi.draft(book, draftId),
        glApi.accounts(book),
        bankApi.accounts(book).catch(() => [] as BankAccount[]),
        arApApi.allParties(book).catch(() => [] as Party[]),
        taxApi.vatGroups(book, "bus").catch(() => [] as VatGroup[]),
        taxApi.vatGroups(book, "prod").catch(() => [] as VatGroup[]),
        glApi.currencies(book).catch(() => null as Currencies | null),
      ]),
    [book, draftId, isNew],
  );
  const accountCards = useNewCardList<GlAccount>(loaded.data?.[1], () => glApi.accounts(book));
  const bankCards = useNewCardList<BankAccount>(loaded.data?.[2], () => bankApi.accounts(book));
  const partyCards = useNewCardList<Party>(loaded.data?.[3], () => arApApi.allParties(book));
  const runner = useRunAction();
  const busy = runner.busy;

  const [selected, setSelected] = useState<number | null>(null);
  const [confirm, setConfirm] = useState<"post" | "delete" | "preview" | "templates" | null>(null);
  const [templates, setTemplates] = useState<VoucherTemplate[]>([]);
  const [pickedTemplateId, setPickedTemplateId] = useState<number | null>(null);
  const [working, setWorking] = useState<string[] | null>(null);
  const [posted, setPosted] = useState<{ number: string; tx: string } | null>(null);
  const [postProblem, setPostProblem] = useState<string | null>(null);
  const [rejected, setRejected] = useState<Map<number, string>>(new Map());
  const savedId = useRef<number | null>(null);
  const version = useRef(0);
  const serverLines = useRef<VoucherDraftLine[]>([]);
  const serverHeader = useRef<ReturnType<typeof headerOf> | null>(null);
  const baseScale = loaded.data?.[6]?.base_scale;

  const saveDraft = async (f: VoucherDraft): Promise<SaveOutcome> => {
    const active = f.lines.filter((l) => !isEmptyDraftLine(l));
    if (savedId.current === null) {
      if (active.length === 0 && sameHeader(headerOf(f), headerOf(blankDraft(f.posting_date)))) return "saved";
      const created = await glApi.createDraft(book, f.posting_date || undefined);
      savedId.current = created.id;
      version.current = created.version;
      serverLines.current = created.lines;
      serverHeader.current = headerOf(created);
      if (window.location.pathname === `${bookPath}/gl/vouchers/drafts/new`)
        window.history.replaceState(window.history.state, "", `${bookPath}/gl/vouchers/drafts/${created.id}`);
    }
    const held = new Set(active.filter((l) => heldLineProblem(l, baseScale) !== null).map((l) => l.line_no));
    const ready = active.filter((l) => !held.has(l.line_no)).map(normalizedDraftLine);
    const kept = serverLines.current.filter((l) => held.has(l.line_no));
    const changes = lineChanges(serverLines.current, [...ready, ...kept], (l) => l.line_no);
    const header = headerOf(f);
    const headerReady = /^\d{4}-\d{2}-\d{2}$/.test(header.posting_date);
    const sendHeader = headerReady && (serverHeader.current === null || !sameHeader(header, serverHeader.current));
    if (!sendHeader && changes.upsert.length === 0 && changes.delete.length === 0) {
      return held.size > 0 || !headerReady ? "held" : "saved";
    }
    const res = await glApi.patchDraft(book, savedId.current, {
      ...(sendHeader ? { header } : {}),
      upsert: changes.upsert,
      delete: changes.delete,
      expected_version: version.current,
    });
    version.current = res.version;
    const refused = new Map<number, string>();
    let headerRefused: string | null = null;
    for (const r of res.rejected) {
      if (r.line_no === null) headerRefused = r.message;
      else refused.set(r.line_no, r.message);
    }
    const byNo = new Map(serverLines.current.map((l) => [l.line_no, l]));
    for (const n of changes.delete) byNo.delete(n);
    for (const l of changes.upsert) if (!refused.has(l.line_no)) byNo.set(l.line_no, l);
    serverLines.current = [...byNo.values()].sort((a, b) => a.line_no - b.line_no);
    if (sendHeader) serverHeader.current = { ...header, document_no: res.document_no };
    setRejected((prev) =>
      prev.size === refused.size && [...refused].every(([k, v]) => prev.get(k) === v) ? prev : refused,
    );
    if (headerRefused) throw new Error(headerRefused);
    return held.size > 0 || refused.size > 0 || !headerReady ? "held" : "saved";
  };

  const auto = useAutosave<VoucherDraft>(saveDraft);
  const form = auto.form;
  const save = auto.state;
  const error = auto.error;
  const change = auto.change;
  const saveNow = auto.saveNow;

  useEffect(() => {
    if (!loaded.data) return;
    const [draft] = loaded.data;
    const withLine = { ...draft, lines: withBlank(draft.lines, draft.next_line_no) };
    savedId.current = isNew ? null : draft.id;
    version.current = draft.version;
    serverLines.current = draft.lines;
    serverHeader.current = isNew ? null : headerOf(draft);
    auto.reset(withLine);
    setSelected(withLine.lines[0]?.line_no ?? null);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [loaded.data]);

  const runCheck = () => {
    const id = savedId.current;
    if (id === null) return;
    let live = true;
    glApi.previewDraft(book, id).then(
      () => live && setPostProblem(null),
      (e: unknown) => live && setPostProblem(e instanceof Error ? e.message : String(e)),
    );
    return () => {
      live = false;
    };
  };
  useIdleCheck(runCheck, save === "saved" && savedId.current !== null, [book, auto.savedTick]);
  useEffect(() => {
    if (!loaded.data || isNew) return;
    return runCheck();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [loaded.data]);

  const busGroups = loaded.data?.[4] ?? [];
  const prodGroups = loaded.data?.[5] ?? [];
  const accounts = accountCards.list;
  const accountById = useMemo(() => new Map(accounts.map((a) => [a.id, a])), [accounts]);
  const bankGroupAccounts = useBankGroupAccounts(book);
  const glOptions = useMemo(
    () => withAccountColumns(accountOptions(accounts, { directOnly: true, exclude: bankGroupAccounts }), accounts),
    [accounts, bankGroupAccounts],
  );
  const glOptionIds = useMemo(() => new Set(glOptions.map((o) => o.id)), [glOptions]);
  const banks = bankCards.list;
  const parties = partyCards.list;
  const currentLine = form?.lines.find((l) => l.line_no === selected) ?? null;
  const currentParty =
    currentLine && (currentLine.account_type === "customer" || currentLine.account_type === "vendor")
      ? (currentLine.account_id ?? null)
      : null;
  const currentPartyKind = currentLine?.account_type === "vendor" ? "vendor" : "customer";
  const partyStats = useLoad(
    () =>
      currentParty === null
        ? Promise.resolve(null)
        : arApApi.partyStatistics(book, currentPartyKind, currentParty).catch(() => null),
    [book, currentPartyKind, currentParty],
  );

  const recordOf = (l: VoucherDraftLine): LineRecord | undefined => {
    if (l.account_id === null) return undefined;
    const id = l.account_id;
    if (l.account_type === "gl_account") {
      const a = accountById.get(id);
      return a && { code: a.code, name: a.name, balance: amount(a.balance), card: `${bookPath}/gl/accounts/${a.id}` };
    }
    if (l.account_type === "bank_account") {
      const b = banks.find((x) => x.id === id);
      return (
        b && {
          code: b.code,
          name: b.name,
          balance: money(b.book_balance.amount, b.book_balance.currency),
          card: `${bookPath}/bank/accounts/${b.id}`,
        }
      );
    }
    const p = parties.find((x) => x.system_id === id && x.kind === l.account_type);
    if (!p) return undefined;
    const stats = partyStats.data && partyStats.data.party_id === p.system_id ? partyStats.data : null;
    return {
      code: p.document_no,
      name: p.name,
      balance: stats ? amount(stats.balance_lcy) : null,
      card: `${bookPath}/${p.kind === "customer" ? "customers" : "vendors"}/${p.system_id}`,
    };
  };

  if (!form) {
    return (
      <DocumentPage
        caption="Journal Voucher"
        title=""
        loading={loaded.loading || !loaded.error}
        error={loaded.error}
        header={null}
        lines={null}
      />
    );
  }

  const partyLookup = (kind: "customer" | "vendor", keep: number | null): LookupSource => ({
    options: parties.filter((p) => p.kind === kind && (!p.blocked || p.system_id === keep)).map(partyOption),
    headers: PARTY_HEADERS,
    listTitle: kind === "customer" ? "Customers" : "Vendors",
    onNew: () => partyCards.openNew(`${bookPath}/${kind === "customer" ? "customers" : "vendors"}/new`),
  });
  const glLookup: LookupSource = {
    options: glOptions,
    headers: ACCOUNT_LOOKUP_HEADERS,
    listTitle: "G/L Accounts",
    onNew: () => accountCards.openNew(`${bookPath}/gl/accounts/new`),
  };
  const lookupFor = (l: VoucherDraftLine): LookupSource => {
    const keep = l.account_id;
    if (l.account_type === "gl_account" && (keep === null || glOptionIds.has(keep))) return glLookup;
    if (l.account_type === "bank_account")
      return {
        options: banks
          .filter((b) => !b.blocked || b.id === keep)
          .map((b) => ({ id: b.id, code: b.code, name: b.name, extra: [b.currency] })),
        headers: ["No.", "Name", "Currency"],
        listTitle: "Bank Accounts",
        onNew: () => bankCards.openNew(`${bookPath}/bank/accounts/new`),
      };
    if (l.account_type === "customer" || l.account_type === "vendor") return partyLookup(l.account_type, keep);
    return {
      options: withAccountColumns(accountOptions(accounts, { directOnly: true, includeId: keep, exclude: bankGroupAccounts }), accounts),
      headers: ACCOUNT_LOOKUP_HEADERS,
      listTitle: "G/L Accounts",
      onNew: () => accountCards.openNew(`${bookPath}/gl/accounts/new`),
    };
  };

  const now = () => auto.latest() ?? form;

  const setLine = (lineNo: number, patch: Partial<VoucherDraftLine>) =>
    change((f) => ({ ...f, lines: withBlank(f.lines.map((l) => (l.line_no === lineNo ? { ...l, ...patch } : l))) }));

  const addLine = () => {
    const cur = now();
    const lines = withBlank(cur.lines);
    if (lines !== cur.lines) change({ ...cur, lines });
    setSelected(lines[lines.length - 1].line_no);
  };

  const duplicateLine = (rowIndex?: number) => {
    const cur = now();
    const src = rowIndex !== undefined ? cur.lines[rowIndex] : cur.lines.find((l) => l.line_no === selected);
    if (!src) return;
    const no = nextNo(cur.lines);
    const kept = cur.lines.filter((l, i) => !(i === cur.lines.length - 1 && isEmptyDraftLine(l)));
    change({ ...cur, lines: withBlank([...kept, { ...src, line_no: no }]) });
    setSelected(no);
  };

  const deleteLine = (rowIndex?: number) => {
    const cur = now();
    const targetNo = rowIndex !== undefined ? cur.lines[rowIndex]?.line_no ?? null : selected;
    if (targetNo === null) return;
    const kept = withBlank(cur.lines.filter((l) => l.line_no !== targetNo));
    change({ ...cur, lines: kept });
    setSelected(kept[0]?.line_no ?? null);
  };

  const autoBalanceLine = (rowIndex?: number) => {
    const cur = now();
    const target = rowIndex !== undefined ? cur.lines[rowIndex] : cur.lines.find((l) => l.line_no === selected);
    if (!target) return;
    const others = cur.lines.filter((l) => l.line_no !== target.line_no);
    const dr = sumDecimals(others.map((l) => amountText(l.debit)));
    const cr = sumDecimals(others.map((l) => amountText(l.credit)));
    const diff = subtractDecimals(dr, cr);
    if (isZero(diff)) return;
    if (diff.units > 0n) {
      setLine(target.line_no, { debit: "", credit: decimalText(diff) });
    } else {
      setLine(target.line_no, { debit: decimalText({ units: -diff.units, scale: diff.scale }), credit: "" });
    }
  };

  const pickAccount = (l: VoucherDraftLine, accountId: number) => {
    const before = recordOf(l)?.name ?? "";
    const rec = recordOf({ ...l, account_id: accountId });
    const keepText = l.description.trim() !== "" && l.description !== before;
    const acc = l.account_type === "gl_account" ? accountById.get(accountId) : undefined;
    const defaults = acc && (acc.gen_posting_type || acc.vat_bus_group || acc.vat_prod_group)
      ? {
          gen_posting_type: acc.gen_posting_type ?? null,
          vat_bus_group: acc.vat_bus_group ?? null,
          vat_prod_group: acc.vat_prod_group ?? null,
        }
      : {};
    setLine(l.line_no, {
      account_id: accountId,
      description: keepText ? l.description : (rec?.name ?? l.description),
      ...defaults,
    });
  };

  const pickType = (l: VoucherDraftLine, type: string) => {
    if (type === l.account_type) return;
    const before = recordOf(l)?.name ?? "";
    setLine(l.line_no, {
      account_type: type,
      account_id: null,
      description: before !== "" && l.description === before ? "" : l.description,
      ...(type === "gl_account" ? {} : { gen_posting_type: null, vat_bus_group: null, vat_prod_group: null }),
    });
  };

  const copyCellAbove = (rowIndex: number, _colIndex: number, ariaLabel: string) => {
    const cur = now();
    const above = cur.lines[rowIndex - 1];
    const target = cur.lines[rowIndex];
    if (!above || !target) return;
    const key = ariaLabel.toLowerCase();
    if (key.includes("account")) setLine(target.line_no, { account_type: above.account_type, account_id: above.account_id });
    else if (key.includes("description")) setLine(target.line_no, { description: above.description });
    else if (key.includes("debit")) setLine(target.line_no, { debit: above.debit, credit: "" });
    else if (key.includes("credit")) setLine(target.line_no, { credit: above.credit, debit: "" });
  };

  const openTemplates = () =>
    runner.run(async () => {
      auto.setError(null);
      const list = await setupApi.voucherTemplates(book);
      setTemplates(list);
      setPickedTemplateId(list[0]?.id ?? null);
      setConfirm("templates");
    }, "The standard journals can't be loaded");

  const applyTemplate = () => {
    const tpl = templates.find((t) => t.id === pickedTemplateId);
    if (!tpl) return;
    const cur = now();
    const existing = cur.lines.filter((l) => !isEmptyDraftLine(l));
    let no = nextNo(existing);
    const inserted: VoucherDraftLine[] = tpl.lines.map((l) => ({
      line_no: no++,
      account_type: l.account_type || "gl_account",
      account_id: l.account_id,
      description: l.description,
      debit: l.debit,
      credit: l.credit,
    }));
    change({
      ...cur,
      description: cur.description || tpl.description || tpl.name,
      lines: withBlank([...existing, ...inserted]),
    });
    setSelected(inserted[0]?.line_no ?? null);
    setConfirm(null);
  };

  const activeLines = form.lines.filter((l) => !isEmptyDraftLine(l));
  const totals = draftTotals(activeLines);
  const readyToPost = canPost(activeLines);
  const current = form.lines.find((l) => l.line_no === selected) ?? null;
  const currentRecord = current ? recordOf(current) : undefined;

  const post = () =>
    runner
      .run(async () => {
        setConfirm(null);
        await saveNow();
        setWorking([
          `Journal Voucher ${form.document_no}`.trim(),
          `Posting lines ${activeLines.length}`,
          "Posting to G/L",
        ]);
        const id = savedId.current;
        if (id === null) throw new Error("The journal voucher has no lines to post.");
        let res;
        try {
          res = await glApi.postDraft(book, id);
        } finally {
          setWorking(null);
        }
        setPosted({ number: res.document_no, tx: res.transaction_id });
      }, "The journal voucher can't be posted")
      .finally(() => setConfirm(null));

  const remove = () =>
    runner
      .run(async () => {
        auto.cancel();
        await saveNow();
        const id = savedId.current;
        auto.cancel();
        if (id !== null) await glApi.deleteDraft(book, id);
        navigate(-1);
      }, "The journal voucher can't be deleted")
      .finally(() => setConfirm(null));

  const lineActive = (l: VoucherDraftLine) => !isEmptyDraftLine(l) || l.line_no === selected;
  const noAmount = (l: VoucherDraftLine) =>
    l.account_id !== null && isZero(sumDecimals([amountText(l.debit), amountText(l.credit)]));
  const baseCurrency = loaded.data?.[6]?.base_currency ?? null;
  const foreignBankProblem = (l: VoucherDraftLine): string | null => {
    if (l.account_type !== "bank_account" || l.account_id === null || baseCurrency === null) return null;
    const b = banks.find((x) => x.id === l.account_id);
    if (!b || !b.currency || b.currency === baseCurrency) return null;
    return `Bank account ${b.code} is in ${b.currency}. A journal voucher can't take ${b.currency} lines yet, so post this with a bank transfer or a receipt/payment instead.`;
  };
  const cellProblem = (l: VoucherDraftLine, v: string) => amountProblemOf(v, baseScale) ?? rejected.get(l.line_no) ?? null;

  const issues: JournalIssue[] =
    activeLines.length === 0
      ? []
      : [
          ...(form.posting_date === "" ? [{ text: "Posting Date must have a value." }] : []),
          ...activeLines.flatMap((l, i) => {
            const blockedBank =
              l.account_type === "bank_account" ? banks.find((b) => b.id === l.account_id && b.blocked) : undefined;
            const p =
              heldLineProblem(l, baseScale) ??
              rejected.get(l.line_no) ??
              lineProblem(l) ??
              foreignBankProblem(l) ??
              (blockedBank ? `Bank Account ${blockedBank.code} is blocked. Choose another bank account.` : null);
            return p ? [{ text: `Line ${i + 1}: ${p}`, line: l.line_no, onOpen: () => setSelected(l.line_no) }] : [];
          }),
          ...(activeLines.length < 2 ? [{ text: "A journal voucher needs at least two lines." }] : []),
          ...(activeLines.length >= 2 && !totals.balanced
            ? [{ text: `The lines do not balance. Balance: ${totals.balance}` }]
            : []),
        ];
  if (issues.length === 0 && activeLines.length > 0 && save === "saved" && postProblem) issues.push({ text: postProblem });

  // BACKEND-GAP(field): General Journal Currency Code / Amount per line: a voucher draft line has only
  // debit and credit in LCY, so a foreign-currency bank account (KHR) can't be used on a journal voucher.
  const columns: LineColumn<VoucherDraftLine>[] = [
    {
      id: "type",
      header: "Account Type",
      width: 120,
      render: (l) => (
        <CellChoice
          label="Account Type"
          value={l.account_type}
          choices={[...VOUCHER_ACCOUNT_TYPES]}
          onChange={(v) => pickType(l, v)}
          onFocus={() => setSelected(l.line_no)}
        />
      ),
    },
    {
      id: "account",
      header: "Account No.",
      width: 130,
      render: (l) => (
        <CellLookup
          {...lookupFor(l)}
          label="Account No."
          required={lineActive(l) && l.account_id === null}
          value={l.account_id ?? null}
          onPick={(v) => pickAccount(l, Number(v))}
          onFocus={() => setSelected(l.line_no)}
        />
      ),
    },
    {
      id: "name",
      header: "Account Name",
      width: 180,
      render: (l) => {
        const name = recordOf(l)?.name ?? "";
        const p = foreignBankProblem(l);
        return p ? <Text className={s.lineProblem} title={p}>{`${name} (${p})`}</Text> : name;
      },
    },
    {
      id: "description",
      header: "Description",
      width: 220,
      render: (l) => (
        <CellText
          label="Description"
          value={l.description}
          onChange={(v) => setLine(l.line_no, { description: v })}
          onFocus={() => setSelected(l.line_no)}
        />
      ),
    },
    {
      id: "debit",
      header: "Debit Amount",
      width: 120,
      align: "end",
      render: (l) => (
        <CellText
          label="Debit Amount"
          amount
          required={noAmount(l)}
          value={l.debit}
          problem={cellProblem(l, l.debit)}
          onChange={(v) => setLine(l.line_no, { debit: v })}
          onCommit={() => setLine(l.line_no, { debit: amountText(l.debit) || l.debit })}
          onFocus={() => setSelected(l.line_no)}
        />
      ),
    },
    {
      id: "credit",
      header: "Credit Amount",
      width: 120,
      align: "end",
      render: (l) => (
        <CellText
          label="Credit Amount"
          amount
          required={noAmount(l)}
          value={l.credit}
          problem={cellProblem(l, l.credit)}
          onChange={(v) => setLine(l.line_no, { credit: v })}
          onCommit={() => setLine(l.line_no, { credit: amountText(l.credit) || l.credit })}
          onFocus={() => setSelected(l.line_no)}
        />
      ),
    },
    ...(
      [
        { id: "gen_type", header: "Gen. Posting Type", key: "gen_posting_type", choices: GEN_POSTING_TYPES },
        { id: "vat_bus", header: "VAT Bus. Posting Group", key: "vat_bus_group", choices: groupChoices(busGroups) },
        { id: "vat_prod", header: "VAT Prod. Posting Group", key: "vat_prod_group", choices: groupChoices(prodGroups) },
      ] as const
    ).map((c) => ({
      id: c.id,
      header: c.header,
      width: 130,
      render: (l: VoucherDraftLine) =>
        l.account_type === "gl_account" ? (
          <CellChoice
            label={c.header}
            value={l[c.key] ?? ""}
            choices={c.choices}
            onChange={(v) => setLine(l.line_no, { [c.key]: v || null })}
            onFocus={() => setSelected(l.line_no)}
          />
        ) : (
          <CellText label={c.header} value="" disabled onChange={() => undefined} />
        ),
    })),
  ];

  return (
    <>
      <DocumentPage
        caption="Journal Voucher"
        title={[form.document_no, form.description].filter(Boolean).join(" · ")}
        save={save}
        headerIcons={[{ label: "Delete", icon: <DeleteRegular />, disabled: busy, onClick: () => setConfirm("delete") }]}
        // BACKEND-GAP(missing): left out because the backend has nothing for them: Renumber Document
        // Numbers, Reconcile, Apply Entries (Process); Edit in Excel (Page); Test Report (Post/Print);
        // the Approve / Request Approval / Bank / Application / Payroll / Incoming Document groups are
        // not listed here yet. Simple / Classic View (Page) does not apply: the voucher is not a
        // journal grid.
        groups={[
          {
            label: "Process",
            actions: [
              {
                label: "Post",
                icon: <CheckmarkCircleRegular />,
                split: true,
                disabled: !readyToPost || busy,
                onClick: () => setConfirm("post"),
                menu: [
                  {
                    label: "Post",
                    icon: <CheckmarkCircleRegular />,
                    disabled: !readyToPost || busy,
                    onClick: () => setConfirm("post"),
                  },
                  {
                    label: "Preview Posting",
                    icon: <PreviewLinkRegular />,
                    disabled: busy,
                    onClick: () => setConfirm("preview"),
                  },
                  greyed("Post and Print", <PrintRegular />),
                  greyed("Test Report", <DocumentTextRegular />),
                ],
              },
              {
                label: "Get Standard Journals...",
                icon: <DocumentCopyRegular />,
                disabled: busy,
                onClick: () => void openTemplates(),
              },
              {
                label: "Delete",
                icon: <DeleteRegular />,
                disabled: busy || (isNew && savedId.current === null),
                onClick: () => setConfirm("delete"),
              },
            ],
          },
          {
            label: "Line",
            // BACKEND-GAP(field): a draft line (gl/vouchers/drafts) has no dimensions; posting a
            // voucher directly (gl/vouchers/post) takes them per line.
            actions: [greyed("Dimensions", <TagMultipleRegular />)],
          },
          {
            label: "Account",
            actions: [
              {
                label: "Card",
                icon: <CardUiRegular />,
                disabled: !currentRecord,
                onClick: () => currentRecord && navigate(currentRecord.card),
              },
            ],
          },
          {
            label: "Page",
            actions: [
              greyed("Next Doc No.", <ArrowNextRegular />),
              greyed("Previous Doc No.", <ArrowPreviousRegular />),
              greyed("New Document Number", <DocumentAddRegular />),
              greyed("Show Lines with Issues", <ErrorCircleRegular />),
            ],
          },
        ]}
        loading={false}
        error={null}
        header={
          <>
            {error && (
              <MessageBar intent="error">
                <MessageBarBody>{error}</MessageBarBody>
              </MessageBar>
            )}
            <FastTab title="General">
              <FieldGrid
                left={
                  <>
                    <SeriesNoField
                      label="Document No."
                      usage="general_journal"
                      date={form.posting_date}
                      value={form.document_no}
                      onChange={(v) => change({ ...form, document_no: v })}
                    />
                    <TextField
                      label="Posting Date"
                      required
                      type="date"
                      value={form.posting_date}
                      onChange={(v) => change({ ...form, posting_date: v })}
                      info={POSTING_DATE_INFO}
                    />
                    <TextField
                      label="VAT Date"
                      type="date"
                      value={form.vat_date ?? ""}
                      onChange={(v) => change({ ...form, vat_date: v || null })}
                    />
                  </>
                }
                right={
                  <TextField
                    label="Description"
                    value={form.description}
                    onChange={(v) => change({ ...form, description: v })}
                  />
                }
              />
            </FastTab>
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
              {
                label: "Balance Line (F9)",
                icon: <CalculatorRegular />,
                disabled: selected === null || totals.balanced,
                onClick: () => autoBalanceLine(),
              },
              { label: "Delete Line", icon: <DeleteRegular />, disabled: selected === null, onClick: () => deleteLine() },
            ],
          },
        ]}
        lines={
          <LinesGrid
            rows={form.lines}
            columns={columns}
            rowKey={(l) => l.line_no}
            selectedKey={selected}
            onSelect={(l) => setSelected(l.line_no)}
            rowDeps={[accounts, banks, parties, busGroups, prodGroups, baseScale, rejected]}
            keys={{
              onCopyAbove: copyCellAbove,
              onDuplicateRow: (idx) => duplicateLine(idx),
              onDeleteRow: (idx) => deleteLine(idx),
              onAutoBalance: (idx) => autoBalanceLine(idx),
              onAddRow: addLine,
            }}
          />
        }
        totals={
          <FieldGrid
            left={
              <>
                <TextField label="Number of Lines" value={String(totals.lines)} readOnly number />
                <TextField label="Total Debit" value={totals.debit} readOnly number />
              </>
            }
            right={
              <>
                <TextField label="Balance" value={totals.balance} readOnly number strong />
                <TextField label="Total Credit" value={totals.credit} readOnly number />
              </>
            }
          />
        }
        factbox={
          <FactBoxPane>
            <JournalCheckFactBox
              linesChecked={activeLines.length}
              issues={issues}
              currentLine={selected}
              onRefresh={() => void saveNow().then(() => runCheck())}
            />
            <FactBox title="Journal Line Details">
              {current && !isEmptyDraftLine(current) ? (
                <div className={s.detail}>
                  <Text className={s.detailLabel}>Account No.</Text>
                  <Text className={s.detailValue}>{currentRecord?.code ?? ""}</Text>
                  <Text className={s.detailLabel}>Account Name</Text>
                  <Text className={s.detailValue}>{currentRecord?.name ?? ""}</Text>
                  {currentRecord?.balance != null && (
                    <>
                      <Text className={s.detailLabel}>Account Balance</Text>
                      <Text className={s.detailValue}>{currentRecord.balance}</Text>
                    </>
                  )}
                </div>
              ) : (
                <NothingToShow />
              )}
            </FactBox>
          </FactBoxPane>
        }
      />
      <ConfirmDialog
        open={confirm === "post"}
        title="Post"
        busy={busy}
        onYes={() => void post()}
        onNo={() => setConfirm(null)}
      >
        {postQuestion("Journal Voucher", form.document_no)}
      </ConfirmDialog>
      <PostingPreviewDialog
        open={confirm === "preview"}
        load={async () => {
          await saveNow();
          return voucherPreview(book, savedId.current ?? 0);
        }}
        canPost={readyToPost}
        busy={busy}
        onPost={() => void post()}
        onClose={() => setConfirm(null)}
      />
      <ConfirmDialog
        open={confirm === "delete"}
        title="Delete"
        busy={busy}
        onYes={() => void remove()}
        onNo={() => setConfirm(null)}
      >
        {form.document_no.trim() !== ""
          ? `Do you want to delete journal voucher ${form.document_no}? Its lines are deleted with it.`
          : "Do you want to delete this journal voucher? Its lines are deleted with it."}
      </ConfirmDialog>
      <ConfirmDialog
        open={confirm === "templates"}
        wide
        title="Get Standard Journals"
        yesLabel="Insert Lines"
        noLabel="Cancel"
        canConfirm={pickedTemplateId !== null}
        onYes={applyTemplate}
        onNo={() => setConfirm(null)}
      >
        {templates.length === 0 ? (
          <Text>No voucher templates found. Create one in General Ledger → Voucher Templates.</Text>
        ) : (
          <DataTable
            label="Standard Journals"
            rows={templates}
            rowKey={(t) => t.id}
            selectedKey={pickedTemplateId}
            onSelect={(t) => setPickedTemplateId(t.id)}
            columns={[
              { id: "name", header: "Code / Name", width: 180, render: (t) => t.name },
              { id: "desc", header: "Description", width: 280, render: (t) => t.description },
              { id: "n", header: "Lines", width: 80, align: "end", render: (t) => String(t.lines.length) },
            ]}
          />
        )}
      </ConfirmDialog>
      <WorkingDialog open={working !== null} lines={working ?? []} />
      <PostedDialog
        posted={posted}
        noun="Journal Voucher"
        listName="Posted Journal Vouchers"
        onOpen={() => posted && navigate(`${bookPath}/gl/vouchers/${encodeURIComponent(posted.tx)}`, { replace: true })}
        onClose={() => posted && navigate(`${bookPath}/gl/vouchers`, selectAfterPost(posted.tx))}
      />
      {runner.dialog}
    </>
  );
}
