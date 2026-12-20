import { useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Link, makeStyles } from "@fluentui/react-components";
import {
  AddRegular,
  ArrowDownRegular,
  ArrowUpRegular,
  DeleteRegular,
  EditRegular,
  FolderAddRegular,
  FolderArrowRightRegular,
  TextBulletListSquareRegular,
  TextIndentDecreaseRegular,
  TextIndentIncreaseRegular,
} from "@fluentui/react-icons";
import { glApi, type GlAccount, type GlCategory } from "../../api/gl";
import { CASH_FLOW_CLASSES, setupApi, type CategoryPlace, type NewCategoryAt } from "../../api/setup";
import type { ActionGroup } from "../../templates/parts/ActionBar";
import { RecordDialog, bool, opt, str, type Form } from "../settings/SetupList";
import { categoriesFor } from "../../lib/account";
import { ApiError } from "../../api/client";
import { reportsApi } from "../../api/reports";
import { accountRoot, categoryName, chartRows, type ChartRow } from "../../lib/coa";
import { saveFile } from "../../lib/download";
import { negateDecimal, sumDecimals } from "../../lib/decimal";
import { amountBlankZero, label } from "../../lib/format";
import { useBookLocalLanguage, useEntityTranslations } from "../../lib/localLanguage";
import { drillPath } from "../../lib/drill";
import { useLoad } from "../../lib/useLoad";
import { ListPage } from "../../templates/ListPage";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { DrillFilterBar, dateRangeFilter } from "../../templates/parts/DrillFilterBar";
import { FactBox, FactBoxPane, FactRows } from "../../templates/parts/FactBox";
import { ErrorBanner, StatusBadge } from "../../templates/parts/UiStates";
import { chartOfAccountsGroups } from "./accountActions";
import { ReadOnlyCheck } from "../../templates/parts/Cells";

const useStyles = makeStyles({ link: { fontWeight: "inherit" } });

