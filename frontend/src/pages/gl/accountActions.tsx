import type { ReactElement } from "react";
import {
  ArrowSwapRegular,
  BookRegular,
  CalendarCheckmarkRegular,
  DataBarVerticalRegular,
  DataTrendingRegular,
  DocumentBulletListRegular,
  DocumentTableRegular,
  FilterRegular,
  LinkMultipleRegular,
  NotebookRegular,
  TableRegular,
  TagMultipleRegular,
  TagRegular,
} from "@fluentui/react-icons";
import type { Action, ActionGroup } from "../../templates/parts/ActionBar";


// BACKEND-GAP(missing): Business Central actions left out because the backend has nothing for them:
//   - Posted Documents without Incoming Document (page 16 and 17, Home): no "incoming document"
//     (source document attached to a posted document) and no query for posted documents lacking one.
//   - Apply Template (page 17, Home): no G/L account templates.
//   - Indent Chart of Accounts (page 16, Home): accounts can be a heading or a total (AccountKind),
//     but there is no Begin-Total / End-Total pairing, no Totaling range and no indentation to
//     compute; the chart is grouped by categories (gl/categories) instead.
//   - Comments (page 16 and 17, Account): no comment lines on an account.
//   - Extended Texts (page 16 and 17, Account): no extended texts.
//   - Receivables-Payables (page 16 and 17, Account): no receivables/payables-by-period view.
//   - G/L Account Balance/Budget, G/L Balance/Budget (page 16, Balance): no G/L budgets.

export function greyed(label: string, icon: ReactElement): Action {
  return { label, icon, onClick: () => undefined, disabled: true };
}

function ledgerEntries(openEntries: (() => void) | undefined): Action {
  return {
    label: "Ledger Entries",
    icon: <DocumentBulletListRegular />,
    onClick: () => openEntries?.(),
    disabled: !openEntries,
  };
}

// BACKEND-GAP(no-api): G/L Account Balance and G/L Balance need net change and balance per period for one account and for all accounts with drill-down; reports/trial-balance-by-period covers the report only.
const balanceActions = (go: (path: string) => void): Action[] => [
  greyed("G/L Account Balance", <DataBarVerticalRegular />),
  greyed("G/L Balance", <TableRegular />),
  { label: "G/L Balance by Dimension", icon: <DataTrendingRegular />, onClick: () => go("reports/balance-by-dimension") },
];

export function accountCardGroups(
  openEntries: (() => void) | undefined,
  go: (path: string) => void,
  accountId?: number,
  accountCode?: string,
): ActionGroup[] {
  return [
    {
      label: "Account",
      actions: [
        {
          label: "Dimensions",
          icon: <TagMultipleRegular />,
          disabled: accountId === undefined,
          onClick: () => accountId !== undefined && go(`settings/default-dimensions?account=${accountId}`),
        },
        // BACKEND-GAP(no-api): GET gl/accounts/{id}/where-used listing each setup that names the account.
        greyed("Where-Used List", <LinkMultipleRegular />),
        ledgerEntries(openEntries),
      ],
    },
    { label: "Balance", actions: balanceActions(go) },
    {
      label: "Related",
      actions: [{ label: "G/L Register", icon: <BookRegular />, onClick: () => go("gl/vouchers") }],
    },
    {
      label: "Report",
      actions: [
        {
          label: "Detail Trial Balance",
          icon: <DocumentTableRegular />,
          onClick: () =>
            go(accountCode ? `reports/detail-trial-balance?account_filter=${encodeURIComponent(accountCode)}` : "reports/detail-trial-balance"),
        },
        { label: "Trial Balance by Period", icon: <DocumentTableRegular />, onClick: () => go("reports/trial-balance-by-period") },
      ],
    },
  ];
}

export function chartOfAccountsGroups(
  openEntries: (() => void) | undefined,
  openJournal: () => void,
  go: (path: string) => void,
  accountId?: number,
  openRevaluation?: () => void,
  openClose?: () => void,
  openCategories?: () => void,
): ActionGroup[] {
  return [
    {
      label: "Home",
      actions: [
        openRevaluation
          ? { label: "G/L Currency Revaluation", icon: <ArrowSwapRegular />, onClick: openRevaluation }
          : greyed("G/L Currency Revaluation", <ArrowSwapRegular />),
        openClose
          ? { label: "Close Income Statement", icon: <CalendarCheckmarkRegular />, onClick: openClose }
          : greyed("Close Income Statement", <CalendarCheckmarkRegular />),
      ],
    },
    {
      label: "Account",
      actions: [
        {
          label: "Dimensions",
          icon: <TagMultipleRegular />,
          onClick: () => undefined,
          menu: [
            {
              label: "Dimensions-Single",
              icon: <TagRegular />,
              disabled: accountId === undefined,
              onClick: () => accountId !== undefined && go(`settings/default-dimensions?account=${accountId}`),
            },
            { label: "Dimensions-Multiple", icon: <TagMultipleRegular />, onClick: () => go("settings/default-dimensions") },
          ],
        },
        // BACKEND-GAP(no-api): GET gl/accounts gives each account's balance with no dimension filter.
        greyed("Set Dimension Filter", <FilterRegular />),
        // BACKEND-GAP(no-api): see the card's Where-Used List.
        greyed("Where-Used List", <LinkMultipleRegular />),
        ledgerEntries(openEntries),
      ],
    },
    {
      label: "Balance",
      actions: [...balanceActions(go), greyed("Chart of Accounts Overview", <TableRegular />)],
    },
    {
      label: "Navigate",
      actions: [
        { label: "G/L Register", icon: <BookRegular />, onClick: () => go("gl/vouchers") },
        { label: "General Journal", icon: <NotebookRegular />, onClick: openJournal },
        ...(openCategories ? [{ label: "G/L Account Categories", icon: <TableRegular />, onClick: openCategories }] : []),
      ],
    },
    {
      label: "Report",
      actions: [
        { label: "Trial Balance by Period", icon: <DocumentTableRegular />, onClick: () => go("reports/trial-balance-by-period") },
        { label: "Detail Trial Balance", icon: <DocumentTableRegular />, onClick: () => go("reports/detail-trial-balance") },
        { label: "G/L Register", icon: <BookRegular />, onClick: () => go("gl/vouchers") },
      ],
    },
  ];
}
