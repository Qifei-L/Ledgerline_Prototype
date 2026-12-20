import { Caption1Strong, Spinner } from "@fluentui/react-components";
import { arApApi, type Party, type PartyKind, type PartyStatisticsResp } from "../../api/arAp";
import { FieldGrid, TextField } from "../../templates/parts/Field";
import { today } from "../../lib/period";
import { percentOf, sumDecimals } from "../../lib/decimal";
import { amount, date } from "../../lib/format";
import { isOpenAmount } from "../../lib/ledger";
import { partyBalance } from "../../lib/trade";
import { useLoad } from "../../lib/useLoad";
import { useParams } from "react-router-dom";
import { foundationApi } from "../../api/foundation";
import { CellLink, StyledText } from "../../templates/parts/Cells";
import { FactBox, FactRows, NothingToShow } from "../../templates/parts/FactBox";

export interface PartyStats {
  balance: string;
  due: string;
  payments: string;
  refunds: string;
  lastPayment: string | null;
}

const magnitude = (v: string) => v.trim().replace(/^-/, "");

export interface PartyBalance {
  balance: string;
  overdue: string;
}

export function usePartyBalance(book: string, kind: PartyKind, partyId: number | null | undefined, refresh?: unknown) {
  return useLoad(
    (): Promise<PartyBalance | null> =>
      partyId === null || partyId === undefined
        ? Promise.resolve(null)
        : arApApi.partyBalances(book, { kind, party_id: partyId, as_of: today() }).then((r) => partyBalance(r, partyId)),
    [book, kind, partyId, refresh],
  );
}

export function PartyDetailsFactBox(props: {
  kind: PartyKind;
  party: Party | null | undefined;
  balance: PartyBalance | null | undefined;
  loading?: boolean;
  onOpenParty?: () => void;
  onOpenBalance?: () => void;
}) {
  const p = props.party;
  const b = props.balance;
  const who = props.kind === "customer" ? "Customer" : "Vendor";
  const { book = "" } = useParams();
  const termsId = p?.payment_terms_id ?? null;
  const terms = useLoad(
    () => (termsId === null ? Promise.resolve([]) : foundationApi.paymentTerms(book).catch(() => [])),
    [book, termsId],
  );
  const termsCode = terms.data?.find((x) => x.system_id === termsId)?.document_no ?? "";
  const none = props.loading ? <Spinner size="extra-tiny" aria-label="Loading" /> : "—";
  return (
    <FactBox title={`${who} Details`}>
      {p ? (
        <FactRows
          rows={[
            [`${who} No.`, props.onOpenParty ? <CellLink onClick={props.onOpenParty}>{p.document_no}</CellLink> : p.document_no],
            ["Name", p.name],
            ["VAT Reg. No.", p.vat_registration_no || p.tax_id || "—"],
            ["Payment Terms Code", termsCode || "—"],
            ["Credit Limit", amount(p.credit_limit ?? "0")],
            [
              "Balance (LCY)",
              b ? props.onOpenBalance ? <CellLink onClick={props.onOpenBalance}>{amount(b.balance)}</CellLink> : amount(b.balance) : none,
            ],
            [
              "Overdue Amounts (LCY)",
              b ? <StyledText look={isOpenAmount(b.overdue) ? "unfavorable" : "standard"}>{amount(b.overdue)}</StyledText> : none,
            ],
          ]}
        />
      ) : (
        <NothingToShow />
      )}
    </FactBox>
  );
}

