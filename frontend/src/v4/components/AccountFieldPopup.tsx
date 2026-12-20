import { useEffect, useMemo, useState, type ReactNode } from "react";
import {
  Checkbox,
  Input,
  SearchBox,
  Select,
  makeStyles,
  mergeClasses,
  tokens,
} from "@fluentui/react-components";
import {
  BookNumberRegular,
  BoxRegular,
  BuildingBankRegular,
  BuildingShopRegular,
  CheckmarkRegular,
  PersonRegular,
} from "@fluentui/react-icons";
import {
  fmtMoney,
  v4Api,
  type L5AccountType,
  type NativeBankAccount,
  type NativeCustomer,
  type NativeFixedAsset,
  type NativeGlAccount,
  type NativeOpenLedgerEntry,
  type NativeVendor,
} from "../api";
import { PopupTemplate, type PopupTabItem } from "../templates";

export const L5_TYPE_META: Record<
  L5AccountType,
  { label: string; shortLabel: string; icon: ReactNode; tintBg: string; tintColor: string }
> = {
  gl_account: {
    label: "G/L Account",
    shortLabel: "G/L",
    icon: <BookNumberRegular />,
    tintBg: "#F1F5F9",
    tintColor: "#334155",
  },
  bank_account: {
    label: "Bank Account",
    shortLabel: "Bank",
    icon: <BuildingBankRegular />,
    tintBg: "#E0F2FE",
    tintColor: "#0369A1",
  },
  customer: {
    label: "Customer (AR)",
    shortLabel: "Customer",
    icon: <PersonRegular />,
    tintBg: "#E6F4F2",
    tintColor: "#0F766E",
  },
  vendor: {
    label: "Vendor (AP)",
    shortLabel: "Vendor",
    icon: <BuildingShopRegular />,
    tintBg: "#FEF3C7",
    tintColor: "#B45309",
  },
  fixed_asset: {
    label: "Fixed Asset",
    shortLabel: "Asset",
    icon: <BoxRegular />,
    tintBg: "#F3E8FF",
    tintColor: "#6D28D9",
  },
};

export interface PickedVoucherLineSpec {
  accountType: L5AccountType;
  targetId: string;
  subDocType: string;
  appliesToDocNo: string;
  sourceAmount: string;
  suggestedDebit?: string;
  suggestedCredit?: string;
  suggestedDescription?: string;
}

export interface AccountFieldPopupProps {
  open: boolean;
  onClose: () => void;
  book: string;
  initialType: L5AccountType;
  initialTargetId: string;
  initialSubDocType: string;
  initialAppliesTo: string;
  initialSourceAmount: string;
  initialSearch?: string;
  directGlAccounts: NativeGlAccount[];
  glBalances: Record<number, string>;
  banks: NativeBankAccount[];
  customers: NativeCustomer[];
  vendors: NativeVendor[];
  assets: NativeFixedAsset[];
  onApply: (pickedLines: PickedVoucherLineSpec[]) => void;
}

const GL_CAT_FILTERS = [
  { key: "all", label: "All" },
  { key: "assets", label: "Assets" },
  { key: "liabilities", label: "Liabilities" },
  { key: "equity", label: "Equity" },
  { key: "pnl", label: "P&L" },
];

const GL_CAT_LABEL: Record<string, string> = {
  assets: "Assets",
  liabilities: "Liabilities",
  equity: "Equity",
  income: "Revenue",
  cost_of_goods_sold: "COGS",
  expense: "Expense",
};

