import { useEffect, useMemo, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import {
  Button,
  Input,
  Popover,
  PopoverSurface,
  PopoverTrigger,
  Tooltip,
  makeStyles,
  mergeClasses,
  tokens,
} from "@fluentui/react-components";
import {
  AddRegular,
  ArrowCounterclockwiseRegular,
  CheckmarkCircleRegular,
  CheckmarkRegular,
  DismissRegular,
  EyeRegular,
  OptionsRegular,
  SaveRegular,
  ScalesRegular,
} from "@fluentui/react-icons";
import {
  fmtMoney,
  v4Api,
  type L5AccountType,
  type NativeBankAccount,
  type NativeCurrency,
  type NativeCustomer,
  type NativeDimension,
  type NativeDimensionValue,
  type NativeFixedAsset,
  type NativeGlAccount,
  type NativeJournalLineInput,
  type NativeJournalPreviewOut,
  type NativeJournalVoucherOut,
  type NativeVatPostingSetup,
  type NativeVendor,
} from "../api";
import {
  AccountFieldPopup,
  L5_TYPE_META,
  type PickedVoucherLineSpec,
} from "../components/AccountFieldPopup";
import {
  LineAttributesPopup,
  type AttrTabKey,
  type LineAttributesValue,
} from "../components/LineAttributesPopup";
import { PostingPreviewPopup } from "../components/PostingPreviewPopup";
import { DocumentTemplate } from "../templates";

const FA_DOC_SHORT: Record<string, string> = {
  acquisition: "Acquisition",
  depreciation: "Depreciation",
  write_down: "Write-down",
  disposal: "Disposal",
};

interface DraftLine {
  key: number;
  accountType: L5AccountType;
  targetId: string;
  subDocType: string;
  appliesToDocNo: string;
  sourceCurrency: string;
  sourceAmount: string;
  vatDirection: "" | "purchase" | "sales";
  vatBusGroup: string;
  vatProdGroup: string;
  pricesIncludeVat: boolean;
  dimensions: Record<string, string>;
  description: string;
  debit: string;
  credit: string;
}

interface LinePillItem {
  key: string;
  shortText: string;
  detailLabel: string;
  detailValue: string;
  action: "account" | AttrTabKey;
}

function makeBlankLine(key: number, defaultDesc = "", accountType: L5AccountType = "gl_account"): DraftLine {
  return {
    key,
    accountType,
    targetId: "",
    subDocType: "",
    appliesToDocNo: "",
    sourceCurrency: "",
    sourceAmount: "",
    vatDirection: "",
    vatBusGroup: "",
    vatProdGroup: "",
    pricesIncludeVat: true,
    dimensions: {},
    description: defaultDesc,
    debit: "",
    credit: "",
  };
}

function parseNum(raw: string): number {
  const cleaned = raw.replace(/,/g, "").trim();
  if (!cleaned) return 0;
  const n = Number(cleaned);
  return Number.isFinite(n) && n > 0 ? Math.round(n * 100) / 100 : 0;
}

const useStyles = makeStyles({
  headerGrid: {
    display: "grid",
    gridTemplateColumns: "152px 160px minmax(240px, 1fr) 180px",
    columnGap: "20px",
    rowGap: "12px",
    alignItems: "end",
    "@media (max-width: 960px)": {
      gridTemplateColumns: "1fr 1fr",
    },
  },
  fieldCol: {
    display: "flex",
    flexDirection: "column",
    rowGap: "3px",
  },
  fieldLabel: {
    fontSize: "11.5px",
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground3,
  },
  table: {
    width: "100%",
    borderCollapse: "collapse",
    tableLayout: "fixed",
  },
  th: {
    padding: "9px 8px",
    fontSize: "12px",
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground3,
    borderBottom: `1px solid ${tokens.colorNeutralStroke2}`,
    textAlign: "left",
    userSelect: "none",
  },
  thRight: { textAlign: "right" },
  thCenter: { textAlign: "center" },
  tr: {
    borderBottom: "1px solid #F1F5F9",
    ":hover": {
      backgroundColor: "#FAFBFD",
    },
  },
  tdIndex: {
    padding: "8px 6px",
    textAlign: "center",
    fontSize: "12px",
    color: tokens.colorNeutralForeground3,
    fontFamily: tokens.fontFamilyMonospace,
    verticalAlign: "middle",
  },
  tdCell: {
    padding: "5px 8px",
    verticalAlign: "middle",
  },
  acctUnderlineField: {
    display: "flex",
    alignItems: "center",
    columnGap: "6px",
    minHeight: "32px",
    padding: "2px 2px 3px 0",
    borderBottom: `1px solid ${tokens.colorNeutralStroke1}`,
    transitionProperty: "border-color",
    transitionDuration: "120ms",
    ":focus-within": {
      borderBottomColor: "#0F766E",
      borderBottomWidth: "2px",
      paddingBottom: "2px",
    },
  },
  prefixIconBtn: {
    border: "none",
    width: "26px",
    height: "24px",
    borderRadius: "4px",
    display: "inline-flex",
    alignItems: "center",
    justifyContent: "center",
    cursor: "pointer",
    flexShrink: 0,
    fontSize: "15px",
    ":hover": {
      filter: "brightness(0.94)",
    },
  },
  acctInlineInput: {
    flex: 1,
    minWidth: "120px",
    border: "none",
    outline: "none",
    backgroundColor: "transparent",
    fontSize: "13px",
    color: tokens.colorNeutralForeground1,
    padding: "2px 0",
    "::placeholder": {
      color: tokens.colorNeutralForeground4,
    },
  },
  // Account name floor lock: guarantees code + account name are never crushed by pills
  acctValueBtn: {
    flex: 1,
    minWidth: "135px",
    border: "none",
    backgroundColor: "transparent",
    textAlign: "left",
    padding: "2px 0",
    cursor: "pointer",
    display: "flex",
    alignItems: "center",
    columnGap: "6px",
    overflow: "hidden",
    whiteSpace: "nowrap",
    fontSize: "13px",
    color: tokens.colorNeutralForeground1,
  },
  acctCode: {
    fontFamily: tokens.fontFamilyMonospace,
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground1,
    flexShrink: 0,
  },
  acctName: {
    overflow: "hidden",
    textOverflow: "ellipsis",
    whiteSpace: "nowrap",
  },
  subMetaPill: {
    border: "none",
    backgroundColor: "#E6F4F2",
    color: "#0F766E",
    fontSize: "11px",
    fontWeight: tokens.fontWeightSemibold,
    fontFamily: tokens.fontFamilyMonospace,
    padding: "1px 6px",
    borderRadius: "4px",
    whiteSpace: "nowrap",
    cursor: "pointer",
    flexShrink: 0,
    ":hover": {
      backgroundColor: "#CCFBF1",
    },
  },
  overflowBadge: {
    border: "none",
    backgroundColor: "#F1F5F9",
    color: "#334155",
    fontSize: "11px",
    fontWeight: tokens.fontWeightSemibold,
    fontFamily: tokens.fontFamilyMonospace,
    padding: "1px 6px",
    borderRadius: "4px",
    whiteSpace: "nowrap",
    cursor: "pointer",
    flexShrink: 0,
    ":hover": {
      backgroundColor: "#E2E8F0",
    },
  },
  popoverCard: {
    padding: "10px 14px",
    backgroundColor: "#FFFFFF",
    border: `1px solid ${tokens.colorNeutralStroke1}`,
    borderRadius: "6px",
    boxShadow: "0 8px 24px rgba(15, 23, 42, 0.12)",
    minWidth: "230px",
  },
  popoverRow: {
    display: "flex",
    alignItems: "baseline",
    justifyContent: "space-between",
    columnGap: "14px",
    padding: "3px 0",
    fontSize: "12px",
  },
  balanceHint: {
    fontSize: "11px",
    color: tokens.colorNeutralForeground3,
    fontFamily: tokens.fontFamilyMonospace,
    fontVariantNumeric: "tabular-nums",
    whiteSpace: "nowrap",
    flexShrink: 0,
  },
  rightMiniBtn: {
    border: "none",
    backgroundColor: "transparent",
    color: tokens.colorNeutralForeground3,
    cursor: "pointer",
    padding: "3px 4px",
    display: "inline-flex",
    alignItems: "center",
    borderRadius: "4px",
    flexShrink: 0,
    ":hover": {
      color: "#0F766E",
      backgroundColor: "#F1F5F9",
    },
  },
  rightMiniBtnActive: {
    color: "#0F766E",
  },
  cellInput: { width: "100%" },
  numInput: {
    width: "100%",
    "& input": {
      textAlign: "right",
      fontFamily: tokens.fontFamilyMonospace,
      fontVariantNumeric: "tabular-nums",
    },
  },
  readCell: {
    padding: "10px 8px",
    fontSize: "13.5px",
    color: tokens.colorNeutralForeground1,
    verticalAlign: "middle",
  },
  readNum: {
    padding: "10px 8px",
    textAlign: "right",
    fontFamily: tokens.fontFamilyMonospace,
    fontVariantNumeric: "tabular-nums",
    fontSize: "13.5px",
    verticalAlign: "middle",
  },
  delBtn: {
    border: "none",
    backgroundColor: "transparent",
    color: tokens.colorNeutralForeground3,
    cursor: "pointer",
    padding: "4px",
    borderRadius: "4px",
    display: "inline-flex",
    alignItems: "center",
    justifyContent: "center",
    ":hover": {
      color: "#DC2626",
      backgroundColor: "#FEE2E2",
    },
  },
  addRowStrip: {
    padding: "8px 8px",
    borderBottom: `1px solid ${tokens.colorNeutralStroke2}`,
  },
  tdTotalLabel: {
    padding: "11px 8px",
    fontWeight: tokens.fontWeightSemibold,
    fontSize: "13.5px",
    borderTop: `1px solid ${tokens.colorNeutralForeground1}`,
    borderBottom: `3px double ${tokens.colorNeutralForeground1}`,
  },
  tdTotalNum: {
    padding: "11px 8px",
    textAlign: "right",
    fontFamily: tokens.fontFamilyMonospace,
    fontVariantNumeric: "tabular-nums",
    fontWeight: tokens.fontWeightBold,
    fontSize: "14px",
    borderTop: `1px solid ${tokens.colorNeutralForeground1}`,
    borderBottom: `3px double ${tokens.colorNeutralForeground1}`,
  },
  balanceOk: {
    display: "inline-flex",
    alignItems: "center",
    columnGap: "5px",
    marginLeft: "16px",
    fontSize: "12.5px",
    fontWeight: tokens.fontWeightMedium,
    color: "#059669",
  },
  balanceDiff: {
    display: "inline-flex",
    alignItems: "center",
    columnGap: "10px",
    marginLeft: "16px",
    fontSize: "12.5px",
    fontWeight: tokens.fontWeightMedium,
    color: "#D97706",
  },
  quickBalanceLink: {
    border: "none",
    backgroundColor: "#FEF3C7",
    color: "#B45309",
    fontSize: "12px",
    fontWeight: tokens.fontWeightSemibold,
    padding: "2px 8px",
    borderRadius: "4px",
    cursor: "pointer",
    ":hover": { backgroundColor: "#FDE68A" },
  },
});

export default function VoucherEntryPage() {
  const s = useStyles();
  const { book = "DEFAULT", voucherNo } = useParams();
  const navigate = useNavigate();
  const base = `/v4/b/${encodeURIComponent(book)}`;

  // Master data for L5 accounts + Tax + Dimensions + Currencies
  const [allGlAccounts, setAllGlAccounts] = useState<NativeGlAccount[]>([]);
  const [glBalances, setGlBalances] = useState<Record<number, string>>({});
  const [banks, setBanks] = useState<NativeBankAccount[]>([]);
  const [customers, setCustomers] = useState<NativeCustomer[]>([]);
  const [vendors, setVendors] = useState<NativeVendor[]>([]);
  const [assets, setAssets] = useState<NativeFixedAsset[]>([]);
  const [taxSetups, setTaxSetups] = useState<NativeVatPostingSetup[]>([]);
  const [dimensions, setDimensions] = useState<NativeDimension[]>([]);
  const [dimValuesByCode, setDimValuesByCode] = useState<Record<string, NativeDimensionValue[]>>({});
  const [currencies, setCurrencies] = useState<NativeCurrency[]>([]);

  // 4 clean first-screen header fields
  const [postingDate, setPostingDate] = useState("2026-12-20");
  const [docNoInput, setDocNoInput] = useState("");
  const [summary, setSummary] = useState("");
  const [externalNo, setExternalNo] = useState("");

  // Lines & inline quick-code buffer
  const [lines, setLines] = useState<DraftLine[]>([
    makeBlankLine(1),
    makeBlankLine(2),
    makeBlankLine(3),
    makeBlankLine(4),
  ]);
  const [nextKey, setNextKey] = useState(5);
  const [quickQueries, setQuickQueries] = useState<Record<number, string>>({});

  // Scheme A Unified Popups:
  // 1) Left prefix icon -> AccountFieldPopup
  // 2) Right micro-icon / pill -> LineAttributesPopup (Tax / Dimensions / FX)
  // 3) Top toolbar -> PostingPreviewPopup (6 ledger tabs)
  const [activeFieldLineKey, setActiveFieldLineKey] = useState<number | null>(null);
  const [fieldInitialSearch, setFieldInitialSearch] = useState("");
  const [activeAttrLineKey, setActiveAttrLineKey] = useState<number | null>(null);
  const [attrInitialTab, setAttrInitialTab] = useState<AttrTabKey | undefined>(undefined);
  const [previewOpen, setPreviewOpen] = useState(false);

  const [savedVoucher, setSavedVoucher] = useState<NativeJournalVoucherOut | null>(null);
  const [preview, setPreview] = useState<NativeJournalPreviewOut | null>(null);
  const [busy, setBusy] = useState(false);
  const [banner, setBanner] = useState<{ tone: "error" | "success"; message: string } | null>(null);

  const isPosted = savedVoucher?.status === "posted";
  const isReadOnly = isPosted || savedVoucher?.status === "voided";

  useEffect(() => {
    let alive = true;
    Promise.all([
      v4Api.listAccounts(book).catch(() => [] as NativeGlAccount[]),
      v4Api.runTrialBalance(book, { fromDate: "2000-01-01", toDate: "2099-12-31", includeZero: true }).catch(() => null),
      v4Api.listBankAccounts(book).catch(() => [] as NativeBankAccount[]),
      v4Api.listCustomers(book).catch(() => [] as NativeCustomer[]),
      v4Api.listVendors(book).catch(() => [] as NativeVendor[]),
      v4Api.listFixedAssets(book).catch(() => [] as NativeFixedAsset[]),
      v4Api.listTaxPostingSetups(book).catch(() => [] as NativeVatPostingSetup[]),
      v4Api.listDimensions(book).catch(() => [] as NativeDimension[]),
      v4Api.listCurrencies(book).catch(() => [] as NativeCurrency[]),
    ]).then(async ([accs, tb, bks, custs, vends, fas, taxes, dims, ccys]) => {
      if (!alive) return;
      setAllGlAccounts(accs);
      if (tb) {
        const bmap: Record<number, string> = {};
        for (const r of tb.items) bmap[r.account_id] = r.closing_balance;
        setGlBalances(bmap);
      }
      setBanks(bks.filter((b) => !b.blocked));
      setCustomers(custs.filter((c) => !c.blocked));
      setVendors(vends.filter((v) => !v.blocked));
      setAssets(fas);
      setTaxSetups(taxes.filter((t) => !t.blocked));
      const activeDims = dims.filter((d) => !d.blocked);
      setDimensions(activeDims);
      setCurrencies(ccys);

      if (activeDims.length > 0) {
        const pairs = await Promise.all(
          activeDims.map(async (d) => [d.code, await v4Api.listDimensionValues(book, d.id).catch(() => [])] as const),
        );
        if (alive) {
          const vmap: Record<string, NativeDimensionValue[]> = {};
          for (const [code, vals] of pairs) vmap[code] = vals.filter((v) => !v.blocked);
          setDimValuesByCode(vmap);
        }
      }
    });
    return () => {
      alive = false;
    };
  }, [book]);

  const directGlAccounts = useMemo(
    () => allGlAccounts.filter((a) => !a.blocked && a.direct_posting),
    [allGlAccounts],
  );
  const glById = useMemo(() => new Map(allGlAccounts.map((a) => [a.id, a])), [allGlAccounts]);
  const bankByCode = useMemo(() => new Map(banks.map((b) => [b.code, b])), [banks]);
  const custByCode = useMemo(() => new Map(customers.map((c) => [c.code, c])), [customers]);
  const vendByCode = useMemo(() => new Map(vendors.map((v) => [v.code, v])), [vendors]);
  const faByCode = useMemo(() => new Map(assets.map((f) => [f.code, f])), [assets]);

  useEffect(() => {
    if (!voucherNo) {
      setSavedVoucher(null);
      return;
    }
    let alive = true;
    v4Api
      .getJournalVoucher(book, voucherNo)
      .then((v) => {
        if (alive) void hydrateFromVoucher(v);
      })
      .catch((err: unknown) => {
        if (alive) setBanner({ tone: "error", message: err instanceof Error ? err.message : String(err) });
      });
    return () => {
      alive = false;
    };
  }, [book, voucherNo]);

  async function hydrateFromVoucher(v: NativeJournalVoucherOut) {
    if (v.status !== "draft") {
      navigate(`${base}/vouchers/${encodeURIComponent(v.voucher_no)}`, { replace: true });
      return;
    }
    setSavedVoucher(v);
    setPostingDate(v.posting_date);
    setDocNoInput(v.voucher_no);
    setSummary(v.description);
    setExternalNo(v.external_document_no || "");

    const setIds = Array.from(
      new Set(v.lines.map((l) => l.dimension_set_id).filter((id): id is number => Boolean(id))),
    );
    const dimSetMap = new Map<number, Record<string, string>>();
    await Promise.all(
      setIds.map(async (id) => {
        try {
          const ds = await v4Api.getDimensionSet(book, id);
          dimSetMap.set(id, ds.dimensions);
        } catch {
          // ignore
        }
      }),
    );

    const mapped: DraftLine[] = v.lines.map((ln, idx) => {
      const amt = Number(ln.amount);
      const at = (ln.account_type || "gl_account") as L5AccountType;
      return {
        key: idx + 1,
        accountType: at,
        targetId: at === "gl_account" ? String(ln.gl_account_id ?? "") : (ln.subledger_code ?? ""),
        subDocType: ln.subledger_doc_type ?? "",
        appliesToDocNo: ln.applies_to_doc_no ?? "",
        sourceCurrency: ln.source_currency_code ?? "",
        sourceAmount: ln.source_amount ? String(Math.abs(Number(ln.source_amount))) : "",
        vatDirection:
          ln.vat_direction === "purchase" || ln.vat_direction === "sales" ? ln.vat_direction : "",
        vatBusGroup: ln.vat_bus_group_code ?? "",
        vatProdGroup: ln.vat_prod_group_code ?? "",
        pricesIncludeVat: ln.prices_include_vat ?? true,
        dimensions: ln.dimension_set_id ? (dimSetMap.get(ln.dimension_set_id) ?? {}) : {},
        description: ln.description,
        debit: amt > 0 ? amt.toFixed(2) : "",
        credit: amt < 0 ? Math.abs(amt).toFixed(2) : "",
      };
    });
    while (mapped.length < 4 && v.status === "draft") {
      mapped.push(makeBlankLine(mapped.length + 1));
    }
    setLines(mapped);
    setNextKey(mapped.length + 10);
    setQuickQueries({});
  }

  const totals = useMemo(() => {
    let dr = 0;
    let cr = 0;
    let validLines = 0;
    for (const ln of lines) {
      const d = parseNum(ln.debit);
      const c = parseNum(ln.credit);
      dr += d;
      cr += c;
      if (ln.targetId && (d > 0 || c > 0)) validLines += 1;
    }
    dr = Math.round(dr * 100) / 100;
    cr = Math.round(cr * 100) / 100;
    const diff = Math.round((dr - cr) * 100) / 100;
    return {
      dr,
      cr,
      diff,
      validLines,
      balanced: Math.abs(diff) < 0.005 && dr > 0 && validLines >= 2,
    };
  }, [lines]);

  const updateLine = (key: number, patch: Partial<DraftLine>) => {
    setPreview(null);
    setLines((prev) => prev.map((ln) => (ln.key === key ? { ...ln, ...patch } : ln)));
  };

  const openFieldPopup = (lineKey: number, seedSearch = "") => {
    setFieldInitialSearch(seedSearch);
    setActiveFieldLineKey(lineKey);
  };

  const openAttrPopup = (lineKey: number, tab?: AttrTabKey) => {
    setAttrInitialTab(tab);
    setActiveAttrLineKey(lineKey);
  };

  const tryQuickResolve = (ln: DraftLine, rawText: string) => {
    const q = rawText.trim().toLowerCase();
    if (!q) return;

    if (ln.accountType === "gl_account") {
      const exact = directGlAccounts.find((a) => a.code.toLowerCase() === q);
      const partial = directGlAccounts.filter(
        (a) => a.code.toLowerCase().includes(q) || a.name.toLowerCase().includes(q),
      );
      const hit = exact ?? (partial.length === 1 ? partial[0] : undefined);
      if (hit) {
        updateLine(ln.key, { targetId: String(hit.id) });
        setQuickQueries((p) => ({ ...p, [ln.key]: "" }));
        return;
      }
    } else if (ln.accountType === "bank_account") {
      const partial = banks.filter((b) => b.code.toLowerCase().includes(q) || b.name.toLowerCase().includes(q));
      if (partial.length === 1) {
        updateLine(ln.key, { targetId: partial[0].code });
        setQuickQueries((p) => ({ ...p, [ln.key]: "" }));
        return;
      }
    } else if (ln.accountType === "customer") {
      const partial = customers.filter((c) => c.code.toLowerCase().includes(q) || c.name.toLowerCase().includes(q));
      if (partial.length === 1) {
        updateLine(ln.key, { targetId: partial[0].code });
        setQuickQueries((p) => ({ ...p, [ln.key]: "" }));
        return;
      }
    } else if (ln.accountType === "vendor") {
      const partial = vendors.filter((v) => v.code.toLowerCase().includes(q) || v.name.toLowerCase().includes(q));
      if (partial.length === 1) {
        updateLine(ln.key, { targetId: partial[0].code });
        setQuickQueries((p) => ({ ...p, [ln.key]: "" }));
        return;
      }
    } else {
      const partial = assets.filter((f) => f.code.toLowerCase().includes(q) || f.name.toLowerCase().includes(q));
      if (partial.length === 1) {
        updateLine(ln.key, { targetId: partial[0].code, subDocType: ln.subDocType || "acquisition" });
        setQuickQueries((p) => ({ ...p, [ln.key]: "" }));
        return;
      }
    }

    openFieldPopup(ln.key, rawText.trim());
  };

  const handleApplyPickedLines = (picked: PickedVoucherLineSpec[]) => {
    if (activeFieldLineKey === null || picked.length === 0) return;
    setPreview(null);

    let keyCursor = nextKey;
    setLines((prev) => {
      const idx = prev.findIndex((l) => l.key === activeFieldLineKey);
      if (idx < 0) return prev;

      const copy = [...prev];
      const applySpecToLine = (existing: DraftLine, spec: PickedVoucherLineSpec): DraftLine => {
        const hasSuggestedAmt = Boolean(spec.suggestedDebit || spec.suggestedCredit);
        const bank = spec.accountType === "bank_account" ? bankByCode.get(spec.targetId) : undefined;
        const fxCcy = bank?.currency_code && bank.currency_code !== "USD" ? bank.currency_code : "";
        return {
          ...existing,
          accountType: spec.accountType,
          targetId: spec.targetId,
          subDocType: spec.subDocType,
          appliesToDocNo: spec.appliesToDocNo,
          sourceCurrency: fxCcy || existing.sourceCurrency,
          sourceAmount: spec.sourceAmount || existing.sourceAmount,
          ...(spec.accountType !== "gl_account"
            ? { vatDirection: "", vatBusGroup: "", vatProdGroup: "" }
            : {}),
          description: spec.suggestedDescription || existing.description || summary,
          debit: hasSuggestedAmt ? (spec.suggestedDebit ?? "") : existing.debit,
          credit: hasSuggestedAmt ? (spec.suggestedCredit ?? "") : existing.credit,
        };
      };

      copy[idx] = applySpecToLine(copy[idx], picked[0]);

      let insertAt = idx + 1;
      for (let i = 1; i < picked.length; i++) {
        const spec = picked[i];
        const candidate = copy[insertAt];
        const isBlank =
          candidate &&
          !candidate.targetId &&
          parseNum(candidate.debit) === 0 &&
          parseNum(candidate.credit) === 0;

        if (isBlank) {
          copy[insertAt] = applySpecToLine(candidate, spec);
        } else {
          const fresh = applySpecToLine(makeBlankLine(keyCursor++, "", spec.accountType), spec);
          copy.splice(insertAt, 0, fresh);
        }
        insertAt += 1;
      }

      while (copy.length < 4) {
        copy.push(makeBlankLine(keyCursor++, ""));
      }
      return copy;
    });
    setNextKey(keyCursor + 1);
    setQuickQueries((p) => ({ ...p, [activeFieldLineKey]: "" }));
  };

  const handleApplyAttributes = (val: LineAttributesValue) => {
    if (activeAttrLineKey === null) return;
    const ln = lines.find((l) => l.key === activeAttrLineKey);
    if (!ln) return;

    const patch: Partial<DraftLine> = {
      vatDirection: val.vatDirection,
      vatBusGroup: val.vatBusGroup,
      vatProdGroup: val.vatProdGroup,
      pricesIncludeVat: val.pricesIncludeVat,
      dimensions: val.dimensions,
      sourceCurrency: val.sourceCurrency,
      sourceAmount: val.sourceAmount,
    };

    if (val.convertedLcyAmount) {
      if (parseNum(ln.credit) > 0 && parseNum(ln.debit) === 0) {
        patch.credit = val.convertedLcyAmount;
      } else {
        patch.debit = val.convertedLcyAmount;
        patch.credit = "";
      }
    }
    updateLine(ln.key, patch);
  };

  const handleAmountChange = (line: DraftLine, side: "debit" | "credit", raw: string) => {
    if (raw.includes("=")) {
      const otherLines = lines.filter((l) => l.key !== line.key);
      const otherDr = otherLines.reduce((acc, l) => acc + parseNum(l.debit), 0);
      const otherCr = otherLines.reduce((acc, l) => acc + parseNum(l.credit), 0);
      const gap = Math.round((otherDr - otherCr) * 100) / 100;
      if (gap > 0) updateLine(line.key, { debit: "", credit: gap.toFixed(2) });
      else if (gap < 0) updateLine(line.key, { debit: Math.abs(gap).toFixed(2), credit: "" });
      return;
    }
    if (side === "debit") {
      updateLine(line.key, { debit: raw, ...(raw.trim() ? { credit: "" } : {}) });
    } else {
      updateLine(line.key, { credit: raw, ...(raw.trim() ? { debit: "" } : {}) });
    }
  };

  const autoBalanceDifference = () => {
    if (Math.abs(totals.diff) < 0.005) return;
    const needCredit = totals.diff > 0;
    const amtStr = Math.abs(totals.diff).toFixed(2);
    const emptyIdx = lines.findIndex((l) => parseNum(l.debit) === 0 && parseNum(l.credit) === 0);
    if (emptyIdx >= 0) {
      const target = lines[emptyIdx];
      updateLine(target.key, {
        description: target.description || summary,
        debit: needCredit ? "" : amtStr,
        credit: needCredit ? amtStr : "",
      });
    } else {
      const k = nextKey;
      setNextKey(k + 1);
      setLines((prev) => [
        ...prev,
        {
          ...makeBlankLine(k, summary),
          debit: needCredit ? "" : amtStr,
          credit: needCredit ? amtStr : "",
        },
      ]);
    }
  };

  const addRow = () => {
    const k = nextKey;
    setNextKey(k + 1);
    setLines((prev) => [...prev, makeBlankLine(k, "")]);
  };

  const removeRow = (key: number) => {
    if (lines.length <= 2) {
      updateLine(key, makeBlankLine(key));
      return;
    }
    setPreview(null);
    setLines((prev) => prev.filter((l) => l.key !== key));
  };

  const buildPayloadLines = (): NativeJournalLineInput[] => {
    const out: NativeJournalLineInput[] = [];
    for (const ln of lines) {
      const d = parseNum(ln.debit);
      const c = parseNum(ln.credit);
      if (!ln.targetId && d === 0 && c === 0) continue;
      if (!ln.targetId) {
        throw new Error("One or more lines have an amount but no account or counterparty selected.");
      }
      if (d === 0 && c === 0) continue;
      const signed = d > 0 ? d : -c;
      const desc = (ln.description || summary || "").trim();

      const bank = ln.accountType === "bank_account" ? bankByCode.get(ln.targetId) : undefined;
      const effectiveCcy =
        (bank?.currency_code && bank.currency_code !== "USD" ? bank.currency_code : ln.sourceCurrency) || null;
      const fxAmt =
        effectiveCcy && parseNum(ln.sourceAmount) > 0
          ? (signed > 0 ? parseNum(ln.sourceAmount) : -parseNum(ln.sourceAmount)).toFixed(2)
          : null;

      const cleanDims: Record<string, string> = {};
      for (const [dk, dv] of Object.entries(ln.dimensions)) {
        if (dv) cleanDims[dk] = dv;
      }

      if (ln.accountType === "gl_account") {
        const hasVat = Boolean(ln.vatDirection && ln.vatBusGroup && ln.vatProdGroup);
        out.push({
          account_type: "gl_account",
          gl_account_id: Number(ln.targetId),
          description: desc,
          amount: signed.toFixed(2),
          ...(effectiveCcy && fxAmt ? { source_currency_code: effectiveCcy, source_amount: fxAmt } : {}),
          ...(hasVat
            ? {
                vat_direction: ln.vatDirection as "purchase" | "sales",
                vat_bus_group_code: ln.vatBusGroup,
                vat_prod_group_code: ln.vatProdGroup,
                prices_include_vat: ln.pricesIncludeVat,
              }
            : {}),
          ...(Object.keys(cleanDims).length > 0 ? { dimensions: cleanDims } : {}),
        });
      } else {
        out.push({
          account_type: ln.accountType,
          subledger_code: ln.targetId,
          subledger_doc_type: ln.subDocType || null,
          applies_to_doc_no: ln.appliesToDocNo.trim() || null,
          description: desc,
          amount: signed.toFixed(2),
          ...(effectiveCcy && fxAmt ? { source_currency_code: effectiveCcy, source_amount: fxAmt } : {}),
          ...(Object.keys(cleanDims).length > 0 ? { dimensions: cleanDims } : {}),
        });
      }
    }
    if (out.length < 2) {
      throw new Error("A journal entry requires at least two valid lines.");
    }
    return out;
  };

  const ensureDraftSaved = async (): Promise<NativeJournalVoucherOut> => {
    const payloadLines = buildPayloadLines();
    if (savedVoucher) {
      return v4Api.updateJournalVoucher(book, savedVoucher.voucher_no, {
        posting_date: postingDate,
        external_document_no: externalNo,
        description: summary,
        lines: payloadLines,
      });
    }
    return v4Api.createJournalVoucher(book, {
      voucher_no: docNoInput.trim() || null,
      posting_date: postingDate,
      document_date: postingDate,
      external_document_no: externalNo,
      description: summary,
      lines: payloadLines,
    });
  };

  const handleSaveDraft = async () => {
    setBusy(true);
    setBanner(null);
    try {
      const res = await ensureDraftSaved();
      await hydrateFromVoucher(res);
      setBanner({ tone: "success", message: `Draft ${res.voucher_no} saved.` });
    } catch (err) {
      setBanner({ tone: "error", message: err instanceof Error ? err.message : String(err) });
    } finally {
      setBusy(false);
    }
  };

  const handlePreviewPosting = async () => {
    setBusy(true);
    setBanner(null);
    try {
      const draft = await ensureDraftSaved();
      await hydrateFromVoucher(draft);
      const pv = await v4Api.previewJournalVoucher(book, draft.voucher_no, postingDate);
      setPreview(pv);
      setPreviewOpen(true);
    } catch (err) {
      setBanner({ tone: "error", message: err instanceof Error ? err.message : String(err) });
    } finally {
      setBusy(false);
    }
  };

  const handlePost = async () => {
    setBusy(true);
    setBanner(null);
    try {
      const draft = await ensureDraftSaved();
      const posted = await v4Api.postJournalVoucher(book, draft.voucher_no, postingDate);
      setPreviewOpen(false);
      setPreview(null);
      navigate(`${base}/vouchers/${encodeURIComponent(posted.voucher.voucher_no)}`);
    } catch (err) {
      setBanner({ tone: "error", message: err instanceof Error ? err.message : String(err) });
    } finally {
      setBusy(false);
    }
  };

  const handleReverse = async () => {
    if (!savedVoucher) return;
    setBusy(true);
    setBanner(null);
    try {
      const rev = await v4Api.reverseJournalVoucher(book, savedVoucher.voucher_no, postingDate);
      await hydrateFromVoucher(rev.voucher);
      setBanner({ tone: "success", message: `Reversed across G/L & Subledgers: ${rev.voucher.voucher_no}.` });
    } catch (err) {
      setBanner({ tone: "error", message: err instanceof Error ? err.message : String(err) });
    } finally {
      setBusy(false);
    }
  };

  const resetForNewVoucher = () => {
    setSavedVoucher(null);
    setPreview(null);
    setPreviewOpen(false);
    setDocNoInput("");
    setSummary("");
    setExternalNo("");
    setBanner(null);
    setLines([makeBlankLine(1), makeBlankLine(2), makeBlankLine(3), makeBlankLine(4)]);
    setNextKey(5);
    setQuickQueries({});
    navigate(`${base}/vouchers/new`);
  };

  const getTargetMeta = (
    ln: DraftLine,
  ): { displayCode: string; displayName: string; balanceHint?: string } => {
    if (!ln.targetId) return { displayCode: "", displayName: "" };
    if (ln.accountType === "gl_account") {
      const a = glById.get(Number(ln.targetId));
      const bal = a ? glBalances[a.id] : undefined;
      return {
        displayCode: a?.code ?? ln.targetId,
        displayName: a?.name ?? "",
        balanceHint: bal !== undefined ? fmtMoney(bal) : undefined,
      };
    }
    if (ln.accountType === "bank_account") {
      const b = bankByCode.get(ln.targetId);
      return {
        displayCode: b?.code ?? ln.targetId,
        displayName: b?.name ?? "",
        balanceHint: b ? fmtMoney(b.balance_lcy) : undefined,
      };
    }
    if (ln.accountType === "customer") {
      const c = custByCode.get(ln.targetId);
      return {
        displayCode: c?.code ?? ln.targetId,
        displayName: c?.name ?? "",
        balanceHint: c ? fmtMoney(c.balance_lcy) : undefined,
      };
    }
    if (ln.accountType === "vendor") {
      const v = vendByCode.get(ln.targetId);
      return {
        displayCode: v?.code ?? ln.targetId,
        displayName: v?.name ?? "",
        balanceHint: v ? fmtMoney(v.balance_lcy) : undefined,
      };
    }
    const f = faByCode.get(ln.targetId);
    return {
      displayCode: f?.code ?? ln.targetId,
      displayName: f?.name ?? "",
    };
  };

  // Priority-ordered attribute pills for single-line "1 Primary Pill + +N Hover Popover" rule:
  // Priority: 1. Applies-to / FA Action > 2. VAT > 3. FX > 4. Dimensions
  const buildLinePills = (ln: DraftLine): LinePillItem[] => {
    const items: LinePillItem[] = [];
    if (ln.appliesToDocNo) {
      items.push({
        key: "apply",
        shortText: `Applies: ${ln.appliesToDocNo}`,
        detailLabel: "Applies-to Doc.",
        detailValue: ln.appliesToDocNo,
        action: "account",
      });
    }
    if (ln.accountType === "fixed_asset" && ln.targetId) {
      const label = FA_DOC_SHORT[ln.subDocType || "acquisition"] ?? "Acquisition";
      items.push({
        key: "fa",
        shortText: label,
        detailLabel: "FA Posting Type",
        detailValue: label,
        action: "account",
      });
    }
    if (ln.accountType === "gl_account" && ln.vatDirection && ln.vatBusGroup && ln.vatProdGroup) {
      const dirText = ln.vatDirection === "purchase" ? "Input" : "Output";
      items.push({
        key: "tax",
        shortText: `${dirText} ${ln.vatProdGroup}${ln.pricesIncludeVat ? " (Incl.)" : ""}`,
        detailLabel: "VAT Splitting",
        detailValue: `${dirText} · ${ln.vatBusGroup} × ${ln.vatProdGroup} (${ln.pricesIncludeVat ? "Tax-Incl." : "Tax-Excl."})`,
        action: "tax",
      });
    }
    if (ln.sourceCurrency && parseNum(ln.sourceAmount) > 0) {
      items.push({
        key: "fx",
        shortText: `${fmtMoney(ln.sourceAmount)} ${ln.sourceCurrency}`,
        detailLabel: "Foreign Currency",
        detailValue: `${fmtMoney(ln.sourceAmount)} ${ln.sourceCurrency}`,
        action: "fx",
      });
    }
    const dimEntries = Object.entries(ln.dimensions).filter(([, v]) => Boolean(v));
    for (const [dCode, dVal] of dimEntries) {
      items.push({
        key: `dim-${dCode}`,
        shortText: `${dCode}: ${dVal}`,
        detailLabel: `Dimension (${dCode})`,
        detailValue: dVal,
        action: "dimensions",
      });
    }
    return items;
  };

  const activePopupLine = useMemo(
    () => lines.find((l) => l.key === activeFieldLineKey) ?? null,
    [lines, activeFieldLineKey],
  );

  const activeAttrLine = useMemo(
    () => lines.find((l) => l.key === activeAttrLineKey) ?? null,
    [lines, activeAttrLineKey],
  );

  const activeAttrMeta = activeAttrLine ? getTargetMeta(activeAttrLine) : { displayCode: "", displayName: "" };

  return (
    <>
      <DocumentTemplate
        onBack={() => navigate(`${base}/entries`)}
        title="Journal Entry"
        documentNo={savedVoucher?.voucher_no || docNoInput || "New"}
        status={isPosted ? { label: "Posted", tone: "posted" } : { label: "Draft", tone: "draft" }}
        banner={banner}
        secondaryActions={
          isReadOnly
            ? [
                ...(isPosted && !savedVoucher?.reversal_voucher_no
                  ? [
                      {
                        key: "reverse",
                        label: "Reverse",
                        icon: <ArrowCounterclockwiseRegular />,
                        disabled: busy,
                        onClick: () => void handleReverse(),
                      },
                    ]
                  : []),
              ]
            : [
                ...(Math.abs(totals.diff) >= 0.005
                  ? [
                      {
                        key: "balance",
                        label: "Auto-Balance",
                        icon: <ScalesRegular />,
                        disabled: busy,
                        onClick: autoBalanceDifference,
                      },
                    ]
                  : []),
                ...(savedVoucher
                  ? [
                      {
                        key: "inspect",
                        label: "Full Read-Only View",
                        onClick: () => navigate(`${base}/vouchers/${encodeURIComponent(savedVoucher.voucher_no)}`),
                      },
                    ]
                  : []),
                {
                  key: "preview",
                  label: "Posting Preview",
                  icon: <EyeRegular />,
                  disabled: busy || !totals.balanced,
                  onClick: () => void handlePreviewPosting(),
                },
                {
                  key: "save",
                  label: "Save Draft",
                  icon: <SaveRegular />,
                  disabled: busy,
                  onClick: () => void handleSaveDraft(),
                },
              ]
        }
        primaryAction={
          isReadOnly
            ? {
                key: "new",
                label: "New Entry",
                icon: <AddRegular />,
                onClick: resetForNewVoucher,
              }
            : {
                key: "post",
                label: "Post",
                icon: <CheckmarkRegular />,
                disabled: busy || !totals.balanced,
                onClick: () => void handlePost(),
              }
        }
        headerFields={
          isReadOnly ? (
            <div className={s.headerGrid}>
              <div className={s.fieldCol}>
                <span className={s.fieldLabel}>Posting Date</span>
                <span style={{ fontSize: "14px", paddingTop: "4px", fontFamily: tokens.fontFamilyMonospace }}>
                  {postingDate}
                </span>
              </div>
              <div className={s.fieldCol}>
                <span className={s.fieldLabel}>Voucher No.</span>
                <span
                  style={{
                    fontSize: "14px",
                    paddingTop: "4px",
                    fontFamily: tokens.fontFamilyMonospace,
                    fontWeight: 600,
                  }}
                >
                  {docNoInput}
                </span>
              </div>
              <div className={s.fieldCol}>
                <span className={s.fieldLabel}>Description</span>
                <span style={{ fontSize: "14px", paddingTop: "4px" }}>{summary || "—"}</span>
              </div>
              <div className={s.fieldCol}>
                <span className={s.fieldLabel}>External Doc. No.</span>
                <span style={{ fontSize: "14px", paddingTop: "4px", fontFamily: tokens.fontFamilyMonospace }}>
                  {externalNo || "—"}
                </span>
              </div>
            </div>
          ) : (
            <div className={s.headerGrid}>
              <div className={s.fieldCol}>
                <span className={s.fieldLabel}>Posting Date</span>
                <Input
                  type="date"
                  size="medium"
                  appearance="underline"
                  value={postingDate}
                  onChange={(_, d) => setPostingDate(d.value)}
                />
              </div>

              <div className={s.fieldCol}>
                <span className={s.fieldLabel}>Voucher No.</span>
                <Input
                  size="medium"
                  appearance="underline"
                  disabled={Boolean(savedVoucher)}
                  placeholder="Auto-assigned"
                  value={docNoInput}
                  onChange={(_, d) => setDocNoInput(d.value)}
                  style={{ fontFamily: tokens.fontFamilyMonospace }}
                />
              </div>

              <div className={s.fieldCol}>
                <span className={s.fieldLabel}>Description</span>
                <Input
                  size="medium"
                  appearance="underline"
                  placeholder="Enter journal summary…"
                  value={summary}
                  onChange={(_, d) => setSummary(d.value)}
                />
              </div>

              <div className={s.fieldCol}>
                <span className={s.fieldLabel}>External Doc. No.</span>
                <Input
                  size="medium"
                  appearance="underline"
                  placeholder="Optional"
                  value={externalNo}
                  onChange={(_, d) => setExternalNo(d.value)}
                />
              </div>
            </div>
          )
        }
        footerLeft={
          isReadOnly
            ? `Created by: ${savedVoucher?.created_by ?? "alice"}`
            : "Left icon: switch subledger, search & multi-select · Right icon: configure VAT, dimensions & FX · Type '=' in Debit/Credit to auto-balance"
        }
        footerRight={
          savedVoucher?.gl_transaction_no
            ? `G/L Transaction: TX-${savedVoucher.gl_transaction_no} · Base Currency: USD`
            : "Base Currency: USD"
        }
      >
        <table className={s.table}>
          <thead>
            <tr>
              <th className={mergeClasses(s.th, s.thCenter)} style={{ width: "42px" }}>
                #
              </th>
              <th className={s.th} style={{ width: "41%" }}>
                Account / Counterparty
              </th>
              <th className={s.th}>Line Description</th>
              <th className={mergeClasses(s.th, s.thRight)} style={{ width: "145px" }}>
                Debit (USD)
              </th>
              <th className={mergeClasses(s.th, s.thRight)} style={{ width: "145px" }}>
                Credit (USD)
              </th>
              {!isReadOnly && <th className={s.th} style={{ width: "36px" }} />}
            </tr>
          </thead>

          <tbody>
            {lines.map((ln, idx) => {
              const meta = getTargetMeta(ln);
              const tMeta = L5_TYPE_META[ln.accountType];
              const pills = buildLinePills(ln);
              const primaryPill = pills[0];
              const extraCount = pills.length > 1 ? pills.length - 1 : 0;

              if (isReadOnly) {
                return (
                  <tr key={ln.key} className={s.tr}>
                    <td className={s.tdIndex}>{idx + 1}</td>
                    <td className={s.readCell}>
                      <div style={{ display: "flex", alignItems: "center", columnGap: "8px", overflow: "hidden" }}>
                        <span
                          className={s.prefixIconBtn}
                          style={{ backgroundColor: tMeta.tintBg, color: tMeta.tintColor, cursor: "default" }}
                          title={tMeta.label}
                        >
                          {tMeta.icon}
                        </span>
                        {meta.displayCode ? (
                          <>
                            <strong style={{ fontFamily: tokens.fontFamilyMonospace }}>{meta.displayCode}</strong>
                            <span className={s.acctName}>{meta.displayName}</span>
                            {primaryPill && (
                              <span className={s.subMetaPill} style={{ cursor: "default" }}>
                                {primaryPill.shortText}
                              </span>
                            )}
                            {extraCount > 0 && <span className={s.overflowBadge}>+{extraCount}</span>}
                          </>
                        ) : (
                          "—"
                        )}
                      </div>
                    </td>
                    <td className={s.readCell}>{ln.description || summary || "—"}</td>
                    <td className={s.readNum}>{ln.debit ? fmtMoney(ln.debit) : "—"}</td>
                    <td className={s.readNum}>{ln.credit ? fmtMoney(ln.credit) : "—"}</td>
                  </tr>
                );
              }

              const qVal = quickQueries[ln.key] ?? "";
              const hasCustomAttrs = Boolean(
                ln.vatDirection || ln.sourceCurrency || Object.values(ln.dimensions).some(Boolean),
              );

              return (
                <tr key={ln.key} className={s.tr}>
                  <td className={s.tdIndex}>{idx + 1}</td>

                  {/* Scheme A: Left prefix icon (Subledger & Search/Multi-select) + Account Name Floor + 1 Primary Pill +N Hover + Right Attr Icon */}
                  <td className={s.tdCell}>
                    <div className={s.acctUnderlineField}>
                      <Tooltip
                        content={`${tMeta.label} — click to switch subledger, search, or multi-select`}
                        relationship="label"
                      >
                        <button
                          type="button"
                          data-testid={`prefix-type-icon-${idx}`}
                          className={s.prefixIconBtn}
                          style={{ backgroundColor: tMeta.tintBg, color: tMeta.tintColor }}
                          onClick={() => openFieldPopup(ln.key)}
                        >
                          {tMeta.icon}
                        </button>
                      </Tooltip>

                      {ln.targetId ? (
                        <>
                          <button
                            type="button"
                            className={s.acctValueBtn}
                            onClick={() => openFieldPopup(ln.key)}
                            title={`${meta.displayCode} · ${meta.displayName}`}
                          >
                            <span className={s.acctCode}>{meta.displayCode}</span>
                            <span className={s.acctName}>{meta.displayName}</span>
                          </button>

                          {primaryPill && (
                            <button
                              type="button"
                              className={s.subMetaPill}
                              onClick={() =>
                                primaryPill.action === "account"
                                  ? openFieldPopup(ln.key)
                                  : openAttrPopup(ln.key, primaryPill.action)
                              }
                            >
                              {primaryPill.shortText}
                            </button>
                          )}

                          {extraCount > 0 && (
                            <Popover openOnHover withArrow positioning="above">
                              <PopoverTrigger disableButtonEnhancement>
                                <button
                                  type="button"
                                  data-testid={`overflow-pill-${idx}`}
                                  className={s.overflowBadge}
                                  onClick={() => openAttrPopup(ln.key)}
                                >
                                  +{extraCount}
                                </button>
                              </PopoverTrigger>
                              <PopoverSurface className={s.popoverCard}>
                                <div
                                  style={{
                                    fontSize: "11px",
                                    fontWeight: 600,
                                    color: tokens.colorNeutralForeground3,
                                    marginBottom: "4px",
                                    textTransform: "uppercase",
                                    letterSpacing: "0.04em",
                                  }}
                                >
                                  Configured Line Attributes ({pills.length})
                                </div>
                                {pills.map((p) => (
                                  <div key={p.key} className={s.popoverRow}>
                                    <span style={{ color: tokens.colorNeutralForeground3 }}>{p.detailLabel}</span>
                                    <strong style={{ fontFamily: tokens.fontFamilyMonospace }}>{p.detailValue}</strong>
                                  </div>
                                ))}
                              </PopoverSurface>
                            </Popover>
                          )}

                          {meta.balanceHint && pills.length === 0 && (
                            <span className={s.balanceHint}>{meta.balanceHint}</span>
                          )}
                        </>
                      ) : (
                        <>
                          <input
                            type="text"
                            className={s.acctInlineInput}
                            placeholder={`Type ${tMeta.shortLabel} code & Enter, or click left icon…`}
                            value={qVal}
                            onChange={(e) => setQuickQueries((p) => ({ ...p, [ln.key]: e.target.value }))}
                            onKeyDown={(e) => {
                              if (e.key === "Enter") {
                                e.preventDefault();
                                if (qVal.trim()) tryQuickResolve(ln, qVal);
                                else openFieldPopup(ln.key);
                              }
                            }}
                          />

                        </>
                      )}

                      {/* Scheme A Right Micro-Icon: shown only once an account is selected */}
                      {ln.targetId && (
                        <Tooltip content="Line Tax (VAT), Dimensions & Foreign Currency" relationship="label">
                          <button
                            type="button"
                            data-testid={`attr-icon-${idx}`}
                            className={mergeClasses(s.rightMiniBtn, hasCustomAttrs && s.rightMiniBtnActive)}
                            onClick={() => openAttrPopup(ln.key)}
                          >
                            <OptionsRegular fontSize={14} />
                          </button>
                        </Tooltip>
                      )}
                    </div>
                  </td>

                  {/* Line Description */}
                  <td className={s.tdCell}>
                    <Input
                      size="small"
                      appearance="underline"
                      className={s.cellInput}
                      placeholder={summary || "Line description…"}
                      value={ln.description}
                      onFocus={() => {
                        if (!ln.description) {
                          const fallback = idx > 0 ? lines[idx - 1].description || summary : summary;
                          if (fallback) updateLine(ln.key, { description: fallback });
                        }
                      }}
                      onChange={(_, d) => updateLine(ln.key, { description: d.value })}
                    />
                  </td>

                  {/* Debit / Credit */}
                  <td className={s.tdCell}>
                    <Input
                      size="small"
                      appearance="underline"
                      className={s.numInput}
                      placeholder="0.00"
                      value={ln.debit}
                      onChange={(_, d) => handleAmountChange(ln, "debit", d.value)}
                      onBlur={() => {
                        const n = parseNum(ln.debit);
                        if (n > 0) updateLine(ln.key, { debit: n.toFixed(2) });
                      }}
                    />
                  </td>

                  <td className={s.tdCell}>
                    <Input
                      size="small"
                      appearance="underline"
                      className={s.numInput}
                      placeholder="0.00"
                      value={ln.credit}
                      onChange={(_, d) => handleAmountChange(ln, "credit", d.value)}
                      onBlur={() => {
                        const n = parseNum(ln.credit);
                        if (n > 0) updateLine(ln.key, { credit: n.toFixed(2) });
                      }}
                    />
                  </td>

                  <td className={s.tdCell} style={{ textAlign: "center" }}>
                    <button
                      type="button"
                      className={s.delBtn}
                      title="Clear or remove line"
                      onClick={() => removeRow(ln.key)}
                    >
                      <DismissRegular fontSize={14} />
                    </button>
                  </td>
                </tr>
              );
            })}
          </tbody>

          <tfoot>
            {!isReadOnly && (
              <tr>
                <td colSpan={6} className={s.addRowStrip}>
                  <Button size="small" appearance="subtle" icon={<AddRegular />} onClick={addRow}>
                    Add Line
                  </Button>
                </td>
              </tr>
            )}
            <tr>
              <td className={s.tdTotalLabel} />
              <td colSpan={2} className={s.tdTotalLabel}>
                <span>Total</span>
                {totals.dr === 0 && totals.cr === 0 ? (
                  <span
                    style={{
                      marginLeft: "14px",
                      fontSize: "12.5px",
                      fontWeight: 400,
                      color: tokens.colorNeutralForeground3,
                    }}
                  >
                    Enter debit and credit amounts
                  </span>
                ) : Math.abs(totals.diff) < 0.005 ? (
                  <span className={s.balanceOk}>
                    <CheckmarkCircleRegular fontSize={15} />
                    <span>Balanced</span>
                  </span>
                ) : (
                  <span className={s.balanceDiff}>
                    <span>
                      Out of balance by {fmtMoney(Math.abs(totals.diff))} USD (
                      {totals.diff > 0 ? "Debit higher" : "Credit higher"})
                    </span>
                    {!isReadOnly && (
                      <button type="button" className={s.quickBalanceLink} onClick={autoBalanceDifference}>
                        Balance Difference
                      </button>
                    )}
                  </span>
                )}
              </td>
              <td className={s.tdTotalNum}>{fmtMoney(totals.dr)}</td>
              <td className={s.tdTotalNum}>{fmtMoney(totals.cr)}</td>
              {!isReadOnly && <td className={s.tdTotalLabel} />}
            </tr>
          </tfoot>
        </table>
      </DocumentTemplate>

      {/* Left Prefix Icon Popup: Subledger Type, Search, Multi-select & Open Invoice Reconciliation */}
      <AccountFieldPopup
        open={activeFieldLineKey !== null}
        onClose={() => setActiveFieldLineKey(null)}
        book={book}
        initialType={activePopupLine?.accountType ?? "gl_account"}
        initialTargetId={activePopupLine?.targetId ?? ""}
        initialSubDocType={activePopupLine?.subDocType ?? ""}
        initialAppliesTo={activePopupLine?.appliesToDocNo ?? ""}
        initialSourceAmount={activePopupLine?.sourceAmount ?? ""}
        initialSearch={fieldInitialSearch}
        directGlAccounts={directGlAccounts}
        glBalances={glBalances}
        banks={banks}
        customers={customers}
        vendors={vendors}
        assets={assets}
        onApply={handleApplyPickedLines}
      />

      {/* Right Micro-Icon Popup (Scheme A): Line Tax (VAT), Dimensions & Foreign Currency */}
      <LineAttributesPopup
        open={activeAttrLineKey !== null}
        onClose={() => setActiveAttrLineKey(null)}
        book={book}
        postingDate={postingDate}
        accountType={activeAttrLine?.accountType ?? "gl_account"}
        accountLabel={
          activeAttrMeta.displayCode ? `${activeAttrMeta.displayCode} · ${activeAttrMeta.displayName}` : ""
        }
        currentLcyAmount={
          activeAttrLine ? Math.max(parseNum(activeAttrLine.debit), parseNum(activeAttrLine.credit)) : 0
        }
        initialTab={attrInitialTab}
        initialValue={{
          vatDirection: activeAttrLine?.vatDirection ?? "",
          vatBusGroup: activeAttrLine?.vatBusGroup ?? "",
          vatProdGroup: activeAttrLine?.vatProdGroup ?? "",
          pricesIncludeVat: activeAttrLine?.pricesIncludeVat ?? true,
          dimensions: activeAttrLine?.dimensions ?? {},
          sourceCurrency: activeAttrLine?.sourceCurrency ?? "",
          sourceAmount: activeAttrLine?.sourceAmount ?? "",
        }}
        taxSetups={taxSetups}
        dimensions={dimensions}
        dimValuesByCode={dimValuesByCode}
        currencies={currencies}
        onApply={handleApplyAttributes}
      />

      {/* Top Toolbar Popup: Multi-Ledger Posting Preview (G/L, Tax VAT, Bank, AR, AP, FA) */}
      <PostingPreviewPopup
        open={previewOpen}
        onClose={() => setPreviewOpen(false)}
        preview={preview}
        glById={glById}
        busy={busy}
        onConfirmPost={() => void handlePost()}
      />
    </>
  );
}
