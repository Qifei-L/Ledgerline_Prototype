import { type ReactNode } from "react";
import { Outlet, useLocation, useNavigate, useParams } from "react-router-dom";
import {
  Avatar,
  FluentProvider,
  Text,
  makeStyles,
  mergeClasses,
  tokens,
} from "@fluentui/react-components";
import {
  BookNumberRegular,
  BuildingBankRegular,
  DataBarVerticalRegular,
  DocumentBulletListRegular,
  DocumentTableRegular,
  EditRegular,
  PeopleRegular,
  ReceiptMoneyRegular,
} from "@fluentui/react-icons";
import { v4Theme } from "./v4Theme";

interface NavItem {
  key: string;
  label: string;
  path: string | null;
  icon: ReactNode;
}

interface NavGroup {
  title: string;
  items: NavItem[];
}

const NAV_GROUPS: NavGroup[] = [
  {
    title: "DAILY ACCOUNTING",
    items: [
      { key: "voucher_new", label: "Journal Entry", path: "vouchers/new", icon: <EditRegular /> },
      { key: "entries", label: "G/L Entries", path: "entries", icon: <DocumentBulletListRegular /> },
      { key: "sales", label: "Sales & Receivables", path: null, icon: <ReceiptMoneyRegular /> },
      { key: "bank", label: "Banking & Cash", path: null, icon: <BuildingBankRegular /> },
    ],
  },
  {
    title: "MASTER DATA",
    items: [
      { key: "accounts", label: "Chart of Accounts", path: "accounts", icon: <BookNumberRegular /> },
      { key: "parties", label: "Customers & Vendors", path: null, icon: <PeopleRegular /> },
    ],
  },
  {
    title: "FINANCIAL REPORTS",
    items: [
      { key: "is", label: "Income Statement", path: "reports/income-statement", icon: <DataBarVerticalRegular /> },
      { key: "bs", label: "Balance Sheet", path: "reports/balance-sheet", icon: <DocumentTableRegular /> },
      { key: "tb", label: "Trial Balance", path: "reports/trial-balance", icon: <DocumentTableRegular /> },
    ],
  },
];

const useStyles = makeStyles({
  shell: {
    minHeight: "100vh",
    display: "grid",
    gridTemplateColumns: "220px minmax(0, 1fr)",
    backgroundColor: "#FFFFFF",
    color: tokens.colorNeutralForeground1,
  },
  sidebar: {
    backgroundColor: "#F8FAFC",
    borderRight: `1px solid ${tokens.colorNeutralStroke2}`,
    display: "flex",
    flexDirection: "column",
    padding: "16px 12px",
    position: "sticky",
    top: 0,
    height: "100vh",
    boxSizing: "border-box",
  },
  brandRow: {
    display: "flex",
    alignItems: "center",
    columnGap: "10px",
    padding: "2px 8px 14px 8px",
    borderBottom: `1px solid ${tokens.colorNeutralStroke2}`,
    marginBottom: "14px",
  },
  brandMark: {
    width: "26px",
    height: "26px",
    borderRadius: "6px",
    backgroundColor: "#0F766E",
    color: "#FFFFFF",
    display: "flex",
    alignItems: "center",
    justifyContent: "center",
    fontWeight: tokens.fontWeightBold,
    fontSize: "13.5px",
    flexShrink: 0,
  },
  brandMeta: {
    display: "flex",
    flexDirection: "column",
    minWidth: 0,
  },
  brandName: {
    fontSize: "14px",
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground1,
    lineHeight: "18px",
  },
  bookTag: {
    fontSize: "11.5px",
    color: tokens.colorNeutralForeground3,
    lineHeight: "15px",
  },
  navScroll: {
    flex: 1,
    display: "flex",
    flexDirection: "column",
    rowGap: "16px",
    overflowY: "auto",
  },
  groupTitle: {
    fontSize: "10.5px",
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground3,
    padding: "0 10px 4px 10px",
    letterSpacing: "0.05em",
  },
  groupList: {
    display: "flex",
    flexDirection: "column",
    rowGap: "1px",
  },
  navBtn: {
    width: "100%",
    border: "none",
    backgroundColor: "transparent",
    display: "flex",
    alignItems: "center",
    columnGap: "9px",
    padding: "7px 10px",
    borderRadius: "6px",
    fontSize: "13px",
    color: tokens.colorNeutralForeground2,
    cursor: "pointer",
    textAlign: "left",
    transition: "background-color 0.1s ease, color 0.1s ease",
    ":hover": {
      backgroundColor: "#EEF2F6",
      color: tokens.colorNeutralForeground1,
    },
  },
  navBtnActive: {
    backgroundColor: "#E6F4F2",
    color: "#0F766E",
    fontWeight: tokens.fontWeightSemibold,
    ":hover": {
      backgroundColor: "#E6F4F2",
      color: "#0F766E",
    },
  },
  navBtnDisabled: {
    opacity: 0.45,
    cursor: "default",
    ":hover": {
      backgroundColor: "transparent",
      color: tokens.colorNeutralForeground2,
    },
  },
  navIcon: {
    fontSize: "16px",
    display: "inline-flex",
    alignItems: "center",
  },
  userFooter: {
    paddingTop: "12px",
    borderTop: `1px solid ${tokens.colorNeutralStroke2}`,
    display: "flex",
    alignItems: "center",
    columnGap: "9px",
    paddingLeft: "6px",
  },
  main: {
    minWidth: 0,
    backgroundColor: "#FFFFFF",
    padding: "24px 36px 40px 36px",
    boxSizing: "border-box",
  },
});

export default function V4Shell() {
  const s = useStyles();
  const { book = "DEFAULT" } = useParams();
  const navigate = useNavigate();
  const { pathname } = useLocation();
  const base = `/v4/b/${encodeURIComponent(book)}`;

  return (
    <FluentProvider theme={v4Theme}>
      <div className={s.shell}>
        <aside className={s.sidebar}>
          <div className={s.brandRow}>
            <div className={s.brandMark}>L</div>
            <div className={s.brandMeta}>
              <span className={s.brandName}>Ledgerline</span>
              <span className={s.bookTag}>Ledgerline Trading Co.</span>
            </div>
          </div>

          <nav className={s.navScroll}>
            {NAV_GROUPS.map((g) => (
              <div key={g.title}>
                <div className={s.groupTitle}>{g.title}</div>
                <div className={s.groupList}>
                  {g.items.map((it) => {
                    const target = it.path ? `${base}/${it.path}` : null;
                    const active =
                      target !== null &&
                      (pathname === target || (it.key === "voucher_new" && pathname.includes("/vouchers/")));
                    return (
                      <button
                        key={it.key}
                        type="button"
                        disabled={!target}
                        className={mergeClasses(
                          s.navBtn,
                          active && s.navBtnActive,
                          !target && s.navBtnDisabled,
                        )}
                        onClick={() => target && navigate(target)}
                      >
                        <span className={s.navIcon}>{it.icon}</span>
                        <span>{it.label}</span>
                      </button>
                    );
                  })}
                </div>
              </div>
            ))}
          </nav>

          <div className={s.userFooter}>
            <Avatar name="Alice Chen" size={26} color="teal" />
            <div style={{ display: "flex", flexDirection: "column" }}>
              <Text size={200} weight="semibold">
                Alice Chen
              </Text>
              <Text size={100} style={{ color: tokens.colorNeutralForeground3 }}>
                Book · {book}
              </Text>
            </div>
          </div>
        </aside>

        <main className={s.main}>
          <Outlet />
        </main>
      </div>
    </FluentProvider>
  );
}
