import { isDecimal, numberInputProblem, rateCheck, type RateIn } from "../../lib/decimal";
import { useEffect, useRef, useState } from "react";
import { MessageBar, MessageBarBody, makeStyles, tokens } from "@fluentui/react-components";
import { bankApi, type BankAccount, type BaseIn } from "../../api/bank";
import { setupApi } from "../../api/setup";
import { money, date as showDate, parseDecimal } from "../../lib/format";
import { today } from "../../lib/period";
import { useLoad } from "../../lib/useLoad";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { ChoiceField, TextField } from "../../templates/parts/Field";

const useStyles = makeStyles({ body: { display: "grid", rowGap: tokens.spacingVerticalS, marginTop: tokens.spacingVerticalM } });

const positive = (v: string) => isDecimal(v) && parseDecimal(v).units > 0n;

const amountIssue = (label: string, v: string, scale: number | undefined): string | null => {
  if (v.trim() === "") return null;
  const p = numberInputProblem(v, { scale, negative: true });
  if (p) return p;
  return positive(v) ? null : `${label} must be greater than zero.`;
};

export function TransferDialog(props: {
  book: string;
  open: boolean;
  accounts: BankAccount[];
  from: BankAccount | null;
  onDone: (entryNo: number, notice: string) => void;
  onClose: () => void;
}) {
  const s = useStyles();
  const usable = props.accounts.filter((a) => !a.blocked);
  const [fromId, setFromId] = useState("");
  const [toId, setToId] = useState("");
  const [date, setDate] = useState(today());
  const [docNo, setDocNo] = useState("");
  const [out, setOut] = useState("");
  const [arrive, setArrive] = useState("");
  const [outLcy, setOutLcy] = useState("");
  const [arriveLcy, setArriveLcy] = useState("");
  const currencies = useLoad(() => setupApi.currencies(props.book), [props.book]);
  const baseCurrency = currencies.data?.base_currency ?? "";
  const [description, setDescription] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!props.open) return;
    setFromId(props.from ? String(props.from.id) : "");
    setToId("");
    setOut("");
    setArrive("");
    setOutLcy("");
    setArriveLcy("");
    setDocNo("");
    setDescription("");
    setError(null);
  }, [props.open, props.from]);

  const from = usable.find((a) => String(a.id) === fromId);
  const to = usable.find((a) => String(a.id) === toId);
  const sameCurrency = !!from && !!to && from.currency === to.currency;
  const fromForeign = !!from && !!to && !sameCurrency && baseCurrency !== "" && from.currency !== baseCurrency;
  const toForeign = !!from && !!to && !sameCurrency && baseCurrency !== "" && to.currency !== baseCurrency;
  const received = sameCurrency ? out : arrive;
  const scaleOf = (cur: string | undefined) =>
    cur === undefined
      ? undefined
      : cur === baseCurrency
        ? currencies.data?.base_scale
        : currencies.data?.currencies.find((c) => c.code === cur)?.scale;
  const outProblem = amountIssue("Amount", out, scaleOf(from?.currency ?? to?.currency));
  const arriveProblem = amountIssue("Amount Received", arrive, scaleOf(to?.currency));
  const outLcyProblem = (v: string) => amountIssue("Amount (LCY)", v, currencies.data?.base_scale);
  const lcyOk = (v: string) => v.trim() === "" || outLcyProblem(v) === null;
  const fixedLcy = !from || !to || sameCurrency
    ? ""
    : from.currency === baseCurrency
      ? out
      : to.currency === baseCurrency
        ? received
        : outLcy.trim() !== ""
          ? outLcy
          : arriveLcy;
  const outLcyLocked = fromForeign && (to?.currency === baseCurrency || (outLcy.trim() === "" && arriveLcy.trim() !== ""));
  const arriveLcyLocked = toForeign && (from?.currency === baseCurrency || outLcy.trim() !== "");
  const outLcyShown = outLcyLocked ? fixedLcy : outLcy;
  const arriveLcyShown = arriveLcyLocked ? fixedLcy : arriveLcy;
  const sentBase: BaseIn = fixedLcy.trim() !== "" && positive(fixedLcy) ? { exact: fixedLcy.trim() } : "translate";
  const ok =
    !!from &&
    !!to &&
    from.id !== to.id &&
    date !== "" &&
    docNo.trim() !== "" &&
    positive(out) &&
    outProblem === null &&
    (sameCurrency || (positive(arrive) && arriveProblem === null)) &&
    (!fromForeign || lcyOk(outLcyShown)) &&
    (!toForeign || lcyOk(arriveLcyShown));
  const crossCurrency = !!from && !!to && !sameCurrency;
  const rates = useLoad(
    () => (crossCurrency && date !== "" ? setupApi.rates(props.book, date) : Promise.resolve(null)),
    [props.book, date, crossCurrency],
  );
  const rateOf = (cur: string): RateIn | undefined =>
    cur === baseCurrency ? { units: "1", base_units: "1" } : rates.data?.rates.find((r) => r.currency === cur)?.rate;
  const rateWarning = (() => {
    if (!from || !to || !crossCurrency || date === "" || rates.loading) return null;
    const fr = rateOf(from.currency);
    const tr = rateOf(to.currency);
    if (!fr || !tr) {
      const missing = [from.currency, to.currency].filter((c) => !rateOf(c)).join(" and ");
      return `There is no exchange rate for ${missing} on ${showDate(date)}, so the amount received can't be checked against the amount sent. Check the amounts before you post, or enter the exchange rate first.`;
    }
    if (!positive(out) || !positive(arrive) || outProblem || arriveProblem) return null;
    const check = rateCheck(out, arrive, fr, tr, scaleOf(to.currency) ?? 2);
    if (check === null || check.tenthsOfPercent <= 100n) return null;
    const pct = `${check.tenthsOfPercent / 10n}.${check.tenthsOfPercent % 10n}`;
    return `Amount Received ${money(arrive, to.currency)} is ${pct}% away from ${money(out, from.currency)} at the exchange rate on ${showDate(date)} (about ${money(check.expected, to.currency)}). Check the amounts before you post.`;
  })();
  const choices = [{ value: "", text: "" }, ...usable.map((a) => ({ value: String(a.id), text: `${a.code} · ${a.name} (${a.currency})` }))];
  const toChoices = [
    { value: "", text: "" },
    ...usable
      .filter((a) => String(a.id) !== fromId)
      .map((a) => ({ value: String(a.id), text: `${a.code} · ${a.name} (${a.currency})` })),
  ];

  const sending = useRef(false);
  const yes = async () => {
    if (!from || !to || sending.current) return;
    sending.current = true;
    setBusy(true);
    setError(null);
    try {
      const r = await bankApi.transfer(props.book, {
        from_bank: from.id,
        to_bank: to.id,
        document_no: docNo.trim(),
        external_document_no: null,
        reason: null,
        posting_date: date,
        document_date: null,
        from_amount: { amount: out.trim(), currency: from.currency },
        from_base: fromForeign ? sentBase : "translate",
        to_amount: { amount: received.trim(), currency: to.currency },
        to_base: toForeign ? sentBase : "translate",
        dimensions: [],
        description: description.trim(),
        memo: description.trim(),
      });
      props.onDone(
        r.in_entry.entry_no,
        `Transfer ${docNo.trim()} is posted: ${money(out.trim(), from.currency)} from ${from.code} to ${money(received.trim(), to.currency)} in ${to.code}.`,
      );
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      sending.current = false;
      setBusy(false);
    }
  };

  return (
    <ConfirmDialog open={props.open} title="Transfer" busy={busy} canConfirm={ok} onYes={() => void yes()} onNo={props.onClose}>
      {"Post a transfer between two bank accounts?"}
      <div className={s.body}>
        {error && (
          <MessageBar intent="error" layout="multiline">
            <MessageBarBody>{error}</MessageBarBody>
          </MessageBar>
        )}
        <ChoiceField
          label="From Bank Account"
          required
          value={fromId}
          choices={choices}
          onChange={(v) => {
            setFromId(v);
            if (v && v === toId) setToId("");
          }}
        />
        <ChoiceField label="To Bank Account" required value={toId} choices={toChoices} onChange={setToId} />
        <TextField label="Posting Date" type="date" value={date} onChange={setDate} />
        <TextField label="Document No." required value={docNo} onChange={setDocNo} />
        <TextField label={`Amount${from ? ` (${from.currency})` : ""}`} required value={out} onChange={setOut} number problem={outProblem} />
        {fromForeign && (
          <TextField
            label={`Amount (LCY, ${baseCurrency})`}
            value={outLcyShown}
            onChange={setOutLcy}
            number
            readOnly={outLcyLocked}
            problem={outLcyLocked ? null : outLcyProblem(outLcyShown)}
          />
        )}
        {from && to && !sameCurrency && (
          <TextField label={`Amount Received (${to.currency})`} required value={arrive} onChange={setArrive} number problem={arriveProblem} />
        )}
        {rateWarning && (
          <MessageBar intent="warning" layout="multiline">
            <MessageBarBody>{rateWarning}</MessageBarBody>
          </MessageBar>
        )}
        {toForeign && (
          <TextField
            label={`Amount Received (LCY, ${baseCurrency})`}
            value={arriveLcyShown}
            onChange={setArriveLcy}
            number
            readOnly={arriveLcyLocked}
            problem={arriveLcyLocked ? null : outLcyProblem(arriveLcyShown)}
          />
        )}
        <TextField label="Description" value={description} onChange={setDescription} />
      </div>
    </ConfirmDialog>
  );
}
