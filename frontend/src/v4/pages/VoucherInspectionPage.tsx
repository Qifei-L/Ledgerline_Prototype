import { useCallback, useEffect, useMemo, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Spinner, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import {
  AddRegular,
  ArrowCounterclockwiseRegular,
  BookOpenRegular,
  CheckmarkRegular,
  CopyRegular,
  EditRegular,
  PrintRegular,
} from "@fluentui/react-icons";
import {
  fmtMoney,
  v4Api,
  type NativeApDatasetRow,
  type NativeArDatasetRow,
  type NativeBankAccount,
  type NativeBankDatasetRow,
  type NativeCustomer,
  type NativeDimension,
  type NativeDimensionValue,
  type NativeFaDatasetRow,
  type NativeFindEntriesOut,
  type NativeFixedAsset,
  type NativeGlAccount,
  type NativeJournalLineOut,
  type NativeJournalPreviewOut,
  type NativeJournalVoucherOut,
  type NativeTaxCalcPreview,
  type NativeVatDatasetRow,
  type NativeVendor,
} from "../api";
import { InspectionTemplate, PopupTemplate, type PopupTabItem } from "../templates";

type LedgerTabKey = "gl" | "vat" | "bank" | "ar" | "ap" | "fa";

const useStyles = makeStyles({
  loadingBox: {
    padding: "72px 24px",
    display: "flex",
    justifyContent: "center",
  },
  docTable: {
    width: "100%",
    borderCollapse: "collapse",
  },
  th: {
    padding: "8px 10px",
    fontSize: "11.5px",
    fontWeight: tokens.fontWeightBold,
    color: "#334155",
    borderBottom: "1.5px solid #0F172A",
    textAlign: "left",
    whiteSpace: "nowrap",
  },
  thFirst: {
    paddingLeft: 0,
  },
  thLast: {
    paddingRight: 0,
  },
  thRight: {
    textAlign: "right",
  },
  tr: {
    borderBottom: "1px solid #E2E8F0",
  },
  td: {
    padding: "9px 10px",
    fontSize: "13px",
    color: "#0F172A",
    verticalAlign: "top",
    lineHeight: "18px",
  },
  tdNowrap: {
    whiteSpace: "nowrap",
  },
  tdFirst: {
    paddingLeft: 0,
  },
  tdLast: {
    paddingRight: 0,
  },
  tdMuted: {
    color: "#475569",
  },
  tdNum: {
    padding: "9px 10px",
    textAlign: "right",
    fontFamily: tokens.fontFamilyMonospace,
    fontVariantNumeric: "tabular-nums",
    fontSize: "13px",
    color: "#0F172A",
    verticalAlign: "top",
    whiteSpace: "nowrap",
  },
  tdTotalLabel: {
    padding: "10px 10px 10px 0",
    fontWeight: tokens.fontWeightBold,
    fontSize: "13px",
    color: "#0F172A",
    textAlign: "right",
    borderTop: "1.5px solid #0F172A",
    borderBottom: "3px double #0F172A",
  },
  tdTotalNum: {
    padding: "10px 10px",
    textAlign: "right",
    fontFamily: tokens.fontFamilyMonospace,
    fontVariantNumeric: "tabular-nums",
    fontWeight: tokens.fontWeightBold,
    fontSize: "13.5px",
    color: "#0F172A",
    borderTop: "1.5px solid #0F172A",
    borderBottom: "3px double #0F172A",
    whiteSpace: "nowrap",
  },
  taxBoxTable: {
    borderCollapse: "collapse",
    fontSize: "12px",
    color: "#334155",
  },
  taxBoxTh: {
    padding: "4px 14px",
    borderBottom: "1px solid #CBD5E1",
    fontWeight: tokens.fontWeightSemibold,
    color: "#64748B",
    textAlign: "right",
    whiteSpace: "nowrap",
  },
  taxBoxTd: {
    padding: "5px 14px",
    textAlign: "right",
    fontFamily: tokens.fontFamilyMonospace,
    fontVariantNumeric: "tabular-nums",
    whiteSpace: "nowrap",
  },
  mono: {
    fontFamily: tokens.fontFamilyMonospace,
    fontVariantNumeric: "tabular-nums",
  },
  // Popup ledger table
  popupTable: {
    width: "100%",
    borderCollapse: "collapse",
  },
  popTh: {
    padding: "8px 16px",
    fontSize: "12px",
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground3,
    borderBottom: `1px solid ${tokens.colorNeutralStroke2}`,
    textAlign: "left",
    backgroundColor: "#FFFFFF",
    position: "sticky",
    top: 0,
    whiteSpace: "nowrap",
  },
  popTd: {
    padding: "9px 16px",
    fontSize: "13px",
    borderBottom: "1px solid #F1F5F9",
  },
  popTdNum: {
    padding: "9px 16px",
    fontSize: "13px",
    textAlign: "right",
    fontFamily: tokens.fontFamilyMonospace,
    fontVariantNumeric: "tabular-nums",
    borderBottom: "1px solid #F1F5F9",
    whiteSpace: "nowrap",
  },
  emptyBox: {
    padding: "48px 20px",
    textAlign: "center",
    color: tokens.colorNeutralForeground3,
    fontSize: "13px",
  },
});

export default function VoucherInspectionPage() {
  const s = useStyles();
  const { book = "DEFAULT", voucherNo = "" } = useParams();
  const navigate = useNavigate();
  const base = `/v4/b/${encodeURIComponent(book)}`;

  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [banner, setBanner] = useState<{ tone: "error" | "success"; message: string } | null>(null);
  const [reloadTick, setReloadTick] = useState(0);

  // Optional Manager.io-style "Journal / Ledger Entries" popup (keeps the document sheet 100% pure!)
  const [ledgerPopupOpen, setLedgerPopupOpen] = useState(false);
  const [ledgerTab, setLedgerTab] = useState<LedgerTabKey>("gl");

  const [glAccounts, setGlAccounts] = useState<NativeGlAccount[]>([]);
  const [banks, setBanks] = useState<NativeBankAccount[]>([]);
  const [customers, setCustomers] = useState<NativeCustomer[]>([]);
  const [vendors, setVendors] = useState<NativeVendor[]>([]);
  const [assets, setAssets] = useState<NativeFixedAsset[]>([]);
  const [dimensions, setDimensions] = useState<NativeDimension[]>([]);
  const [dimValNames, setDimValNames] = useState<Record<string, Record<string, string>>>({});

  const [voucher, setVoucher] = useState<NativeJournalVoucherOut | null>(null);
  const [lineDimsBySetId, setLineDimsBySetId] = useState<Record<number, Record<string, string>>>({});
  const [lineTaxSplits, setLineTaxSplits] = useState<Record<number, NativeTaxCalcPreview>>({});

  const [draftPreview, setDraftPreview] = useState<NativeJournalPreviewOut | null>(null);
  const [glFind, setGlFind] = useState<NativeFindEntriesOut | null>(null);
  const [vatRows, setVatRows] = useState<NativeVatDatasetRow[]>([]);
  const [bankRows, setBankRows] = useState<NativeBankDatasetRow[]>([]);
  const [arRows, setArRows] = useState<NativeArDatasetRow[]>([]);
  const [apRows, setApRows] = useState<NativeApDatasetRow[]>([]);
  const [faRows, setFaRows] = useState<NativeFaDatasetRow[]>([]);

  useEffect(() => {
    let alive = true;
    Promise.all([
      v4Api.listAccounts(book).catch(() => [] as NativeGlAccount[]),
      v4Api.listBankAccounts(book).catch(() => [] as NativeBankAccount[]),
      v4Api.listCustomers(book).catch(() => [] as NativeCustomer[]),
      v4Api.listVendors(book).catch(() => [] as NativeVendor[]),
      v4Api.listFixedAssets(book).catch(() => [] as NativeFixedAsset[]),
      v4Api.listDimensions(book).catch(() => [] as NativeDimension[]),
    ]).then(async ([accs, bks, custs, vends, fas, dims]) => {
      if (!alive) return;
      setGlAccounts(accs);
      setBanks(bks);
      setCustomers(custs);
      setVendors(vends);
      setAssets(fas);
      setDimensions(dims);

      if (dims.length > 0) {
        const pairs = await Promise.all(
          dims.map(async (d) => [d.code, await v4Api.listDimensionValues(book, d.id).catch(() => [])] as const),
        );
        if (alive) {
          const map: Record<string, Record<string, string>> = {};
          for (const [dCode, vals] of pairs) {
            map[dCode] = {};
            for (const v of vals as NativeDimensionValue[]) map[dCode][v.code] = v.name;
          }
          setDimValNames(map);
        }
      }
    });
    return () => {
      alive = false;
    };
  }, [book]);

  const loadData = useCallback(async () => {
    if (!voucherNo) return;
    setLoading(true);
    try {
      const v = await v4Api.getJournalVoucher(book, voucherNo).catch(() => null);
      setVoucher(v);

      if (v) {
        const setIds = Array.from(
          new Set(v.lines.map((l) => l.dimension_set_id).filter((id): id is number => Boolean(id))),
        );
        const dimMap: Record<number, Record<string, string>> = {};
        await Promise.all(
          setIds.map(async (sid) => {
            const ds = await v4Api.getDimensionSet(book, sid).catch(() => null);
            if (ds) dimMap[sid] = ds.dimensions;
          }),
        );
        setLineDimsBySetId(dimMap);

        const taxMap: Record<number, NativeTaxCalcPreview> = {};
        await Promise.all(
          v.lines
            .filter(
              (ln) =>
                ln.account_type === "gl_account" &&
                ln.vat_direction &&
                ln.vat_bus_group_code &&
                ln.vat_prod_group_code,
            )
            .map(async (ln) => {
              const res = await v4Api
                .calculateTaxPreview(book, {
                  direction: ln.vat_direction === "sales" ? "sales" : "purchase",
                  bus_group_code: ln.vat_bus_group_code!,
                  prod_group_code: ln.vat_prod_group_code!,
                  posting_date: v.posting_date,
                  prices_include_vat: ln.prices_include_vat ?? true,
                  amount: Math.abs(Number(ln.amount)).toFixed(2),
                })
                .catch(() => null);
              if (res) taxMap[ln.id] = res;
            }),
        );
        setLineTaxSplits(taxMap);
      }

      if (v && v.status === "draft") {
        const pv = await v4Api.previewJournalVoucher(book, v.voucher_no, v.posting_date).catch(() => null);
        setDraftPreview(pv);
        setGlFind(null);
      } else {
        setDraftPreview(null);
        const [fRes, vatDs, bankDs, arDs, apDs, faDs] = await Promise.all([
          v4Api.findGlEntries(book, voucherNo).catch(() => null),
          v4Api.queryDatasetByDocNo<NativeVatDatasetRow>(book, "vat_entries", voucherNo).catch(() => null),
          v4Api.queryDatasetByDocNo<NativeBankDatasetRow>(book, "bank_ledger", voucherNo).catch(() => null),
          v4Api.queryDatasetByDocNo<NativeArDatasetRow>(book, "ar_ledger", voucherNo).catch(() => null),
          v4Api.queryDatasetByDocNo<NativeApDatasetRow>(book, "ap_ledger", voucherNo).catch(() => null),
          v4Api.queryDatasetByDocNo<NativeFaDatasetRow>(book, "fa_ledger", voucherNo).catch(() => null),
        ]);
        setGlFind(fRes);
        setVatRows(vatDs?.items ?? []);
        setBankRows(bankDs?.items ?? []);
        setArRows(arDs?.items ?? []);
        setApRows(apDs?.items ?? []);
        setFaRows(faDs?.items ?? []);
      }
    } finally {
      setLoading(false);
    }
  }, [book, voucherNo]);

  useEffect(() => {
    void loadData();
  }, [loadData, reloadTick]);

  const glById = useMemo(() => new Map(glAccounts.map((a) => [a.id, a])), [glAccounts]);
  const bankByCode = useMemo(() => new Map(banks.map((b) => [b.code, b])), [banks]);
  const custByCode = useMemo(() => new Map(customers.map((c) => [c.code, c])), [customers]);
  const vendByCode = useMemo(() => new Map(vendors.map((v) => [v.code, v])), [vendors]);
  const faByCode = useMemo(() => new Map(assets.map((f) => [f.code, f])), [assets]);
  const dimNameByCode = useMemo(() => new Map(dimensions.map((d) => [d.code, d.name])), [dimensions]);

  const isDraft = voucher?.status === "draft";
  const isReversed = voucher?.status === "reversed" || Boolean(voucher?.reversal_voucher_no);

  const handlePostDraft = async () => {
    if (!voucher) return;
    setBusy(true);
    setBanner(null);
    try {
      await v4Api.postJournalVoucher(book, voucher.voucher_no, voucher.posting_date);
      setReloadTick((n) => n + 1);
    } catch (err) {
      setBanner({ tone: "error", message: err instanceof Error ? err.message : String(err) });
    } finally {
      setBusy(false);
    }
  };

  const handleReverse = async () => {
    if (!voucher) return;
    setBusy(true);
    setBanner(null);
    try {
      const rev = await v4Api.reverseJournalVoucher(book, voucher.voucher_no, voucher.posting_date);
      setBanner({ tone: "success", message: `Reversed by ${rev.voucher.voucher_no}.` });
      setReloadTick((n) => n + 1);
    } catch (err) {
      setBanner({ tone: "error", message: err instanceof Error ? err.message : String(err) });
    } finally {
      setBusy(false);
    }
  };

  const handleCopyToNew = async () => {
    if (!voucher) return;
    setBusy(true);
    setBanner(null);
    try {
      const cloned = await v4Api.copyJournalVoucher(book, voucher.voucher_no);
      navigate(`${base}/vouchers/${encodeURIComponent(cloned.voucher_no)}/edit`);
    } catch (err) {
      setBanner({ tone: "error", message: err instanceof Error ? err.message : String(err) });
    } finally {
      setBusy(false);
    }
  };

  // Manager.io-style clean document formatting for Account / Subaccount
  const formatDocumentAccount = (ln: NativeJournalLineOut): string => {
    if (ln.account_type === "gl_account" && ln.gl_account_id) {
      const a = glById.get(ln.gl_account_id);
      return a ? `${a.code} — ${a.name}` : String(ln.gl_account_id);
    }
    const code = ln.subledger_code ?? "";
    if (ln.account_type === "bank_account") {
      const b = bankByCode.get(code);
      return b ? `Bank — ${b.code} ${b.name}` : `Bank — ${code}`;
    }
    if (ln.account_type === "customer") {
      const c = custByCode.get(code);
      return c ? `Accounts Receivable — ${c.code} ${c.name}` : `Accounts Receivable — ${code}`;
    }
    if (ln.account_type === "vendor") {
      const v = vendByCode.get(code);
      return v ? `Accounts Payable — ${v.code} ${v.name}` : `Accounts Payable — ${code}`;
    }
    const f = faByCode.get(code);
    return f ? `Fixed Assets — ${f.code} ${f.name}` : `Fixed Assets — ${code}`;
  };

  if (loading) {
    return (
      <div className={s.loadingBox}>
        <Spinner size="medium" label="Loading document…" />
      </div>
    );
  }

  // Build normalized document rows (works both for CompositeJournalHeader AND raw G/L transactions)
  const vLines = voucher?.lines ?? [];
  const hasVoucherLines = vLines.length > 0;

  // Dynamic columns (Manager.io rule: ONLY render columns actually used on this document!)
  const showAppliesCol = hasVoucherLines && vLines.some((l) => Boolean(l.applies_to_doc_no));
  const usedDimCodes: string[] = [];
  if (hasVoucherLines) {
    for (const l of vLines) {
      const dmap = l.dimension_set_id ? (lineDimsBySetId[l.dimension_set_id] ?? {}) : {};
      for (const dk of Object.keys(dmap)) {
        if (dmap[dk] && !usedDimCodes.includes(dk)) usedDimCodes.push(dk);
      }
    }
  }
  const showTaxCol =
    hasVoucherLines &&
    vLines.some((l) => Boolean(l.account_type === "gl_account" && l.vat_direction && l.vat_prod_group_code));
  const showFxCol =
    hasVoucherLines &&
    vLines.some(
      (l) => Boolean(l.source_currency_code && l.source_currency_code !== "USD" && Number(l.source_amount ?? 0) !== 0),
    );

  // Totals
  let totalDr = 0;
  let totalCr = 0;
  if (hasVoucherLines) {
    for (const l of vLines) {
      const n = Number(l.amount);
      if (n > 0) totalDr += n;
      else totalCr += Math.abs(n);
    }
  } else if (glFind) {
    for (const ge of glFind.entries) {
      totalDr += Number(ge.debit_amount);
      totalCr += Number(ge.credit_amount);
    }
  }

  const nonAmountColCount =
    2 + (showAppliesCol ? 1 : 0) + usedDimCodes.length + (showTaxCol ? 1 : 0) + (showFxCol ? 1 : 0);

  // Tax summary rows at bottom-right of document (Manager.io style)
  const taxBreakdownRows = vLines
    .filter((l) => l.account_type === "gl_account" && l.vat_direction && lineTaxSplits[l.id])
    .map((l) => ({
      label: `${l.vat_direction === "sales" ? "Output" : "Input"} VAT (${l.vat_prod_group_code}${l.prices_include_vat ? ", Incl." : ""})`,
      net: lineTaxSplits[l.id].total_net,
      tax: lineTaxSplits[l.id].total_tax,
    }));

  const postingDate = voucher?.posting_date ?? glFind?.posting_date ?? "—";
  const extRef = voucher?.external_document_no ?? "";
  const narration = voucher?.description || glFind?.entries[0]?.description || "";
  const createdBy = voucher?.created_by ?? glFind?.entries[0]?.user_id ?? "owner";
  const txNo = voucher?.gl_transaction_no ?? glFind?.entries[0]?.transaction_no ?? null;
  const reg = glFind?.registers?.[0] ?? null;

  const metaRows = [
    { label: "Date", value: postingDate, mono: true },
    { label: "Reference", value: voucherNo, mono: true },
    ...(extRef ? [{ label: "External Ref.", value: extRef, mono: true }] : []),
    ...(voucher?.reversal_voucher_no
      ? [{ label: "Reversed By", value: voucher.reversal_voucher_no, mono: true }]
      : []),
    ...(voucher?.reversed_from_voucher_no
      ? [{ label: "Reversal Of", value: voucher.reversed_from_voucher_no, mono: true }]
      : []),
  ];

  // Counts for the optional "Journal / Ledger Entries" popup
  const glCount = isDraft ? (draftPreview?.gl_lines.length ?? 0) : (glFind?.entries.length ?? 0);
  const vatCount = isDraft ? (draftPreview?.vat_lines.length ?? 0) : vatRows.length;
  const bankCount = isDraft
    ? (draftPreview?.subledger_lines.filter((l) => l.subledger === "bank").length ?? 0)
    : bankRows.length;
  const arCount = isDraft
    ? (draftPreview?.subledger_lines.filter((l) => l.subledger === "customer").length ?? 0)
    : arRows.length;
  const apCount = isDraft
    ? (draftPreview?.subledger_lines.filter((l) => l.subledger === "vendor").length ?? 0)
    : apRows.length;
  const faCount = isDraft
    ? (draftPreview?.subledger_lines.filter((l) => l.subledger === "fa").length ?? 0)
    : faRows.length;

  const popupTabs: PopupTabItem[] = [
    { key: "gl", label: "G/L Entries", count: glCount },
    { key: "vat", label: "Tax (VAT)", count: vatCount },
    { key: "bank", label: "Bank", count: bankCount },
    { key: "ar", label: "Receivables", count: arCount },
    { key: "ap", label: "Payables", count: apCount },
    { key: "fa", label: "Fixed Assets", count: faCount },
  ];

  return (
    <>
      <InspectionTemplate
        onBack={() => navigate(`${base}/entries`)}
        backLabel="G/L Entries"
        banner={banner}
        secondaryActions={[
          ...(isDraft
            ? [
                {
                  key: "edit",
                  label: "Edit",
                  icon: <EditRegular />,
                  disabled: busy,
                  onClick: () => navigate(`${base}/vouchers/${encodeURIComponent(voucherNo)}/edit`),
                },
              ]
            : []),
          ...(!isDraft && voucher && !isReversed && !voucher.reversed_from_voucher_no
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
          ...(voucher
            ? [
                {
                  key: "copy",
                  label: "Copy to",
                  icon: <CopyRegular />,
                  disabled: busy,
                  onClick: () => void handleCopyToNew(),
                },
              ]
            : []),
          {
            key: "journal",
            label: "Ledger Entries",
            icon: <BookOpenRegular />,
            onClick: () => {
              setLedgerTab("gl");
              setLedgerPopupOpen(true);
            },
          },
          {
            key: "print",
            label: "Print",
            icon: <PrintRegular />,
            onClick: () => window.print(),
          },
        ]}
        primaryAction={
          isDraft
            ? {
                key: "post",
                label: "Post",
                icon: <CheckmarkRegular />,
                disabled: busy,
                onClick: () => void handlePostDraft(),
              }
            : {
                key: "new",
                label: "New Journal Entry",
                icon: <AddRegular />,
                onClick: () => navigate(`${base}/vouchers/new`),
              }
        }
        documentTitle="Journal Entry"
        statusStamp={
          isDraft
            ? { label: "Draft", tone: "draft" }
            : isReversed
              ? { label: "Reversed", tone: "reversed" }
              : { label: "Posted", tone: "posted" }
        }
        narration={narration}
        companyName="Ledgerline Trading Co., Ltd."
        metaRows={metaRows}
        taxSummary={
          taxBreakdownRows.length > 0 ? (
            <table className={s.taxBoxTable}>
              <thead>
                <tr>
                  <th className={s.taxBoxTh}>Tax Code</th>
                  <th className={s.taxBoxTh}>Net Base (USD)</th>
                  <th className={s.taxBoxTh} style={{ paddingRight: 0 }}>
                    Tax Amount (USD)
                  </th>
                </tr>
              </thead>
              <tbody>
                {taxBreakdownRows.map((tr, i) => (
                  <tr key={i}>
                    <td className={s.taxBoxTd} style={{ fontFamily: tokens.fontFamilyBase }}>
                      {tr.label}
                    </td>
                    <td className={s.taxBoxTd}>{fmtMoney(tr.net)}</td>
                    <td className={s.taxBoxTd} style={{ paddingRight: 0 }}>
                      {fmtMoney(tr.tax)}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          ) : undefined
        }
        signatures={[
          { label: "Prepared by", value: createdBy },
          { label: "Reviewed by", value: "" },
          { label: "Approved by", value: !isDraft ? "Posted" : "" },
        ]}
        auditFootnote={
          <>
            <span>Book: {book} · Base Currency: USD</span>
            <span>
              {txNo
                ? `Transaction TX-${txNo}${reg ? ` · Register #${reg.register_no} (Entries #${reg.from_entry_no}–#${reg.to_entry_no})` : ""}`
                : "Draft (Unposted)"}
            </span>
          </>
        }
      >
        <table className={s.docTable}>
          <thead>
            <tr>
              <th className={mergeClasses(s.th, s.thFirst)}>Account</th>
              <th className={s.th}>Description</th>
              {showAppliesCol && <th className={s.th}>Applies-to</th>}
              {usedDimCodes.map((dk) => (
                <th key={dk} className={s.th}>
                  {dimNameByCode.get(dk) ?? dk}
                </th>
              ))}
              {showTaxCol && <th className={s.th}>Tax Code</th>}
              {showFxCol && <th className={mergeClasses(s.th, s.thRight)}>Foreign Amount</th>}
              <th className={mergeClasses(s.th, s.thRight)} style={{ width: "110px" }}>
                Debit
              </th>
              <th className={mergeClasses(s.th, s.thRight, s.thLast)} style={{ width: "110px" }}>
                Credit
              </th>
            </tr>
          </thead>

          <tbody>
            {hasVoucherLines
              ? vLines.map((ln) => {
                  const amt = Number(ln.amount);
                  const dmap = ln.dimension_set_id ? (lineDimsBySetId[ln.dimension_set_id] ?? {}) : {};
                  const hasTax = Boolean(
                    ln.account_type === "gl_account" && ln.vat_direction && ln.vat_prod_group_code,
                  );
                  const hasFx = Boolean(
                    ln.source_currency_code &&
                      ln.source_currency_code !== "USD" &&
                      Number(ln.source_amount ?? 0) !== 0,
                  );

                  return (
                    <tr key={ln.id} className={s.tr}>
                      <td className={mergeClasses(s.td, s.tdFirst)}>{formatDocumentAccount(ln)}</td>
                      <td className={mergeClasses(s.td, s.tdMuted)}>{ln.description || ""}</td>
                      {showAppliesCol && (
                        <td className={mergeClasses(s.td, s.mono, s.tdNowrap)}>
                          {ln.applies_to_doc_no || ""}
                        </td>
                      )}
                      {usedDimCodes.map((dk) => {
                        const vCode = dmap[dk];
                        const vName = vCode ? dimValNames[dk]?.[vCode] : undefined;
                        return (
                          <td key={dk} className={s.td}>
                            {vCode ? vName || vCode : ""}
                          </td>
                        );
                      })}
                      {showTaxCol && (
                        <td className={mergeClasses(s.td, s.tdNowrap)}>
                          {hasTax
                            ? `${ln.vat_prod_group_code}${ln.prices_include_vat ? " (Incl.)" : ""}`
                            : ""}
                        </td>
                      )}
                      {showFxCol && (
                        <td className={s.tdNum}>
                          {hasFx
                            ? `${fmtMoney(Math.abs(Number(ln.source_amount ?? 0)))} ${ln.source_currency_code}`
                            : ""}
                        </td>
                      )}
                      <td className={s.tdNum}>{amt > 0 ? fmtMoney(amt) : ""}</td>
                      <td className={mergeClasses(s.tdNum, s.tdLast)}>
                        {amt < 0 ? fmtMoney(Math.abs(amt)) : ""}
                      </td>
                    </tr>
                  );
                })
              : (glFind?.entries ?? []).map((ge) => {
                  const acc = glById.get(ge.account_id);
                  return (
                    <tr key={ge.entry_no} className={s.tr}>
                      <td className={mergeClasses(s.td, s.tdFirst)}>
                        {acc ? `${acc.code} — ${acc.name}` : ge.account_id}
                      </td>
                      <td className={mergeClasses(s.td, s.tdMuted)}>{ge.description}</td>
                      <td className={s.tdNum}>{Number(ge.debit_amount) > 0 ? fmtMoney(ge.debit_amount) : ""}</td>
                      <td className={mergeClasses(s.tdNum, s.tdLast)}>
                        {Number(ge.credit_amount) > 0 ? fmtMoney(ge.credit_amount) : ""}
                      </td>
                    </tr>
                  );
                })}
          </tbody>

          <tfoot>
            <tr>
              <td colSpan={nonAmountColCount} className={s.tdTotalLabel}>
                Total (USD)
              </td>
              <td className={s.tdTotalNum}>{fmtMoney(totalDr)}</td>
              <td className={mergeClasses(s.tdTotalNum, s.tdLast)}>{fmtMoney(totalCr)}</td>
            </tr>
          </tfoot>
        </table>
      </InspectionTemplate>

      {/* Manager.io "Journal" equivalent: clean unified Popup to inspect underlying G/L & subledger entries on demand */}
      <PopupTemplate
        open={ledgerPopupOpen}
        onClose={() => setLedgerPopupOpen(false)}
        width="lg"
        title="Ledger Entries"
        subtitle={`${voucherNo} · ${isDraft ? "Projected posting simulation" : `Posted Transaction TX-${txNo ?? ""}`}`}
        tabs={popupTabs}
        activeTab={ledgerTab}
        onTabChange={(k) => setLedgerTab(k as LedgerTabKey)}
        cancelLabel="Close"
        footerLeft={
          <span>
            Total Balanced: <strong>{fmtMoney(totalDr)} USD</strong>
          </span>
        }
      >
        {ledgerTab === "gl" ? (
          isDraft ? (
            <table className={s.popupTable}>
              <thead>
                <tr>
                  <th className={s.popTh}>G/L Account</th>
                  <th className={s.popTh}>Description</th>
                  <th className={mergeClasses(s.popTh, s.thRight)}>Debit (USD)</th>
                  <th className={mergeClasses(s.popTh, s.thRight)}>Credit (USD)</th>
                </tr>
              </thead>
              <tbody>
                {(draftPreview?.gl_lines ?? []).map((gl, idx) => {
                  const acc = glById.get(gl.account_id);
                  const n = Number(gl.amount);
                  return (
                    <tr key={idx}>
                      <td className={s.popTd}>{acc ? `${acc.code} — ${acc.name}` : gl.account_id}</td>
                      <td className={s.popTd}>{gl.description}</td>
                      <td className={s.popTdNum}>{n > 0 ? fmtMoney(n) : ""}</td>
                      <td className={s.popTdNum}>{n < 0 ? fmtMoney(Math.abs(n)) : ""}</td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          ) : (
            <table className={s.popupTable}>
              <thead>
                <tr>
                  <th className={s.popTh} style={{ width: "80px" }}>
                    Entry #
                  </th>
                  <th className={s.popTh}>G/L Account</th>
                  <th className={s.popTh}>Description</th>
                  <th className={mergeClasses(s.popTh, s.thRight)}>Debit (USD)</th>
                  <th className={mergeClasses(s.popTh, s.thRight)}>Credit (USD)</th>
                </tr>
              </thead>
              <tbody>
                {(glFind?.entries ?? []).map((ge) => {
                  const acc = glById.get(ge.account_id);
                  return (
                    <tr key={ge.entry_no}>
                      <td className={mergeClasses(s.popTd, s.mono)}>#{ge.entry_no}</td>
                      <td className={s.popTd}>{acc ? `${acc.code} — ${acc.name}` : ge.account_id}</td>
                      <td className={s.popTd}>{ge.description}</td>
                      <td className={s.popTdNum}>
                        {Number(ge.debit_amount) > 0 ? fmtMoney(ge.debit_amount) : ""}
                      </td>
                      <td className={s.popTdNum}>
                        {Number(ge.credit_amount) > 0 ? fmtMoney(ge.credit_amount) : ""}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          )
        ) : ledgerTab === "vat" ? (
          (isDraft ? (draftPreview?.vat_lines.length ?? 0) : vatRows.length) === 0 ? (
            <div className={s.emptyBox}>No VAT register entries</div>
          ) : (
            <table className={s.popupTable}>
              <thead>
                <tr>
                  <th className={s.popTh}>Tax Code</th>
                  <th className={s.popTh}>Direction</th>
                  <th className={mergeClasses(s.popTh, s.thRight)}>Tax Base (USD)</th>
                  <th className={mergeClasses(s.popTh, s.thRight)}>VAT Amount (USD)</th>
                </tr>
              </thead>
              <tbody>
                {isDraft
                  ? (draftPreview?.vat_lines ?? []).map((vl, i) => (
                      <tr key={i}>
                        <td className={mergeClasses(s.popTd, s.mono)}>
                          {vl.tax_type_code} ({Number(vl.rate_pct)}%)
                        </td>
                        <td className={s.popTd}>{vl.direction === "input" ? "Input VAT" : "Output VAT"}</td>
                        <td className={s.popTdNum}>{fmtMoney(vl.base_amount)}</td>
                        <td className={s.popTdNum}>{fmtMoney(vl.vat_amount)}</td>
                      </tr>
                    ))
                  : vatRows.map((vr) => (
                      <tr key={vr.entry_no}>
                        <td className={mergeClasses(s.popTd, s.mono)}>
                          {vr.tax_type_code} ({Number(vr.rate_pct)}%)
                        </td>
                        <td className={s.popTd}>{vr.direction === "input" ? "Input VAT" : "Output VAT"}</td>
                        <td className={s.popTdNum}>{fmtMoney(vr.base_amount)}</td>
                        <td className={s.popTdNum}>{fmtMoney(vr.vat_amount)}</td>
                      </tr>
                    ))}
              </tbody>
            </table>
          )
        ) : ledgerTab === "bank" ? (
          (isDraft
            ? (draftPreview?.subledger_lines.filter((l) => l.subledger === "bank").length ?? 0)
            : bankRows.length) === 0 ? (
            <div className={s.emptyBox}>No bank ledger entries</div>
          ) : (
            <table className={s.popupTable}>
              <thead>
                <tr>
                  <th className={s.popTh}>Bank Account</th>
                  <th className={s.popTh}>Description</th>
                  <th className={mergeClasses(s.popTh, s.thRight)}>Amount (USD)</th>
                </tr>
              </thead>
              <tbody>
                {isDraft
                  ? (draftPreview?.subledger_lines.filter((l) => l.subledger === "bank") ?? []).map((b, i) => (
                      <tr key={i}>
                        <td className={s.popTd}>
                          {b.code} — {b.name}
                        </td>
                        <td className={s.popTd}>{b.description}</td>
                        <td className={s.popTdNum}>{fmtMoney(b.amount_lcy)}</td>
                      </tr>
                    ))
                  : bankRows.map((br) => (
                      <tr key={br.entry_no}>
                        <td className={s.popTd}>
                          {br.bank_code} — {br.bank_name}
                        </td>
                        <td className={s.popTd}>{br.description}</td>
                        <td className={s.popTdNum}>{fmtMoney(br.amount_lcy)}</td>
                      </tr>
                    ))}
              </tbody>
            </table>
          )
        ) : ledgerTab === "ar" || ledgerTab === "ap" ? (
          (() => {
            const rows =
              ledgerTab === "ar"
                ? arRows.map((r) => ({
                    no: r.entry_no,
                    party: `${r.customer_code} — ${r.customer_name}`,
                    desc: r.description,
                    status: r.open ? "Open" : "Closed",
                    orig: r.original_amount_lcy,
                    rem: r.remaining_amount_lcy,
                  }))
                : apRows.map((r) => ({
                    no: r.entry_no,
                    party: `${r.vendor_code} — ${r.vendor_name}`,
                    desc: r.description,
                    status: r.open ? "Open" : "Closed",
                    orig: r.original_amount_lcy,
                    rem: r.remaining_amount_lcy,
                  }));
            if (isDraft) {
              const target = ledgerTab === "ar" ? "customer" : "vendor";
              const pvRows = draftPreview?.subledger_lines.filter((l) => l.subledger === target) ?? [];
              return pvRows.length === 0 ? (
                <div className={s.emptyBox}>No entries</div>
              ) : (
                <table className={s.popupTable}>
                  <thead>
                    <tr>
                      <th className={s.popTh}>Counterparty</th>
                      <th className={s.popTh}>Applies-to</th>
                      <th className={mergeClasses(s.popTh, s.thRight)}>Amount (USD)</th>
                    </tr>
                  </thead>
                  <tbody>
                    {pvRows.map((r, i) => (
                      <tr key={i}>
                        <td className={s.popTd}>
                          {r.code} — {r.name}
                        </td>
                        <td className={mergeClasses(s.popTd, s.mono)}>{r.applies_to_doc_no || ""}</td>
                        <td className={s.popTdNum}>{fmtMoney(r.amount_lcy)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              );
            }
            return rows.length === 0 ? (
              <div className={s.emptyBox}>No entries</div>
            ) : (
              <table className={s.popupTable}>
                <thead>
                  <tr>
                    <th className={s.popTh}>Counterparty</th>
                    <th className={s.popTh}>Description</th>
                    <th className={s.popTh}>Status</th>
                    <th className={mergeClasses(s.popTh, s.thRight)}>Original (USD)</th>
                    <th className={mergeClasses(s.popTh, s.thRight)}>Remaining (USD)</th>
                  </tr>
                </thead>
                <tbody>
                  {rows.map((r) => (
                    <tr key={r.no}>
                      <td className={s.popTd}>{r.party}</td>
                      <td className={s.popTd}>{r.desc}</td>
                      <td className={s.popTd}>{r.status}</td>
                      <td className={s.popTdNum}>{fmtMoney(r.orig)}</td>
                      <td className={s.popTdNum}>{fmtMoney(r.rem)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            );
          })()
        ) : (isDraft
            ? (draftPreview?.subledger_lines.filter((l) => l.subledger === "fa").length ?? 0)
            : faRows.length) === 0 ? (
          <div className={s.emptyBox}>No Fixed Asset entries</div>
        ) : (
          <table className={s.popupTable}>
            <thead>
              <tr>
                <th className={s.popTh}>Fixed Asset</th>
                <th className={s.popTh}>{isDraft ? "Description" : "Book"}</th>
                <th className={mergeClasses(s.popTh, s.thRight)}>Amount (USD)</th>
              </tr>
            </thead>
            <tbody>
              {isDraft
                ? (draftPreview?.subledger_lines.filter((l) => l.subledger === "fa") ?? []).map((fr, i) => (
                    <tr key={i}>
                      <td className={s.popTd}>
                        {fr.code} — {fr.name}
                      </td>
                      <td className={s.popTd}>{fr.description}</td>
                      <td className={s.popTdNum}>{fmtMoney(fr.amount_lcy)}</td>
                    </tr>
                  ))
                : faRows.map((fr) => (
                    <tr key={fr.entry_no}>
                      <td className={s.popTd}>
                        {fr.fa_code} — {fr.fa_name}
                      </td>
                      <td className={s.popTd}>{fr.depreciation_book_code}</td>
                      <td className={s.popTdNum}>{fmtMoney(fr.amount)}</td>
                    </tr>
                  ))}
            </tbody>
          </table>
        )}
      </PopupTemplate>
    </>
  );
}
