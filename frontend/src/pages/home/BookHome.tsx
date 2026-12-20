import { useMemo, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import {
  Button,
  Link,
  Menu,
  MenuItem,
  MenuList,
  MenuPopover,
  MenuTrigger,
  Text,
  makeStyles,
  mergeClasses,
  tokens,
} from "@fluentui/react-components";
import {
  AddRegular,
  ChevronDownRegular,
  ChevronRightRegular,
  DocumentTableRegular,
} from "@fluentui/react-icons";
import { arApApi, type PartyBalanceRow } from "../../api/arAp";
import { bankApi, type BankAccount } from "../../api/bank";
import { settingsApi } from "../../api/books";
import { glApi } from "../../api/gl";
import { inventoryApi } from "../../api/inventory";
import { reportsApi, type ReportInboxEntry } from "../../api/reports";
import { setupApi } from "../../api/setup";
import { tradeApi } from "../../api/trade";
import { sumDecimals } from "../../lib/decimal";
import { amount, money, date } from "../../lib/format";
import { periodRows, taskKey, type HomeRow, type JobRun } from "../../lib/homeTodos";
import { monthOf, today } from "../../lib/period";
import { useLoad } from "../../lib/useLoad";
import { useSession } from "../../session";
import { REPORTS_CATALOG } from "../../shell/menu";
import { usePageKind } from "../../shell/pageKind";
import { LoadState } from "../../templates/Layout";

const BAR_FAVORABLE = tokens.colorPaletteGreenForeground1;
const BAR_UNFAVORABLE = tokens.colorPaletteRedForeground1;
const BAR_NEUTRAL = tokens.colorNeutralStroke1;

const useStyles = makeStyles({
  page: {
    minHeight: "100%",
    boxSizing: "border-box",
    backgroundColor: tokens.colorNeutralBackground1,
    paddingTop: tokens.spacingVerticalXL,
    paddingBottom: "48px",
    paddingLeft: tokens.spacingHorizontalXXL,
    paddingRight: tokens.spacingHorizontalXXL,
  },
  inner: {
    width: "100%",
    display: "flex",
    flexDirection: "column",
    rowGap: "32px",
  },
  hero: {
    display: "grid",
    gridTemplateColumns: "minmax(0, 1.15fr) minmax(0, 1fr)",
    columnGap: "48px",
    rowGap: tokens.spacingVerticalL,
    alignItems: "start",
    "@media (max-width: 1180px)": {
      gridTemplateColumns: "1fr",
    },
  },
  headlineWrap: {
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalS,
    paddingTop: tokens.spacingVerticalXS,
  },
  eyebrow: {
    fontSize: tokens.fontSizeBase300,
    color: tokens.colorNeutralForeground3,
  },
  headlineText: {
    fontSize: tokens.fontSizeBase600,
    lineHeight: tokens.lineHeightBase600,
    fontWeight: tokens.fontWeightRegular,
    color: tokens.colorNeutralForeground1,
    minHeight: "64px",
  },
  headlineAccent: {
    color: tokens.colorBrandForeground1,
    fontWeight: tokens.fontWeightSemibold,
    cursor: "pointer",
    ":hover": { textDecorationLine: "underline" },
  },
  dots: {
    display: "flex",
    alignItems: "center",
    columnGap: "6px",
    marginTop: tokens.spacingVerticalXS,
  },
  dot: {
    width: "7px",
    height: "7px",
    borderRadius: "50%",
    border: "none",
    padding: 0,
    cursor: "pointer",
    backgroundColor: tokens.colorNeutralStroke1,
  },
  dotActive: {
    backgroundColor: tokens.colorNeutralForeground2,
  },
  actionsBlock: {
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalS,
  },
  actionsTitle: {
    fontSize: tokens.fontSizeBase300,
    fontWeight: tokens.fontWeightRegular,
    color: tokens.colorNeutralForeground3,
  },
  actionsGrid: {
    display: "grid",
    gridTemplateColumns: "minmax(0, 2fr) minmax(0, 1fr)",
    columnGap: tokens.spacingHorizontalL,
    alignItems: "start",
    "@media (max-width: 720px)": {
      gridTemplateColumns: "1fr",
      rowGap: tokens.spacingVerticalS,
    },
  },
  createCols: {
    display: "grid",
    gridTemplateColumns: "repeat(2, minmax(0, 1fr))",
    columnGap: tokens.spacingHorizontalM,
    rowGap: "2px",
  },
  navCol: {
    display: "flex",
    flexDirection: "column",
    rowGap: "2px",
  },
  actionItem: {
    justifyContent: "flex-start",
    paddingLeft: "4px",
    paddingRight: "4px",
    minWidth: 0,
    height: "32px",
    whiteSpace: "nowrap",
    fontSize: tokens.fontSizeBase300,
    fontWeight: tokens.fontWeightRegular,
    color: tokens.colorBrandForeground1,
    "& svg": { color: tokens.colorBrandForeground1, flexShrink: 0 },
  },
  sectionRule: {
    display: "flex",
    alignItems: "baseline",
    justifyContent: "space-between",
    paddingBottom: "6px",
    borderBottom: `1px solid ${tokens.colorNeutralForeground3}`,
    marginBottom: tokens.spacingVerticalL,
  },
  sectionHeading: {
    fontSize: tokens.fontSizeBase300,
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground1,
  },
  wideGrid: {
    display: "grid",
    gridTemplateColumns: "repeat(auto-fit, minmax(210px, 1fr))",
    columnGap: "36px",
    rowGap: tokens.spacingVerticalL,
    paddingBottom: tokens.spacingVerticalXL,
    borderBottom: `1px solid ${tokens.colorNeutralStroke2}`,
  },
  wideCue: {
    display: "flex",
    flexDirection: "column",
    alignItems: "flex-start",
    rowGap: "6px",
    backgroundColor: "transparent",
    border: "none",
    padding: 0,
    cursor: "pointer",
    textAlign: "left",
    ":hover .wide-val": { color: tokens.colorBrandForeground1 },
  },
  wideCaption: {
    fontSize: tokens.fontSizeBase200,
    color: tokens.colorNeutralForeground2,
  },
  wideValue: {
    fontSize: tokens.fontSizeHero700,
    lineHeight: tokens.lineHeightHero700,
    fontWeight: tokens.fontWeightRegular,
    fontVariantNumeric: "tabular-nums",
    color: tokens.colorNeutralForeground1,
  },
  wideBar: {
    width: "76px",
    height: "4px",
    borderRadius: "1px",
  },
  wideDrill: {
    display: "inline-flex",
    alignItems: "center",
    columnGap: "2px",
    fontSize: tokens.fontSizeBase200,
    color: tokens.colorBrandForeground1,
    marginTop: "2px",
  },
  cueGroupsRow: {
    display: "flex",
    flexWrap: "wrap",
    columnGap: "clamp(20px, 2vw, 36px)",
    rowGap: tokens.spacingVerticalXL,
    paddingTop: tokens.spacingVerticalL,
  },
  cueGroup: {
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalS,
    flex: "1 1 390px",
    minWidth: "fit-content",
  },
  cueGroupLabel: {
    fontSize: tokens.fontSizeBase200,
    fontWeight: tokens.fontWeightRegular,
    color: tokens.colorNeutralForeground2,
  },
  cueSquares: {
    display: "flex",
    flexWrap: "wrap",
    gap: "6px",
  },
  cueSquare: {
    flex: "1 1 134px",
    minWidth: "134px",
    maxWidth: "220px",
    height: "106px",
    boxSizing: "border-box",
    padding: "12px 12px",
    backgroundColor: tokens.colorBrandBackground,
    color: tokens.colorNeutralForegroundOnBrand,
    border: "none",
    display: "flex",
    flexDirection: "column",
    justifyContent: "space-between",
    alignItems: "flex-start",
    textAlign: "left",
    cursor: "pointer",
    transitionDuration: "120ms",
    ":hover": {
      backgroundColor: tokens.colorBrandBackgroundHover,
    },
  },
  cueNumber: {
    fontSize: tokens.fontSizeHero800,
    lineHeight: tokens.lineHeightHero800,
    fontWeight: tokens.fontWeightRegular,
    fontVariantNumeric: "tabular-nums",
    color: tokens.colorNeutralForegroundOnBrand,
  },
  cueSquareLabel: {
    fontSize: tokens.fontSizeBase200,
    lineHeight: "16px",
    fontWeight: tokens.fontWeightRegular,
    color: tokens.colorNeutralForegroundOnBrand,
  },
  insightsGrid: {
    display: "grid",
    gridTemplateColumns: "repeat(3, minmax(0, 1fr))",
    columnGap: "clamp(28px, 3vw, 48px)",
    rowGap: tokens.spacingVerticalXL,
    alignItems: "start",
    "@media (max-width: 1519px)": {
      gridTemplateColumns: "repeat(2, minmax(0, 1fr))",
    },
    "@media (max-width: 960px)": {
      gridTemplateColumns: "1fr",
    },
  },
  part: {
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalS,
  },
  partHead: {
    display: "flex",
    alignItems: "center",
    justifyContent: "space-between",
    paddingBottom: "6px",
    borderBottom: `1px solid ${tokens.colorNeutralStroke2}`,
  },
  partTitle: {
    fontSize: tokens.fontSizeBase300,
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground1,
  },
  partTable: {
    width: "100%",
    borderCollapse: "collapse",
    fontSize: tokens.fontSizeBase300,
  },
  partTh: {
    textAlign: "left",
    fontWeight: tokens.fontWeightRegular,
    fontSize: tokens.fontSizeBase200,
    color: tokens.colorNeutralForeground3,
    paddingTop: "6px",
    paddingBottom: "6px",
    borderBottom: `1px solid ${tokens.colorNeutralStroke2}`,
  },
  partThRight: {
    textAlign: "right",
  },
  partTd: {
    paddingTop: "8px",
    paddingBottom: "8px",
    borderBottom: `1px solid ${tokens.colorNeutralStroke2}`,
    color: tokens.colorNeutralForeground1,
  },
  partTdRight: {
    textAlign: "right",
    fontVariantNumeric: "tabular-nums",
  },
  statusOk: { color: tokens.colorPaletteGreenForeground1, fontSize: tokens.fontSizeBase200 },
  statusErr: { color: tokens.colorPaletteRedForeground1, fontSize: tokens.fontSizeBase200, fontWeight: tokens.fontWeightSemibold },
  statusMuted: { color: tokens.colorNeutralForeground3, fontSize: tokens.fontSizeBase200 },
  rightParts: {
    display: "flex",
    flexDirection: "column",
    rowGap: "28px",
  },
  reportRow: {
    display: "flex",
    alignItems: "center",
    justifyContent: "space-between",
    paddingTop: "6px",
    paddingBottom: "6px",
    borderBottom: `1px solid ${tokens.colorNeutralStroke2}`,
  },
});

interface WideCue {
  id: string;
  caption: string;
  value: string;
  barColor: string;
  drillLabel: string;
  to: string;
}

interface CueTile {
  id: string;
  label: string;
  count: number;
  to: string;
}

interface CueGroup {
  id: string;
  title: string;
  tiles: CueTile[];
}

interface HeadlineItem {
  id: string;
  prefix: string;
  highlight: string;
  suffix: string;
  to: string;
}

interface HomeData {
  enabled: Set<string>;
  baseCurrency: string;
  wideCues: WideCue[];
  cueGroups: CueGroup[];
  close: HomeRow[];
  banks: BankAccount[];
  inbox: ReportInboxEntry[];
  headlines: HeadlineItem[];
}

function overdueTotal(rows: PartyBalanceRow[] | null): string {
  if (!rows) return "0";
  return sumDecimals(rows.map((r) => r.overdue_invoices_lcy));
}

function isPositive(dec: string): boolean {
  const n = Number(dec);
  return Number.isFinite(n) && n > 0;
}

function isNegative(dec: string): boolean {
  const n = Number(dec);
  return Number.isFinite(n) && n < 0;
}

function greeting(): string {
  const h = new Date().getHours();
  if (h < 12) return "Good morning";
  if (h < 18) return "Good afternoon";
  return "Good evening";
}

async function loadHome(book: string): Promise<HomeData> {
  const mods = await settingsApi.modules(book);
  const enabled = new Set(mods.modules.filter((m) => m.enabled).map((m) => m.key));
  const trade = enabled.has("trade");
  const arAp = enabled.has("ar_ap");
  const bank = enabled.has("bank");
  const inventory = enabled.has("inventory");
  const now = today();
  const range = monthOf(now);

  const [
    currencies,
    vouchers,
    salesInvoices,
    salesCredits,
    purchaseInvoices,
    purchaseCredits,
    receiptVouchers,
    paymentVouchers,
    invReceipts,
    invShipments,
    log,
    close,
    bankAccounts,
    arBalances,
    apBalances,
    salesStats,
    inbox,
  ] = await Promise.all([
    glApi.currencies(book).catch(() => null),
    glApi.drafts(book).catch(() => []),
    trade ? tradeApi.drafts(book, "sales", "invoice").catch(() => []) : Promise.resolve([]),
    trade ? tradeApi.drafts(book, "sales", "credit_memo").catch(() => []) : Promise.resolve([]),
    trade ? tradeApi.drafts(book, "purchase", "invoice").catch(() => []) : Promise.resolve([]),
    trade ? tradeApi.drafts(book, "purchase", "credit_memo").catch(() => []) : Promise.resolve([]),
    arAp ? arApApi.paymentVouchers(book, "customer", { direction: "receipt", status: "draft" }).catch(() => []) : Promise.resolve([]),
    arAp ? arApApi.paymentVouchers(book, "vendor", { direction: "payment", status: "draft" }).catch(() => []) : Promise.resolve([]),
    inventory ? inventoryApi.documents(book, { kind: "receipt" }).catch(() => []) : Promise.resolve([]),
    inventory ? inventoryApi.documents(book, { kind: "shipment" }).catch(() => []) : Promise.resolve([]),
    setupApi.jobLog(book, 200).catch(() => []),
    setupApi.periodClose(book),
    bank ? bankApi.accounts(book).catch(() => []) : Promise.resolve([]),
    arAp ? arApApi.partyBalances(book, { kind: "customer", as_of: now }).catch(() => null) : Promise.resolve(null),
    arAp ? arApApi.partyBalances(book, { kind: "vendor", as_of: now }).catch(() => null) : Promise.resolve(null),
    trade ? reportsApi.tradeStatistics(book, "sales", { from: range.from, to: range.to }).catch(() => null) : Promise.resolve(null),
    reportsApi.inbox(book).catch(() => []),
  ]);

  const baseCurrency = currencies?.base_currency ?? "";
  const suffix = baseCurrency ? ` ${baseCurrency}` : "";
  const activeBanks = bankAccounts.filter((b) => !b.blocked);
  const baseBanks = activeBanks.filter((b) => !baseCurrency || b.currency === baseCurrency);
  const bankTotal = sumDecimals(baseBanks.map((b) => b.book_balance.amount));
  const arOverdue = overdueTotal(arBalances);
  const apOverdue = overdueTotal(apBalances);

  const salesMonthBase = salesStats?.total_net_amount ?? null;

  const wideCues: WideCue[] = [];
  if (trade && salesMonthBase !== null) {
    wideCues.push({
      id: "sales-month",
      caption: `Sales This Month${baseCurrency ? ` (${baseCurrency})` : ""}`,
      value: amount(salesMonthBase),
      barColor: isPositive(salesMonthBase) ? BAR_FAVORABLE : BAR_NEUTRAL,
      drillLabel: "Sales statistics",
      to: "reports/sales-statistics",
    });
  }
  if (arAp && arBalances) {
    wideCues.push({
      id: "overdue-ar",
      caption: `Overdue Sales Invoice Amount${baseCurrency ? ` (${baseCurrency})` : ""}`,
      value: amount(arOverdue),
      barColor: isPositive(arOverdue) ? BAR_UNFAVORABLE : BAR_NEUTRAL,
      drillLabel: "AR aging",
      to: "reports/ar-aging",
    });
  }
  if (arAp && apBalances) {
    wideCues.push({
      id: "overdue-ap",
      caption: `Overdue Purchase Invoice Amount${baseCurrency ? ` (${baseCurrency})` : ""}`,
      value: amount(apOverdue),
      barColor: isPositive(apOverdue) ? BAR_UNFAVORABLE : BAR_NEUTRAL,
      drillLabel: "AP aging",
      to: "reports/ap-aging",
    });
  }
  if (bank) {
    wideCues.push({
      id: "cash-balance",
      caption: `Cash & Bank Balance${baseCurrency ? ` (${baseCurrency})` : ""}`,
      value: amount(bankTotal),
      barColor: isPositive(bankTotal) ? BAR_FAVORABLE : isNegative(bankTotal) ? BAR_UNFAVORABLE : BAR_NEUTRAL,
      drillLabel: "Bank accounts",
      to: "bank/accounts",
    });
  }

  const openInvReceipts = invReceipts.filter((d) => d.status === "open").length;
  const openInvShipments = invShipments.filter((d) => d.status === "open").length;

  const cueGroups: CueGroup[] = [];
  if (trade || arAp) {
    const salesTiles: CueTile[] = [
      ...(trade
        ? [
            { id: "si", label: "Sales Invoices", count: salesInvoices.length, to: "sales/invoices" },
            { id: "scm", label: "Sales Credit Memos", count: salesCredits.length, to: "sales/credit-memos" },
          ]
        : []),
      ...(arAp ? [{ id: "cr", label: "Customer Receipts", count: receiptVouchers.length, to: "sales/receipts" }] : []),
    ];
    if (salesTiles.length > 0) cueGroups.push({ id: "sales", title: "Ongoing Sales", tiles: salesTiles });

    const purchTiles: CueTile[] = [
      ...(trade
        ? [
            { id: "pi", label: "Purchase Invoices", count: purchaseInvoices.length, to: "purchases/invoices" },
            { id: "pcm", label: "Purch. Cr. Memos", count: purchaseCredits.length, to: "purchases/credit-memos" },
          ]
        : []),
      ...(arAp ? [{ id: "vp", label: "Vendor Payments", count: paymentVouchers.length, to: "purchases/payments" }] : []),
    ];
    if (purchTiles.length > 0) cueGroups.push({ id: "purchases", title: "Ongoing Purchases", tiles: purchTiles });
  }

  const glInvTiles: CueTile[] = [
    { id: "jv", label: "Journal Vouchers", count: vouchers.length, to: "gl/vouchers/drafts" },
    ...(inventory
      ? [
          { id: "ir", label: "Invt. Receipts", count: openInvReceipts, to: "inventory/receipts" },
          { id: "is", label: "Invt. Shipments", count: openInvShipments, to: "inventory/shipments" },
        ]
      : []),
  ];
  cueGroups.push({ id: "journals", title: inventory ? "Journals & Inventory" : "General Ledger", tiles: glInvTiles });

  const totalPending = cueGroups.reduce((acc, g) => acc + g.tiles.reduce((s, t) => s + t.count, 0), 0);

  const headlines: HeadlineItem[] = [
    totalPending > 0
      ? {
          id: "pending",
          prefix: "You have ",
          highlight: `${totalPending} unposted document${totalPending === 1 ? "" : "s"}`,
          suffix: " ready to review and post.",
          to: vouchers.length > 0 ? "gl/vouchers/drafts" : "sales/invoices",
        }
      : {
          id: "clean",
          prefix: "All drafts are posted — open ",
          highlight: "Journal Vouchers",
          suffix: " or create a new document to start recording.",
          to: "gl/vouchers/drafts",
        },
    ...(bank
      ? [
          {
            id: "cash",
            prefix: "Cash & bank balance across ",
            highlight: `${amount(bankTotal)}${suffix}`,
            suffix: ` (${activeBanks.length} active account${activeBanks.length === 1 ? "" : "s"}).`,
            to: "bank/accounts",
          },
        ]
      : []),
    {
      id: "lock",
      prefix: close.lock_date ? "Books are locked through " : "No posting lock date set — review ",
      highlight: close.lock_date ? date(close.lock_date) : "Period Close Hub",
      suffix: close.lock_date ? " in Period Close." : " to manage month-end closing.",
      to: "gl/period-close",
    },
  ];

  const runs: JobRun[] = log.map((entry) => ({ task: taskKey(entry.task), end: entry.end ?? entry.start, status: entry.status }));

  return {
    enabled,
    baseCurrency,
    wideCues,
    cueGroups,
    close: periodRows({ enabled, runs, lockDate: close.lock_date, closedYears: close.closed_years }),
    banks: activeBanks.slice(0, 6),
    inbox: inbox.slice(0, 5),
    headlines,
  };
}

const DEFAULT_REPORT_KEYS = [
  "reports/trial-balance",
  "reports/statements/profit-and-loss",
  "reports/statements/balance-sheet",
  "reports/sales-tax-register",
  "reports/purchase-tax-register",
];

export function BookHomePage() {
  const s = useStyles();
  usePageKind("list");
  const { book = "" } = useParams();
  const navigate = useNavigate();
  const { user, bookPreferences } = useSession();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const loaded = useLoad(() => loadHome(book), [book]);
  const [headlineIdx, setHeadlineIdx] = useState(0);

  const go = (to: string | null) => {
    if (to) navigate(`${bookPath}/${to}`);
  };

  const data = loaded.data;
  const enabled = data?.enabled ?? new Set<string>();

  const favoriteReports = useMemo(() => {
    const allReportLinks = REPORTS_CATALOG.flatMap((g) => g.links).filter(
      (l) => l.to && (l.module === undefined || enabled.has(l.module)),
    );
    const pinnedKeys = bookPreferences?.pinned_reports ?? [];
    const chosenKeys = pinnedKeys.length > 0 ? pinnedKeys : DEFAULT_REPORT_KEYS;
    return chosenKeys
      .map((k) => allReportLinks.find((l) => l.key === k || l.to === k))
      .filter((x): x is NonNullable<typeof x> => Boolean(x));
  }, [bookPreferences?.pinned_reports, enabled]);

  const activeHeadline = data ? data.headlines[headlineIdx % data.headlines.length] : null;
  const firstName = (user?.name || user?.email || "").split(/[\s@]/)[0];

  return (
    <div className={s.page}>
      <div className={s.inner}>
        {loaded.loading || loaded.error || !data ? (
          <LoadState loading={loaded.loading} error={loaded.error} />
        ) : (
          <>
            <div className={s.hero}>
              <div className={s.headlineWrap}>
                <Text className={s.eyebrow}>
                  {greeting()}
                  {firstName ? `, ${firstName}` : ""}
                  {bookPreferences?.work_date ? ` · Work Date ${date(bookPreferences.work_date)}` : ""}
                </Text>
                {activeHeadline && (
                  <div className={s.headlineText}>
                    {activeHeadline.prefix}
                    <span className={s.headlineAccent} onClick={() => go(activeHeadline.to)}>
                      {activeHeadline.highlight}
                    </span>
                    {activeHeadline.suffix}
                  </div>
                )}
                {data.headlines.length > 1 && (
                  <div className={s.dots} role="tablist" aria-label="Headlines">
                    {data.headlines.map((h, i) => (
                      <button
                        key={h.id}
                        type="button"
                        role="tab"
                        aria-selected={i === headlineIdx % data.headlines.length}
                        aria-label={`Headline ${i + 1}`}
                        className={mergeClasses(s.dot, i === headlineIdx % data.headlines.length && s.dotActive)}
                        onClick={() => setHeadlineIdx(i)}
                      />
                    ))}
                  </div>
                )}
              </div>

              <div className={s.actionsBlock} aria-label="Actions">
                <Text className={s.actionsTitle}>Actions</Text>
                <div className={s.actionsGrid}>
                  <div className={s.createCols}>
                    {enabled.has("trade") && (
                      <Button
                        className={s.actionItem}
                        appearance="transparent"
                        icon={<AddRegular />}
                        onClick={() => go("sales/invoices/new")}
                      >
                        Sales Invoice
                      </Button>
                    )}
                    {enabled.has("ar_ap") && (
                      <Button
                        className={s.actionItem}
                        appearance="transparent"
                        icon={<AddRegular />}
                        onClick={() => go("sales/receipts/new")}
                      >
                        Customer Receipt
                      </Button>
                    )}
                    {enabled.has("trade") && (
                      <Button
                        className={s.actionItem}
                        appearance="transparent"
                        icon={<AddRegular />}
                        onClick={() => go("purchases/invoices/new")}
                      >
                        Purchase Invoice
                      </Button>
                    )}
                    {enabled.has("ar_ap") && (
                      <Button
                        className={s.actionItem}
                        appearance="transparent"
                        icon={<AddRegular />}
                        onClick={() => go("purchases/payments/new")}
                      >
                        Vendor Payment
                      </Button>
                    )}
                    <Button
                      className={s.actionItem}
                      appearance="transparent"
                      icon={<AddRegular />}
                      onClick={() => go("gl/vouchers/drafts")}
                    >
                      Journal Voucher
                    </Button>
                    {enabled.has("trade") && (
                      <Button
                        className={s.actionItem}
                        appearance="transparent"
                        icon={<AddRegular />}
                        onClick={() => go("sales/credit-memos/new")}
                      >
                        Sales Credit Memo
                      </Button>
                    )}
                  </div>
                  <div className={s.navCol}>
                    <Button
                      className={s.actionItem}
                      appearance="transparent"
                      icon={<ChevronRightRegular />}
                      onClick={() => go("gl/find-entries")}
                    >
                      Find Entries
                    </Button>
                    <Button
                      className={s.actionItem}
                      appearance="transparent"
                      icon={<ChevronRightRegular />}
                      onClick={() => go("gl/period-close")}
                    >
                      Period Close
                    </Button>
                    <Menu positioning="below-start">
                      <MenuTrigger disableButtonEnhancement>
                        <Button className={s.actionItem} appearance="transparent" icon={<ChevronRightRegular />}>
                          Reports <ChevronDownRegular fontSize={12} style={{ marginLeft: 4 }} />
                        </Button>
                      </MenuTrigger>
                      <MenuPopover>
                        <MenuList>
                          {favoriteReports.map((r) => (
                            <MenuItem key={r.to} onClick={() => go(r.to ?? null)}>
                              {r.label}
                            </MenuItem>
                          ))}
                        </MenuList>
                      </MenuPopover>
                    </Menu>
                  </div>
                </div>
              </div>
            </div>

            <section aria-label="Activities">
              <div className={s.sectionRule}>
                <Text as="h2" className={s.sectionHeading}>
                  Activities
                </Text>
              </div>

              {data.wideCues.length > 0 && (
                <div className={s.wideGrid}>
                  {data.wideCues.map((w) => (
                    <button key={w.id} type="button" className={s.wideCue} onClick={() => go(w.to)}>
                      <Text className={s.wideCaption}>{w.caption}</Text>
                      <Text className={mergeClasses(s.wideValue, "wide-val")}>{w.value}</Text>
                      <span className={s.wideBar} style={{ backgroundColor: w.barColor }} />
                      <span className={s.wideDrill}>
                        <ChevronRightRegular fontSize={12} />
                        {w.drillLabel}
                      </span>
                    </button>
                  ))}
                </div>
              )}

              <div className={s.cueGroupsRow}>
                {data.cueGroups.map((g) => (
                  <div key={g.id} className={s.cueGroup}>
                    <Text className={s.cueGroupLabel}>{g.title}</Text>
                    <div className={s.cueSquares}>
                      {g.tiles.map((t) => (
                        <button key={t.id} type="button" className={s.cueSquare} onClick={() => go(t.to)}>
                          <Text className={s.cueNumber}>{t.count}</Text>
                          <Text className={s.cueSquareLabel}>{t.label}</Text>
                        </button>
                      ))}
                    </div>
                  </div>
                ))}
              </div>
            </section>

            <section aria-label="Insights">
              <div className={s.sectionRule}>
                <Text as="h2" className={s.sectionHeading}>
                  Insights
                </Text>
              </div>
              <div className={s.insightsGrid}>
                <div className={s.part}>
                  <div className={s.partHead}>
                    <Text className={s.partTitle}>Period Close</Text>
                    <Link onClick={() => go("gl/period-close")}>Open Hub</Link>
                  </div>
                  <table className={s.partTable}>
                    <thead>
                      <tr>
                        <th className={s.partTh}>Task</th>
                        <th className={mergeClasses(s.partTh, s.partThRight)}>Status</th>
                      </tr>
                    </thead>
                    <tbody>
                      {data.close.map((row) => {
                        const isErr = row.detail.toLowerCase().includes("error");
                        return (
                          <tr key={row.id}>
                            <td className={s.partTd}>
                              {row.to ? <Link onClick={() => go(row.to)}>{row.name}</Link> : row.name}
                            </td>
                            <td className={mergeClasses(s.partTd, s.partTdRight)}>
                              <span
                                className={
                                  !row.detail ? s.statusMuted : isErr ? s.statusErr : s.statusOk
                                }
                              >
                                {row.detail || "Ready"}
                              </span>
                            </td>
                          </tr>
                        );
                      })}
                    </tbody>
                  </table>
                </div>

                {enabled.has("bank") && (
                  <div className={s.part}>
                    <div className={s.partHead}>
                      <Text className={s.partTitle}>Cash &amp; Bank Accounts</Text>
                      <Link onClick={() => go("bank/transactions")}>Transactions</Link>
                    </div>
                    {data.banks.length === 0 ? (
                      <Text size={200} style={{ paddingTop: 8 }}>
                        No bank accounts yet. <Link onClick={() => go("bank/accounts/new")}>New Bank Account</Link>
                      </Text>
                    ) : (
                      <table className={s.partTable}>
                        <thead>
                          <tr>
                            <th className={s.partTh}>No.</th>
                            <th className={s.partTh}>Name</th>
                            <th className={mergeClasses(s.partTh, s.partThRight)}>Balance</th>
                          </tr>
                        </thead>
                        <tbody>
                          {data.banks.map((b) => (
                            <tr key={b.id}>
                              <td className={s.partTd}>
                                <Link onClick={() => go(`bank/accounts/${b.id}`)}>{b.code}</Link>
                              </td>
                              <td className={s.partTd}>{b.name}</td>
                              <td className={mergeClasses(s.partTd, s.partTdRight)}>
                                <Link onClick={() => go(`bank/entries?bank_account=${b.id}`)}>
                                  {money(b.book_balance.amount, b.currency)}
                                </Link>
                              </td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    )}
                  </div>
                )}

                <div className={s.part}>
                  <div className={s.partHead}>
                    <Text className={s.partTitle}>
                      {data.inbox.length > 0 ? "Report Inbox" : "Key Reports"}
                    </Text>
                    <Link onClick={() => go("reports/inbox")}>Report Inbox</Link>
                  </div>
                  {data.inbox.length > 0 ? (
                    <table className={s.partTable}>
                      <thead>
                        <tr>
                          <th className={s.partTh}>Report</th>
                          <th className={mergeClasses(s.partTh, s.partThRight)}>Status</th>
                        </tr>
                      </thead>
                      <tbody>
                        {data.inbox.map((item) => (
                          <tr key={item.id}>
                            <td className={s.partTd}>
                              <Link onClick={() => go("reports/inbox")}>{item.title}</Link>
                            </td>
                            <td className={mergeClasses(s.partTd, s.partTdRight)}>
                              <span className={item.status === "ready" ? s.statusOk : s.statusMuted}>
                                {item.status}
                              </span>
                            </td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  ) : (
                    <div>
                      {favoriteReports.map((r) => (
                        <div key={r.to} className={s.reportRow}>
                          <Link onClick={() => go(r.to ?? null)}>
                            <DocumentTableRegular style={{ verticalAlign: "middle", marginRight: 6 }} />
                            {r.label}
                          </Link>
                        </div>
                      ))}
                    </div>
                  )}
                </div>
              </div>
            </section>
          </>
        )}
      </div>
    </div>
  );
}
