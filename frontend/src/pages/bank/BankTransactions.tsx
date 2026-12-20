import { useMemo, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import {
  Badge,
  Link,
  MessageBar,
  MessageBarBody,
  Text,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import {
  AddRegular,
  ArrowSwapRegular,
  BookOpenRegular,
  MoneyHandRegular,
  ReceiptMoneyRegular,
} from "@fluentui/react-icons";
import { bankApi, type BankAccountDraftRow, type BankEntry } from "../../api/bank";
import { glApi } from "../../api/gl";
import { amount, money, date } from "../../lib/format";
import { today } from "../../lib/period";
import { useLoad } from "../../lib/useLoad";
import { useSession } from "../../session";
import { ListPage } from "../../templates/ListPage";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { ChoiceField } from "../../templates/parts/Field";
import { useWithdrawn } from "../../templates/parts/Withdrawn";
import { RecordDialog, str, type Form } from "../settings/SetupList";
import { useDeletePosted } from "../gl/DeletePostedDialog";
import { ReadOnlyCheck } from "../../templates/parts/Cells";

const useStyles = makeStyles({
  bar: {
    display: "grid",
    gridTemplateColumns: "minmax(260px, 420px) 1fr",
    columnGap: tokens.spacingHorizontalXXL,
    rowGap: tokens.spacingVerticalS,
    alignItems: "center",
    paddingTop: tokens.spacingVerticalM,
    paddingBottom: tokens.spacingVerticalM,
    "@media (max-width: 960px)": {
      gridTemplateColumns: "1fr",
    },
  },
  balance: {
    display: "flex",
    alignItems: "baseline",
    justifyContent: "flex-end",
    columnGap: tokens.spacingHorizontalS,
  },
  balanceValue: {
    fontSize: tokens.fontSizeBase500,
    fontWeight: tokens.fontWeightSemibold,
    fontVariantNumeric: "tabular-nums",
  },
  link: { fontWeight: "inherit" },
});

interface UnifiedRow {
  key: string;
  source: "draft" | "posted";
  date: string;
  docNo: string;
  type: string;
  description: string;
  deposit: string;
  withdrawal: string;
  status: string;
  reconciled: boolean;
  muted: boolean;
  tx: string | null;
  reverses: string | null;
  reversedBy: string | null;
  onOpen: () => void;
}

export function BankTransactionsPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const { bookPreferences } = useSession();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const [tick, setTick] = useState(0);
  const accountsLoaded = useLoad(() => bankApi.accounts(book), [book, tick]);
  const accounts = accountsLoaded.data ?? [];
  const [pickedBankId, setPickedBankId] = useState<number | null>(null);
  const bankId = pickedBankId ?? accounts.find((a) => !a.blocked)?.id ?? accounts[0]?.id ?? null;
  const currentBank = accounts.find((a) => a.id === bankId) ?? null;

  const withdrawn = useWithdrawn("bank.transactions");
  const dataLoaded = useLoad(
    () =>
      bankId
        ? Promise.all([
            bankApi.accountDrafts(book, bankId).catch(() => [] as BankAccountDraftRow[]),
            bankApi.entries(book, { bank_account_id: bankId, hide_withdrawn: withdrawn.query.hide_withdrawn }),
          ])
        : Promise.resolve([[] as BankAccountDraftRow[], [] as BankEntry[]] as const),
    [book, bankId, tick, withdrawn.show],
  );

  const [drafts, entries] = dataLoaded.data ?? [[], []];
  const [query, setQuery] = useState("");
  const [activeView, setActiveView] = useState("all");
  const [selected, setSelected] = useState<string | null>(null);
  const [transferOpen, setTransferOpen] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const unified: UnifiedRow[] = useMemo(() => {
    const draftRows: UnifiedRow[] = drafts.map((d) => {
      const isReceipt = d.draft_kind === "receipt_voucher";
      const isPayment = d.draft_kind === "payment_voucher";
      const onOpen = () => {
        if (isReceipt) navigate(`${bookPath}/sales/receipts/${d.id}`);
        else if (isPayment) navigate(`${bookPath}/purchases/payments/${d.id}`);
        else navigate(`${bookPath}/gl/vouchers/drafts/${d.id}`);
      };
      return {
        key: `draft:${d.draft_kind}:${d.id}`,
        source: "draft",
        date: d.posting_date,
        docNo: d.document_no || `DRAFT-${d.id}`,
        type: isReceipt ? "Customer Receipt" : isPayment ? "Vendor Payment" : "Journal Voucher",
        description: d.description,
        deposit: isReceipt ? amount(d.amount) : "",
        withdrawal: isPayment ? amount(d.amount) : "",
        status: "Draft",
        reconciled: false,
        muted: false,
        tx: null,
        reverses: null,
        reversedBy: null,
        onOpen,
      };
    });

    const entryRows: UnifiedRow[] = entries.map((e) => {
      const txPath =
        "kernel" in e.gl_tx ? `TX-${e.gl_tx.kernel}` : `P-${e.gl_tx.parallel_only}`;
      return {
        key: `entry:${e.entry_no}`,
        source: "posted",
        date: e.posting_date,
        docNo: e.document_no,
        type: e.side === "debit" ? "Deposit" : "Withdrawal",
        description: e.memo,
        deposit: e.side === "debit" ? amount(e.amount.amount, e.amount.currency) : "",
        withdrawal: e.side === "credit" ? amount(e.amount.amount, e.amount.currency) : "",
        status: e.reversed_by !== null ? "Reversed" : e.reverses !== null ? "Reversal" : "Posted",
        reconciled: e.reconciled_by !== null,
        muted: e.reversed_by !== null || e.reverses !== null,
        tx: txPath,
        reverses: e.reverses === null ? null : `entry:${e.reverses}`,
        reversedBy: e.reversed_by === null ? null : `entry:${e.reversed_by}`,
        onOpen: () => navigate(`${bookPath}/gl/vouchers/${txPath}`),
      };
    });

    return [...draftRows, ...entryRows].sort(
      (a, b) => b.date.localeCompare(a.date) || (a.source === "draft" ? -1 : 1),
    );
  }, [drafts, entries, bookPath, navigate]);

  const del = useDeletePosted(book);
  const deleteBlock = (r: UnifiedRow) =>
    r.reversedBy !== null ? "This entry has already been reversed." : r.reverses !== null ? "This entry is itself a reversal." : null;
  const q = query.trim().toLowerCase();
  const rows = unified.filter((r) => {
    if (activeView === "drafts" && r.source !== "draft") return false;
    if (activeView === "posted" && r.source !== "posted") return false;
    if (activeView === "unreconciled" && (r.source !== "posted" || r.reconciled || r.muted)) return false;
    if (!q) return true;
    return `${r.docNo} ${r.type} ${r.description}`.toLowerCase().includes(q);
  });

  const current = rows.find((r) => r.key === selected) ?? rows[0] ?? null;

  const columns: Column<UnifiedRow>[] = [
    {
      id: "doc",
      header: "Document No.",
      width: 140,
      sortValue: (r) => r.docNo,
      render: (r) => (
        <Link className={s.link} onClick={r.onOpen}>
          {r.docNo}
        </Link>
      ),
    },
    { id: "date", header: "Posting Date", width: 105, sortValue: (r) => r.date, render: (r) => date(r.date) },
    { id: "type", header: "Type", width: 140, sortValue: (r) => r.type, render: (r) => r.type },
    { id: "desc", header: "Description", width: 260, render: (r) => r.description },
    { id: "in", header: "Deposit (+)", width: 120, align: "end", render: (r) => r.deposit },
    { id: "out", header: "Withdrawal (−)", width: 120, align: "end", render: (r) => r.withdrawal },
    {
      id: "status",
      header: "Status",
      width: 100,
      sortValue: (r) => r.status,
      render: (r) => (
        <Badge
          appearance="tint"
          color={r.status === "Draft" ? "warning" : r.status === "Reversed" || r.status === "Reversal" ? "subtle" : "success"}
        >
          {r.status}
        </Badge>
      ),
    },
    {
      id: "recon",
      header: "Reconciled",
      width: 85,
      render: (r) => <ReadOnlyCheck checked={r.reconciled} label="Reconciled" />,
    },
  ];

  const newOtherVoucher = async () => {
    if (bankId === null) return;
    try {
      const d = await glApi.createDraft(book);
      try {
        await glApi.saveDraft(book, d.id, {
          document_no: d.document_no,
          posting_date: d.posting_date,
          description: d.description,
          lines: [
            { line_no: 1, account_type: "bank_account", account_id: bankId, description: "", debit: "", credit: "" },
          ],
          expected_version: d.version,
        });
      } catch (e) {
        await glApi.deleteDraft(book, d.id).catch(() => undefined);
        throw e;
      }
      navigate(`${bookPath}/gl/vouchers/drafts/${d.id}`);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    }
  };

  const otherBanks = accounts.filter((a) => !a.blocked && a.id !== bankId);

  return (
    <ListPage
      caption="Bank Transactions"
      title="Bank Transactions"
      pageKey="bank.transactions"
      views={[
        { id: "all", label: "All" },
        { id: "drafts", label: "Open Drafts" },
        { id: "posted", label: "Posted" },
        { id: "unreconciled", label: "Unreconciled" },
      ]}
      activeView={activeView}
      onSelectView={setActiveView}
      search={{ value: query, onChange: setQuery }}
      quick={[
        {
          label: "New",
          icon: <AddRegular />,
          disabled: !currentBank,
          onClick: () => undefined,
          menu: [
            {
              label: "Customer Receipt",
              icon: <ReceiptMoneyRegular />,
              onClick: () => navigate(`${bookPath}/sales/receipts/new?bank=${bankId}`),
            },
            {
              label: "Vendor Payment",
              icon: <MoneyHandRegular />,
              onClick: () => navigate(`${bookPath}/purchases/payments/new?bank=${bankId}`),
            },
            {
              label: "Other Receipt / Expense",
              icon: <BookOpenRegular />,
              onClick: () => void newOtherVoucher(),

            },
            {
              label: "Bank Transfer...",
              icon: <ArrowSwapRegular />,
              disabled: otherBanks.length === 0,
              onClick: () => setTransferOpen(true),
            },
          ],
        },
        del.action(current?.tx, current?.docNo, current ? deleteBlock(current) : null),
        withdrawn.action,
      ]}
      loading={(accountsLoaded.loading && !accountsLoaded.data) || (dataLoaded.loading && !dataLoaded.data)}
      error={accountsLoaded.error ?? dataLoaded.error}
    >
      {error && (
        <MessageBar intent="error">
          <MessageBarBody>{error}</MessageBarBody>
        </MessageBar>
      )}
      {accounts.length > 0 && (
        <div className={s.bar}>
          <ChoiceField
            label="Bank Account"
            value={bankId !== null ? String(bankId) : ""}
            choices={accounts.map((a) => ({ value: String(a.id), text: `${a.code} · ${a.name} (${a.currency})` }))}
            onChange={(v) => setPickedBankId(Number(v))}
          />
          {currentBank && (
            <div className={s.balance}>
              <Text size={200}>Book Balance:</Text>
              <Text className={s.balanceValue}>
                {money(currentBank.book_balance.amount, currentBank.book_balance.currency)}
              </Text>
            </div>
          )}
        </div>
      )}
      <DataTable
        label="Bank Transactions"
        layoutKey="bank.transactions"
        rows={rows}
        columns={columns}
        rowKey={(r) => r.key}
        selectedKey={current?.key ?? null}
        onSelect={(r) => setSelected(r.key)}
        rowMuted={(r) => r.muted}
        rowActions={(r) => (r.source === "posted" ? [del.action(r.tx, r.docNo, deleteBlock(r))] : [])}
      />
      {del.dialog}

      <RecordDialog
        open={transferOpen && currentBank !== null}
        title="Bank Transfer"
        editing={false}
        initial={{
          to_bank: otherBanks[0] ? String(otherBanks[0].id) : "",
          document_no: "",
          posting_date: bookPreferences?.work_date ?? today(),
          amount: "",
          description: "",
        }}
        fields={[
          {
            key: "to_bank",
            label: "To Bank Account",
            kind: "choice",
            required: true,
            choices: otherBanks.map((b) => ({ value: String(b.id), text: `${b.code} · ${b.name} (${b.currency})` })),
          },
          { key: "document_no", label: "Document No.", required: true },
          { key: "posting_date", label: "Posting Date", kind: "date", required: true },
          { key: "amount", label: `Amount (${currentBank?.currency ?? ""})`, kind: "decimal", required: true },
          { key: "description", label: "Description" },
        ]}
        onClose={() => setTransferOpen(false)}
        onSave={async (f: Form) => {
          if (!currentBank) return;
          const dest = otherBanks.find((b) => String(b.id) === str(f, "to_bank"));
          if (!dest) throw new Error("Choose a destination bank account.");
          const amt = str(f, "amount");
          await bankApi.transfer(book, {
            from_bank: currentBank.id,
            to_bank: dest.id,
            document_no: str(f, "document_no"),
            external_document_no: null,
            reason: null,
            posting_date: str(f, "posting_date"),
            document_date: str(f, "posting_date"),
            from_amount: { amount: amt, currency: currentBank.currency },
            from_base: "translate",
            to_amount: { amount: amt, currency: dest.currency },
            to_base: "translate",
            dimensions: [],
            description: str(f, "description") || `Transfer ${currentBank.code} → ${dest.code}`,
            memo: str(f, "description"),
          });
          setTransferOpen(false);
          setError(null);
          setTick((n) => n + 1);
        }}
      />
    </ListPage>
  );
}