export function usePartyStats(book: string, kind: PartyKind, partyId: number | null | undefined, refresh?: unknown) {
  return useLoad(async (): Promise<PartyStats | null> => {
    if (partyId === null || partyId === undefined) return null;
    const [current, entries] = await Promise.all([
      arApApi.partyBalances(book, { kind, party_id: partyId, as_of: today() }).then((r) => partyBalance(r, partyId)),
      arApApi.entries(book, kind, { kind, party_id: partyId }).catch(() => []),
    ]);
    const pays = entries.filter((e) => e.doc_type === "payment" && e.reversed_by === null && e.reverses === null);
    const refunds = entries.filter((e) => e.doc_type === "refund" && e.reversed_by === null && e.reverses === null);
    const last = pays.map((e) => e.posting_date).sort().pop() ?? null;
    return {
      balance: current.balance,
      due: current.overdue,
      payments: sumDecimals(pays.map((e) => magnitude(e.original_base.amount))),
      refunds: sumDecimals(refunds.map((e) => magnitude(e.original_base.amount))),
      lastPayment: last,
    };
  }, [book, kind, partyId, refresh]);
}

export function PartyStatisticsFactBox(props: {
  kind: PartyKind;
  party: Party;
  stats: PartyStats | null;
  loading?: boolean;
  onOpenParty?: () => void;
  onOpenEntries?: () => void;
}) {
  const p = props.party;
  const st = props.stats;
  const none = props.loading ? <Spinner size="extra-tiny" aria-label="Loading" /> : "—";
  const who = props.kind === "customer" ? "Customer" : "Vendor";
  const hasLimit = (p.credit_limit ?? "0").replace(/[-0.]/g, "") !== "";
  // BACKEND-GAP(missing): Outstanding Orders (LCY), Shipped/Amt. Rcd. Not Invoiced (LCY), Outstanding Invoices (LCY), Total (LCY), Total Sales (LCY) and Balance (LCY) As Vendor/Customer (BC pages 9082/9094): ar-ap has no party statistics endpoint and orders are not built.
  return (
    <FactBox title={`${who} Statistics`}>
      <FactRows
        rows={[
          [`${who} No.`, props.onOpenParty ? <CellLink onClick={props.onOpenParty}>{p.document_no}</CellLink> : p.document_no],
          [
            "Balance (LCY)",
            st ? props.onOpenEntries ? <CellLink onClick={props.onOpenEntries}>{amount(st.balance)}</CellLink> : amount(st.balance) : none,
          ],
          ["Payments (LCY)", st ? amount(st.payments) : none],
          ["Refunds (LCY)", st ? amount(st.refunds) : none],
          [props.kind === "customer" ? "Last Payment Receipt Date" : "Last Payment Date", st?.lastPayment ? date(st.lastPayment) : ""],
          ...(props.kind === "customer"
            ? ([["Credit Limit (LCY)", hasLimit ? amount(p.credit_limit) : amount("0")]] as [string, string][])
            : []),
          [
            "Balance Due (LCY)",
            st ? <StyledText look={isOpenAmount(st.due) ? "unfavorable" : "standard"}>{amount(st.due)}</StyledText> : none,
          ],
        ]}
      />
    </FactBox>
  );
}

export function usePartyStatistics(book: string, kind: PartyKind, partyId: number | null | undefined) {
  return useLoad(
    () =>
      partyId === null || partyId === undefined
        ? Promise.resolve(null)
        : arApApi.partyStatistics(book, kind, partyId, { as_of: today() }).catch(() => null),
    [book, kind, partyId],
  );
}

const neg = (x: string | null | undefined) =>
  x === null || x === undefined ? x : /[1-9]/.test(x) ? (x.startsWith("-") ? x.slice(1) : `-${x}`) : x;

const pctText = (v: string | null | undefined) => (v === null || v === undefined ? "" : `${amount(v)} %`);

