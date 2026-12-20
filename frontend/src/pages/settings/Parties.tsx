import { useMemo, useRef, useState } from "react";
import { today } from "../../lib/period";
import { useNavigate, useParams } from "react-router-dom";
import {
  Button,
  Dialog,
  DialogActions,
  DialogBody,
  DialogContent,
  DialogSurface,
  DialogTitle,
  Link,
  MessageBar,
  MessageBarBody,
  makeStyles,
} from "@fluentui/react-components";
import {
  AddRegular,
  ArrowSwapRegular,
  DeleteRegular,
  DocumentAddRegular,
  EditRegular,
  MoneyHandRegular,
  ReceiptMoneyRegular,
  TagRegular,
  TextBulletListSquareRegular,
} from "@fluentui/react-icons";
import { glApi } from "../../api/gl";
import {
  arApApi,
  type AltPostingGroup,
  type ApplicationMethod,
  type Party,
  type PartyKind,
  type PostingGroup,
  type PostingGroupInput,
} from "../../api/arAp";
import { taxApi } from "../../api/tax";
import { ApiError } from "../../api/client";
import { setupApi } from "../../api/setup";
import { ACCT_CLASSES } from "../../lib/accountFilter";
import { isDecimal } from "../../lib/decimal";
import { amount } from "../../lib/format";
import { useBookLocalLanguage, useEntityTranslations } from "../../lib/localLanguage";
import {
  addressFieldsOf,
  addressOf,
  addressPayload,
  emptyAddress,
  findRegion,
  formatAddress,
  regionLanguage,
  useRegions,
} from "../../lib/address";
import { ADDRESS_FIELDS, type FixedAddress } from "../../api/regions";
import { addressFieldNodes, localOrder } from "../../templates/parts/AddressFields";
import { useLoad } from "../../lib/useLoad";
import { usePagedList } from "../../lib/usePagedList";
import { CardPage } from "../../templates/CardPage";
import { PartyDetailsFactBox, PartyStatisticsFactBox, PartyStatisticsSection, usePartyStatistics, usePartyStats } from "../ledgers/PartyStatistics";
import { ListPage } from "../../templates/ListPage";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FactBoxPane } from "../../templates/parts/FactBox";
import { FastTab } from "../../templates/parts/FastTab";
import {
  ChoiceField,
  FieldGrid,
  LocalLanguageSection,
  LocalTextField,
  LookupField,
  SwitchField,
  TextField,
} from "../../templates/parts/Field";
import type { FilterDef } from "../../templates/parts/FilterPane";
import type { SaveState } from "../../templates/parts/PageHeader";
import { useAccounts } from "./GlSetup";
import { SetupList, num, str, type Form } from "./SetupList";
import { ReadOnlyCheck } from "../../templates/parts/Cells";
import { foundationApi } from "../../api/foundation";

const useStyles = makeStyles({
  link: { fontWeight: "inherit" },
});

const TEXT = {
  customer: {
    list: "Customers",
    card: "Customer Card",
    group: "Customer Posting Group",
    path: "customers",
    entries: "sales/customer-entries",
    pageKey: "sales.customers",
  },
  vendor: {
    list: "Vendors",
    card: "Vendor Card",
    group: "Vendor Posting Group",
    path: "vendors",
    entries: "purchases/vendor-entries",
    pageKey: "purchases.vendors",
  },
};

function partyVatNo(p: Party): string {
  return p.vat_registration_no ?? p.tax_id ?? "";
}