const useStyles = makeStyles({
  catPills: {
    display: "inline-flex",
    alignItems: "center",
    columnGap: "4px",
  },
  catBtn: {
    border: "none",
    backgroundColor: "transparent",
    color: tokens.colorNeutralForeground2,
    fontSize: "12px",
    padding: "3px 9px",
    borderRadius: "4px",
    cursor: "pointer",
    ":hover": {
      backgroundColor: "#F1F5F9",
    },
  },
  catBtnActive: {
    backgroundColor: "#E6F4F2",
    color: "#0F766E",
    fontWeight: tokens.fontWeightSemibold,
  },
  table: {
    width: "100%",
    borderCollapse: "collapse",
  },
  th: {
    padding: "8px 16px",
    fontSize: "12px",
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground3,
    borderBottom: `1px solid ${tokens.colorNeutralStroke2}`,
    backgroundColor: "#FFFFFF",
    textAlign: "left",
    position: "sticky",
    top: 0,
    zIndex: 1,
  },
  thCheck: {
    padding: "6px 8px 6px 14px",
    width: "38px",
    borderBottom: `1px solid ${tokens.colorNeutralStroke2}`,
    backgroundColor: "#FFFFFF",
    position: "sticky",
    top: 0,
    zIndex: 1,
  },
  thRight: { textAlign: "right" },
  tr: {
    borderBottom: "1px solid #F1F5F9",
    cursor: "pointer",
    ":hover": {
      backgroundColor: "#F8FAFC",
    },
  },
  trSelected: {
    backgroundColor: "#F0FDFA",
    ":hover": {
      backgroundColor: "#CCFBF1",
    },
  },
  tdCheck: {
    padding: "6px 8px 6px 14px",
    width: "38px",
    verticalAlign: "middle",
  },
  td: {
    padding: "9px 16px",
    fontSize: "13px",
    color: tokens.colorNeutralForeground1,
    verticalAlign: "middle",
  },
  tdNum: {
    padding: "9px 16px",
    textAlign: "right",
    fontFamily: tokens.fontFamilyMonospace,
    fontVariantNumeric: "tabular-nums",
    fontSize: "13px",
    color: tokens.colorNeutralForeground2,
  },
  subPanel: {
    borderTop: `1.5px solid ${tokens.colorNeutralForeground1}`,
    backgroundColor: "#FAFBFD",
    padding: "12px 20px 16px 20px",
  },
  subHeader: {
    display: "flex",
    alignItems: "center",
    justifyContent: "space-between",
    marginBottom: "8px",
    fontSize: "12.5px",
    fontWeight: tokens.fontWeightSemibold,
  },
  emptyBox: {
    padding: "40px 20px",
    textAlign: "center",
    fontSize: "13px",
    color: tokens.colorNeutralForeground3,
  },
});

