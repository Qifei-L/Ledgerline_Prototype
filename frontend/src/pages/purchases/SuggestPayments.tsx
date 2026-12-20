import { useEffect, useMemo, useRef, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Caption1Strong, Checkbox, MessageBar, MessageBarBody } from "@fluentui/react-components";
import { CheckmarkCircleRegular, PlayRegular } from "@fluentui/react-icons";
import { arApApi, type SuggestedVendorPayment } from "../../api/arAp";
import { bankApi } from "../../api/bank";
import { noSeriesApi } from "../../api/noSeries";
import { amountProblem, sumDecimals } from "../../lib/decimal";
import { amount } from "../../lib/format";
import { today } from "../../lib/period";
import { useLoad } from "../../lib/useLoad";
import { useSession } from "../../session";
import { ReportPage } from "../../templates/ReportPage";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FastTab } from "../../templates/parts/FastTab";
import { FieldGrid, LookupField, SwitchField, TextField } from "../../templates/parts/Field";

export function SuggestPaymentsPage() {
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const { bookPreferences } = useSession();
  const bookPath = `/b/${encodeURIComponent(book)}`;

  const loaded = useLoad(
    () =>
      Promise.all([
        bankApi.accounts(book),
        arApApi.parties(book, "vendor"),
        noSeriesApi.next(book, "vendor_payment").catch(() => null),
        arApApi.paymentMethods(book).catch(() => []),
      ]),
    [book],
  );
  const [banks, vendors, series, methods] = loaded.data ?? [[], [], null, []];
  const vendorById = useMemo(() => new Map(vendors.map((v) => [v.system_id, v])), [vendors]);

  const [postingDate, setPostingDate] = useState(() => bookPreferences?.work_date ?? today());
  const [lastPaymentDate, setLastPaymentDate] = useState(() => bookPreferences?.work_date ?? today());
  const [bankId, setBankId] = useState<number | null>(null);
  const [findDiscounts, setFindDiscounts] = useState(true);
  const [summarize, setSummarize] = useState(true);
  const [budget, setBudget] = useState("");
  const [vendorId, setVendorId] = useState<number | null>(null);
  const [methodId, setMethodId] = useState<number | null>(null);
  const [suggestions, setSuggestions] = useState<SuggestedVendorPayment[]>([]);
  const [picked, setPicked] = useState<Set<number>>(new Set());
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [info, setInfo] = useState<string | null>(null);

  const effectiveBankId = bankId ?? banks.find((b) => !b.blocked)?.id ?? banks[0]?.id ?? null;
  const selectedBank = banks.find((b) => b.id === effectiveBankId) ?? null;
  const autoRan = useRef(false);
  const vendorFilter =
    vendorId !== null
      ? [vendorId]
      : methodId !== null
        ? vendors.filter((v) => v.default_payment_method === methodId).map((v) => v.system_id)
        : null;

  const runSuggest = async () => {
    setBusy(true);
    setError(null);
    setInfo(null);
    try {
      const budgetProblem = amountProblem("Available Amount (LCY)", budget, "positive");
      if (budgetProblem) throw new Error(budgetProblem);
      const res = await arApApi.suggestVendorPayments(book, {
        posting_date: postingDate,
        last_payment_date: lastPaymentDate,
        find_payment_discounts: findDiscounts,
        available_amount_base: budget.trim() || null,
        currency_filter: selectedBank?.currency ?? null,
        summarize_per_vendor: summarize,
        vendor_filter: vendorFilter,
      });
      setSuggestions(res.suggestions);
      setPicked(new Set(res.suggestions.map((_, idx) => idx)));
      setInfo(`${res.suggestions.length} payment suggestion(s) generated.`);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  useEffect(() => {
    if (!loaded.loading && loaded.data && !autoRan.current) {
      autoRan.current = true;
      void runSuggest();
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [loaded.loading, loaded.data]);

  const createVouchers = async () => {
    if (!selectedBank) {
      setError("Choose a bank account first.");
      return;
    }
    const chosen = suggestions.filter((_, idx) => picked.has(idx));
    if (chosen.length === 0) return;
    setBusy(true);
    setError(null);
    try {
      for (const s of chosen) {
        await arApApi.createPaymentVoucher(book, "vendor", {
          direction: "payment",
          document_no: "",
          external_document_no: null,
          posting_date: postingDate,
          bank_account: selectedBank.id,
          currency: s.currency,
          description: `Suggested payment — ${vendorById.get(s.vendor_id)?.name ?? s.vendor_id}`,
          lines: [
            {
              line_no: 10000,
              party_kind: "vendor",
              party_id: s.vendor_id,
              doc_type: "payment",
              amount: s.total_foreign,
              applies_to: s.targets.map((t) => ({
                target_entry_id: t.entry_id,
                applied_foreign: t.net_pay_foreign,
                payment_discount_foreign: t.discount_foreign,
                payment_discount_tolerance_foreign: "0",
                payment_tolerance_foreign: "0",
              })),
              memo: s.targets.map((t) => t.document_no).join(", "),
            },
          ],
        });
      }
      navigate(`${bookPath}/purchases/payments`);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };


  const rows = suggestions.map((s, idx) => ({ idx, ...s }));
  const totalBase = sumDecimals(rows.filter((r) => picked.has(r.idx)).map((r) => r.total_base));

  const columns: Column<(typeof rows)[number]>[] = [
    {
      id: "pick",
      header: "",
      width: 40,
      render: (r) => (
        <Checkbox
          checked={picked.has(r.idx)}
          onChange={(_, d) =>
            setPicked((prev) => {
              const next = new Set(prev);
              if (d.checked) next.add(r.idx);
              else next.delete(r.idx);
              return next;
            })
          }
        />
      ),
    },
    {
      id: "vendor",
      header: "Vendor",
      width: 240,
      render: (r) => {
        const v = vendorById.get(r.vendor_id);
        return v ? `${v.document_no} · ${v.name}` : String(r.vendor_id);
      },
    },
    {
      id: "docs",
      header: "Applies-to Doc. No.",
      width: 220,
      render: (r) => r.targets.map((t) => t.document_no).join(", "),
    },
    {
      id: "due",
      header: "Due Date",
      width: 100,
      render: (r) => r.targets.map((t) => t.due_date).sort()[0] ?? "",
    },
    { id: "cur", header: "Currency", width: 80, render: (r) => r.currency },
    { id: "disc", header: "Pmt. Discount Amount", width: 110, align: "end", render: (r) => amount(r.total_discount_foreign) },
    { id: "amt", header: "Amount", width: 130, align: "end", render: (r) => amount(r.total_foreign) },
    { id: "base", header: "Amount (LCY)", width: 130, align: "end", render: (r) => amount(r.total_base) },
  ];

  return (
    <ReportPage
      caption="Suggest Vendor Payments"
      title="Suggest Vendor Payments"
      onRecalculate={() => void runSuggest()}
      groups={[
        {
          label: "Actions",
          actions: [
            { label: "Suggest Payments", icon: <PlayRegular />, disabled: busy, onClick: () => void runSuggest() },
            {
              label: `Create Payment Vouchers (${picked.size})`,
              icon: <CheckmarkCircleRegular />,
              disabled: busy || picked.size === 0 || !selectedBank,
              onClick: () => void createVouchers(),
            },
          ],
        },
      ]}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
      options={
        <>
          <FastTab title="Options" summary={[lastPaymentDate, postingDate, selectedBank?.code ?? ""]}>
            <FieldGrid
              left={
                <>
                  <Caption1Strong>FIND PAYMENTS</Caption1Strong>
                  <TextField
                    label="Last Payment Date"
                    required
                    type="date"
                    value={lastPaymentDate}
                    onChange={setLastPaymentDate}
                  />
                  <SwitchField label="Find Payment Discounts" checked={findDiscounts} onChange={setFindDiscounts} />
                  <TextField label="Available Amount (LCY)" number value={budget} onChange={setBudget} />
                  <Caption1Strong>SUMMARIZE RESULTS</Caption1Strong>
                  <SwitchField label="Summarize per Vendor" checked={summarize} onChange={setSummarize} />
                </>
              }
              right={
                <>
                  <Caption1Strong>FILL IN PAYMENT VOUCHERS</Caption1Strong>
                  <TextField label="Posting Date" required type="date" value={postingDate} onChange={setPostingDate} />
                  <TextField
                    label="Starting Document No."
                    value={series?.next_no ?? ""}
                    info={series?.series_code ? `Each payment voucher gets the next number from No. Series ${series.series_code}.` : "Payment Nos. is not set up in Purchases & Payables Setup."}
                    readOnly
                  />
                  <LookupField
                    label="Bal. Account No."
                    required
                    listTitle="Bank Accounts"
                    options={banks
                      .filter((b) => !b.blocked || b.id === effectiveBankId)
                      .map((b) => ({ id: b.id, code: b.code, name: `${b.name} (${b.currency})` }))}
                    value={effectiveBankId}
                    onPick={(v) => setBankId(Number(v))}
                  />
                </>
              }
            />
          </FastTab>
          <FastTab title="Vendor" summary={[vendorById.get(vendorId ?? -1)?.document_no ?? "", methods.find((m) => m.system_id === methodId)?.document_no ?? ""]}>
            <FieldGrid
              left={
                <LookupField
                  label="No."
                  listTitle="Vendors"
                  options={vendors.map((v) => ({ id: v.system_id, code: v.document_no, name: v.name }))}
                  value={vendorId}
                  onPick={(v) => setVendorId(Number(v))}
                  onClear={() => setVendorId(null)}
                />
              }
              right={
                <LookupField
                  label="Payment Method Code"
                  listTitle="Payment Methods"
                  options={methods.map((m) => ({ id: m.system_id, code: m.document_no, name: m.description }))}
                  value={methodId}
                  onPick={(v) => setMethodId(Number(v))}
                  onClear={() => setMethodId(null)}
                />
              }
            />
          </FastTab>
        </>
      }
    >
      {error && (
        <MessageBar intent="error">
          <MessageBarBody>{error}</MessageBarBody>
        </MessageBar>
      )}
      {info && (
        <MessageBar intent="info">
          <MessageBarBody>{info}</MessageBarBody>
        </MessageBar>
      )}
      <DataTable label="Suggested Payments" rows={rows} columns={columns} rowKey={(r) => r.idx} />
      {rows.length > 0 && (
        <FieldGrid
          left={null}
          right={<TextField label="Total Amount (LCY)" value={amount(totalBase)} number strong readOnly />}
        />
      )}
    </ReportPage>
  );
}
