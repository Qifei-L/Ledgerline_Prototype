import { useMemo, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import {
  Badge,
  Button,
  Link,
  MessageBar,
  MessageBarBody,
  Text,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import {
  AddRegular,
  CheckmarkCircleRegular,
  DeleteRegular,
  EditRegular,
} from "@fluentui/react-icons";
import { glApi } from "../../api/gl";
import {
  glAdvancedApi,
  recurringLineAmount,
  type AllocationBasisKind,
  type RecurringAmount,
  type RecurringMethod,
  type RecurringVoucherView,
} from "../../api/glAdvanced";
import { sumDecimals, isDecimal } from "../../lib/decimal";
import { amount, date, label } from "../../lib/format";
import { today } from "../../lib/period";
import { useLoad } from "../../lib/useLoad";
import { txText } from "../../lib/voucher";
import { ListPage } from "../../templates/ListPage";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { CellChoice, CellLookup, CellText } from "../../templates/parts/Cells";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { ChoiceField, FieldGrid, TextField } from "../../templates/parts/Field";

const useStyles = makeStyles({
  body: { display: "flex", flexDirection: "column", rowGap: tokens.spacingVerticalM, minWidth: 0 },
  lineBar: { display: "flex", alignItems: "center", justifyContent: "space-between", gap: tokens.spacingHorizontalS },
  err: { whiteSpace: "normal", overflowWrap: "anywhere" },
  allocActions: { display: "flex", justifyContent: "flex-end", columnGap: tokens.spacingHorizontalS },
});

const METHODS: { value: RecurringMethod; text: string }[] = [
  { value: "fixed", text: "F Fixed" },
  { value: "variable", text: "V Variable" },
  { value: "reversing_fixed", text: "RF Reversing Fixed" },
  { value: "reversing_variable", text: "RV Reversing Variable" },
  { value: "balance", text: "B Balance" },
  { value: "reversing_balance", text: "RB Reversing Balance" },
  { value: "balance_by_dimension", text: "BD Balance by Dimension" },
  { value: "reversing_balance_by_dimension", text: "RBD Reversing Balance by Dimension" },
];

interface AllocDraft {
  key: number;
  accountId: number | null;
  quantity: string;
  percent: string;
  amount: string;
  dimensions: string;
}

interface RecLineDraft {
  key: number;
  accountId: number | null;
  memo: string;
  currency: string;
  debit: string;
  credit: string;
  dimensions: string;
  dimensionFilters: string;
  allocations: AllocDraft[];
}

const REVERSING: RecurringMethod[] = [
  "reversing_fixed",
  "reversing_variable",
  "reversing_balance",
  "reversing_balance_by_dimension",
];
const BALANCE: RecurringMethod[] = [
  "balance",
  "reversing_balance",
  "balance_by_dimension",
  "reversing_balance_by_dimension",
];
const BY_DIMENSION: RecurringMethod[] = ["balance_by_dimension", "reversing_balance_by_dimension"];

const dimsText = (dims: [string, string][] | null | undefined) => (dims ?? []).map(([d, v]) => `${d}:${v}`).join(", ");

function parseDimsText(text: string, what: string): [string, string][] {
  return text
    .split(",")
    .map((p) => p.trim())
    .filter((p) => p !== "")
    .map((p) => {
      const at = p.indexOf(":");
      if (at <= 0 || at === p.length - 1) throw new Error(`${what} must be written as CODE:VALUE, e.g. DEPARTMENT:SALES.`);
      return [p.slice(0, at).trim().toUpperCase(), p.slice(at + 1).trim().toUpperCase()] as [string, string];
    });
}

const amountCurrency = (a: RecurringAmount) => (typeof a === "string" ? "" : (a.currency ?? ""));

const newLine = (key: number): RecLineDraft => ({
  key,
  accountId: null,
  memo: "",
  currency: "",
  debit: "",
  credit: "",
  dimensions: "",
  dimensionFilters: "",
  allocations: [],
});

const newAlloc = (key: number): AllocDraft => ({ key, accountId: null, quantity: "", percent: "", amount: "", dimensions: "" });

export function RecurringVouchersPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const [tick, setTick] = useState(0);
  const loaded = useLoad(
    () =>
      Promise.all([
        glAdvancedApi.recurringVouchers(book),
        glApi.accounts(book),
        glApi.currencies(book).catch(() => null),
      ]),
    [book, tick],
  );
  const [vouchers, accounts, currencies] = loaded.data ?? [[], [], null];
  const baseCurrency = currencies?.base_currency ?? "";
  const currencyChoices = [
    { value: "", text: baseCurrency ? `${baseCurrency} (base)` : "" },
    ...(currencies?.currencies ?? []).map((c) => ({ value: c.code, text: c.code })),
  ];
  const accountById = useMemo(() => new Map(accounts.map((a) => [a.id, a])), [accounts]);
  const postableOptions = useMemo(
    () =>
      accounts
        .filter((a) => a.kind === "posting" && !a.blocked && a.direct_posting)
        .map((a) => ({ id: a.id, code: a.code, name: a.name })),
    [accounts],
  );

  const [query, setQuery] = useState("");
  const [selected, setSelected] = useState<number | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [info, setInfo] = useState<string | null>(null);
  const [posting, setPosting] = useState<RecurringVoucherView | null>(null);
  const [deleting, setDeleting] = useState<RecurringVoucherView | null>(null);
  const [editorError, setEditorError] = useState<string | null>(null);
  const [allocLine, setAllocLine] = useState<{ key: number; rows: AllocDraft[] } | null>(null);
  const [editing, setEditing] = useState<{
    id: number | null;
    document_no: string;
    description: string;
    method: RecurringMethod;
    frequency: string;
    posting_date: string;
    expiration_date: string;
    reverse_date_formula: string;
    lines: RecLineDraft[];
  } | null>(null);

  const q = query.trim().toLowerCase();
  const rows = vouchers.filter(
    (v) => q === "" || v.document_no.toLowerCase().includes(q) || v.description.toLowerCase().includes(q),
  );
  const current = rows.find((v) => v.id === selected) ?? rows[0] ?? null;

  const openEditor = (v: RecurringVoucherView | null) => {
    setEditorError(null);
    if (!v) {
      setEditing({
        id: null,
        document_no: "",
        description: "",
        method: "fixed",
        frequency: "1M",
        posting_date: today(),
        expiration_date: "",
        reverse_date_formula: "",
        lines: [newLine(1), newLine(2)],
      });
      return;
    }
    setEditing({
      id: v.id,
      document_no: v.document_no,
      description: v.description,
      method: v.method,
      frequency: v.frequency,
      posting_date: v.posting_date,
      expiration_date: v.expiration_date ?? "",
      reverse_date_formula: v.reverse_date_formula ?? "",
      lines: v.lines.map((l, idx) => {
        const cur = l.currency ?? amountCurrency(l.amount);
        const zero = /^-?0*(\.0*)?$/.test(recurringLineAmount(l.amount).trim());
        return {
          key: idx + 1,
          accountId: l.account,
          memo: l.memo,
          currency: cur === baseCurrency ? "" : cur,
          debit: l.side === "debit" && !zero ? recurringLineAmount(l.amount) : "",
          credit: l.side === "credit" && !zero ? recurringLineAmount(l.amount) : "",
          dimensions: dimsText(l.dimensions),
          dimensionFilters: dimsText(l.dimension_filters),
          allocations: (l.allocations ?? []).map((a, n) => ({
            key: n + 1,
            accountId: a.account,
            quantity: a.basis.by === "quantity" ? a.basis.value : "",
            percent: a.basis.by === "percent" ? a.basis.value : "",
            amount: a.basis.by === "amount" ? a.basis.value : "",
            dimensions: dimsText(a.dimensions),
          })),
        };
      }),
    });
  };

  const saveEditor = async () => {
    if (!editing) return;
    setBusy(true);
    setEditorError(null);
    try {
      const balanceMethod = BALANCE.includes(editing.method);
      const lines = editing.lines
        .filter((l) => l.accountId !== null || l.debit.trim() !== "" || l.credit.trim() !== "" || l.allocations.length > 0)
        .map((l) => {
          const acct = l.accountId ? accountById.get(l.accountId) : undefined;
          if (!acct) throw new Error("Choose a G/L account for every populated line.");
          const hasDr = l.debit.trim() !== "" && l.debit.trim() !== "0";
          const hasCr = l.credit.trim() !== "" && l.credit.trim() !== "0";
          if (hasDr && hasCr) throw new Error("A line cannot have both Debit and Credit amounts.");
          if (balanceMethod) {
            if (hasDr || hasCr) throw new Error("With a Balance recurring method the lines have no amount; the balance of the account is allocated.");
            if (l.allocations.length === 0) throw new Error(`Line ${acct.code}: a Balance recurring method needs allocations.`);
          } else if (!hasDr && !hasCr) throw new Error("Enter either a Debit or Credit amount on each line.");
          const amt = balanceMethod ? "0" : (hasDr ? l.debit : l.credit).trim();
          if (!isDecimal(amt)) throw new Error("Amounts must be valid decimals.");
          const allocations = l.allocations
            .filter((a) => a.accountId !== null || a.quantity.trim() || a.percent.trim() || a.amount.trim())
            .map((a) => {
              const to = a.accountId ? accountById.get(a.accountId) : undefined;
              if (!to) throw new Error(`Line ${acct.code}: choose a G/L account for every allocation.`);
              const by: AllocationBasisKind = a.percent.trim() ? "percent" : a.quantity.trim() ? "quantity" : "amount";
              const value = (by === "percent" ? a.percent : by === "quantity" ? a.quantity : a.amount).trim();
              if (!isDecimal(value)) throw new Error(`Line ${acct.code}: enter an Allocation Quantity, Allocation % or Amount for allocation ${to.code}.`);
              return { account_code: to.code, dimensions: parseDimsText(a.dimensions, "Allocation dimensions"), basis: { by, value } };
            });
          return {
            account_code: acct.code,
            side: (hasCr ? "credit" : "debit") as "debit" | "credit",
            amount: amt,
            currency: l.currency || null,
            memo: l.memo.trim(),
            dimensions: parseDimsText(l.dimensions, "Dimensions"),
            dimension_filters: BY_DIMENSION.includes(editing.method) ? parseDimsText(l.dimensionFilters, "Dimension filters") : null,
            allocations: allocations.length > 0 ? allocations : null,
          };
        });
      if (lines.length < (balanceMethod ? 1 : 2)) throw new Error("Enter at least two balanced lines.");
      const body = {
        document_no: editing.document_no.trim(),
        description: editing.description.trim(),
        method: editing.method,
        frequency: editing.frequency.trim(),
        posting_date: editing.posting_date,
        expiration_date: editing.expiration_date.trim() || null,
        reverse_date_formula: REVERSING.includes(editing.method) ? editing.reverse_date_formula.trim() || null : null,
        lines,
      };
      if (editing.id === null) await glAdvancedApi.createRecurringVoucher(book, body);
      else await glAdvancedApi.updateRecurringVoucher(book, editing.id, body);
      setEditing(null);
      setTick((t) => t + 1);
    } catch (e) {
      setEditorError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  const applyAlloc = () => {
    if (!allocLine || !editing) return;
    const kept = allocLine.rows.filter(
      (a) => a.accountId !== null || a.quantity.trim() || a.percent.trim() || a.amount.trim() || a.dimensions.trim(),
    );
    setEditing({
      ...editing,
      lines: editing.lines.map((x) => (x.key === allocLine.key ? { ...x, allocations: kept } : x)),
    });
    setAllocLine(null);
  };

  const debitTotal = editing ? sumDecimals(editing.lines.map((l) => (isDecimal(l.debit) ? l.debit : "0"))) : "0";
  const creditTotal = editing ? sumDecimals(editing.lines.map((l) => (isDecimal(l.credit) ? l.credit : "0"))) : "0";

  const columns: Column<RecurringVoucherView>[] = [
    { id: "doc", header: "Document No.", width: 130, render: (r) => r.document_no },
    { id: "desc", header: "Description", width: 220, render: (r) => r.description },
    {
      id: "method",
      header: "Recurring Method",
      width: 150,
      render: (r) => <Badge appearance="tint" color="brand">{label(r.method)}</Badge>,
    },
    { id: "freq", header: "Recurring Frequency", width: 100, render: (r) => r.frequency },
    { id: "next", header: "Next Posting Date", width: 120, render: (r) => date(r.posting_date) },
    { id: "exp", header: "Expiration Date", width: 120, render: (r) => date(r.expiration_date) },
    {
      id: "amt",
      header: "Amount",
      width: 130,
      align: "end",
      render: (r) =>
        amount(sumDecimals(r.lines.filter((l) => l.side === "debit").map((l) => recurringLineAmount(l.amount)))),
    },
    { id: "n", header: "Lines", width: 70, align: "end", render: (r) => String(r.lines.length) },
  ];

  return (
    <>
      <ListPage
        caption="Recurring General Journals"
        title="Recurring General Journals"
        search={{ value: query, onChange: setQuery }}
        quick={[
          { label: "New", icon: <AddRegular />, onClick: () => openEditor(null) },
          { label: "Edit", icon: <EditRegular />, disabled: !current, onClick: () => current && openEditor(current) },
          { label: "Delete", icon: <DeleteRegular />, disabled: !current || busy, onClick: () => current && setDeleting(current) },
        ]}
        groups={[
          {
            label: "Post",
            actions: [
              {
                label: "Post",
                icon: <CheckmarkCircleRegular />,
                disabled: !current || busy,
                onClick: () => current && setPosting(current),
              },
            ],
          },
        ]}
        loading={loaded.loading && !loaded.data}
        error={loaded.error}
      >
        {error && (
          <MessageBar intent="error">
            <MessageBarBody>{error}</MessageBarBody>
          </MessageBar>
        )}
        {info && (
          <MessageBar intent="success">
            <MessageBarBody>{info}</MessageBarBody>
          </MessageBar>
        )}
        <DataTable
          label="Recurring General Journals"
          rows={rows}
          columns={columns}
          rowKey={(r) => r.id}
          selectedKey={current?.id ?? null}
          onSelect={(r) => setSelected(r.id)}
        />
      </ListPage>

      <ConfirmDialog
        open={editing !== null}
        wide
        title={editing?.id === null ? "New Recurring General Journal" : `Edit Recurring Journal — ${editing?.document_no ?? ""}`}
        busy={busy}
        yesLabel="Save"
        noLabel="Cancel"
        canConfirm={Boolean(
          allocLine === null && editing && editing.document_no.trim() && editing.frequency.trim() && editing.posting_date,
        )}
        onYes={() => void saveEditor()}
        onNo={() => {
          setAllocLine(null);
          setEditing(null);
        }}
      >
        {editing && (
          <div className={s.body}>
            {editorError && (
              <MessageBar intent="error">
                <MessageBarBody className={s.err}>{editorError}</MessageBarBody>
              </MessageBar>
            )}
            <FieldGrid
              left={
                <>
                  <TextField
                    label="Document No."
                    required
                    value={editing.document_no}
                    onChange={(v) => setEditing({ ...editing, document_no: v })}
                  />
                  <TextField
                    label="Description"
                    value={editing.description}
                    onChange={(v) => setEditing({ ...editing, description: v })}
                  />
                  <ChoiceField
                    label="Recurring Method"
                    value={editing.method}
                    choices={METHODS}
                    onChange={(v) => setEditing({ ...editing, method: v as RecurringMethod })}
                  />
                </>
              }
              right={
                <>
                  <TextField
                    label="Recurring Frequency"
                    required
                    placeholder="e.g. 1M, 1Q, 1Y"
                    value={editing.frequency}
                    onChange={(v) => setEditing({ ...editing, frequency: v })}
                  />
                  <TextField
                    label="Next Posting Date"
                    required
                    type="date"
                    value={editing.posting_date}
                    onChange={(v) => setEditing({ ...editing, posting_date: v })}
                  />
                  <TextField
                    label="Expiration Date"
                    type="date"
                    value={editing.expiration_date}
                    onChange={(v) => setEditing({ ...editing, expiration_date: v })}
                  />
                  {REVERSING.includes(editing.method) && (
                    <TextField
                      label="Reverse Date Calculation"
                      placeholder="e.g. 1D"
                      value={editing.reverse_date_formula}
                      onChange={(v) => setEditing({ ...editing, reverse_date_formula: v })}
                    />
                  )}
                </>
              }
            />
            <div className={s.lineBar}>
              <Text weight="semibold">
                Lines — Debit: {amount(debitTotal)} · Credit: {amount(creditTotal)}
              </Text>
              <Button
                size="small"
                icon={<AddRegular />}
                onClick={() =>
                  setEditing({
                    ...editing,
                    lines: [...editing.lines, newLine(Math.max(0, ...editing.lines.map((l) => l.key)) + 1)],
                  })
                }
              >
                Add Line
              </Button>
            </div>
            <DataTable
              label="Recurring Lines"
              rows={editing.lines}
              rowKey={(l) => l.key}
              columns={[
                {
                  id: "acct",
                  header: "G/L Account",
                  width: 170,
                  render: (l) => (
                    <CellLookup
                      label="G/L Account"
                      options={postableOptions}
                      value={l.accountId}
                      onPick={(id) =>
                        setEditing({
                          ...editing,
                          lines: editing.lines.map((x) => (x.key === l.key ? { ...x, accountId: Number(id) } : x)),
                        })
                      }
                    />
                  ),
                },
                {
                  id: "memo",
                  header: "Description",
                  width: 130,
                  render: (l) => (
                    <CellText
                      label="Description"
                      value={l.memo}
                      onChange={(v) =>
                        setEditing({
                          ...editing,
                          lines: editing.lines.map((x) => (x.key === l.key ? { ...x, memo: v } : x)),
                        })
                      }
                    />
                  ),
                },
                {
                  id: "cur",
                  header: "Currency Code",
                  width: 90,
                  render: (l) => (
                    <CellChoice
                      label="Currency Code"
                      value={l.currency}
                      choices={currencyChoices}
                      onChange={(v) =>
                        setEditing({
                          ...editing,
                          lines: editing.lines.map((x) => (x.key === l.key ? { ...x, currency: v } : x)),
                        })
                      }
                    />
                  ),
                },
                {
                  id: "dr",
                  header: "Debit Amount",
                  width: 100,
                  align: "end",
                  render: (l) => (
                    <CellText
                      label="Debit Amount"
                      amount
                      value={l.debit}
                      onChange={(v) =>
                        setEditing({
                          ...editing,
                          lines: editing.lines.map((x) => (x.key === l.key ? { ...x, debit: v, credit: v.trim() ? "" : x.credit } : x)),
                        })
                      }
                    />
                  ),
                },
                {
                  id: "cr",
                  header: "Credit Amount",
                  width: 100,
                  align: "end",
                  render: (l) => (
                    <CellText
                      label="Credit Amount"
                      amount
                      value={l.credit}
                      onChange={(v) =>
                        setEditing({
                          ...editing,
                          lines: editing.lines.map((x) => (x.key === l.key ? { ...x, credit: v, debit: v.trim() ? "" : x.debit } : x)),
                        })
                      }
                    />
                  ),
                },
                {
                  id: "dims",
                  header: "Dimensions",
                  width: 120,
                  render: (l) => (
                    <CellText
                      label="Dimensions"
                      value={l.dimensions}
                      onChange={(v) =>
                        setEditing({
                          ...editing,
                          lines: editing.lines.map((x) => (x.key === l.key ? { ...x, dimensions: v } : x)),
                        })
                      }
                    />
                  ),
                },
                ...(BY_DIMENSION.includes(editing.method)
                  ? [
                      {
                        id: "dimfilter",
                        header: "Dimension Filters",
                        width: 120,
                        render: (l: RecLineDraft) => (
                          <CellText
                            label="Dimension Filters"
                            value={l.dimensionFilters}
                            onChange={(v) =>
                              setEditing({
                                ...editing,
                                lines: editing.lines.map((x) => (x.key === l.key ? { ...x, dimensionFilters: v } : x)),
                              })
                            }
                          />
                        ),
                      },
                    ]
                  : []),
                {
                  id: "alloc",
                  header: "Allocations",
                  width: 80,
                  render: (l) => (
                    <Link
                      aria-label={`Allocations ${l.key}`}
                      onClick={() =>
                        setAllocLine({ key: l.key, rows: l.allocations.length > 0 ? l.allocations : [newAlloc(1)] })
                      }
                    >
                      {l.allocations.length > 0 ? String(l.allocations.length) : "Add..."}
                    </Link>
                  ),
                },
                {
                  id: "del",
                  header: "",
                  width: 44,
                  render: (l) => (
                    <Button
                      size="small"
                      appearance="subtle"
                      aria-label="Remove line"
                      icon={<DeleteRegular />}
                      disabled={editing.lines.length <= 2}
                      onClick={() => setEditing({ ...editing, lines: editing.lines.filter((x) => x.key !== l.key) })}
                    />
                  ),
                },
              ]}
            />
            {allocLine && (
              <section className={s.body} aria-label="Allocations">
                <div className={s.lineBar}>
                  <Text weight="semibold">
                    {`Allocations - Line ${editing.lines.findIndex((x) => x.key === allocLine.key) + 1} · Allocation %: ${sumDecimals(allocLine.rows.map((a) => (isDecimal(a.percent) ? a.percent : "0")))}`}
                  </Text>
                  <Button
                    size="small"
                    icon={<AddRegular />}
                    onClick={() =>
                      setAllocLine({
                        ...allocLine,
                        rows: [...allocLine.rows, newAlloc(Math.max(0, ...allocLine.rows.map((a) => a.key)) + 1)],
                      })
                    }
                  >
                    Add Line
                  </Button>
                </div>
                <DataTable
                  label="Allocation Lines"
                  rows={allocLine.rows}
                  rowKey={(a) => a.key}
                  columns={[
                    {
                      id: "acct",
                      header: "Account No.",
                      width: 240,
                      render: (a) => (
                        <CellLookup
                          label="Account No."
                          options={postableOptions}
                          value={a.accountId}
                          onPick={(id) =>
                            setAllocLine({
                              ...allocLine,
                              rows: allocLine.rows.map((x) => (x.key === a.key ? { ...x, accountId: Number(id) } : x)),
                            })
                          }
                        />
                      ),
                    },
                    ...(
                      [
                        ["quantity", "Allocation Quantity"],
                        ["percent", "Allocation %"],
                        ["amount", "Amount"],
                      ] as const
                    ).map(([k, header]) => ({
                      id: k,
                      header,
                      width: 120,
                      align: "end" as const,
                      render: (a: AllocDraft) => (
                        <CellText
                          label={header}
                          amount
                          value={a[k]}
                          invalid={a[k].trim() !== "" && !isDecimal(a[k].trim())}
                          onChange={(v) =>
                            setAllocLine({
                              ...allocLine,
                              rows: allocLine.rows.map((x) =>
                                x.key === a.key
                                  ? { ...x, quantity: "", percent: "", amount: "", [k]: v }
                                  : x,
                              ),
                            })
                          }
                        />
                      ),
                    })),
                    {
                      id: "dims",
                      header: "Dimensions",
                      width: 180,
                      render: (a) => (
                        <CellText
                          label="Allocation Dimensions"
                          value={a.dimensions}
                          onChange={(v) =>
                            setAllocLine({
                              ...allocLine,
                              rows: allocLine.rows.map((x) => (x.key === a.key ? { ...x, dimensions: v } : x)),
                            })
                          }
                        />
                      ),
                    },
                    {
                      id: "del",
                      header: "",
                      width: 44,
                      render: (a) => (
                        <Button
                          size="small"
                          appearance="subtle"
                          aria-label="Remove allocation"
                          icon={<DeleteRegular />}
                          onClick={() => setAllocLine({ ...allocLine, rows: allocLine.rows.filter((x) => x.key !== a.key) })}
                        />
                      ),
                    },
                  ]}
                />
                <div className={s.allocActions}>
                  <Button size="small" appearance="primary" onClick={applyAlloc}>
                    OK
                  </Button>
                  <Button size="small" onClick={() => setAllocLine(null)}>
                    Cancel
                  </Button>
                </div>
              </section>
            )}
          </div>
        )}
      </ConfirmDialog>

      <ConfirmDialog
        open={posting !== null}
        title="Post Recurring General Journal"
        busy={busy}
        yesLabel="Post"
        noLabel="Cancel"
        onYes={async () => {
          if (!posting) return;
          setBusy(true);
          setError(null);
          try {
            const res = await glAdvancedApi.postRecurringVoucher(book, posting.id);
            setPosting(null);
            setInfo(
              `Posted ${res.document_no} (${txText(res.transaction_id)}). Next posting date advanced to ${date(res.next.posting_date)}.`,
            );
            setTick((t) => t + 1);
            if (res.transaction_id) {
              void navigate;
            }
          } catch (e) {
            setError(e instanceof Error ? e.message : String(e));
            setPosting(null);
          } finally {
            setBusy(false);
          }
        }}
        onNo={() => setPosting(null)}
      >
        Post recurring journal {posting?.document_no} on {date(posting?.posting_date)} and advance next date by{" "}
        {posting?.frequency}?
      </ConfirmDialog>

      <ConfirmDialog
        open={deleting !== null}
        title="Delete Recurring General Journal"
        busy={busy}
        onYes={async () => {
          if (!deleting) return;
          setBusy(true);
          try {
            await glAdvancedApi.deleteRecurringVoucher(book, deleting.id);
            setDeleting(null);
            setTick((t) => t + 1);
          } catch (e) {
            setError(e instanceof Error ? e.message : String(e));
            setDeleting(null);
          } finally {
            setBusy(false);
          }
        }}
        onNo={() => setDeleting(null)}
      >
        Delete recurring general journal {deleting?.document_no}?
      </ConfirmDialog>
    </>
  );
}