export function AccountFieldPopup(props: AccountFieldPopupProps) {
  const s = useStyles();

  const [acctType, setAcctType] = useState<L5AccountType>(props.initialType);
  const [search, setSearch] = useState("");
  const [glCat, setGlCat] = useState("all");
  const [multiMode, setMultiMode] = useState(false);

  const [selectedIds, setSelectedIds] = useState<string[]>([]);
  const [subDocType, setSubDocType] = useState("");
  const [manualAppliesTo, setManualAppliesTo] = useState("");
  const [sourceAmount, setSourceAmount] = useState("");

  const [openInvoices, setOpenInvoices] = useState<NativeOpenLedgerEntry[]>([]);
  const [selectedInvoiceDocs, setSelectedInvoiceDocs] = useState<string[]>([]);

  useEffect(() => {
    if (!props.open) return;
    setAcctType(props.initialType);
    setSearch(props.initialSearch ?? "");
    setGlCat("all");
    setMultiMode(false);
    setSelectedIds(props.initialTargetId ? [props.initialTargetId] : []);
    setSubDocType(props.initialSubDocType || (props.initialType === "fixed_asset" ? "acquisition" : ""));
    setManualAppliesTo(props.initialAppliesTo || "");
    setSourceAmount(props.initialSourceAmount || "");
    setSelectedInvoiceDocs(props.initialAppliesTo ? [props.initialAppliesTo] : []);
  }, [
    props.open,
    props.initialType,
    props.initialTargetId,
    props.initialSubDocType,
    props.initialAppliesTo,
    props.initialSourceAmount,
    props.initialSearch,
  ]);

  const primaryTargetId = !multiMode && selectedIds.length === 1 ? selectedIds[0] : "";

  useEffect(() => {
    if (!props.open || !primaryTargetId) {
      setOpenInvoices([]);
      return;
    }
    let alive = true;
    if (acctType === "customer") {
      v4Api
        .listOpenCustomerEntries(props.book, primaryTargetId)
        .then((rows) => {
          if (alive) setOpenInvoices(rows.filter((r) => Math.abs(Number(r.remaining_amount_lcy)) > 0.005));
        })
        .catch(() => {
          if (alive) setOpenInvoices([]);
        });
    } else if (acctType === "vendor") {
      v4Api
        .listOpenVendorEntries(props.book, primaryTargetId)
        .then((rows) => {
          if (alive) setOpenInvoices(rows.filter((r) => Math.abs(Number(r.remaining_amount_lcy)) > 0.005));
        })
        .catch(() => {
          if (alive) setOpenInvoices([]);
        });
    } else {
      setOpenInvoices([]);
    }
    return () => {
      alive = false;
    };
  }, [props.open, props.book, acctType, primaryTargetId]);

  const tabs: PopupTabItem[] = (Object.keys(L5_TYPE_META) as L5AccountType[]).map((k) => ({
    key: k,
    label: L5_TYPE_META[k].label,
    icon: L5_TYPE_META[k].icon,
    count:
      k === "gl_account"
        ? props.directGlAccounts.length
        : k === "bank_account"
          ? props.banks.length
          : k === "customer"
            ? props.customers.length
            : k === "vendor"
              ? props.vendors.length
              : props.assets.length,
  }));

  const candidateRows = useMemo(() => {
    const q = search.trim().toLowerCase();
    const match = (code: string, name: string) =>
      !q || code.toLowerCase().includes(q) || name.toLowerCase().includes(q);

    if (acctType === "gl_account") {
      return props.directGlAccounts
        .filter((a) => {
          if (!match(a.code, a.name)) return false;
          if (glCat === "all") return true;
          if (glCat === "pnl") return ["income", "cost_of_goods_sold", "expense"].includes(a.account_category ?? "");
          return a.account_category === glCat;
        })
        .map((a) => ({
          id: String(a.id),
          code: a.code,
          name: a.name,
          extra: GL_CAT_LABEL[a.account_category ?? ""] ?? (a.account_category || ""),
          balance: props.glBalances[a.id] ?? "0.00",
        }));
    }
    if (acctType === "bank_account") {
      return props.banks
        .filter((b) => match(b.code, b.name))
        .map((b) => ({
          id: b.code,
          code: b.code,
          name: b.name,
          extra: b.currency_code || "USD",
          balance: b.balance_lcy,
        }));
    }
    if (acctType === "customer") {
      return props.customers
        .filter((c) => match(c.code, c.name))
        .map((c) => ({
          id: c.code,
          code: c.code,
          name: c.name,
          extra: c.currency_code || "USD",
          balance: c.balance_lcy,
        }));
    }
    if (acctType === "vendor") {
      return props.vendors
        .filter((v) => match(v.code, v.name))
        .map((v) => ({
          id: v.code,
          code: v.code,
          name: v.name,
          extra: v.currency_code || "USD",
          balance: v.balance_lcy,
        }));
    }
    return props.assets
      .filter((f) => match(f.code, f.name))
      .map((f) => ({
        id: f.code,
        code: f.code,
        name: f.name,
        extra: f.fa_class_code || "Asset",
        balance: "—",
      }));
  }, [
    acctType,
    search,
    glCat,
    props.directGlAccounts,
    props.glBalances,
    props.banks,
    props.customers,
    props.vendors,
    props.assets,
  ]);

  const toggleRow = (id: string) => {
    if (multiMode) {
      setSelectedIds((prev) => (prev.includes(id) ? prev.filter((x) => x !== id) : [...prev, id]));
    } else {
      setSelectedIds([id]);
      setSelectedInvoiceDocs([]);
    }
  };

  const toggleAllCandidates = () => {
    const visibleIds = candidateRows.map((r) => r.id);
    const allChecked = visibleIds.length > 0 && visibleIds.every((id) => selectedIds.includes(id));
    if (allChecked) {
      setSelectedIds((prev) => prev.filter((id) => !visibleIds.includes(id)));
    } else {
      setSelectedIds((prev) => Array.from(new Set([...prev, ...visibleIds])));
    }
  };

  const toggleInvoiceDoc = (docNo: string) => {
    setSelectedInvoiceDocs((prev) => (prev.includes(docNo) ? prev.filter((d) => d !== docNo) : [...prev, docNo]));
  };

  const toggleAllInvoices = () => {
    if (selectedInvoiceDocs.length === openInvoices.length) {
      setSelectedInvoiceDocs([]);
    } else {
      setSelectedInvoiceDocs(openInvoices.map((inv) => inv.document_no));
    }
  };

  const selectedBank =
    acctType === "bank_account" && primaryTargetId
      ? props.banks.find((b) => b.code === primaryTargetId)
      : undefined;
  const fxCcy = selectedBank?.currency_code && selectedBank.currency_code !== "USD" ? selectedBank.currency_code : null;

  const selectedInvoices = useMemo(
    () => openInvoices.filter((inv) => selectedInvoiceDocs.includes(inv.document_no)),
    [openInvoices, selectedInvoiceDocs],
  );
  const selectedInvoiceTotal = useMemo(
    () => selectedInvoices.reduce((acc, inv) => acc + Math.abs(Number(inv.remaining_amount_lcy)), 0),
    [selectedInvoices],
  );

  const handleConfirm = () => {
    if (selectedIds.length === 0) return;

    if (
      (acctType === "customer" || acctType === "vendor") &&
      !multiMode &&
      selectedIds.length === 1 &&
      selectedInvoices.length > 0
    ) {
      const pid = selectedIds[0];
      const out: PickedVoucherLineSpec[] = selectedInvoices.map((inv) => {
        const rem = Math.abs(Number(inv.remaining_amount_lcy)).toFixed(2);
        return {
          accountType: acctType,
          targetId: pid,
          subDocType: acctType === "customer" ? "receipt" : "payment",
          appliesToDocNo: inv.document_no,
          sourceAmount: "",
          suggestedDebit: acctType === "vendor" ? rem : "",
          suggestedCredit: acctType === "customer" ? rem : "",
          suggestedDescription: `${acctType === "customer" ? "Customer receipt applied to" : "Vendor payment applied to"} ${inv.document_no}`,
        };
      });
      props.onApply(out);
      props.onClose();
      return;
    }

    const out: PickedVoucherLineSpec[] = selectedIds.map((id) => ({
      accountType: acctType,
      targetId: id,
      subDocType: subDocType || (acctType === "fixed_asset" ? "acquisition" : ""),
      appliesToDocNo: selectedIds.length === 1 ? manualAppliesTo.trim() : "",
      sourceAmount: selectedIds.length === 1 ? sourceAmount.trim() : "",
    }));
    props.onApply(out);
    props.onClose();
  };

  const allCandidatesChecked =
    candidateRows.length > 0 && candidateRows.every((r) => selectedIds.includes(r.id));

  return (
    <PopupTemplate
      open={props.open}
      onClose={props.onClose}
      width="lg"
      title="Select Account & Subledger"
      subtitle="Switch subledger type, search & filter, batch-select rows, or apply open invoices"
      tabs={tabs}
      activeTab={acctType}
      onTabChange={(next) => {
        const nt = next as L5AccountType;
        setAcctType(nt);
        setSelectedIds([]);
        setSelectedInvoiceDocs([]);
        setSubDocType(nt === "fixed_asset" ? "acquisition" : "");
      }}
      toolbar={
        <>
          <div style={{ display: "flex", alignItems: "center", columnGap: "10px", flexWrap: "wrap" }}>
            <SearchBox
              size="small"
              appearance="underline"
              placeholder="Search code or name…"
              value={search}
              onChange={(_, d) => setSearch(d.value)}
              style={{ width: "220px" }}
            />
            {acctType === "gl_account" && (
              <div className={s.catPills}>
                {GL_CAT_FILTERS.map((f) => (
                  <button
                    key={f.key}
                    type="button"
                    className={mergeClasses(s.catBtn, glCat === f.key && s.catBtnActive)}
                    onClick={() => setGlCat(f.key)}
                  >
                    {f.label}
                  </button>
                ))}
              </div>
            )}
          </div>
          <Checkbox
            label="Multi-select (batch insert rows)"
            checked={multiMode}
            onChange={(_, d) => {
              const on = Boolean(d.checked);
              setMultiMode(on);
              if (!on && selectedIds.length > 1) setSelectedIds([selectedIds[0]]);
              if (on) setSelectedInvoiceDocs([]);
            }}
          />
        </>
      }
      footerLeft={
        selectedInvoices.length > 0 ? (
          <span style={{ color: "#0F766E", fontWeight: 600 }}>
            {selectedInvoices.length} open invoice(s) selected · Auto-filled total {fmtMoney(selectedInvoiceTotal)} USD
          </span>
        ) : (
          <span>
            Type: <strong>{L5_TYPE_META[acctType].label}</strong>
            {selectedIds.length > 0 ? ` · ${selectedIds.length} selected` : ""}
          </span>
        )
      }
      primaryAction={{
        label:
          selectedInvoices.length > 0
            ? `Apply (${selectedInvoices.length} Invoices)`
            : selectedIds.length > 1
              ? `Insert ${selectedIds.length} Rows`
              : "Apply",
        icon: <CheckmarkRegular />,
        disabled: selectedIds.length === 0,
        onClick: handleConfirm,
      }}
    >
      {candidateRows.length === 0 ? (
        <div className={s.emptyBox}>No matching records found</div>
      ) : (
        <table className={s.table}>
          <thead>
            <tr>
              {multiMode && (
                <th className={s.thCheck}>
                  <Checkbox checked={allCandidatesChecked} onChange={toggleAllCandidates} />
                </th>
              )}
              <th className={s.th} style={{ width: "120px" }}>
                Code
              </th>
              <th className={s.th}>Name</th>
              <th className={s.th} style={{ width: "120px" }}>
                Currency / Type
              </th>
              <th className={mergeClasses(s.th, s.thRight)} style={{ width: "145px" }}>
                Balance (USD)
              </th>
            </tr>
          </thead>
          <tbody>
            {candidateRows.map((row) => {
              const checked = selectedIds.includes(row.id);
              return (
                <tr
                  key={row.id}
                  className={mergeClasses(s.tr, checked && s.trSelected)}
                  onClick={() => toggleRow(row.id)}
                  onDoubleClick={() => {
                    if (!multiMode) {
                      setSelectedIds([row.id]);
                      props.onApply([
                        {
                          accountType: acctType,
                          targetId: row.id,
                          subDocType: subDocType || (acctType === "fixed_asset" ? "acquisition" : ""),
                          appliesToDocNo: "",
                          sourceAmount: "",
                        },
                      ]);
                      props.onClose();
                    }
                  }}
                >
                  {multiMode && (
                    <td className={s.tdCheck} onClick={(e) => e.stopPropagation()}>
                      <Checkbox checked={checked} onChange={() => toggleRow(row.id)} />
                    </td>
                  )}
                  <td className={s.td} style={{ fontFamily: tokens.fontFamilyMonospace, fontWeight: 600 }}>
                    {row.code}
                  </td>
                  <td className={s.td}>{row.name}</td>
                  <td className={s.td} style={{ fontSize: "12px", color: tokens.colorNeutralForeground3 }}>
                    {row.extra}
                  </td>
                  <td className={s.tdNum}>{row.balance === "—" ? "—" : fmtMoney(row.balance)}</td>
                </tr>
              );
            })}
          </tbody>
        </table>
      )}

      {(acctType === "customer" || acctType === "vendor") && primaryTargetId && (
        <div className={s.subPanel}>
          <div className={s.subHeader}>
            <span>
              {acctType === "customer"
                ? "Open Customer Invoices (multi-select to apply)"
                : "Open Vendor Bills (multi-select to apply)"}{" "}
              · {primaryTargetId}
            </span>
            <div style={{ display: "inline-flex", alignItems: "center", columnGap: "12px", fontWeight: 400 }}>
              <span>Document Type:</span>
              <Select
                size="small"
                appearance="underline"
                value={subDocType}
                onChange={(_, d) => setSubDocType(d.value)}
              >
                <option value="">Auto (from Debit/Credit)</option>
                {acctType === "customer" ? (
                  <>
                    <option value="receipt">Receipt</option>
                    <option value="invoice">Invoice</option>
                    <option value="credit_memo">Credit Memo</option>
                  </>
                ) : (
                  <>
                    <option value="payment">Payment</option>
                    <option value="invoice">Bill / Invoice</option>
                    <option value="credit_memo">Credit Memo</option>
                  </>
                )}
              </Select>
              {openInvoices.length === 0 && (
                <Input
                  size="small"
                  appearance="underline"
                  placeholder="Applies-to Doc. No."
                  value={manualAppliesTo}
                  onChange={(_, d) => setManualAppliesTo(d.value)}
                  style={{ width: "148px", fontFamily: tokens.fontFamilyMonospace }}
                />
              )}
            </div>
          </div>

          {openInvoices.length > 0 && (
            <table className={s.table} style={{ backgroundColor: "#FFFFFF", border: "1px solid #E2E8F0" }}>
              <thead>
                <tr>
                  <th className={s.thCheck}>
                    <Checkbox
                      checked={openInvoices.length > 0 && selectedInvoiceDocs.length === openInvoices.length}
                      onChange={toggleAllInvoices}
                    />
                  </th>
                  <th className={s.th} style={{ width: "130px" }}>
                    Document No.
                  </th>
                  <th className={s.th} style={{ width: "115px" }}>
                    Posting Date
                  </th>
                  <th className={s.th}>Description</th>
                  <th className={mergeClasses(s.th, s.thRight)} style={{ width: "145px" }}>
                    Open Balance (USD)
                  </th>
                </tr>
              </thead>
              <tbody>
                {openInvoices.map((inv) => {
                  const ck = selectedInvoiceDocs.includes(inv.document_no);
                  return (
                    <tr
                      key={inv.entry_no}
                      className={mergeClasses(s.tr, ck && s.trSelected)}
                      onClick={() => toggleInvoiceDoc(inv.document_no)}
                    >
                      <td className={s.tdCheck} onClick={(e) => e.stopPropagation()}>
                        <Checkbox checked={ck} onChange={() => toggleInvoiceDoc(inv.document_no)} />
                      </td>
                      <td className={s.td} style={{ fontFamily: tokens.fontFamilyMonospace, fontWeight: 600 }}>
                        {inv.document_no}
                      </td>
                      <td className={s.td} style={{ fontFamily: tokens.fontFamilyMonospace, fontSize: "12px" }}>
                        {inv.posting_date}
                      </td>
                      <td className={s.td} style={{ color: tokens.colorNeutralForeground2 }}>
                        {inv.description || inv.document_type}
                      </td>
                      <td className={s.tdNum}>{fmtMoney(Math.abs(Number(inv.remaining_amount_lcy)))}</td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          )}
        </div>
      )}

      {acctType === "fixed_asset" && primaryTargetId && (
        <div className={s.subPanel}>
          <div style={{ display: "flex", alignItems: "center", columnGap: "12px", fontSize: "13px" }}>
            <strong>FA Posting Type:</strong>
            <Select
              size="small"
              appearance="underline"
              value={subDocType || "acquisition"}
              onChange={(_, d) => setSubDocType(d.value)}
            >
              <option value="acquisition">Acquisition Cost</option>
              <option value="depreciation">Depreciation</option>
              <option value="write_down">Write-down</option>
              <option value="disposal">Disposal</option>
            </Select>
          </div>
        </div>
      )}

      {fxCcy && (
        <div className={s.subPanel}>
          <div style={{ display: "flex", alignItems: "center", columnGap: "12px", fontSize: "13px" }}>
            <strong>Bank Foreign Amount ({fxCcy}):</strong>
            <Input
              size="small"
              appearance="underline"
              placeholder={`Amount in ${fxCcy}`}
              value={sourceAmount}
              onChange={(_, d) => setSourceAmount(d.value)}
              style={{ width: "160px", fontFamily: tokens.fontFamilyMonospace }}
            />
          </div>
        </div>
      )}
    </PopupTemplate>
  );
}