export function PartiesPage(props: { kind: PartyKind }) {
  const s = useStyles();
  const t = TEXT[props.kind];
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const list = usePagedList((q) => arApApi.partiesPage(book, props.kind, { kind: props.kind, ...q }), [book, props.kind]);
  const loaded = useLoad(() => arApApi.postingGroups(book, props.kind), [book]);
  const { localLang } = useBookLocalLanguage(book);
  const [activeView, setActiveView] = useState("all");
  const [selected, setSelected] = useState<number | null>(null);
  const parties = list.rows;
  const groups = loaded.data ?? [];
  const groupCode = useMemo(() => new Map(groups.map((g) => [g.system_id, g.document_no])), [groups]);
  const ownGroups = useMemo(() => groups.filter((g) => g.kind === props.kind), [groups, props.kind]);

  const filterDefs: FilterDef[] = useMemo(() => {
    const busValues = Array.from(new Set(parties.map((p) => p.business_group).filter((x): x is string => Boolean(x))));
    const curValues = Array.from(new Set(parties.map((p) => p.default_currency).filter((x): x is string => Boolean(x))));
    return [
      {
        key: "blocked",
        label: "Status",
        kind: "choice",
        choices: [
          { value: "false", text: "Active" },
          { value: "true", text: "Blocked" },
        ],
      },
      {
        key: "posting_group_id",
        label: t.group,
        kind: "choice",
        choices: ownGroups.map((g) => ({ value: String(g.system_id), text: `${g.document_no} · ${g.description}` })),
      },
      ...(busValues.length > 0
        ? [
            {
              key: "business_group",
              label: "Gen. Bus. Posting Group",
              kind: "choice" as const,
              choices: busValues.map((v) => ({ value: v, text: v })),
            },
          ]
        : []),
      ...(curValues.length > 0
        ? [
            {
              key: "currency",
              label: "Currency Code",
              kind: "choice" as const,
              choices: curValues.map((v) => ({ value: v, text: v })),
            },
          ]
        : []),
    ];
  }, [parties, ownGroups, t.group]);

  const localNameOf = (p: Party) => (p.local_name ?? "").trim();

  const rows = parties;

  const current = rows.find((p) => p.system_id === selected) ?? rows[0] ?? null;
  const listStats = usePartyStats(book, props.kind, current?.system_id);
  const open = (p: Party) => navigate(`${bookPath}/${t.path}/${p.system_id}`);
  const entriesOf = (p: Party) => navigate(`${bookPath}/${t.entries}?party=${p.system_id}`);

  const balances = useLoad(
    () =>
      arApApi.partyBalances(book, { kind: props.kind, as_of: today() }).then(
        (rows) =>
          new Map(
            rows.map((row) => [
              row.party_id,
              { balance: row.balance_lcy, due: row.balance_due_lcy, overdue: row.overdue_lcy },
            ]),
          ),
      ),
    [book, props.kind],
  );
  const balanceOf = (p: Party) =>
    balances.data?.get(p.system_id) ?? (balances.data ? { balance: "0", due: "0", overdue: "0" } : null);
  const balanceLink = (p: Party, value: string | undefined) =>
    value === undefined ? (
      ""
    ) : (
      <Link className={s.link} onClick={() => entriesOf(p)}>
        {amount(value)}
      </Link>
    );

  const columns: Column<Party>[] = [
    {
      id: "no",
      header: "No.",
      width: 110,
      sortValue: (p) => p.document_no,
      render: (p) => (
        <Link className={s.link} onClick={() => open(p)}>
          {p.document_no}
        </Link>
      ),
    },
    { id: "name", header: "Name", width: 220, sortValue: (p) => p.name, render: (p) => p.name },
    ...(localLang
      ? [
          {
            id: "local_name",
            header: `Name (${localLang.shortCode})`,
            width: 170,
            sortValue: (p: Party) => localNameOf(p),
            render: (p: Party) => localNameOf(p),
          },
        ]
      : []),
    {
      id: "vat",
      header: "VAT Registration No.",
      width: 140,
      sortValue: (p) => partyVatNo(p),
      render: (p) => partyVatNo(p),
    },
    {
      id: "phone",
      header: "Phone No.",
      width: 120,
      sortValue: (p) => p.phone_no ?? "",
      render: (p) => p.phone_no ?? "",
    },
    {
      id: "group",
      header: t.group,
      width: 130,
      defaultHidden: true,
      sortValue: (p) => groupCode.get(p.posting_group_id) ?? "",
      render: (p) => groupCode.get(p.posting_group_id) ?? "",
    },
    {
      id: "bus",
      header: "Gen. Bus. Posting Group",
      width: 120,
      defaultHidden: true,
      sortValue: (p) => p.business_group ?? "",
      render: (p) => p.business_group ?? "",
    },
    {
      id: "cur",
      header: "Currency Code",
      width: 90,
      sortValue: (p) => p.default_currency ?? "",
      render: (p) => p.default_currency ?? "",
    },
    {
      id: "terms",
      header: "Payment Terms (Days)",
      width: 110,
      align: "end",
      defaultHidden: true,
      sortValue: (p) => p.payment_terms_days,
      render: (p) => String(p.payment_terms_days),
    },
    ...(props.kind === "customer"
      ? [
          {
            id: "limit",
            header: "Credit Limit (LCY)",
            width: 120,
            align: "end" as const,
            sortValue: (p: Party) => Number(p.credit_limit ?? 0),
            render: (p: Party) => amount(p.credit_limit),
          },
        ]
      : []),
    {
      id: "balance",
      header: "Balance (LCY)",
      width: 110,
      align: "end",
      sortValue: (p) => Number(balanceOf(p)?.balance ?? 0),
      render: (p) => balanceLink(p, balanceOf(p)?.balance),
    },
    {
      id: "due",
      header: "Balance Due (LCY)",
      width: 110,
      align: "end",
      sortValue: (p) => Number(balanceOf(p)?.due ?? 0),
      render: (p) => balanceLink(p, balanceOf(p)?.due),
    },
    {
      id: "blocked",
      header: "Blocked",
      width: 70,
      sortValue: (p) => (p.blocked ? 1 : 0),
      render: (p) => <ReadOnlyCheck checked={p.blocked} label="Blocked" />,
    },
  ];

  const currentBalance = current ? balanceOf(current) : null;
  const factbox = current ? (
    <FactBoxPane book={book} recordKey={{ ar_ap: { party: current.system_id } }}>
      <PartyDetailsFactBox
        kind={props.kind}
        party={current}
        balance={currentBalance ? { balance: currentBalance.balance, overdue: currentBalance.overdue } : null}
        onOpenParty={() => open(current)}
        onOpenBalance={() => entriesOf(current)}
      />
      <PartyStatisticsFactBox kind={props.kind} party={current} stats={listStats.data} onOpenEntries={() => entriesOf(current)} />
    </FactBoxPane>
  ) : undefined;

  return (
    <ListPage
      caption={t.list}
      title={t.list}
      pageKey={t.pageKey}
      views={[
        { id: "all", label: "All" },
        { id: "active", label: "Active" },
        { id: "blocked", label: "Blocked" },
      ]}
      activeView={activeView}
      onSelectView={(id) => {
        setActiveView(id);
        list.setFilters({ ...list.filters, blocked: id === "active" ? "false" : id === "blocked" ? "true" : "" });
      }}
      filterDefs={filterDefs}
      list={list}
      quick={[
        { label: "New", icon: <AddRegular />, onClick: () => navigate(`${bookPath}/${t.path}/new`) },
        { label: "Edit", icon: <EditRegular />, disabled: !current, onClick: () => current && open(current) },
      ]}
      groups={[
        {
          label: "New Document",
          actions: [
            {
              label: props.kind === "customer" ? "Sales Invoice" : "Purchase Invoice",
              icon: <DocumentAddRegular />,
              disabled: !current,
              onClick: () =>
                current &&
                navigate(
                  `${bookPath}/${props.kind === "customer" ? "sales/invoices/new" : "purchases/invoices/new"}?party=${current.system_id}`,
                ),
            },
            {
              label: props.kind === "customer" ? "Sales Credit Memo" : "Purchase Credit Memo",
              icon: <DocumentAddRegular />,
              disabled: !current,
              onClick: () =>
                current &&
                navigate(
                  `${bookPath}/${props.kind === "customer" ? "sales/credit-memos/new" : "purchases/credit-memos/new"}?party=${current.system_id}`,
                ),
            },
          ],
        },
        {
          label: "Process",
          actions: [
            {
              label: props.kind === "customer" ? "Customer Receipt" : "Vendor Payment",
              icon: props.kind === "customer" ? <ReceiptMoneyRegular /> : <MoneyHandRegular />,
              disabled: !current,
              onClick: () =>
                current &&
                navigate(
                  `${bookPath}/${props.kind === "customer" ? "sales/receipts/new" : "purchases/payments/new"}?party=${current.system_id}`,
                ),
            },
          ],
        },
        {
          label: props.kind === "customer" ? "Customer" : "Vendor",
          actions: [
            {
              label: "Ledger Entries",
              icon: <TextBulletListSquareRegular />,
              disabled: !current,
              onClick: () => current && navigate(`${bookPath}/${t.entries}?party=${current.system_id}`),
            },
            {
              label: "Posted Invoices",
              icon: <TextBulletListSquareRegular />,
              disabled: !current,
              onClick: () =>
                current &&
                navigate(`${bookPath}/${props.kind === "customer" ? "sales/posted-invoices" : "purchases/posted-invoices"}`),
            },
            {
              label: "Prices",
              icon: <TagRegular />,
              disabled: !current,
              onClick: () =>
                current &&
                navigate(
                  `${bookPath}/${props.kind === "customer" ? "settings/sales-prices" : "settings/purchases-prices"}?party=${current.system_id}`,
                ),
            },
            {
              label: "Line Discounts",
              icon: <TagRegular />,
              disabled: !current,
              onClick: () =>
                current &&
                navigate(
                  `${bookPath}/${props.kind === "customer" ? "settings/sales-line-discounts" : "settings/purchases-line-discounts"}?party=${current.system_id}`,
                ),
            },
            {
              label: "Invoice Discounts",
              icon: <TagRegular />,
              disabled: !current,
              onClick: () =>
                current &&
                navigate(
                  `${bookPath}/${props.kind === "customer" ? "settings/sales-invoice-discounts" : "settings/purchases-invoice-discounts"}?party=${current.system_id}`,
                ),
            },
          ],
        },
      ]}
      factbox={factbox}
      error={list.error ?? loaded.error}
    >
      <DataTable
        label={t.list}
        layoutKey={t.pageKey}
        rows={rows}
        columns={columns}
        rowKey={(p) => p.system_id}
        selectedKey={current?.system_id ?? null}
        onSelect={(p) => setSelected(p.system_id)}
        onOpen={open}
        paging={list}
        rowMuted={(p) => p.blocked}
        rowActions={(p) => [
          { label: "Edit", icon: <EditRegular />, onClick: () => open(p) },
          {
            label: "Ledger Entries",
            icon: <TextBulletListSquareRegular />,
            onClick: () => navigate(`${bookPath}/${t.entries}?party=${p.system_id}`),
          },
        ]}
      />
    </ListPage>
  );
}

