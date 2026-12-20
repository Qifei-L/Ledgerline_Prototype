import { applyAmountProblem, isDecimal, scaleOfCurrency } from "../../lib/decimal";
import { setupApi, type RatePair } from "../../api/setup";
import { translate } from "../../lib/fx";
import { useEffect, useRef, useState } from "react";
import {
  Dialog,
  DialogActions,
  DialogBody,
  DialogContent,
  DialogSurface,
  DialogTitle,
  Button,
  MessageBar,
  MessageBarBody,
  Text,
  makeStyles,
  mergeClasses,
  tokens,
} from "@fluentui/react-components";
import { CheckmarkCircleRegular, FilterRegular, PersonTagRegular } from "@fluentui/react-icons";
import { arApApi, type CvEntry } from "../../api/arAp";
import { amount, date, decimalText, documentType, parseDecimal, subtractDecimals, sumDecimals } from "../../lib/format";
import { signedText } from "../../lib/ledger";
import { useNotify } from "../../lib/notify";
import { useLoad } from "../../lib/useLoad";
import { ActionBar } from "../../templates/parts/ActionBar";
import { CellText } from "../../templates/parts/Cells";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FieldGrid, TextField } from "../../templates/parts/Field";

const useStyles = makeStyles({
  surface: { maxWidth: "1200px", width: "92vw" },
  small: { maxWidth: "440px" },
  body: { display: "grid", rowGap: tokens.spacingVerticalM },
  section: {
    fontSize: tokens.fontSizeBase300,
    fontWeight: tokens.fontWeightSemibold,
    borderBottom: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke1}`,
    paddingBottom: tokens.spacingVerticalXXS,
  },
  totals: {
    display: "grid",
    gridTemplateColumns: "repeat(4, minmax(120px, 1fr))",
    columnGap: tokens.spacingHorizontalL,
    rowGap: tokens.spacingVerticalXXS,
    paddingTop: tokens.spacingVerticalS,
    borderTop: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
  },
  totalHead: { color: tokens.colorNeutralForeground3, fontSize: tokens.fontSizeBase200 },
  num: { fontVariantNumeric: "tabular-nums" },
  bad: { color: tokens.colorPaletteRedForeground1, fontWeight: tokens.fontWeightSemibold },
});

const dec = (v: string) => (isDecimal(v) ? parseDecimal(v) : parseDecimal("0"));
const smaller = (a: string, b: string) => (subtractDecimals(dec(a), dec(b)).units <= 0n ? a : b);

export function ApplyEntriesDialog(props: {
  book: string;
  entry: CvEntry | null;
  onDone: () => void;
  onClose: () => void;
}) {
  const notify = useNotify();
  const s = useStyles();
  const e = props.entry;
  const lastEntry = useRef<CvEntry | null>(null);
  if (e) lastEntry.current = e;
  const loaded = useLoad(
    () =>
      e
        ? arApApi.entries(props.book, e.party_kind, { kind: e.party_kind, party_id: e.party_id, open: true })
        : Promise.resolve([] as CvEntry[]),
    [props.book, e?.system_id],
  );
  const [applies, setApplies] = useState<Map<number, string>>(new Map());
  const [selected, setSelected] = useState<number | null>(null);
  const [onlyMarked, setOnlyMarked] = useState(false);
  const [dueUpTo, setDueUpTo] = useState("");
  const [posting, setPosting] = useState(false);
  const [postingDate, setPostingDate] = useState("");
  const [docNo, setDocNo] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    setApplies(new Map());
    setSelected(null);
    setOnlyMarked(false);
    setDueUpTo("");
    setError(null);
    setDocNo(e?.document_no ?? "");
    setPostingDate(e?.posting_date ?? "");
  }, [e]);

  const cur = e?.original_foreign.currency ?? "";
  const policy = useLoad(() => setupApi.currencyApplication(props.book).catch(() => null), [props.book]);
  const crossAllowed = policy.data ? (e?.party_kind === "vendor" ? policy.data.vendors : policy.data.customers) !== "none" : false;
  const rates = useLoad(
    () => (e ? setupApi.rates(props.book, e.posting_date).catch(() => null) : Promise.resolve(null)),
    [props.book, e?.posting_date],
  );
  const opposite = (loaded.data ?? []).filter((x) => e && x.system_id !== e.system_id && x.side !== e.side);
  const all = opposite.filter((x) => x.original_foreign.currency === cur || crossAllowed);
  const hiddenCurrencies = [
    ...new Set(opposite.filter((x) => !all.includes(x)).map((x) => x.original_foreign.currency)),
  ];
  const cross = all.some((x) => x.original_foreign.currency !== cur);
  const rows = all.filter(
    (x) =>
      (!onlyMarked || applies.has(x.system_id)) &&
      (dueUpTo === "" || (x.due_date !== null && x.due_date <= dueUpTo)),
  );
  const available = e?.remaining_foreign ?? "0";
  const appliedTotal = sumDecimals([...applies.values()].map((v) => (isDecimal(v) ? v : "0")));
  const balance = subtractDecimals(dec(available), appliedTotal);
  const overApplied = balance.units < 0n;
  const currencies = useLoad(() => setupApi.currencies(props.book), [props.book]);
  const scale = scaleOfCurrency(currencies.data, cur);
  const rateOf = (c: string): RatePair | null | undefined =>
    rates.data && c === rates.data.base_currency ? null : rates.data?.rates.find((r) => r.currency === c)?.rate;
  const remainingIn = (x: CvEntry): string | null => {
    if (x.original_foreign.currency === cur) return x.remaining_foreign;
    const from = rateOf(x.original_foreign.currency);
    const to = rateOf(cur);
    if (from === undefined || to === undefined || scale === undefined) return null;
    return translate(x.remaining_foreign, from, to ?? { units: "1", base_units: "1" }, scale);
  };
  const noRate = (x: CvEntry) =>
    `There is no exchange rate between ${x.original_foreign.currency} and ${cur} on ${date(e?.posting_date ?? "")}. Add one in Currencies first.`;
  const problemOf = (id: number) => {
    const x = all.find((y) => y.system_id === id);
    const rem = x ? remainingIn(x) : "0";
    if (x && rem === null) return noRate(x);
    return (
      applyAmountProblem(applies.get(id) ?? "", scale, rem ?? "0") ??
      ((applies.get(id) ?? "").trim() === "" ? "Amount to Apply must have a value." : null)
    );
  };
  const firstProblem =
    [...applies.keys()]
      .map((id) => {
        const p = problemOf(id);
        return p ? `${all.find((x) => x.system_id === id)?.document_no ?? ""}: ${p}` : null;
      })
      .find((p) => p !== null) ?? null;
  const amountsOk = firstProblem === null && [...applies.values()].every((v) => isDecimal(v) && dec(v).units > 0n);

  const toggle = (x: CvEntry) => {
    const next = new Map(applies);
    if (next.has(x.system_id)) next.delete(x.system_id);
    else {
      const left = decimalText(subtractDecimals(dec(available), sumDecimals([...next.values()].filter(isDecimal))));
      const rem = remainingIn(x) ?? "0";
      next.set(x.system_id, dec(left).units > 0n ? smaller(rem, left) : "0");
    }
    setApplies(next);
  };
  const selectedRow = all.find((x) => x.system_id === selected) ?? null;
  const canPost = e !== null && applies.size > 0 && amountsOk && !overApplied;

  const post = async () => {
    if (!e) return;
    setBusy(true);
    setError(null);
    const done: number[] = [];
    try {
      for (const [target, amt] of applies) {
        await arApApi.apply(props.book, e.party_kind, {
          posting_date: postingDate,
          target_entry_id: target,
          applying_entry_id: e.system_id,
          applied_foreign: amt.trim(),
          document_no: docNo.trim(),
          reason: null,
          description: "",
        });
        done.push(target);
      }
      setPosting(false);
      props.onDone();
      notify.success("The application was successfully posted.");
    } catch (err) {
      const msg = err instanceof Error ? err.message : String(err);
      if (done.length > 0) {
        const left = new Map(applies);
        done.forEach((d) => left.delete(d));
        setApplies(left);
        setError(`${done.length} application(s) were posted; the next one failed: ${msg}`);
      } else setError(msg);
      setPosting(false);
    } finally {
      setBusy(false);
    }
  };

  const columns: Column<CvEntry>[] = [
    {
      id: "id",
      header: "Applies-to ID",
      width: 100,
      render: (x) => (applies.has(x.system_id) ? docNo || e?.document_no || "" : ""),
    },
    { id: "date", header: "Posting Date", width: 96, render: (x) => date(x.posting_date) },
    { id: "type", header: "Document Type", width: 96, render: (x) => (x.doc_type ? documentType(x.doc_type) : "") },
    { id: "doc", header: "Document No.", width: 110, render: (x) => x.document_no },
    { id: "ext", header: "External Document No.", width: 120, defaultHidden: true, render: (x) => x.external_document_no ?? "" },
    { id: "desc", header: "Description", width: 200, render: (x) => x.memo },
    { id: "cur", header: "Currency Code", width: 72, render: (x) => x.original_foreign.currency },
    {
      id: "orig",
      header: "Original Amount",
      defaultHidden: true,
      width: 110,
      align: "end",
      render: (x) => amount(signedText(x.original_foreign.amount, x.side), x.original_foreign.currency),
    },
    {
      id: "rem",
      header: "Remaining Amount",
      width: 110,
      align: "end",
      render: (x) => amount(signedText(x.remaining_foreign, x.side), x.original_foreign.currency),
    },
    ...(cross
      ? [
          {
            id: "remIn",
            header: `Remaining (${cur})`,
            width: 120,
            align: "end" as const,
            render: (x: CvEntry) => {
              const r = remainingIn(x);
              return r === null ? "" : amount(signedText(r, x.side), cur);
            },
          },
        ]
      : []),
    {
      id: "apply",
      header: cross ? `Amount to Apply (${cur})` : "Amount to Apply",
      width: cross ? 140 : 120,
      align: "end",
      render: (x) =>
        applies.has(x.system_id) ? (
          <CellText
            label="Amount to Apply"
            amount
            currency={cur}
            value={applies.get(x.system_id) ?? ""}
            invalid={problemOf(x.system_id) !== null}
            onChange={(v) => setApplies(new Map(applies).set(x.system_id, v))}
            onFocus={() => setSelected(x.system_id)}
          />
        ) : (
          ""
        ),
    },
    { id: "due", header: "Due Date", width: 96, render: (x) => date(x.due_date) },
    { id: "no", header: "Entry No.", width: 76, align: "end", render: (x) => String(x.system_id) },
  ];

  const partyWord = (e ?? lastEntry.current)?.party_kind === "vendor" ? "Vendor" : "Customer";
  return (
    <>
      <Dialog open={e !== null} onOpenChange={(_, d) => !d.open && props.onClose()}>
        <DialogSurface className={s.surface}>
          <DialogBody>
            <DialogTitle>{`Apply ${partyWord} Entries`}</DialogTitle>
            <DialogContent className={s.body}>
              <ActionBar
                quick={[
                  {
                    label: "Set Applies-to ID",
                    icon: <PersonTagRegular />,
                    disabled: selectedRow === null,
                    onClick: () => selectedRow && toggle(selectedRow),
                  },
                  {
                    label: "Post Application...",
                    icon: <CheckmarkCircleRegular />,
                    disabled: !canPost || busy,
                    onClick: () => setPosting(true),
                  },
                  {
                    label: onlyMarked ? "Show All Entries" : "Show Only Selected Entries to Be Applied",
                    icon: <FilterRegular />,
                    onClick: () => setOnlyMarked(!onlyMarked),
                  },
                ]}
              />
              {(error ?? firstProblem) && (
                <MessageBar intent="error">
                  <MessageBarBody>{error ?? firstProblem}</MessageBarBody>
                </MessageBar>
              )}
              {e && hiddenCurrencies.length > 0 && !policy.loading && (
                <MessageBar intent="info">
                  <MessageBarBody>
                    {`Open entries in ${hiddenCurrencies.join(", ")} are not listed, because applying entries in different currencies is turned off for ${partyWord.toLowerCase()}s. Only ${cur} entries can be applied here.`}
                  </MessageBarBody>
                </MessageBar>
              )}
              {e && cross && (
                <MessageBar intent="info">
                  <MessageBarBody>
                    {`Entries in other currencies are converted to ${cur} at the exchange rate on ${date(e.posting_date)}. Enter Amount to Apply in ${cur}.`}
                  </MessageBarBody>
                </MessageBar>
              )}
              {e && (
                <>
                  <Text className={s.section}>General</Text>
                  <FieldGrid
                    left={
                      <>
                        <TextField label="Posting Date" value={date(e.posting_date)} readOnly />
                        <TextField label="Document Type" value={e.doc_type ? documentType(e.doc_type) : ""} readOnly />
                        <TextField label="Document No." value={e.document_no} readOnly />
                        <TextField label="Show Due Date up to" type="date" value={dueUpTo} onChange={setDueUpTo} />
                      </>
                    }
                    right={
                      <>
                        <TextField label="Currency Code" value={e.original_foreign.currency} readOnly />
                        <TextField
                          label="Amount"
                          value={amount(signedText(e.original_foreign.amount, e.side), cur)}
                          readOnly
                          number
                        />
                        <TextField
                          label="Remaining Amount"
                          value={amount(signedText(e.remaining_foreign, e.side), cur)}
                          readOnly
                          number
                        />
                      </>
                    }
                  />
                </>
              )}
              <DataTable
                label="Open entries"
                rows={rows}
                columns={columns}
                rowKey={(x) => x.system_id}
                selectedKey={selected}
                onSelect={(x) => setSelected(x.system_id)}
                onOpen={toggle}
              />
              <div className={s.totals}>
                <span className={s.totalHead}>Appln. Currency</span>
                <span className={s.totalHead}>Applied Amount</span>
                <span className={s.totalHead}>Available Amount</span>
                <span className={s.totalHead}>Balance</span>
                <Text>{e?.original_foreign.currency ?? ""}</Text>
                <Text className={s.num}>
                  {amount(signedText(decimalText(appliedTotal), e?.side === "debit" ? "credit" : "debit"), cur)}
                </Text>
                <Text className={s.num}>{amount(signedText(available, e?.side ?? "debit"), cur)}</Text>
                <Text className={mergeClasses(s.num, overApplied && s.bad)}>
                  {amount(signedText(decimalText(balance), e?.side ?? "debit"), cur)}
                </Text>
              </div>
            </DialogContent>
            <DialogActions>
              <Button disabled={busy} onClick={props.onClose}>
                Close
              </Button>
            </DialogActions>
          </DialogBody>
        </DialogSurface>
      </Dialog>
      <Dialog open={posting} onOpenChange={(_, d) => !d.open && !busy && setPosting(false)}>
        <DialogSurface className={s.small}>
          <DialogBody>
            <DialogTitle>Post Application</DialogTitle>
            <DialogContent className={s.body}>
              <TextField label="Document No." value={docNo} onChange={setDocNo} />
              <TextField label="Posting Date" type="date" value={postingDate} onChange={setPostingDate} />
            </DialogContent>
            <DialogActions>
              <Button
                appearance="primary"
                disabled={busy || docNo.trim() === "" || postingDate === ""}
                onClick={() => void post()}
              >
                OK
              </Button>
              <Button disabled={busy} onClick={() => setPosting(false)}>
                Cancel
              </Button>
            </DialogActions>
          </DialogBody>
        </DialogSurface>
      </Dialog>
    </>
  );
}
