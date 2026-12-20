import { useEffect, useRef, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { MessageBar, MessageBarBody } from "@fluentui/react-components";
import {
  DeleteRegular,
  DocumentTableRegular,
  LockClosedRegular,
  LockOpenRegular,
  ReceiptRegular,
  ScalesRegular,
  TextBulletListSquareRegular,
} from "@fluentui/react-icons";
import { bankApi, type BankAccount, type UpdateBankAccountReq } from "../../api/bank";
import { ApiError } from "../../api/client";
import { glApi } from "../../api/gl";
import { amount, money, date } from "../../lib/format";
import { isOpenAmount } from "../../lib/ledger";
import { useLoad } from "../../lib/useLoad";
import { CardPage } from "../../templates/CardPage";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { SeriesNoField } from "../../templates/parts/SeriesNoField";
import { FastTab } from "../../templates/parts/FastTab";
import { ChoiceField, FieldGrid, LookupField, SwitchField, TextField } from "../../templates/parts/Field";
import type { SaveState } from "../../templates/parts/PageHeader";

interface NewBank {
  code: string;
  name: string;
  external_account_no: string;
  currency: string;
  posting_group: string | null;
}

const toUpdate = (a: BankAccount): UpdateBankAccountReq => ({
  code: a.code,
  name: a.name,
  external_account_no: a.external_account_no,
  blocked: a.blocked,
  posting_group: a.posting_group,
});

export function BankAccountCardPage() {
  const navigate = useNavigate();
  const { book = "", id = "new" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const isNew = id === "new";
  const loaded = useLoad(
    () =>
      Promise.all([
        isNew ? Promise.resolve(null) : bankApi.account(book, Number(id)),
        glApi.accounts(book),
        glApi.currencies(book),
        bankApi.postingGroups(book),
      ]),
    [book, id],
  );
  const [rec, setRec] = useState<BankAccount | null>(null);
  const [form, setForm] = useState<NewBank>({ code: "", name: "", external_account_no: "", currency: "", posting_group: null });
  const [save, setSave] = useState<SaveState>("saved");
  const [error, setError] = useState<string | null>(null);
  const [confirmDelete, setConfirmDelete] = useState(false);
  const [blockFallback, setBlockFallback] = useState<string | null>(null);
  const [groupChange, setGroupChange] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const latest = useRef<BankAccount | null>(null);
  const queue = useRef<Promise<void>>(Promise.resolve());
  const createKey = useRef(crypto.randomUUID());

  const show = (a: BankAccount) => {
    latest.current = a;
    setRec(a);
    setForm({ code: a.code, name: a.name, external_account_no: a.external_account_no, currency: a.currency, posting_group: a.posting_group });
  };
  useEffect(() => {
    const a = loaded.data?.[0];
    if (a) show(a);
    else if (loaded.data) setForm((f) => ({ ...f, currency: f.currency || loaded.data![2].base_currency }));
  }, [loaded.data]);

  const commit = (patch: Partial<UpdateBankAccountReq>) => {
    queue.current = queue.current.then(async () => {
      const current = latest.current;
      if (!current) return;
      const before = toUpdate(current);
      const body = { ...before, ...patch };
      if (JSON.stringify(body) === JSON.stringify(before)) return;
      setSave("saving");
      try {
        show(await bankApi.updateAccount(book, current.id, { ...body, expected_version: current.version }));
        setSave("saved");
        setError(null);
      } catch (e) {
        setSave("error");
        setError(e instanceof Error ? e.message : String(e));
      }
    });
  };
  const commitBlocked = (blocked: boolean) => {
    queue.current = queue.current.then(async () => {
      const current = latest.current;
      if (!current || current.blocked === blocked) return;
      setSave("saving");
      try {
        show(await bankApi.block(book, current.id, { blocked, expected_version: current.version }));
        setSave("saved");
        setError(null);
      } catch (e) {
        setSave("error");
        setError(e instanceof Error ? e.message : String(e));
      }
    });
  };
  const commitNew = (next: NewBank) => {
    setForm(next);
    if (!next.name.trim() || !next.currency || next.posting_group === null) return;
    const body = { ...next, code: next.code.trim() || undefined, name: next.name.trim(), posting_group: next.posting_group };
    queue.current = queue.current.then(async () => {
      setSave("saving");
      try {
        const made = await bankApi.createAccount(book, body, createKey.current);
        navigate(`${bookPath}/bank/accounts/${made.id}`, { replace: true });
      } catch (e) {
        setSave("error");
        setError(e instanceof Error ? e.message : String(e));
      }
    });
  };
  const remove = async () => {
    if (!rec) return;
    setBusy(true);
    setError(null);
    try {
      await bankApi.deleteAccount(book, rec.id);
      navigate(`${bookPath}/bank/accounts`, { replace: true });
    } catch (e) {
      setConfirmDelete(false);
      if (e instanceof ApiError && (e.status === 409 || e.code === "Book.RecordInUse")) {
        setBlockFallback(e.message);
      } else {
        setError(e instanceof Error ? e.message : String(e));
      }
    } finally {
      setBusy(false);
    }
  };
  const blockInstead = async () => {
    setBlockFallback(null);
    commitBlocked(true);
  };
  const field = (k: "code" | "name" | "external_account_no") => ({
    value: form[k],
    onChange: (v: string) => setForm({ ...form, [k]: v }),
    onCommit: () => (rec ? commit({ [k]: form[k].trim() }) : commitNew(form)),
  });

  const [, accounts = [], currencies = null, groups = []] = loaded.data ?? [];
  const groupAccount = (code: string | null) => {
    const g = groups.find((x) => x.code === code);
    return g ? accounts.find((a) => a.id === g.gl_account) : undefined;
  };
  const fitsCurrency = (code: string, currency: string) => {
    const a = groupAccount(code);
    return !a?.only_currency || a.only_currency === currency;
  };
  const groupChoices = groups
    .filter((g) => g.code === form.posting_group || fitsCurrency(g.code, form.currency))
    .map((g) => ({ id: g.code, code: g.code, name: g.description }));
  const gl = groupAccount(form.posting_group);
  const currencyChoices = currencies
    ? [currencies.base_currency, ...currencies.currencies.map((c) => c.code)]
        .filter((c, i, all) => all.indexOf(c) === i)
        .map((c) => ({ value: c, text: c }))
    : [];

  return (
    <CardPage
      caption="Bank Account Card"
      title={rec ? `${rec.code} · ${rec.name}` : ""}
      save={rec || save !== "saved" ? save : undefined}
      // Tabs from page 370 (Promoted). BACKEND-GAP(missing): Positive Pay Export, the Bank Statement
      // Service tab, Dimensions, Statistics, Comments, Contact, Receivables-Payables, Check Ledger
      // Entries, Cash Receipt / Payment Journals: nothing in the backend.
      groups={[
        {
          label: "Bank Account",
          actions: [
            {
              label: "Ledger Entries",
              icon: <TextBulletListSquareRegular />,
              disabled: !rec,
              onClick: () => rec && navigate(`${bookPath}/bank/entries?bank_account=${rec.id}`),
            },
            {
              label: "Statements",
              icon: <ReceiptRegular />,
              disabled: !rec,
              onClick: () => rec && navigate(`${bookPath}/bank/statements?bank_account=${rec.id}`),
            },
            {
              label: "Bank Acc. Reconciliations",
              icon: <ScalesRegular />,
              disabled: !rec,
              onClick: () => rec && navigate(`${bookPath}/bank/reconciliations?bank_account=${rec.id}`),
            },
            rec?.blocked
              ? { label: "Unblock", icon: <LockOpenRegular />, onClick: () => commitBlocked(false) }
              : { label: "Block", icon: <LockClosedRegular />, disabled: !rec, onClick: () => commitBlocked(true) },
            {
              label: "Delete",
              icon: <DeleteRegular />,
              disabled: !rec,
              onClick: () => setConfirmDelete(true),
            },
          ],
        },
        {
          label: "Report",
          actions: [
            {
              label: "Detail Trial Balance",
              icon: <DocumentTableRegular />,
              disabled: !gl,
              onClick: () => gl && navigate(`${bookPath}/reports/detail-trial-balance?account_filter=${encodeURIComponent(gl.code)}`),
            },
          ],
        },
      ]}
      loading={loaded.loading || (!loaded.data && !loaded.error)}
      error={loaded.error}
    >
      {error && (
        <MessageBar intent="error">
          <MessageBarBody>{error}</MessageBarBody>
        </MessageBar>
      )}
      {/* BACKEND-GAP(field): Bank Branch No., Search Name, Min. Balance, Our Contact Code, the
          Communication FastTab (address, phone, e-mail), Last Check No., SWIFT Code, IBAN, Bank
          Statement Import Format (page 370): a bank account has none of them. */}
      <FastTab title="General">
        <FieldGrid
          left={
            <>
              {rec ? (
                <TextField label="No." {...field("code")} />
              ) : (
                <SeriesNoField usage="bank_account" value={form.code} onChange={(v) => setForm({ ...form, code: v })} />
              )}
              <TextField label="Name" {...field("name")} />
              <TextField label="Bank Account No." {...field("external_account_no")} />
            </>
          }
          right={
            <>
              <TextField label="Balance" value={rec ? amount(rec.book_balance.amount, rec.book_balance.currency) : ""} readOnly number />
              <SwitchField
                label="Blocked"
                checked={rec?.blocked ?? false}
                onChange={rec ? commitBlocked : undefined}
              />
            </>
          }
        />
      </FastTab>
      <FastTab title="Posting" summary={[form.currency]}>
        <FieldGrid
          left={
            rec ? (
              <>
                <TextField label="Currency Code" value={rec.currency} readOnly />
                <LookupField
                  label="Bank Acc. Posting Group"
                  required
                  display="code"
                  headers={["Code", "Description"]}
                  options={groupChoices}
                  value={form.posting_group}
                  onPick={(v) => {
                    const next = String(v);
                    if (next === rec.posting_group) return;
                    if (isOpenAmount(rec.book_balance.amount)) {
                      setGroupChange(next);
                      return;
                    }
                    setForm({ ...form, posting_group: next });
                    commit({ posting_group: next });
                  }}
                />
              </>
            ) : (
              <>
                <ChoiceField
                  label="Currency Code"
                  value={form.currency}
                  choices={currencyChoices}
                  onChange={(v) => {
                    const keep = form.posting_group !== null && fitsCurrency(form.posting_group, v);
                    commitNew({ ...form, currency: v, posting_group: keep ? form.posting_group : null });
                  }}
                />
                <LookupField
                  label="Bank Acc. Posting Group"
                  required
                  display="code"
                  headers={["Code", "Description"]}
                  options={groupChoices}
                  value={form.posting_group}
                  onPick={(v) => commitNew({ ...form, posting_group: String(v) })}
                />
              </>
            )
          }
          right={
            <>
              <TextField label="Last Statement No." value={rec?.last_statement_no ?? ""} readOnly />
              <TextField label="Balance Last Statement" value={rec ? amount(rec.last_statement_balance, rec.currency) : ""} readOnly number />
              <TextField label="Last Statement Date" value={rec ? date(rec.last_statement_date) : ""} readOnly />
            </>
          }
        />
      </FastTab>
      <ConfirmDialog
        open={confirmDelete}
        title="Delete Bank Account"
        busy={busy}
        onNo={() => setConfirmDelete(false)}
        onYes={() => void remove()}
      >
        {rec ? `Delete bank account ${rec.code} (${rec.name})?` : ""}
      </ConfirmDialog>
      <ConfirmDialog
        open={blockFallback !== null}
        title="Cannot Delete Bank Account — Block Instead?"
        busy={busy}
        yesLabel="Block"
        noLabel="Cancel"
        onNo={() => setBlockFallback(null)}
        onYes={() => void blockInstead()}
      >
        {blockFallback || "This bank account has posted entries or statements and cannot be deleted. Block it instead?"}
      </ConfirmDialog>
      <ConfirmDialog
        open={groupChange !== null}
        title="Change Bank Acc. Posting Group"
        onNo={() => setGroupChange(null)}
        onYes={() => {
          const next = groupChange;
          setGroupChange(null);
          if (next === null) return;
          setForm({ ...form, posting_group: next });
          commit({ posting_group: next });
        }}
      >
        {rec && groupChange !== null
          ? `Bank account ${rec.code} has a balance of ${money(rec.book_balance.amount, rec.book_balance.currency)}. If you change the posting group to ${groupChange}, the existing balance stays on G/L account ${groupAccount(rec.posting_group)?.code ?? rec.posting_group}, and new transactions are posted to G/L account ${groupAccount(groupChange)?.code ?? groupChange}.\n\nDo you want to change the posting group?`
          : ""}
      </ConfirmDialog>
    </CardPage>
  );
}
