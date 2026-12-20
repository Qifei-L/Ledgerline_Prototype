import { useRef, useState } from "react";
import { useNavigate, useParams, useSearchParams } from "react-router-dom";
import { getBookWorkDate } from "../../api/client";
import { MessageBar, MessageBarBody } from "@fluentui/react-components";
import {
  ArrowSyncRegular,
  BookOpenRegular,
  BuildingBankRegular,
  CalendarCheckmarkRegular,
  CalendarLtrRegular,
  GridRegular,
  MoneyRegular,
  NumberSymbolRegular,
  PersonSettingsRegular,
  SettingsRegular,
} from "@fluentui/react-icons";
import { glApi, type ReportingCurrencyStatus } from "../../api/gl";
import { NumberSeriesTab } from "./NumberSeriesTab";
import { CURRENCY_CHOICES } from "../../lib/currencies";
import {
  ROUNDING_MODES,
  setupApi,
  type PeriodClose,
  type PostingWindow,
  type PostingWindowReq,
  type UpdatePeriodCloseReq,
} from "../../api/setup";
import { ACCT_CLASSES } from "../../lib/accountFilter";
import { date, label } from "../../lib/format";
import { selectAfterPost } from "../../lib/selectAfterPost";
import { useLoad } from "../../lib/useLoad";
import { CardPage } from "../../templates/CardPage";
import { FastTab } from "../../templates/parts/FastTab";
import { ChoiceField, FieldGrid, LookupField, TextField } from "../../templates/parts/Field";
import type { SaveState } from "../../templates/parts/PageHeader";
import { useAccounts } from "./GlSetup";
import { RecordDialog, opt, str } from "./SetupList";

const shiftDay = (iso: string, days: number) => {
  const d = new Date(`${iso}T00:00:00Z`);
  d.setUTCDate(d.getUTCDate() + days);
  return d.toISOString().slice(0, 10);
};

const MONTHS = [
  "January",
  "February",
  "March",
  "April",
  "May",
  "June",
  "July",
  "August",
  "September",
  "October",
  "November",
  "December",
];