interface PartyForm {
  no: string;
  name: string;
  vat: string;
  taxBranch: string;
  addr: FixedAddress;
  country: string;
  phone: string;
  email: string;
  group: number | null;
  bus: string;
  cur: string;
  terms: string;
  limit: string;
  overReceipt: string;
  blocked: boolean;
  name2: string;
  contact: string;
  mobile: string;
  homePage: string;
  lang: string;
  salesperson: string;
  vatBus: string;
  pricesIncl: boolean;
  appMethod: ApplicationMethod;
  termsId: number | null;
  methodId: number | null;
  reminderId: number | null;
  finChargeId: number | null;
}

const toForm = (p: Party): PartyForm => ({
  no: p.document_no,
  name: p.name,
  vat: partyVatNo(p),
  taxBranch: p.tax_branch_code ?? "",
  addr: addressOf(p),
  country: p.country ?? "",
  phone: p.phone_no ?? "",
  email: p.email ?? "",
  group: p.posting_group_id,
  bus: p.business_group ?? "",
  cur: p.default_currency ?? "",
  terms: String(p.payment_terms_days),
  limit: p.credit_limit ?? "",
  overReceipt: p.over_receipt_code ?? "",
  blocked: p.blocked,
  name2: p.name_2 ?? "",
  contact: p.contact ?? "",
  mobile: p.mobile_phone_no ?? "",
  homePage: p.home_page ?? "",
  lang: p.language_code ?? "",
  salesperson: p.salesperson_code ?? "",
  vatBus: p.vat_bus_posting_group ?? "",
  pricesIncl: p.prices_including_vat ?? false,
  appMethod: p.application_method ?? "manual",
  termsId: p.payment_terms_id ?? null,
  methodId: p.default_payment_method ?? null,
  reminderId: p.reminder_terms_id ?? null,
  finChargeId: p.fin_charge_terms_id ?? null,
});

