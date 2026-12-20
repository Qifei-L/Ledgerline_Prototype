import { useEffect, useMemo, useState } from "react";
import { useNavigate, useParams, useSearchParams } from "react-router-dom";
import { tokens } from "@fluentui/react-components";
import { AddRegular } from "@fluentui/react-icons";
import { fmtMoney, v4Api, type NativeDatasetResult, type NativeGlEntryRow } from "../api";
import { ListTemplate, type V4Column } from "../templates";

export default function EntriesListPage() {
  const { book = "DEFAULT" } = useParams();
  const navigate = useNavigate();
  const [searchParams, setSearchParams] = useSearchParams();
  const accountFilter = searchParams.get("account") || "";

  const [tab, setTab] = useState<"all" | "normal" | "reversed">("all");
  const [search, setSearch] = useState("");
  const [page, setPage] = useState(1);
  const pageSize = 20;

  const [loading, setLoading] = useState(true);
  const [data, setData] = useState<NativeDatasetResult<NativeGlEntryRow> | null>(null);

  useEffect(() => {
    let alive = true;
    setLoading(true);
    v4Api
      .queryGlEntries(book, {
        page,
        pageSize,
        accountCode: accountFilter || undefined,
        search: search || undefined,
      })
      .then((res) => {
        if (alive) setData(res);
      })
      .catch(() => {
        if (alive) setData(null);
      })
      .finally(() => {
        if (alive) setLoading(false);
      });
    return () => {
      alive = false;
    };
  }, [book, page, pageSize, accountFilter, search]);

  const filteredRows = useMemo(() => {
    const items = data?.items ?? [];
    if (tab === "normal") return items.filter((r) => !r.reversed);
    if (tab === "reversed") return items.filter((r) => Boolean(r.reversed));
    return items;
  }, [data, tab]);

  const totalDebit = data?.summary?.debit_amount ?? "0";
  const totalCredit = data?.summary?.credit_amount ?? "0";
  const totalCount = data?.page_info.total ?? 0;

  const columns: V4Column<NativeGlEntryRow>[] = [
    {
      key: "date",
      header: "Posting Date",
      width: "124px",
      mono: true,
      render: (r) => r.posting_date,
    },
    {
      key: "doc",
      header: "Document No.",
      width: "140px",
      mono: true,
      render: (r) => <span style={{ fontWeight: 600 }}>{r.document_no || `TX-${r.transaction_no}`}</span>,
    },
    {
      key: "account",
      header: "G/L Account",
      width: "250px",
      render: (r) => (
        <span style={{ display: "inline-flex", alignItems: "baseline", columnGap: "8px" }}>
          <span
            style={{
              fontFamily: tokens.fontFamilyMonospace,
              fontSize: "12.5px",
              color: tokens.colorNeutralForeground3,
            }}
          >
            {r.account_code}
          </span>
          <span>{r.account_name}</span>
        </span>
      ),
    },
    {
      key: "desc",
      header: "Description",
      render: (r) => <span style={{ color: tokens.colorNeutralForeground2 }}>{r.description || "—"}</span>,
    },
    {
      key: "debit",
      header: "Debit (USD)",
      align: "right",
      mono: true,
      width: "136px",
      render: (r) => fmtMoney(r.debit_amount, true),
    },
    {
      key: "credit",
      header: "Credit (USD)",
      align: "right",
      mono: true,
      width: "136px",
      render: (r) => fmtMoney(r.credit_amount, true),
    },
    {
      key: "status",
      header: "Status",
      align: "right",
      width: "92px",
      render: (r) => (
        <span style={{ fontSize: "12.5px", color: r.reversed ? "#D97706" : "#059669" }}>
          {r.reversed ? "Reversed" : "Posted"}
        </span>
      ),
    },
  ];

  return (
    <ListTemplate<NativeGlEntryRow>
      title="G/L Entries"
      primaryAction={{
        label: "New Journal Entry",
        icon: <AddRegular />,
        onClick: () => navigate(`/v4/b/${encodeURIComponent(book)}/vouchers/new`),
      }}
      onExport={() => window.open("/api/v1/reports/datasets/gl_entries/export?format=xlsx", "_blank")}
      exportLabel="Export Excel"
      tabs={[
        { key: "all", label: "All", count: totalCount },
        { key: "normal", label: "Posted" },
        { key: "reversed", label: "Reversed" },
      ]}
      activeTab={tab}
      onTabChange={(k) => setTab(k as "all" | "normal" | "reversed")}
      activeFilterChip={
        accountFilter
          ? {
              label: `Account ${accountFilter}`,
              onClear: () => {
                searchParams.delete("account");
                setSearchParams(searchParams);
                setPage(1);
              },
            }
          : null
      }
      searchPlaceholder="Search description…"
      searchValue={search}
      onSearchChange={(v) => {
        setSearch(v);
        setPage(1);
      }}
      columns={columns}
      rows={filteredRows}
      getRowKey={(r) => r.entry_no}
      onRowClick={(r) => r.document_no && navigate(`/v4/b/${encodeURIComponent(book)}/vouchers/${encodeURIComponent(r.document_no)}`)}
      loading={loading}
      footerSummary={
        <span style={{ fontVariantNumeric: "tabular-nums" }}>
          Total Debit <strong>{fmtMoney(totalDebit)}</strong> · Total Credit{" "}
          <strong>{fmtMoney(totalCredit)}</strong> USD
        </span>
      }
      pagination={{
        page,
        pageSize,
        total: totalCount,
        onPageChange: setPage,
      }}
    />
  );
}