export function GlSetupCardPage() {
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const loaded = useLoad(() => setupApi.periodClose(book), [book]);
  const curLoaded = useLoad(() => setupApi.currencies(book).catch(() => null), [book]);
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const accounts = useAccounts(book);
  const [rec, setRec] = useState<PeriodClose | null>(null);
  const [save, setSave] = useState<SaveState>("saved");
  const [error, setError] = useState<string | null>(null);
  const [searchParams, setSearchParams] = useSearchParams();
  const [closing, setClosing] = useState(searchParams.get("run") === "close-income");
  const rcLoaded = useLoad(() => glApi.reportingCurrency(book), [book]);
  const [rc, setRc] = useState<ReportingCurrencyStatus | null>(null);
  const rcShown = rc ?? rcLoaded.data ?? null;
  const [rcBusy, setRcBusy] = useState(false);
  const runRc = async (f: () => Promise<ReportingCurrencyStatus>) => {
    setRcBusy(true);
    setSave("saving");
    try {
      setRc(await f());
      setSave("saved");
      setError(null);
    } catch (e) {
      setSave("error");
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setRcBusy(false);
    }
  };
  const missing = rcShown?.missing_rates ?? [];
  const missingText =
    missing.length === 0
      ? ""
      : `${missing
          .slice(0, 6)
          .map((m) => `${m.currency} ${date(m.date)}`)
          .join(", ")}${missing.length > 6 ? ` and ${missing.length - 6} more` : ""}`;
  const queue = useRef<Promise<void>>(Promise.resolve());
  const shown = rec ?? loaded.data ?? null;
  const pwLoaded = useLoad(() => setupApi.postingWindow(book), [book]);
  const [pw, setPw] = useState<PostingWindow | null>(null);
  const pwShown = pw ?? pwLoaded.data ?? null;
  const glVersion = useRef(0);
  const seen = (v: number | undefined) => {
    if (v !== undefined && v > glVersion.current) glVersion.current = v;
  };
  seen(loaded.data?.version);
  seen(pwLoaded.data?.version);
  const [fromFormula, setFromFormula] = useState<string | null>(null);
  const [toFormula, setToFormula] = useState<string | null>(null);
  const savePw = (next: PostingWindowReq) => {
    setSave("saving");
    queue.current = queue.current.then(async () => {
      try {
        if (next.posting_from_formula && shown?.lock_date) seen((await setupApi.setLockDate(book, null, glVersion.current)).version);
        const saved = await setupApi.setPostingWindow(book, next);
        seen(saved.version);
        setPw(saved);
        setFromFormula(null);
        setToFormula(null);
        const pc = await setupApi.periodClose(book);
        seen(pc.version);
        setRec(pc);
        setSave("saved");
        setError(null);
      } catch (e) {
        setSave("error");
        setError(e instanceof Error ? e.message : String(e));
      }
    });
  };
  const pwReq = (w: PostingWindow): PostingWindowReq => ({
    posting_from_formula: w.posting_from_formula,
    posting_to: w.posting_to,
    deferral_posting_from: w.deferral_posting_from,
    deferral_posting_to: w.deferral_posting_to,
  });
  const allowFrom = pwShown?.posting_from_formula ? "" : shown?.lock_date ? shiftDay(shown.lock_date, 1) : "";
  const allowTo = pwShown?.posting_to && "date" in pwShown.posting_to ? pwShown.posting_to.date : "";
  const toFormulaShown =
    toFormula ?? (pwShown?.posting_to && "formula" in pwShown.posting_to ? pwShown.posting_to.formula : "");
  const fromFormulaShown = fromFormula ?? pwShown?.posting_from_formula ?? "";

  const update = (next: PeriodClose, patch: UpdatePeriodCloseReq) => {
    setRec(next);
    if (
      ("base_rounding_gain_account_id" in patch || "base_rounding_loss_account_id" in patch) &&
      (next.base_rounding_gain_account_id === null) !== (next.base_rounding_loss_account_id === null)
    ) {
      setSave("saving");
      return;
    }
    const body: UpdatePeriodCloseReq =
      "base_rounding_gain_account_id" in patch || "base_rounding_loss_account_id" in patch
        ? {
            base_rounding_gain_account_id: next.base_rounding_gain_account_id,
            base_rounding_loss_account_id: next.base_rounding_loss_account_id,
          }
        : patch;
    setSave("saving");
    queue.current = queue.current.then(async () => {
      try {
        const saved = await setupApi.updatePeriodClose(book, body);
        seen(saved.version);
        setRec(saved);
        setSave("saved");
        setError(null);
      } catch (e) {
        setSave("error");
        setError(e instanceof Error ? e.message : String(e));
      }
    });
  };

  const saveLock = (lock: string | null) => {
    if (shown) setRec({ ...shown, lock_date: lock });
    setSave("saving");
    queue.current = queue.current.then(async () => {
      try {
        const saved = await setupApi.setLockDate(book, lock, glVersion.current);
        seen(saved.version);
        setPw(saved);
        const pc = await setupApi.periodClose(book);
        seen(pc.version);
        setRec(pc);
        setSave("saved");
        setError(null);
      } catch (e) {
        setRec(await setupApi.periodClose(book).catch(() => shown));
        setSave("error");
        setError(e instanceof Error ? e.message : String(e));
      }
    });
  };

  const lastYear = Number((getBookWorkDate(book) ?? new Date().toISOString()).slice(0, 4)) - 1;
  const yearEnd = (start: number, year: number) => {
    const end = new Date(Date.UTC(year + 1, start - 1, 1) - 86400000);
    return end.toISOString().slice(0, 10);
  };

  return (
    <>
      <CardPage
        caption="General Ledger Setup"
        title="General Ledger Setup"
        save={save}
        groups={[
          {
            label: "Related",
            actions: [
              {
                label: "Accounting Periods",
                icon: <CalendarLtrRegular />,
                onClick: () => navigate(`${bookPath}/gl/period-close`),
              },
              { label: "Currencies", icon: <MoneyRegular />, onClick: () => navigate(`${bookPath}/settings/currencies`) },
              { label: "Dimensions", icon: <GridRegular />, onClick: () => navigate(`${bookPath}/settings/dimensions`) },
              {
                label: "User Setup",
                icon: <PersonSettingsRegular />,
                disabled: true,
                hint: "Page not built yet",
                onClick: () => undefined,
              },
              {
                label: "No. Series",
                icon: <NumberSymbolRegular />,
                onClick: () => navigate(`${bookPath}/settings/no-series`),
              },
            ],
          },
          {
            label: "General Ledger Posting",
            actions: [
              {
                label: "General Posting Setup",
                icon: <SettingsRegular />,
                onClick: () => navigate(`${bookPath}/settings/general-posting-setup`),
              },
              {
                label: "Gen. Business Posting Groups",
                icon: <SettingsRegular />,
                onClick: () => navigate(`${bookPath}/settings/gen-business-groups`),
              },
              {
                label: "Gen. Product Posting Groups",
                icon: <SettingsRegular />,
                onClick: () => navigate(`${bookPath}/settings/gen-product-groups`),
              },
            ],
          },
          {
            label: "VAT Posting",
            actions: [
              { label: "VAT Setup", icon: <SettingsRegular />, onClick: () => navigate(`${bookPath}/tax/setup`) },
              {
                label: "VAT Posting Setup",
                icon: <SettingsRegular />,
                onClick: () => navigate(`${bookPath}/tax/vat-posting-setup`),
              },
            ],
          },
          {
            label: "Bank Posting",
            actions: [
              {
                label: "Bank Account Posting Groups",
                icon: <BuildingBankRegular />,
                onClick: () => navigate(`${bookPath}/bank/posting-groups`),
              },
            ],
          },
          {
            label: "Journal Templates",
            actions: [
              {
                label: "Standard General Journals",
                icon: <BookOpenRegular />,
                onClick: () => navigate(`${bookPath}/settings/voucher-templates`),
              },
            ],
          },
          {
            label: "Process",
            actions: [
              {
                label: "Close Income Statement...",
                icon: <CalendarCheckmarkRegular />,
                disabled: !shown,
                onClick: () => setClosing(true),
              },
              {
                label: "Activate Reporting Currency",
                icon: <ArrowSyncRegular />,
                disabled: rcBusy || !rcShown?.reporting_currency || rcShown.active,
                hint: rcShown?.active ? "The reporting currency is already active." : undefined,
                onClick: () => void runRc(() => glApi.activateReportingCurrency(book)),
              },
            ],
          },
        ]}
        loading={(loaded.loading && !loaded.data) || (pwLoaded.loading && !pwLoaded.data)}
        error={loaded.error ?? pwLoaded.error}
      >
        {error && (
          <MessageBar intent="error">
            <MessageBarBody>{error}</MessageBarBody>
          </MessageBar>
        )}
        {shown && pwShown && (
          <FastTab
            title="General"
            summary={[
              allowFrom ? `Allow Posting From ${date(allowFrom)}` : "",
              allowTo ? `To ${date(allowTo)}` : "",
            ]}
          >
            <FieldGrid
              left={
                <>
                  <TextField
                    label="Allow Posting From"
                    type="date"
                    value={allowFrom}
                    info="The first date on which entries can be posted. Everything before it is locked."
                    onChange={(v) => {
                      saveLock(v === "" ? null : shiftDay(v, -1));
                    }}
                  />
                  <TextField
                    label="Allow Posting To"
                    type="date"
                    value={allowTo}
                    info="The last date on which entries can be posted."
                    onChange={(v) => savePw({ ...pwReq(pwShown), posting_to: v === "" ? null : { date: v } })}
                  />
                  <TextField
                    label="Allow Posting From DateFormula"
                    value={fromFormulaShown}
                    placeholder="e.g. -CM"
                    info="A rolling start of the posting window counted from the work date, such as -CM for the start of the current month. It replaces Allow Posting From."
                    onChange={setFromFormula}
                    onCommit={() => {
                      if (fromFormula === null) return;
                      const f = fromFormula.trim();
                      if (f === (pwShown.posting_from_formula ?? "")) return;
                      savePw({ ...pwReq(pwShown), posting_from_formula: f === "" ? null : f });
                    }}
                  />
                  <TextField
                    label="Allow Posting To DateFormula"
                    value={toFormulaShown}
                    placeholder="e.g. CM"
                    info="A rolling end of the posting window counted from the work date. It replaces Allow Posting To."
                    onChange={setToFormula}
                    onCommit={() => {
                      if (toFormula === null) return;
                      const f = toFormula.trim();
                      savePw({ ...pwReq(pwShown), posting_to: f === "" ? null : { formula: f } });
                    }}
                  />
                  <TextField
                    label="Allow Deferral Posting From"
                    type="date"
                    value={pwShown.deferral_posting_from ?? ""}
                    onChange={(v) => savePw({ ...pwReq(pwShown), deferral_posting_from: v === "" ? null : v })}
                  />
                  <TextField
                    label="Allow Deferral Posting To"
                    type="date"
                    value={pwShown.deferral_posting_to ?? ""}
                    onChange={(v) => savePw({ ...pwReq(pwShown), deferral_posting_to: v === "" ? null : v })}
                  />
                </>
              }
              right={
                <>
                  <ChoiceField
                    label="Inv. Rounding Type (LCY)"
                    value={shown.base_rounding}
                    choices={ROUNDING_MODES.map((m) => ({ value: m, text: label(m) }))}
                    info="How amounts in the local currency are rounded to cents."
                    onChange={(v) => update({ ...shown, base_rounding: v }, { base_rounding: v })}
                  />
                  {curLoaded.data && (
                    <TextField label="Amount Decimal Places" value={String(curLoaded.data.base_scale)} readOnly />
                  )}
                  <LookupField
                    label="Rounding Gain Account"
                    options={accounts.for({ includeId: shown.base_rounding_gain_account_id })}
                    explainMissing={accounts.missing}
                    value={shown.base_rounding_gain_account_id}
                    onPick={(v) =>
                      update(
                        { ...shown, base_rounding_gain_account_id: Number(v) },
                        { base_rounding_gain_account_id: Number(v) },
                      )
                    }
                    onClear={() =>
                      update(
                        { ...shown, base_rounding_gain_account_id: null },
                        { base_rounding_gain_account_id: null },
                      )
                    }
                  />
                  <LookupField
                    label="Rounding Loss Account"
                    options={accounts.for({ includeId: shown.base_rounding_loss_account_id })}
                    explainMissing={accounts.missing}
                    value={shown.base_rounding_loss_account_id}
                    onPick={(v) =>
                      update(
                        { ...shown, base_rounding_loss_account_id: Number(v) },
                        { base_rounding_loss_account_id: Number(v) },
                      )
                    }
                    onClear={() =>
                      update(
                        { ...shown, base_rounding_loss_account_id: null },
                        { base_rounding_loss_account_id: null },
                      )
                    }
                  />
                </>
              }
            />
          </FastTab>
        )}
        {shown && (
          <FastTab title="Fiscal Year & Closing" summary={[MONTHS[shown.fiscal_year_start - 1] ?? ""]}>
            <FieldGrid
              left={
                <>
                  <ChoiceField
                    label="Fiscal Year Starting Month"
                    value={String(shown.fiscal_year_start)}
                    choices={MONTHS.map((m, i) => ({ value: String(i + 1), text: m }))}
                    info="Can only be changed before anything is posted."
                    onChange={(v) =>
                      update({ ...shown, fiscal_year_start: Number(v) }, { fiscal_year_start: Number(v) })
                    }
                  />
                  <TextField label="Closed Fiscal Years" value={shown.closed_years.join(", ")} readOnly />
                </>
              }
              right={
                <>
                  <LookupField
                    label="Retained Earnings Acc."
                    options={accounts.for({ classes: ACCT_CLASSES.equity, includeId: shown.retained_earnings_account_id })}
                    explainMissing={accounts.missing}
                    value={shown.retained_earnings_account_id}
                    onPick={(v) =>
                      update(
                        { ...shown, retained_earnings_account_id: Number(v) },
                        { retained_earnings_account_id: Number(v) },
                      )
                    }
                  />
                </>
              }
            />
          </FastTab>
        )}
        {curLoaded.data && (
          <FastTab title="Currency" summary={[curLoaded.data.base_currency]}>
            <FieldGrid
              left={<TextField label="LCY Code" value={curLoaded.data.base_currency} readOnly />}
              right={
                <TextField
                  label="Foreign Currencies"
                  value={curLoaded.data.currencies.map((c) => c.code).join(", ")}
                  readOnly
                />
              }
            />
          </FastTab>
        )}
        {rcShown && (
          <FastTab
            title="Reporting"
            summary={[rcShown.reporting_currency ?? "", rcShown.active ? "Active" : "Not active"]}
          >
            <FieldGrid
              left={
                <>
                  <ChoiceField
                    label="Additional Reporting Currency"
                    value={rcShown.reporting_currency ?? ""}
                    choices={CURRENCY_CHOICES.filter((c) => c.value !== rcShown.base_currency)}
                    onChange={
                      rcBusy
                        ? undefined
                        : (v) => {
                            if (v !== rcShown.reporting_currency) void runRc(() => glApi.setReportingCurrency(book, v));
                          }
                    }
                    info="The second currency every entry is also kept in. It can't be changed once entries are posted."
                  />
                  <TextField
                    label="Status"
                    value={rcShown.reporting_currency ? (rcShown.active ? "Active" : "Not active") : ""}
                    readOnly
                  />
                </>
              }
              right={
                <>
                  {rcShown.problem && <TextField label="Problem" value={rcShown.problem} readOnly />}
                  {missing.length > 0 && <TextField label="Missing Exchange Rates" value={missingText} readOnly />}
                </>
              }
            />
          </FastTab>
        )}
        {shown && (
          <FastTab title="Application">
            <FieldGrid
              left={
                // BACKEND-GAP(no-api): Appln. Rounding Precision (LCY) can be set with PUT gl/currencies/{LCY}/appln-rounding but no endpoint returns it (GET gl/currencies/{LCY} always gives 0); Pmt. Disc. / Payment Tolerance fields and App. Dimension Posting are missing.
                <TextField label="Appln. Rounding Precision" value="" readOnly />
              }
            />
          </FastTab>
        )}
        <NumberSeriesTab area="general_ledger" />
      </CardPage>
      <RecordDialog
        open={closing && shown !== null}
        title="Close Income Statement"
        yesLabel="OK"
        editing={false}
        initial={
          shown
            ? {
                end: yearEnd(shown.fiscal_year_start, lastYear),
                doc: `CLOSE-${lastYear}`,
                ext: "",
                acc: shown.retained_earnings_account_id,
                lines: "balance",
                desc: `Close income statement ${lastYear}`,
              }
            : {}
        }
        fields={[
          { key: "end", label: "Fiscal Year Ending Date", kind: "date", required: true },
          { key: "doc", label: "Document No.", required: true },
          { key: "ext", label: "External Document No." },
          { key: "acc", label: "Retained Earnings Acc.", kind: "lookup", options: accounts.for({ classes: ACCT_CLASSES.equity }), required: true },
          {
            key: "lines",
            label: "Post to Retained Earnings Acc.",
            kind: "choice",
            choices: [
              { value: "balance", text: "Balance" },
              { value: "details", text: "Details" },
            ],
          },
          { key: "desc", label: "Posting Description", required: true },
        ]}
        onClose={() => {
          setClosing(false);
          if (searchParams.has("run")) setSearchParams({}, { replace: true });
        }}
        onSave={async (f) => {
          const r = await setupApi.closeYear(book, {
            fiscal_year_end: str(f, "end"),
            document_no: str(f, "doc"),
            external_document_no: opt(f, "ext"),
            retained_earnings_account_id: typeof f.acc === "number" ? f.acc : null,
            retained_earnings_lines: str(f, "lines") === "details" ? "details" : "balance",
            description: str(f, "desc"),
          });
          setClosing(false);
          navigate(`/b/${encodeURIComponent(book)}/gl/vouchers`, selectAfterPost(r.transaction_id));
        }}
      />
    </>
  );
}
