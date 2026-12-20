import { useRef, useState } from "react";
import { useNavigate, useParams, useSearchParams } from "react-router-dom";
import { AlertRegular, CalendarClockRegular, MoneyRegular, PaymentRegular, PeopleRegular, PersonRegular } from "@fluentui/react-icons";
import { arApApi, type Party } from "../../api/arAp";
import { inventoryApi, type Item } from "../../api/inventory";
import {
  setupApi,
  type AppliesTo,
  type InvoiceDiscountTier,
  type PurchaseSetup,
  type SalesSetup,
  type TradeSide,
} from "../../api/setup";
import { amount } from "../../lib/format";
import { useLoad } from "../../lib/useLoad";
import type { ActionGroup } from "../../templates/parts/ActionBar";
import type { Column } from "../../templates/parts/DataTable";
import { SetupCard } from "./SetupCard";
import { NumberSeriesTab } from "./NumberSeriesTab";
import { SetupList, num, opt, str, type Form, type SetupField } from "./SetupList";

type Appln = { appln_customers: string; appln_vendors: string };

function useSetupWithAppln<S extends object>(load: (book: string) => Promise<S>, store: (book: string, body: S) => Promise<S>) {
  const { book = "" } = useParams();
  type Row = S & Appln;
  const loaded = useLoad(
    () =>
      Promise.all([load(book), setupApi.currencyApplication(book)]).then(
        ([t, c]): Row => ({ ...t, appln_customers: c.customers, appln_vendors: c.vendors }),
      ),
    [book],
  );
  const last = useRef<{ customers: string; vendors: string } | null>(null);
  const save = async (next: Row): Promise<Row> => {
    const { appln_customers, appln_vendors, ...rest } = next;
    const before = last.current ?? (loaded.data ? { customers: loaded.data.appln_customers, vendors: loaded.data.appln_vendors } : null);
    let c = { customers: appln_customers, vendors: appln_vendors };
    if (!before || before.customers !== appln_customers || before.vendors !== appln_vendors)
      c = await setupApi.setCurrencyApplication(book, c);
    last.current = c;
    const t = await store(book, rest as unknown as S);
    return { ...t, appln_customers: c.customers, appln_vendors: c.vendors };
  };
  return { loaded, save };
}

const appln = (key: "appln_customers" | "appln_vendors") =>
  ({ key, label: "Appln. between Currencies", choices: ["none", "all"], texts: { none: "None", all: "All" } }) as const;
const whse = {
  key: "auto_post_non_invt_via_whse",
  label: "Auto Post Non-Invt. via Whse.",
  choices: ["none", "attached_assigned", "all"],
  texts: { none: "None", attached_assigned: "Attached/Assigned", all: "All" },
} as const;
const posting = {
  key: "default_posting_date_policy",
  label: "Default Posting Date",
  choices: ["work_date", "document_date", "no_date"],
  texts: { no_date: "No Date" },
} as const;
const discountPosting = {
  key: "discount_posting",
  label: "Discount Posting",
  choices: ["none", "invoice_discounts", "line_discounts", "all_discounts"],
  texts: { none: "No Discounts" },
} as const;

function useTerms(sales: boolean): ActionGroup {
  const { book = "" } = useParams();
  const navigate = useNavigate();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  return {
    label: "Payments",
    actions: [
      { label: "Payment Terms", icon: <CalendarClockRegular />, onClick: () => navigate(`${bookPath}/settings/payment-terms`) },
      { label: "Payment Methods", icon: <PaymentRegular />, disabled: true, hint: "This page is not built yet.", onClick: () => undefined },
      ...(sales
        ? [
            { label: "Reminder Terms", icon: <AlertRegular />, disabled: true, hint: "This page is not built yet.", onClick: () => undefined },
            { label: "Finance Charge Terms", icon: <MoneyRegular />, disabled: true, hint: "This page is not built yet.", onClick: () => undefined },
          ]
        : []),
    ],
  };
}

export function TradeSetupPage(props: { side: TradeSide }) {
  return props.side === "sales" ? <SalesSetupPage /> : <PurchaseSetupPage />;
}