export function ChartOfAccountsPage() {
  const s = useStyles();
  const { book = "" } = useParams();
  const navigate = useNavigate();
  const [reload, setReload] = useState(0);
  const loaded = useLoad(() => Promise.all([glApi.accounts(book), glApi.categories(book)]), [book, reload]);
  const [query, setQuery] = useState("");
  const [dateFilter, setDateFilter] = useState<Record<string, string>>({});
  const from = dateFilter.from ?? "";
  const to = dateFilter.to ?? "";
  const netLoaded = useLoad(
    () => (from === "" && to === "" ? Promise.resolve(null) : reportsApi.trialBalance(book, { from: from || null, to: to || null, show_zero: true })),
    [book, from, to, reload],
  );
  const [selected, setSelected] = useState<string | null>(null);
  const [confirm, setConfirm] = useState(false);
  const [blockFallback, setBlockFallback] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const { localLang } = useBookLocalLanguage(book);
  const tr = useEntityTranslations(book, "gl_account");

  const [accounts, categories] = loaded.data ?? [[], []];
  const rows = chartRows(accounts, categories, query);
  const netByAccount = new Map<number, string>();
  for (const l of netLoaded.data?.lines ?? [])
    if (l.account_id !== undefined) netByAccount.set(l.account_id, sumDecimals([l.net_change_debit, negateDecimal(l.net_change_credit)]));
  const accountNet = (a: GlAccount) => (netLoaded.data ? (netByAccount.get(a.id) ?? "0") : a.balance);
  const groupNet = new Map<string, string>();
  rows.forEach((r, i) => {
    if (r.kind === "account") return;
    const body: string[] = [];
    for (let j = i + 1; j < rows.length && rows[j].level > r.level; j++) {
      const x = rows[j];
      if (x.kind === "account") body.push(accountNet(x.account));
    }
    groupNet.set(r.key, sumDecimals(body));
  });
  const current = rows.find((r) => r.key === selected) ?? rows[0];
  const account = current?.kind === "account" ? current.account : null;
  const groupRow = current && current.kind !== "account" ? current : null;
  const cat: GlCategory | null =
    groupRow?.kind === "category" ? (categories.find((c) => c.id === groupRow.id) ?? null) : null;
  const catEditable = cat !== null && !cat.system_generated;
  const [groupDialog, setGroupDialog] = useState<"new" | "edit" | "move" | null>(null);
  const [groupInitial, setGroupInitial] = useState<Form>({});
  const [groupDeleting, setGroupDeleting] = useState(false);
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const refresh = () => setReload((n) => n + 1);
  const runGroup = async (f: () => Promise<unknown>) => {
    setBusy(true);
    try {
      await f();
      setError(null);
      refresh();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };
  const siblingsOf = (c: GlCategory) =>
    categories
      .filter((x) => (c.under !== null ? x.under === c.under : x.under === null && x.root === c.root))
      .sort((a, b) => a.sequence - b.sequence);
  const siblings = cat ? siblingsOf(cat) : [];
  const catIndex = cat ? siblings.findIndex((x) => x.id === cat.id) : -1;
  const prevSibling = catIndex > 0 ? siblings[catIndex - 1] : null;
  const isLast = catIndex === siblings.length - 1;
  const catHasContent =
    cat !== null && (categories.some((x) => x.under === cat.id) || accounts.some((a) => a.category_id === cat.id));
  const parentCat = cat && cat.under !== null ? (categories.find((x) => x.id === cat.under) ?? null) : null;
  const childCats = cat ? categories.filter((x) => x.under === cat.id) : [];
  const childAccounts = cat ? accounts.filter((a) => a.category_id === cat.id) : [];
  const parentName = cat ? (parentCat?.description ?? categoryName(cat.root ?? "")) : "";
  const count = (n: number, one: string) => `${n} ${one}${n === 1 ? "" : "s"}`;
  const contentText = [
    childAccounts.length > 0 ? count(childAccounts.length, "account") : "",
    childCats.length > 0 ? count(childCats.length, "subgroup") : "",
  ]
    .filter(Boolean)
    .join(" and ");
  const moveCat = (place: CategoryPlace | null, shift: "up" | "down" | null) =>
    cat &&
    runGroup(() =>
      setupApi.updateCategory(book, cat.id, {
        description: cat.description,
        cash_flow: cat.cash_flow,
        other_income_expense: cat.other_income_expense,
        place,
        shift,
      }),
    );
  const moveAccount = (a: GlAccount, categoryId: number | null) =>
    glApi.updateAccount(book, a.id, {
      code: a.code,
      name: a.name,
      category_id: categoryId,
      blocked: a.blocked,
      direct_posting: a.direct_posting,
      only_currency: a.only_currency,
      valuation: a.valuation,
      expected_version: a.version,
    });
  const newAccount = () => {
    if (groupRow && groupRow.accountClass) {
      const q = new URLSearchParams({ class: groupRow.accountClass });
      if (groupRow.kind === "category") q.set("category", String(groupRow.id));
      navigate(`${bookPath}/gl/accounts/new?${q.toString()}`);
    } else navigate(`${bookPath}/gl/accounts/new`);
  };
  const cashFlow = [{ value: "", text: "" }, ...CASH_FLOW_CLASSES.map((c) => ({ value: c, text: label(c) }))];
  const groupActions: ActionGroup = {
    label: "Group",
    actions: [
      {
        label: "New Group",
        icon: <FolderAddRegular />,
        disabled: !groupRow || busy,
        onClick: () => {
          setGroupInitial({ description: "", place: "under" });
          setGroupDialog("new");
        },
      },
      {
        label: "Edit Group",
        icon: <EditRegular />,
        disabled: !catEditable || busy,
        onClick: () => {
          if (!cat) return;
          setGroupInitial({ description: cat.description, cash_flow: cat.cash_flow ?? "", oie: cat.other_income_expense });
          setGroupDialog("edit");
        },
      },
      { label: "Delete Group", icon: <DeleteRegular />, disabled: !catEditable || busy, onClick: () => setGroupDeleting(true) },
      { label: "Move Up", icon: <ArrowUpRegular />, disabled: !catEditable || !prevSibling || busy, onClick: () => void moveCat(null, "up") },
      { label: "Move Down", icon: <ArrowDownRegular />, disabled: !catEditable || isLast || busy, onClick: () => void moveCat(null, "down") },
      {
        label: "Indent",
        icon: <TextIndentIncreaseRegular />,
        disabled: !catEditable || !prevSibling || busy,
        onClick: () => prevSibling && void moveCat({ under: prevSibling.id }, null),
      },
      {
        label: "Outdent",
        icon: <TextIndentDecreaseRegular />,
        disabled: !catEditable || !parentCat || busy,
        onClick: () =>
          parentCat &&
          void moveCat(parentCat.under !== null ? { under: parentCat.under } : { root: parentCat.root ?? "" }, null),
      },
      {
        label: "Move to Group...",
        icon: <FolderArrowRightRegular />,
        disabled: !account || busy,
        onClick: () => {
          if (!account) return;
          setGroupInitial({ group: account.category_id === null ? "" : String(account.category_id) });
          setGroupDialog("move");
        },
      },
    ],
  };
  const open = (id: number) => navigate(`/b/${encodeURIComponent(book)}/gl/accounts/${id}`);
  const openEntries = (id: number) => navigate(drillPath(book, "gl-entries", { account_ids: [id] }));
  const openNetEntries = (id: number) => navigate(drillPath(book, "gl-entries", { account_ids: [id], from, to }));

  const remove = async () => {
    if (!account) return;
    setBusy(true);
    try {
      await glApi.deleteAccount(book, account.id);
      setConfirm(false);
      setSelected(null);
      setReload((n) => n + 1);
    } catch (e) {
      setConfirm(false);
      if (e instanceof ApiError && (e.status === 409 || e.code === "Book.RecordInUse")) {
        setBlockFallback(e.message);
      } else {
        setError(e instanceof Error ? e.message : String(e));
      }
    } finally {
      setBusy(false);
    }
  };

  const blockCurrent = async () => {
    if (!account) return;
    setBusy(true);
    try {
      await glApi.updateAccount(book, account.id, {
        code: account.code,
        name: account.name,
        category_id: account.category_id,
        blocked: true,
        direct_posting: account.direct_posting,
        only_currency: account.only_currency,
        valuation: account.valuation,
        expected_version: account.version,
      });
      setBlockFallback(null);
      setReload((n) => n + 1);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
      setBlockFallback(null);
    } finally {
      setBusy(false);
    }
  };

  // BACKEND-GAP(field): Totaling, Gen. Posting Type, Gen. Bus./Prod. and VAT Bus./Prod. Posting Groups, Debit/Credit Amount (page 16).
  const columns: Column<ChartRow>[] = [
    {
      id: "code",
      header: "No.",
      width: 90,
      render: (r) =>
        r.kind === "account" ? (
          <Link className={s.link} onClick={() => open(r.account.id)}>
            {r.account.code}
          </Link>
        ) : null,
    },
    {
      id: "name",
      header: "Name",
      width: 260,
      indented: true,
      render: (r) => (r.kind === "account" ? r.account.name : r.name),
    },
    ...(localLang
      ? [
          {
            id: "local_name",
            header: `Name (${localLang.shortCode})`,
            width: 220,
            render: (r: ChartRow) => (r.kind === "account" ? tr.get(r.account.id, "name", localLang.tag) : ""),
          },
        ]
      : []),
    {
      id: "net",
      header: "Net Change",
      width: 130,
      align: "end",
      render: (r) =>
        r.kind === "account" ? (
          amountBlankZero(accountNet(r.account)) && (
            <Link className={s.link} onClick={() => openNetEntries(r.account.id)}>
              {amountBlankZero(accountNet(r.account))}
            </Link>
          )
        ) : (
          amountBlankZero(groupNet.get(r.key) ?? "0")
        ),
    },
    {
      id: "balance",
      header: "Balance",
      width: 130,
      align: "end",
      render: (r) =>
        r.kind === "account" ? (
          amountBlankZero(r.account.balance) && (
            <Link className={s.link} onClick={() => openEntries(r.account.id)}>
              {amountBlankZero(r.account.balance)}
            </Link>
          )
        ) : (
          amountBlankZero(r.total)
        ),
    },
    {
      id: "incbal",
      header: "Income/Balance",
      width: 135,
      render: (r) => {
        const c = r.kind === "account" ? r.account.class : r.accountClass;
        return c === "revenue" || c === "expense" ? "Income Statement" : "Balance Sheet";
      },
    },
    {
      id: "class",
      header: "Account Category",
      width: 140,
      render: (r) => categoryName(r.root),
    },
    {
      id: "category",
      header: "Account Subcategory",
      width: 200,
      render: (r) => (r.kind === "account" ? (r.account.category_name ?? "") : ""),
    },
    {
      id: "kind",
      header: "Account Type",
      width: 90,
      render: (r) => (r.kind === "account" ? label(r.account.kind) : "Heading"),
    },
    {
      id: "currency",
      header: "Currency Code",
      width: 110,
      render: (r) => (r.kind === "account" ? (r.account.only_currency ?? "") : ""),
    },
    {
      id: "direct",
      header: "Direct Posting",
      width: 70,
      render: (r) =>
        r.kind === "account" ? (
          <ReadOnlyCheck checked={r.account.direct_posting} label="Direct Posting" />
        ) : null,
    },
    {
      id: "blocked",
      header: "Blocked",
      width: 70,
      render: (r) =>
        r.kind === "account" ? <ReadOnlyCheck checked={r.account.blocked} label="Blocked" /> : null,
    },
  ];

  const factbox = account ? (
    <FactBoxPane>
      <FactBox title="G/L Account Details">
        <FactRows
          rows={[
            ["No.", account.code],
            ["Name", account.name],
            ["Category", label(account.class)],
            ["Subcategory", account.category_name || "—"],
            ["Direct Posting", account.direct_posting ? "Yes" : "No"],
            ["Currency", account.only_currency || "Any"],
            ["Status", <StatusBadge status={account.blocked ? "blocked" : "active"} />],
            ["Net Change", amountBlankZero(accountNet(account)) || "0.00"],
            ["Balance", amountBlankZero(account.balance) || "0.00"],
          ]}
        />
      </FactBox>
    </FactBoxPane>
  ) : undefined;

  return (
    <>
      <ListPage
        caption="Chart of Accounts"
        title="Chart of Accounts"
        onExportExcel={() => void reportsApi.chartOfAccountsFile(book, "xlsx").then(saveFile)}
        search={{ value: query, onChange: setQuery }}
        filterDefs={[
          { key: "from", label: "Date Filter From", kind: "date" },
          { key: "to", label: "Date Filter To", kind: "date" },
        ]}
        filters={dateFilter}
        onFiltersChange={setDateFilter}
        quick={[
          {
            label: "New",
            icon: <AddRegular />,
            onClick: newAccount,
          },
          { label: "Edit", icon: <EditRegular />, disabled: !account, onClick: () => account && open(account.id) },
          {
            label: "Delete",
            icon: <DeleteRegular />,
            disabled: !account || account.has_entries || busy,
            onClick: () => setConfirm(true),
          },
        ]}
        groups={withGroupTab(
          chartOfAccountsGroups(
            account ? () => openEntries(account.id) : undefined,
            () => navigate(`/b/${encodeURIComponent(book)}/gl/vouchers/drafts`),
            (path) => navigate(`/b/${encodeURIComponent(book)}/${path}`),
            account?.id,
            () => navigate(`/b/${encodeURIComponent(book)}/gl/rate-adjustments`),
            () => navigate(`/b/${encodeURIComponent(book)}/settings/gl-setup?run=close-income`),
            () => navigate(`/b/${encodeURIComponent(book)}/gl/account-categories`),
          ),
          groupActions,
        )}
        factbox={factbox}
        loading={loaded.loading && !loaded.data}
        error={loaded.error}
        onRetry={() => setReload((n) => n + 1)}
      >
        <ErrorBanner message={error} onDismiss={() => setError(null)} />
        <ErrorBanner message={netLoaded.error} />
        <DrillFilterBar
          filters={[dateRangeFilter(from, to) && `Date Filter ${dateRangeFilter(from, to)}`]}
          onClear={() => setDateFilter({})}
          clearLabel="Clear date filter"
        />
        <DataTable
          label="Chart of Accounts"
          layoutKey="gl.accounts"
          rows={rows}
          columns={columns}
          rowKey={(r) => r.key}
          selectedKey={current?.key ?? null}
          onSelect={(r) => setSelected(r.key)}
          onOpen={(r) => {
            if (r.kind === "account") open(r.account.id);
            else if (r.kind === "category") {
              const c = categories.find((x) => x.id === r.id);
              if (!c || c.system_generated) return;
              setSelected(r.key);
              setGroupInitial({ description: c.description, cash_flow: c.cash_flow ?? "", oie: c.other_income_expense });
              setGroupDialog("edit");
            }
          }}
          rowStrong={(r) => r.kind !== "account"}
          level={(r) => r.level}
          rowActions={(r) =>
            r.kind === "account"
              ? [
                  { label: "Edit", icon: <EditRegular />, onClick: () => open(r.account.id) },
                  {
                    label: "Ledger Entries",
                    icon: <TextBulletListSquareRegular />,
                    onClick: () => openEntries(r.account.id),
                  },
                  {
                    label: "Delete",
                    icon: <DeleteRegular />,
                    disabled: r.account.has_entries || busy,
                    onClick: () => {
                      setSelected(r.key);
                      setConfirm(true);
                    },
                  },
                ]
              : []
          }
        />
      </ListPage>
      <RecordDialog
        open={groupDialog !== null}
        title={
          groupDialog === "new"
            ? "New - G/L Account Group"
            : groupDialog === "edit"
              ? "Edit - G/L Account Group"
              : `Move to Group - ${account ? `${account.code} ${account.name}` : ""}`
        }
        editing={groupDialog !== "new"}
        initial={groupInitial}
        fields={
          groupDialog === "new"
            ? [
                { key: "description", label: "Description", required: true },
                {
                  key: "place",
                  label: "Position",
                  kind: "choice",
                  choices: cat
                    ? [
                        { value: "under", text: `Under ${cat.description}` },
                        { value: "after", text: `After ${cat.description}` },
                      ]
                    : [{ value: "under", text: `Under ${groupRow?.name ?? ""}` }],
                },
              ]
            : groupDialog === "edit"
              ? [
                  { key: "description", label: "Description", required: true },
                  { key: "cash_flow", label: "Additional Report Definition", kind: "choice", choices: cashFlow },
                  { key: "oie", label: "Other Income/Expense", kind: "bool" },
                ]
              : [
                  {
                    key: "group",
                    label: "Group",
                    kind: "choice",
                    choices: account
                      ? [
                          { value: "", text: categoryName(accountRoot(categories, account.class, account.category_id)) },
                          ...categoriesFor(categories, accountRoot(categories, account.class, account.category_id)).map((c) => ({
                            value: String(c.id),
                            text: c.description,
                          })),
                        ]
                      : [],
                  },
                ]
        }
        onClose={() => setGroupDialog(null)}
        onSave={async (f: Form) => {
          if (groupDialog === "new" && groupRow) {
            const at: NewCategoryAt = cat
              ? str(f, "place") === "after"
                ? { after: cat.id }
                : { last_child_of: { under: cat.id } }
              : { last_child_of: { root: groupRow.root } };
            const made = await setupApi.createCategory(book, at, str(f, "description"));
            setSelected(`c${made.id}`);
          } else if (groupDialog === "edit" && cat) {
            await setupApi.updateCategory(book, cat.id, {
              description: str(f, "description"),
              cash_flow: opt(f, "cash_flow"),
              other_income_expense: bool(f, "oie"),
              place: null,
              shift: null,
            });
          } else if (groupDialog === "move" && account) {
            const g = str(f, "group");
            await moveAccount(account, g === "" ? null : Number(g));
          }
          setGroupDialog(null);
          refresh();
        }}
      />
      <ConfirmDialog
        open={groupDeleting}
        title="Delete - G/L Account Group"
        busy={busy}
        onYes={() => {
          setGroupDeleting(false);
          if (!cat) return;
          const up: CategoryPlace = cat.under !== null ? { under: cat.under } : { root: cat.root ?? "" };
          void runGroup(async () => {
            for (const c of childCats)
              await setupApi.updateCategory(book, c.id, {
                description: c.description,
                cash_flow: c.cash_flow,
                other_income_expense: c.other_income_expense,
                place: up,
                shift: null,
              });
            for (const a of childAccounts) await moveAccount(a, cat.under);
            await setupApi.deleteCategory(book, cat.id);
            setSelected(parentCat ? `c${parentCat.id}` : null);
          });
        }}
        onNo={() => setGroupDeleting(false)}
      >
        {catHasContent
          ? `Do you want to delete the group ${cat?.description ?? ""}? Its ${contentText} will move up to ${parentName}.`
          : `Do you want to delete the group ${cat?.description ?? ""}?`}
      </ConfirmDialog>
      <ConfirmDialog
        open={confirm}
        title="Delete"
        busy={busy}
        onYes={() => void remove()}
        onNo={() => setConfirm(false)}
      >
        {account ? `Do you want to delete account ${account.code} ${account.name}?` : ""}
      </ConfirmDialog>
      <ConfirmDialog
        open={blockFallback !== null}
        title="Cannot Delete Account — Block Instead?"
        busy={busy}
        yesLabel="Block"
        noLabel="Cancel"
        onYes={() => void blockCurrent()}
        onNo={() => setBlockFallback(null)}
      >
        {blockFallback || "This account is in use and cannot be deleted. Block it instead?"}
      </ConfirmDialog>
    </>
  );
}

function withGroupTab(groups: ActionGroup[], group: ActionGroup): ActionGroup[] {
  const at = groups.findIndex((g) => g.label === "Home") + 1;
  return [...groups.slice(0, at), group, ...groups.slice(at)];
}