export function PartyCardPage(props: { kind: PartyKind }) {
  const t = TEXT[props.kind];
  const navigate = useNavigate();
  const { book = "", id = "new" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const isNew = id === "new";
  const loaded = useLoad(
    () =>
      Promise.all([
        isNew ? Promise.resolve(null) : arApApi.party(book, props.kind, Number(id)),
        arApApi.postingGroups(book, props.kind),
        setupApi.postingSetup(book),
        setupApi.currencies(book),
        glApi.accounts(book).catch(() => []),
      ]),
    [book, id],
  );
  const masters = useLoad(
    () =>
      Promise.all([
        arApApi.salespeople(book).catch(() => []),
        foundationApi.paymentTerms(book).catch(() => []),
        arApApi.paymentMethods(book).catch(() => []),
        arApApi.reminderTerms(book).catch(() => []),
        arApApi.finChargeTerms(book).catch(() => []),
        taxApi.vatGroups(book, "bus").catch(() => []),
      ]),
    [book],
  );
  const [salespeople, termsList, methodList, reminderList, finChargeList, vatSetups] = masters.data ?? [[], [], [], [], [], []];
  const vatBusChoices = [
    { value: "", text: "" },
    ...vatSetups.filter((g) => !g.blocked).map((g) => ({ value: g.code, text: g.description ? `${g.code} · ${g.description}` : g.code })),
  ];
  const { localLang } = useBookLocalLanguage(book);
  const [party, groups, setup, currencies, glAccounts] = loaded.data ?? [null, [], null, null, []];
  const accountText = (accId: number | null | undefined) => {
    const a = glAccounts.find((x) => x.id === accId);
    return a ? `${a.code} · ${a.name}` : "";
  };
  const controlHeader = props.kind === "customer" ? "Receivables Account" : "Payables Account";
  const wrongKind = party !== null && party.kind !== props.kind ? `${party.document_no} is not a ${props.kind}.` : null;
  const [rec, setRec] = useState<Party | null>(null);
  const [form, setForm] = useState<PartyForm | null>(null);
  const [save, setSave] = useState<SaveState>("saved");
  const [error, setError] = useState<string | null>(null);
  const [confirmDelete, setConfirmDelete] = useState(false);
  const [inUseDialog, setInUseDialog] = useState<string | null>(null);
  const latest = useRef<{ form: PartyForm; rec: Party | null } | null>(null);
  const queue = useRef<Promise<void>>(Promise.resolve());
  const timer = useRef<number | undefined>(undefined);
  const created = useRef(false);

  const current = rec ?? party;
  const stats = usePartyStats(book, props.kind, current?.system_id);
  const fullStats = usePartyStatistics(book, props.kind, current?.system_id);

  const shown: PartyForm =
    form ??
    (current
      ? toForm(current)
      : {
          no: "",
          name: "",
          vat: "",
          taxBranch: "",
          addr: emptyAddress(),
          country: "",
          phone: "",
          email: "",
          group: null,
          bus: "",
          cur: "",
          terms: "0",
          limit: "",
          overReceipt: "",
          blocked: false,
          name2: "",
          contact: "",
          mobile: "",
          homePage: "",
          lang: "",
          salesperson: "",
          vatBus: "",
          pricesIncl: false,
          appMethod: "manual",
          termsId: null,
          methodId: null,
          reminderId: null,
          finChargeId: null,
        });
  const ownGroups = groups.filter((g) => g.kind === props.kind);
  const limitOk = shown.limit.trim() === "" || isDecimal(shown.limit);
  const regions = useRegions(book);
  const region = findRegion(regions, shown.country);
  const addrSpecs = addressFieldsOf(region);
  const partyLang = regionLanguage(region) ?? localLang;
  const tr = useEntityTranslations(book, "party", current ? String(current.system_id) : "new");
  const localName = current && partyLang ? tr.get(current.system_id, "name", partyLang.tag) : "";
  const localAddr = emptyAddress();
  if (current && partyLang) for (const f of ADDRESS_FIELDS) localAddr[f] = tr.get(current.system_id, f, partyLang.tag);
  const setLocal = (field: string, v: string) => {
    if (current && partyLang) tr.set(current.system_id, field, partyLang.tag, v);
  };
  const addrNodes = addressFieldNodes({
    specs: addrSpecs,
    value: shown.addr,
    onChange: (field, v) => change({ addr: { ...shown.addr, [field]: v } }),
  });
  const localNodes = partyLang
    ? addressFieldNodes({
        specs: localOrder(addrSpecs, region?.address_local_format),
        value: localAddr,
        onChange: setLocal,
        local: partyLang,
      })
    : [];
  const localSplit = Math.ceil((localNodes.length + 1) / 2) - 1;

  const persist = async () => {
    const l = latest.current;
    if (!l) return;
    const f = l.form;
    if (!/^\d+$/.test(f.terms.trim()) || (f.limit.trim() !== "" && !isDecimal(f.limit))) return;
    if (f.no.trim() === "" || f.name.trim() === "" || f.group === null) return;
    const base = {
      name: f.name.trim(),
      business_group: f.bus || null,
      default_currency: f.cur || null,
      payment_terms_days: Number(f.terms.trim()),
      credit_limit: f.limit.trim() || null,
      tax_id: f.vat.trim() || null,
      vat_registration_no: f.vat.trim() || null,
      tax_branch_code: f.taxBranch.trim() || null,
      ...addressPayload(f.addr),
      country: f.country.trim() || null,
      phone_no: f.phone.trim() || null,
      email: f.email.trim() || null,
      over_receipt_code: f.overReceipt.trim() || null,
      blocked: f.blocked,
      name_2: f.name2.trim() || null,
      contact: f.contact.trim() || null,
      mobile_phone_no: f.mobile.trim() || null,
      home_page: f.homePage.trim() || null,
      language_code: f.lang.trim() || null,
      salesperson_code: f.salesperson || null,
      vat_bus_posting_group: f.vatBus || null,
      prices_including_vat: f.pricesIncl,
      application_method: f.appMethod,
      payment_terms_id: f.termsId,
      default_payment_method: f.methodId,
      reminder_terms_id: props.kind === "customer" ? f.reminderId : null,
      fin_charge_terms_id: props.kind === "customer" ? f.finChargeId : null,
    };
    try {
      let saved: Party;
      const known = latest.current?.rec ?? null;
      if (!known) {
        if (created.current) return;
        created.current = true;
        const code = groups.find((g) => g.system_id === f.group)?.document_no ?? "";
        saved = await arApApi.createParty(book, props.kind, { ...base, code: f.no.trim(), kind: props.kind, posting_group: code });
        navigate(`${bookPath}/${t.path}/${saved.system_id}`, { replace: true });
      } else {
        saved = await arApApi.updateParty(book, props.kind, known.system_id, {
          ...base,
          document_no: f.no.trim() === known.document_no ? null : f.no.trim(),
          posting_group_id: f.group,
          expected_version: known.version,
        });
      }
      if (latest.current) latest.current.rec = saved;
      setRec(saved);
      if (latest.current?.form === f) setSave("saved");
      setError(null);
    } catch (e) {
      if (!latest.current?.rec) created.current = false;
      setSave("error");
      setError(e instanceof Error ? e.message : String(e));
    }
  };

  const change = (patch: Partial<PartyForm>, immediate = false) => {
    const next = { ...shown, ...patch };
    setForm(next);
    latest.current = { form: next, rec: latest.current?.rec ?? current };
    setSave("saving");
    window.clearTimeout(timer.current);
    timer.current = window.setTimeout(
      () => {
        queue.current = queue.current.then(persist);
      },
      immediate ? 0 : 600,
    );
  };

  const handleDelete = async () => {
    if (!current) return;
    setConfirmDelete(false);
    try {
      await arApApi.deleteParty(book, props.kind, current.system_id);
      navigate(`${bookPath}/${t.path}`, { replace: true });
    } catch (e) {
      if (e instanceof ApiError && (e.code === "Book.RecordInUse" || e.status === 409)) {
        setInUseDialog(e.message);
      } else {
        setError(e instanceof Error ? e.message : String(e));
      }
    }
  };

  const busGroups = [
    { value: "", text: "" },
    ...(setup?.business_groups ?? []).map((g) => ({ value: g.code, text: g.code })),
  ];
  const curChoices = [
    { value: "", text: "" },
    ...(currencies?.currencies ?? []).map((c) => ({ value: c.code, text: c.code })),
  ];


  const factbox = current ? (
    <FactBoxPane book={book} recordKey={{ ar_ap: { party: current.system_id } }}>
      <PartyDetailsFactBox
        kind={props.kind}
        party={current}
        balance={stats.data ? { balance: stats.data.balance, overdue: stats.data.due } : null}
        onOpenBalance={() => navigate(`${bookPath}/${t.entries}?party=${current.system_id}`)}
      />
      <PartyStatisticsFactBox
        kind={props.kind}
        party={current}
        stats={stats.data}
        onOpenEntries={() => navigate(`${bookPath}/${t.entries}?party=${current.system_id}`)}
      />
    </FactBoxPane>
  ) : undefined;

  return (
    <CardPage
      caption={t.card}
      title={wrongKind ? t.card : current ? `${current.document_no} · ${current.name}` : `${t.card} (new)`}
      save={save}
      icons={[
        {
          label: "Delete",
          icon: <DeleteRegular />,
          disabled: !current,
          onClick: () => setConfirmDelete(true),
        },
      ]}
      groups={[
        {
          label: "New Document",
          actions: [
            {
              label: props.kind === "customer" ? "Sales Invoice" : "Purchase Invoice",
              icon: <DocumentAddRegular />,
              disabled: !current,
              onClick: () =>
                current &&
                navigate(
                  `${bookPath}/${props.kind === "customer" ? "sales/invoices/new" : "purchases/invoices/new"}?party=${current.system_id}`,
                ),
            },
            {
              label: props.kind === "customer" ? "Sales Credit Memo" : "Purchase Credit Memo",
              icon: <DocumentAddRegular />,
              disabled: !current,
              onClick: () =>
                current &&
                navigate(
                  `${bookPath}/${props.kind === "customer" ? "sales/credit-memos/new" : "purchases/credit-memos/new"}?party=${current.system_id}`,
                ),
            },
          ],
        },
        {
          label: "Process",
          actions: [
            {
              label: props.kind === "customer" ? "Customer Receipt" : "Vendor Payment",
              icon: props.kind === "customer" ? <ReceiptMoneyRegular /> : <MoneyHandRegular />,
              disabled: !current,
              onClick: () =>
                current &&
                navigate(
                  `${bookPath}/${props.kind === "customer" ? "sales/receipts/new" : "purchases/payments/new"}?party=${current.system_id}`,
                ),
            },
          ],
        },
        {
          label: props.kind === "customer" ? "Customer" : "Vendor",
          actions: [
            {
              label: "Ledger Entries",
              icon: <TextBulletListSquareRegular />,
              disabled: !current,
              onClick: () => current && navigate(`${bookPath}/${t.entries}?party=${current.system_id}`),
            },
            {
              label: "Posted Invoices",
              icon: <TextBulletListSquareRegular />,
              disabled: !current,
              onClick: () =>
                current &&
                navigate(`${bookPath}/${props.kind === "customer" ? "sales/posted-invoices" : "purchases/posted-invoices"}`),
            },
            {
              label: "Prices",
              icon: <TagRegular />,
              disabled: !current,
              onClick: () =>
                current &&
                navigate(
                  `${bookPath}/${props.kind === "customer" ? "settings/sales-prices" : "settings/purchases-prices"}?party=${current.system_id}`,
                ),
            },
            {
              label: "Line Discounts",
              icon: <TagRegular />,
              disabled: !current,
              onClick: () =>
                current &&
                navigate(
                  `${bookPath}/${props.kind === "customer" ? "settings/sales-line-discounts" : "settings/purchases-line-discounts"}?party=${current.system_id}`,
                ),
            },
            {
              label: "Invoice Discounts",
              icon: <TagRegular />,
              disabled: !current,
              onClick: () =>
                current &&
                navigate(
                  `${bookPath}/${props.kind === "customer" ? "settings/sales-invoice-discounts" : "settings/purchases-invoice-discounts"}?party=${current.system_id}`,
                ),
            },
          ],
        },
      ]}
      factbox={factbox}
      loading={loaded.loading && !loaded.data}
      error={loaded.error ?? wrongKind}
    >
      {(error ?? tr.error) && (
        <MessageBar intent="error">
          <MessageBarBody>{error ?? tr.error}</MessageBarBody>
        </MessageBar>
      )}
      <FastTab
        title="General"
        summary={[shown.no, shown.name]}
        additional={
          <FieldGrid
            left={<TextField label="Name 2" value={shown.name2} onChange={(v) => change({ name2: v })} />}
            right={null}
          />
        }
      >
        <FieldGrid
          left={
            <>
              <TextField
                label="No."
                required
                value={shown.no}
                invalid={shown.no.trim() === ""}
                onChange={(v) => change({ no: v })}
              />
              <TextField
                label="Name"
                required
                value={shown.name}
                invalid={shown.name.trim() === ""}
                onChange={(v) => change({ name: v })}
              />
              <LookupField
                label={props.kind === "customer" ? "Salesperson Code" : "Purchaser Code"}
                listTitle="Salespeople/Purchasers"
                headers={["Code", "Name"]}
                display="code"
                options={salespeople
                  .filter((sp) => !sp.blocked || sp.code === shown.salesperson)
                  .map((sp) => ({ id: sp.code, code: sp.code, name: sp.name }))}
                value={shown.salesperson || null}
                onPick={(v) => change({ salesperson: String(v) }, true)}
                onClear={() => change({ salesperson: "" }, true)}
                onNew={() => navigate(`${bookPath}/settings/salespeople`)}
              />
              {current && (
                <TextField
                  label="Balance (LCY)"
                  value={stats.data ? amount(stats.data.balance) : ""}
                  readOnly
                  number
                />
              )}
            </>
          }
          right={
            <>
              {current && (
                <TextField
                  label="Balance Due (LCY)"
                  value={stats.data ? amount(stats.data.due) : ""}
                  readOnly
                  number
                />
              )}
              {props.kind === "customer" && (
                <TextField
                  label="Credit Limit (LCY)"
                  number
                  value={shown.limit}
                  invalid={!limitOk}
                  onChange={(v) => change({ limit: v })}
                />
              )}
              <SwitchField label="Blocked" checked={shown.blocked} onChange={(v) => change({ blocked: v }, true)} />
            </>
          }
        />
      </FastTab>
      {partyLang && current && (
        <LocalLanguageSection
          lang={partyLang}
          summary={[localName, formatAddress(localAddr, region?.address_local_format ?? region?.address_format)]}
        >
          <FieldGrid
            left={
              <>
                <LocalTextField label="Name" lang={partyLang} value={localName} onChange={(v) => setLocal("name", v)} />
                {localNodes.slice(0, localSplit)}
              </>
            }
            right={<>{localNodes.slice(localSplit)}</>}
          />
        </LocalLanguageSection>
      )}
      <FastTab
        title="Address & Contact"
        summary={[formatAddress(shown.addr, region?.address_format), shown.phone, shown.email]}
      >
        <FieldGrid
          left={
            <>
              <LookupField
                label="Country/Region Code"
                listTitle="Countries/Regions"
                headers={["Code", "Name"]}
                display="code"
                options={regions.map((r) => ({ id: r.code, code: r.code, name: r.name, localName: r.native_name }))}
                value={shown.country.trim().toUpperCase() || null}
                onPick={(v) => change({ country: String(v) }, true)}
                onClear={() => change({ country: "" }, true)}
              />
              {addrNodes}
              <TextField label="Language Code" value={shown.lang} onChange={(v) => change({ lang: v.toUpperCase() })} />
            </>
          }
          right={
            <>
              <TextField label="Contact" value={shown.contact} onChange={(v) => change({ contact: v })} />
              <TextField label="Phone No." value={shown.phone} onChange={(v) => change({ phone: v })} />
              <TextField label="Mobile Phone No." value={shown.mobile} onChange={(v) => change({ mobile: v })} />
              <TextField label="Email" value={shown.email} onChange={(v) => change({ email: v })} />
              <TextField label="Home Page" value={shown.homePage} onChange={(v) => change({ homePage: v })} />
            </>
          }
        />
      </FastTab>
      <FastTab title="Invoicing" summary={[shown.vat, shown.bus, shown.cur]}>
        <FieldGrid
          left={
            <>
              <TextField label="VAT Registration No." value={shown.vat} onChange={(v) => change({ vat: v })} />
              <TextField label="Tax Branch Code" value={shown.taxBranch} onChange={(v) => change({ taxBranch: v })} />
              <ChoiceField
                label="Gen. Bus. Posting Group"
                value={shown.bus}
                choices={busGroups}
                onChange={(v) => change({ bus: v })}
              />
              <LookupField
                label={t.group}
                required
                headers={["Code", "Description", controlHeader]}
                options={ownGroups.map((g) => ({
                  id: g.system_id,
                  code: g.document_no,
                  name: g.description,
                  extra: [accountText(g.control_account)],
                }))}
                value={shown.group}
                onPick={(v) => change({ group: Number(v) })}
              />
              <TextField
                label={controlHeader}
                value={accountText(ownGroups.find((g) => g.system_id === shown.group)?.control_account)}
                readOnly
              />
            </>
          }
          right={
            <>
              <ChoiceField
                label="VAT Bus. Posting Group"
                value={shown.vatBus}
                choices={vatBusChoices}
                onChange={(v) => change({ vatBus: v }, true)}
              />
              <ChoiceField
                label="Currency Code"
                value={shown.cur}
                choices={curChoices}
                onChange={(v) => change({ cur: v })}
              />
              <SwitchField
                label="Prices Including VAT"
                checked={shown.pricesIncl}
                onChange={(v) => change({ pricesIncl: v }, true)}
              />
              {props.kind === "vendor" && (
                <TextField label="Over-Receipt Code" value={shown.overReceipt} onChange={(v) => change({ overReceipt: v })} />
              )}
            </>
          }
        />
      </FastTab>
      <FastTab title="Payments" summary={[termsList.find((x) => x.system_id === shown.termsId)?.document_no ?? ""]}>
        <FieldGrid
          left={
            <>
              <ChoiceField
                label="Application Method"
                value={shown.appMethod}
                choices={[
                  { value: "manual", text: "Manual" },
                  { value: "apply_to_oldest", text: "Apply to Oldest" },
                ]}
                onChange={(v) => change({ appMethod: v as ApplicationMethod }, true)}
              />
              <LookupField
                label="Payment Terms Code"
                listTitle="Payment Terms"
                headers={["Code", "Description", "Due Date Calculation"]}
                display="code"
                options={termsList.map((x) => ({
                  id: x.system_id,
                  code: x.document_no,
                  name: x.description,
                  extra: [x.due_date_formula ?? `${x.due_days}D`],
                }))}
                value={shown.termsId}
                onPick={(v) => {
                  const picked = termsList.find((x) => x.system_id === Number(v));
                  change({ termsId: Number(v), terms: picked ? String(picked.due_days) : shown.terms }, true);
                }}
                onClear={() => change({ termsId: null }, true)}
              />
              <LookupField
                label="Payment Method Code"
                listTitle="Payment Methods"
                display="code"
                options={methodList.map((x) => ({ id: x.system_id, code: x.document_no, name: x.description }))}
                value={shown.methodId}
                onPick={(v) => change({ methodId: Number(v) }, true)}
                onClear={() => change({ methodId: null }, true)}
              />
            </>
          }
          right={
            props.kind === "customer" ? (
              <>
                <LookupField
                  label="Reminder Terms Code"
                  listTitle="Reminder Terms"
                  display="code"
                  options={reminderList.map((x) => ({ id: x.system_id, code: x.document_no, name: x.description }))}
                  value={shown.reminderId}
                  onPick={(v) => change({ reminderId: Number(v) }, true)}
                  onClear={() => change({ reminderId: null }, true)}
                />
                <LookupField
                  label="Fin. Charge Terms Code"
                  listTitle="Finance Charge Terms"
                  display="code"
                  options={finChargeList.map((x) => ({ id: x.system_id, code: x.document_no, name: x.description }))}
                  value={shown.finChargeId}
                  onPick={(v) => change({ finChargeId: Number(v) }, true)}
                  onClear={() => change({ finChargeId: null }, true)}
                />
              </>
            ) : null
          }
        />
      </FastTab>

      {current && (
        <FastTab
          title="Statistics"
          summary={fullStats.data ? [amount(fullStats.data.balance_lcy), amount(fullStats.data.this_year.total_lcy)] : []}
        >
          <PartyStatisticsSection kind={props.kind} stats={fullStats.data} creditLimit={shown.limit || null} />
        </FastTab>
      )}

      <ConfirmDialog
        open={confirmDelete}
        title={`Delete ${props.kind}`}
        onYes={() => void handleDelete()}
        onNo={() => setConfirmDelete(false)}
      >
        Delete {current?.document_no} · {current?.name}?
      </ConfirmDialog>

      <Dialog open={inUseDialog !== null} onOpenChange={(_, d) => !d.open && setInUseDialog(null)}>
        <DialogSurface>
          <DialogBody>
            <DialogTitle>{`Cannot Delete ${props.kind === "customer" ? "Customer" : "Vendor"} — Block Instead?`}</DialogTitle>
            <DialogContent>{inUseDialog}</DialogContent>
            <DialogActions>
              <Button
                appearance="primary"
                onClick={() => {
                  setInUseDialog(null);
                  change({ blocked: true }, true);
                }}
              >
                Block
              </Button>
              <Button appearance="secondary" onClick={() => setInUseDialog(null)}>
                Cancel
              </Button>
            </DialogActions>
          </DialogBody>
        </DialogSurface>
      </Dialog>
    </CardPage>
  );
}

const GROUP_ACCOUNTS = (kind: PartyKind): { key: keyof PostingGroup & string; text: string; hidden?: boolean }[] => [
  { key: "control_account", text: kind === "customer" ? "Receivables Account" : "Payables Account" },
  { key: "service_charge_account", text: "Service Charge Acc." },
  { key: "payment_disc_debit_account", text: "Payment Disc. Debit Acc." },
  { key: "payment_disc_credit_account", text: "Payment Disc. Credit Acc." },
  ...(kind === "customer"
    ? [
        { key: "interest_account" as const, text: "Interest Account" },
        { key: "additional_fee_account" as const, text: "Additional Fee Account" },
      ]
    : []),
  { key: "rounding_account", text: "Invoice Rounding Account" },
  { key: "curr_appln_rounding_debit_account", text: "Debit Curr. Appln. Rndg. Acc.", hidden: true },
  { key: "curr_appln_rounding_credit_account", text: "Credit Curr. Appln. Rndg. Acc.", hidden: true },
  { key: "payment_disc_tolerance_debit_account", text: "Pmt. Disc. Tolerance Debit Acc.", hidden: true },
  { key: "payment_disc_tolerance_credit_account", text: "Pmt. Disc. Tolerance Credit Acc.", hidden: true },
  { key: "payment_tolerance_debit_account", text: "Payment Tolerance Debit Acc." },
  { key: "payment_tolerance_credit_account", text: "Payment Tolerance Credit Acc." },
];

export function PartyPostingGroupsPage(props: { kind: PartyKind }) {
  const { book = "" } = useParams();
  const [n, setN] = useState(0);
  const loaded = useLoad(() => arApApi.postingGroups(book, props.kind), [book, n]);
  const accounts = useAccounts(book);
  const rows = (loaded.data ?? []).filter((g) => g.kind === props.kind);
  const accs = GROUP_ACCOUNTS(props.kind);
  const navigate = useNavigate();
  const input = (f: Form): PostingGroupInput => ({
    document_no: str(f, "code").toUpperCase(),
    kind: props.kind,
    description: str(f, "description"),
    control_account: num(f, "control_account") ?? 0,
    payment_disc_debit_account: num(f, "payment_disc_debit_account"),
    payment_disc_credit_account: num(f, "payment_disc_credit_account"),
    payment_tolerance_debit_account: num(f, "payment_tolerance_debit_account"),
    payment_tolerance_credit_account: num(f, "payment_tolerance_credit_account"),
    rounding_account: num(f, "rounding_account"),
    service_charge_account: num(f, "service_charge_account"),
    interest_account: props.kind === "customer" ? num(f, "interest_account") : null,
    additional_fee_account: props.kind === "customer" ? num(f, "additional_fee_account") : null,
    curr_appln_rounding_debit_account: num(f, "curr_appln_rounding_debit_account"),
    curr_appln_rounding_credit_account: num(f, "curr_appln_rounding_credit_account"),
    payment_disc_tolerance_debit_account: num(f, "payment_disc_tolerance_debit_account"),
    payment_disc_tolerance_credit_account: num(f, "payment_disc_tolerance_credit_account"),
  });
  const columns: Column<PostingGroup>[] = [
    { id: "code", header: "Code", width: 110, render: (g) => g.document_no },
    { id: "desc", header: "Description", width: 200, render: (g) => g.description },
    ...accs.map((a) => ({
      id: a.key,
      header: a.text,
      width: 110,
      defaultHidden: a.hidden,
      render: (g: PostingGroup) => accounts.code(g[a.key] as number | null),
    })),
  ];
  return (
    <SetupList<PostingGroup>
      title={props.kind === "customer" ? "Customer Posting Groups" : "Vendor Posting Groups"}
      rows={rows}
      rowKey={(g) => g.system_id}
      columns={columns}
      search={(g) => `${g.document_no} ${g.description}`}
      fields={[
        { key: "code", label: "Code", required: true },
        { key: "description", label: "Description" },
        ...accs.map((a, i) => ({
          key: a.key,
          label: a.text,
          kind: "lookup" as const,
          options: accounts.for({
            classes:
              i === 0
                ? props.kind === "customer"
                  ? ACCT_CLASSES.asset
                  : ACCT_CLASSES.liability
                : ACCT_CLASSES.pnl,
          }),
          required: i === 0,
        })),
      ]}
      toForm={(g) => ({
        code: g?.document_no ?? "",
        description: g?.description ?? "",
        ...Object.fromEntries(accs.map((a) => [a.key, g ? ((g[a.key] as number | null | undefined) ?? null) : null])),
      })}
      groups={(g) => [
        {
          label: "Posting Group",
          actions: [
            {
              label: "Alternative Groups",
              icon: <ArrowSwapRegular />,
              disabled: !g,
              onClick: () =>
                g &&
                navigate(
                  `/b/${encodeURIComponent(book)}/settings/${props.kind}-posting-groups/${g.system_id}/alternatives`,
                ),
            },
          ],
        },
      ]}
      onCreate={(f) => arApApi.createPostingGroup(book, props.kind, input(f))}
      onUpdate={(g, f) => arApApi.updatePostingGroup(book, props.kind, g.system_id, { ...g, ...input(f), system_id: g.system_id })}
      onDelete={(g) => arApApi.deletePostingGroup(book, props.kind, g.system_id)}
      deleteText={(g) => `Delete posting group ${g.document_no}?`}
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    />
  );
}

export function AltPostingGroupsPage(props: { kind: PartyKind }) {
  const { book = "", id = "" } = useParams();
  const primary = Number(id);
  const [n, setN] = useState(0);
  const loaded = useLoad(
    () => Promise.all([arApApi.postingGroups(book, props.kind), arApApi.altPostingGroups(book, props.kind)]),
    [book, props.kind, n],
  );
  const [groups, alts] = loaded.data ?? [[], []];
  const byId = new Map(groups.map((g) => [g.system_id, g]));
  const main = byId.get(primary);
  const rows = alts.filter((a) => a.primary_id === primary);
  const choices = groups
    .filter((g) => g.kind === props.kind && g.system_id !== primary && !rows.some((r) => r.alternative_id === g.system_id))
    .map((g) => ({ value: String(g.system_id), text: `${g.document_no} · ${g.description}` }));
  const word = props.kind === "customer" ? "Customer" : "Vendor";
  const columns: Column<AltPostingGroup>[] = [
    { id: "code", header: `${word} Posting Group`, width: 160, render: () => main?.document_no ?? "" },
    { id: "alt", header: `Alt. ${word} Posting Group`, width: 180, render: (r) => byId.get(r.alternative_id)?.document_no ?? "" },
    { id: "desc", header: "Description", width: 240, render: (r) => byId.get(r.alternative_id)?.description ?? "" },
  ];
  return (
    <SetupList<AltPostingGroup>
      caption={main?.document_no ?? ""}
      title={`Alt. ${word} Posting Groups`}
      rows={rows}
      rowKey={(r) => r.alternative_id}
      columns={columns}
      search={(r) => byId.get(r.alternative_id)?.document_no ?? ""}
      fields={[{ key: "alternative_id", label: `Alt. ${word} Posting Group`, kind: "choice", choices, required: true }]}
      toForm={() => ({ alternative_id: "" })}
      onCreate={(f) =>
        arApApi.addAltPostingGroup(book, props.kind, { kind: props.kind, primary_id: primary, alternative_id: Number(str(f, "alternative_id")) })
      }
      onDelete={(r) => arApApi.removeAltPostingGroup(book, props.kind, r)}
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    />
  );
}