function SalesSetupPage() {
  const { book = "" } = useParams();
  const navigate = useNavigate();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const { loaded, save } = useSetupWithAppln<SalesSetup>(setupApi.salesSetup, setupApi.setSalesSetup);
  const terms = useTerms(true);
  return (
    <SetupCard<SalesSetup & Appln>
      caption="Sales & Receivables Setup"
      loaded={loaded}
      save={save}
      extra={<NumberSeriesTab area="sales" />}
      groups={[
        {
          label: "Customer",
          actions: [
            { label: "Customer Posting Groups", icon: <PeopleRegular />, onClick: () => navigate(`${bookPath}/settings/customer-posting-groups`) },
            { label: "Salespeople/Purchasers", icon: <PersonRegular />, onClick: () => navigate(`${bookPath}/settings/salespeople`) },
          ],
        },
        terms,
      ]}
      tabs={[
        {
          title: "General",
          left: [
            discountPosting,
            {
              key: "credit_warnings",
              label: "Credit Warnings",
              choices: ["both_warnings", "credit_limit", "overdue_balance", "no_warning"],
            },
            { key: "credit_limit_action", label: "Credit Limit Action", choices: ["warn", "block"] },
            { key: "stockout_warning", label: "Stockout Warning" },
            { key: "shipment_on_invoice", label: "Shipment on Invoice" },
            { key: "return_receipt_on_credit_memo", label: "Return Receipt on Credit Memo" },
            { key: "invoice_rounding", label: "Invoice Rounding" },
            { key: "ext_doc_no_mandatory", label: "Ext. Doc. No. Mandatory" },
          ],
          right: [
            appln("appln_customers"),
            posting,
            whse,
            { key: "allow_vat_difference", label: "Allow VAT Difference" },
            { key: "allow_invoice_disc", label: "Calc. Inv. Discount" },
            { key: "calc_inv_disc_per_vat_id", label: "Calc. Inv. Disc. per VAT ID" },
            { key: "exact_cost_reversing_mandatory", label: "Exact Cost Reversing Mandatory" },
            { key: "check_prepmt_when_posting", label: "Check Prepmt. when Posting" },
          ],
        },
      ]}
    />
  );
}

function PurchaseSetupPage() {
  const { book = "" } = useParams();
  const navigate = useNavigate();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const { loaded, save } = useSetupWithAppln<PurchaseSetup>(setupApi.purchaseSetup, setupApi.setPurchaseSetup);
  const terms = useTerms(false);
  return (
    <SetupCard<PurchaseSetup & Appln>
      caption="Purchases & Payables Setup"
      loaded={loaded}
      save={save}
      extra={<NumberSeriesTab area="purchases" />}
      groups={[
        {
          label: "Vendor",
          actions: [
            { label: "Vendor Posting Groups", icon: <PeopleRegular />, onClick: () => navigate(`${bookPath}/settings/vendor-posting-groups`) },
            { label: "Salespeople/Purchasers", icon: <PersonRegular />, onClick: () => navigate(`${bookPath}/settings/salespeople`) },
          ],
        },
        terms,
      ]}
      tabs={[
        {
          title: "General",
          left: [
            discountPosting,
            { key: "receipt_on_invoice", label: "Receipt on Invoice" },
            { key: "return_shipment_on_credit_memo", label: "Return Shipment on Credit Memo" },
            { key: "invoice_rounding", label: "Invoice Rounding" },
            { key: "ext_doc_no_mandatory", label: "Ext. Doc. No. Mandatory" },
            { key: "allow_vat_difference", label: "Allow VAT Difference" },
            { key: "allow_invoice_disc", label: "Calc. Inv. Discount" },
          ],
          right: [
            { key: "calc_inv_disc_per_vat_id", label: "Calc. Inv. Disc. per VAT ID" },
            appln("appln_vendors"),
            { key: "exact_cost_reversing_mandatory", label: "Exact Cost Reversing Mandatory" },
            { key: "check_prepmt_when_posting", label: "Check Prepmt. when Posting" },
            posting,
            whse,
          ],
        },
      ]}
    />
  );
}

const SIDE_TEXT = {
  sales: { type: "Customer", price: "Sales Prices" },
  purchase: { type: "Vendor", price: "Purchase Prices" },
};

type Indexed<T> = T & { index: number };

