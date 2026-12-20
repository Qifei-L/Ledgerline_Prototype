import { useEffect, useMemo, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { tokens } from "@fluentui/react-components";
import { AddRegular } from "@fluentui/react-icons";
import { fmtMoney, v4Api, type NativeGlAccount } from "../api";
import { ListTemplate, type V4Column } from "../templates";

const CATEGORY_TEXT: Record<string, string> = {
  assets: "Assets",
  liabilities: "Liabilities",
  equity: "Equity",
  income: "Revenue",
  cost_of_goods_sold: "Cost of Sales",
  expense: "Operating Expenses",
};

export default function AccountsListPage() {
  const { book = "DEFAULT" } = useParams();
  const navigate = useNavigate();
  const [tab, setTab] = useState("all");
  const [search, setSearch] = useState("");
  const [loading, setLoading] = useState(true);
  const [accounts, setAccounts] = useState<NativeGlAccount[]>([]);
  const [balances, setBalances] = useState<Record<string, string>>({});

  useEffect(() => {
    let alive = true;
    setLoading(true);
    Promise.all([
      v4Api.listAccounts(book, search),
      v4Api.runTrialBalance(book, { fromDate: "2000-01-01", toDate: "2099-12-31", includeZero: true }),
    ])
      .then(([accs, tb]) => {
        if (!alive) return;
        setAccounts(accs);
        const bmap: Record<string, string> = {};
        for (const row of tb.items) {
          bmap[row.account_code] = row.closing_balance;
        }
        setBalances(bmap);
      })
      .finally(() => {
        if (alive) setLoading(false);
      });
    return () => {
      alive = false;
    };
  }, [book, search]);

  const filtered = useMemo(() => {
    if (tab === "all") return accounts;
    if (tab === "pnl") {
      return accounts.filter((a) => ["income", "cost_of_goods_sold", "expense"].includes(a.account_category ?? ""));
    }
    return accounts.filter((a) => a.account_category === tab);
  }, [accounts, tab]);

  const columns: V4Column<NativeGlAccount>[] = [
    {
      key: "code",
      header: "Code",
      width: "110px",
      mono: true,
      render: (a) => <span style={{ fontWeight: 600 }}>{a.code}</span>,
    },
    {
      key: "name",
      header: "Account Name",
      render: (a) => a.name,
    },
    {
      key: "cat",
      header: "Category",
      width: "160px",
      render: (a) => (
        <span style={{ color: tokens.colorNeutralForeground2 }}>
          {CATEGORY_TEXT[a.account_category ?? ""] ?? "Other"}
        </span>
      ),
    },
    {
      key: "balance",
      header: "Balance (USD)",
      align: "right",
      mono: true,
      width: "160px",
      render: (a) => fmtMoney(balances[a.code] ?? "0"),
    },
    {
      key: "status",
      header: "Status",
      align: "right",
      width: "96px",
      render: (a) => (
        <span style={{ fontSize: "12.5px", color: a.blocked ? "#D97706" : "#059669" }}>
          {a.blocked ? "Blocked" : "Active"}
        </span>
      ),
    },
  ];

  return (
    <ListTemplate<NativeGlAccount>
      title="Chart of Accounts"
      primaryAction={{
        label: "New Account",
        icon: <AddRegular />,
        onClick: () => undefined,
      }}
      tabs={[
        { key: "all", label: "All", count: accounts.length },
        { key: "assets", label: "Assets" },
        { key: "liabilities", label: "Liabilities" },
        { key: "equity", label: "Equity" },
        { key: "pnl", label: "P&L" },
      ]}
      activeTab={tab}
      onTabChange={setTab}
      searchPlaceholder="Search code or name…"
      searchValue={search}
      onSearchChange={setSearch}
      columns={columns}
      rows={filtered}
      getRowKey={(a) => a.id}
      onRowClick={(a) => navigate(`/v4/b/${encodeURIComponent(book)}/entries?account=${encodeURIComponent(a.code)}`)}
      loading={loading}
      pagination={{
        page: 1,
        pageSize: 50,
        total: filtered.length,
        onPageChange: () => undefined,
      }}
    />
  );
}