export function PartyStatisticsSection(props: {
  kind: PartyKind;
  stats: PartyStatisticsResp | null;
  creditLimit: string | null;
  onOpenEntries?: () => void;
}) {
  const st = props.stats;
  const sales = props.kind === "customer";
  const v = (x: string | null | undefined) => (st && x !== null && x !== undefined ? amount(x) : "");
  const n = (x: number | null | undefined) => (st && x !== null && x !== undefined ? String(x) : "");
  const hasLimit = (props.creditLimit ?? "0").replace(/[-0.]/g, "") !== "";
  const used =
    st && hasLimit ? percentOf(st.balance_lcy, String(props.creditLimit)) : null;
  const ty = st?.this_year;
  const ly = st?.last_year;
  return (
    <FieldGrid
      left={
        <>
          <Caption1Strong>GENERAL</Caption1Strong>
          <TextField label={sales ? "Customer Since" : "Vendor Since"} value={st?.first_entry_date ? date(st.first_entry_date) : ""} readOnly />
          <TextField label={sales ? "Days Since Last Sale" : "Days Since Last Purchase"} value={n(st?.days_since_last_invoice)} readOnly number />
          <Caption1Strong>BALANCE</Caption1Strong>
          <TextField label="Money Owed - Current" value={v(st?.balance_lcy)} readOnly number />
          <TextField label="Outstanding Invoices (LCY)" value={v(st?.outstanding_invoices_lcy)} readOnly number />
          <TextField label="Outstanding Cr. Memos (LCY)" value={v(st?.outstanding_credit_memos_lcy)} readOnly number />
          {sales && <TextField label="Credit Limit" value={hasLimit ? amount(String(props.creditLimit)) : "0.00"} readOnly number />}
          {sales && <TextField label="Usage Of Credit Limit" value={used === null ? "0 %" : `${used} %`} readOnly number />}
          <Caption1Strong>AGING</Caption1Strong>
          {st?.aging_labels.map((l, i) => (
            <TextField key={l} label={l} value={amount(st.aging_lcy[i] ?? "0")} readOnly number />
          ))}
        </>
      }
      right={
        <>
          <Caption1Strong>PAYMENTS</Caption1Strong>
          <TextField label="Balance Due" value={v(st?.balance_due_lcy)} readOnly number />
          <TextField label="Overdue Amount (LCY)" value={v(st?.overdue_lcy)} readOnly number />
          <TextField label="Overdue Payments Count" value={n(st?.overdue_invoices)} readOnly number />
          <TextField label="Average Late Payments (Days)" value={n(st?.avg_days_past_due)} readOnly number />
          <TextField label="Invoices Paid Late" value={n(st?.invoices_paid_late)} readOnly number />
          <TextField label="Invoices Paid On Time" value={n(st?.invoices_paid_on_time)} readOnly number />
          <TextField label="Percent Paid Late" value={pctText(st?.paid_late_pct)} readOnly number />
          <TextField label={sales ? "Last Payment Receipt Date" : "Last Payment Date"} value={st?.last_payment_date ? date(st.last_payment_date) : ""} readOnly />
          <TextField label="Last Payment Amount" value={v(st?.last_payment_lcy)} readOnly number />
          <Caption1Strong>{sales ? "SALES THIS YEAR" : "PURCHASES THIS YEAR"}</Caption1Strong>
          <TextField label="Posted Invoices (LCY)" value={v(ty?.invoices_lcy)} readOnly number />
          <TextField label="Posted Cr. Memos (LCY)" value={v(neg(ty?.credit_memos_lcy))} readOnly number />
          <TextField label={sales ? "Total Sales" : "Total Purchases"} value={v(ty?.total_lcy)} readOnly number strong />
          <TextField label="Invoice Discounts" value={v(ty?.invoice_discounts_lcy)} readOnly number />
          {sales && <TextField label="Costs (LCY)" value={v(ty?.costs_lcy)} readOnly number />}
          {sales && <TextField label="Profit (LCY)" value={v(ty?.profit_lcy)} readOnly number />}
          {sales && <TextField label="Profit %" value={pctText(ty?.profit_pct)} readOnly number />}
          <Caption1Strong>LAST YEAR</Caption1Strong>
          <TextField label={sales ? "Total Sales" : "Total Purchases"} value={v(ly?.total_lcy)} readOnly number />
          {sales && <TextField label="Profit (LCY)" value={v(ly?.profit_lcy)} readOnly number />}
        </>
      }
    />
  );
}