function usePricing(book: string, side: TradeSide, groupText?: string) {
  const [params] = useSearchParams();
  const only = params.get("party") ? Number(params.get("party")) : null;
  const loaded = useLoad(
    () => Promise.all([arApApi.parties(book, side === "sales" ? "customer" : "vendor"), inventoryApi.items(book)]),
    [book, side],
  );
  const [parties, items]: [Party[], Item[]] = loaded.data ?? [[], []];
  const partyCode = new Map(parties.map((p) => [p.system_id, p.document_no]));
  const itemCode = new Map(items.map((i) => [i.id, i.code]));
  const t = SIDE_TEXT[side];
  const group = groupText ?? "Customer Price Group";
  const typeText = (a: AppliesTo) => (a === "all" ? `All ${t.type}s` : "party" in a ? t.type : group);
  const codeText = (a: AppliesTo) => (a === "all" ? "" : "party" in a ? (partyCode.get(a.party) ?? "") : a.price_group);
  const assignFields: SetupField[] = [
    {
      key: "type",
      label: "Assign-to Type",
      kind: "choice",
      choices: [
        { value: "all", text: `All ${t.type}s` },
        { value: "party", text: t.type },
        ...(side === "sales" ? [{ value: "group", text: group }] : []),
      ],
    },
    {
      key: "party",
      label: `${t.type} No.`,
      kind: "lookup",
      required: true,
      options: parties.map((p) => ({ id: p.system_id, code: p.document_no, name: p.name })),
      when: (f) => f.type === "party",
    },
    { key: "group", label: group, required: true, when: (f) => f.type === "group" },
  ];
  const assigned = (f: Form): AppliesTo =>
    str(f, "type") === "party" && num(f, "party") !== null
      ? { party: num(f, "party") ?? 0 }
      : str(f, "type") === "group" && str(f, "group") !== ""
        ? { price_group: str(f, "group").toUpperCase() }
        : "all";
  const assignForm = (a: AppliesTo | null): Form =>
    a === null
      ? only !== null
        ? { type: "party", party: only, group: "" }
        : { type: "all", party: null, group: "" }
      : a === "all"
        ? { type: "all", party: null, group: "" }
        : "party" in a
          ? { type: "party", party: a.party, group: "" }
          : { type: "group", party: null, group: a.price_group };
  const mine = (a: AppliesTo) => only === null || (a !== "all" && "party" in a && a.party === only);
  const caption = only !== null ? `${partyCode.get(only) ?? ""}` : undefined;
  const itemOptions = items.map((i) => ({ id: i.id, code: i.code, name: i.name }));
  return { loaded, t, typeText, codeText, itemCode, assignFields, assigned, assignForm, mine, caption, itemOptions };
}

export function InvoiceDiscountsPage(props: { side: TradeSide }) {
  const { book = "" } = useParams();
  const [n, setN] = useState(0);
  const loaded = useLoad(() => setupApi.invoiceDiscounts(book, props.side), [book, props.side, n]);
  const p = usePricing(book, props.side);
  type Row = Indexed<InvoiceDiscountTier>;
  const rows: Row[] = (loaded.data ?? [])
    .map((r, index) => ({ ...r, index }))
    .filter((r) => r.side === props.side && p.mine(r.party_or_group));
  const columns: Column<Row>[] = [
    { id: "type", header: "Assign-to Type", width: 140, render: (r) => p.typeText(r.party_or_group) },
    { id: "to", header: "Code", width: 100, render: (r) => p.codeText(r.party_or_group) },
    { id: "cur", header: "Currency Code", width: 90, render: (r) => r.currency ?? "" },
    { id: "min", header: "Minimum Amount", width: 120, align: "end", render: (r) => amount(r.min_amount) },
    { id: "pct", header: "Discount %", width: 90, align: "end", render: (r) => r.discount_pct },
    { id: "sc", header: "Service Charge", width: 110, align: "end", render: (r) => amount(r.service_charge) },
  ];
  const tier = (f: Form): InvoiceDiscountTier => ({
    side: props.side,
    party_or_group: p.assigned(f),
    currency: opt(f, "cur")?.toUpperCase() ?? null,
    min_amount: str(f, "min"),
    discount_pct: str(f, "pct"),
    service_charge: str(f, "sc"),
  });
  return (
    <SetupList<Row>
      caption={p.caption}
      title={props.side === "sales" ? "Cust. Invoice Discounts" : "Vend. Invoice Discounts"}
      rows={rows}
      rowKey={(r) => r.index}
      columns={columns}
      search={(r) => p.codeText(r.party_or_group)}
      fields={[
        ...p.assignFields,
        { key: "cur", label: "Currency Code" },
        { key: "min", label: "Minimum Amount", kind: "decimal", required: true },
        { key: "pct", label: "Discount %", kind: "decimal", required: true },
        { key: "sc", label: "Service Charge", kind: "decimal", required: true },
      ]}
      toForm={(r) => ({
        ...p.assignForm(r?.party_or_group ?? null),
        cur: r?.currency ?? "",
        min: r?.min_amount ?? "0",
        pct: r?.discount_pct ?? "",
        sc: r?.service_charge ?? "0",
      })}
      onCreate={(f) => setupApi.addInvoiceDiscount(book, tier(f))}
      onUpdate={(r, f) => setupApi.updateInvoiceDiscount(book, r.index, tier(f))}
      onDelete={(r) => setupApi.deleteInvoiceDiscount(book, props.side, r.index)}
      reload={() => setN((x) => x + 1)}
      loading={(loaded.loading && !loaded.data) || (p.loaded.loading && !p.loaded.data)}
      error={loaded.error ?? p.loaded.error}
    />
  );
}
