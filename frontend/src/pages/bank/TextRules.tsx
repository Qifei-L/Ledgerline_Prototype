import { isDecimal } from "../../lib/decimal";
import { useState } from "react";
import { useParams } from "react-router-dom";
import { Checkbox, MessageBar, MessageBarBody, makeStyles, tokens } from "@fluentui/react-components";
import { AddRegular, DeleteRegular } from "@fluentui/react-icons";
import { bankApi, type NewTextRule, type RuleSide, type TextRule } from "../../api/bank";
import { glApi } from "../../api/gl";
import { amount, label } from "../../lib/format";
import { useLoad } from "../../lib/useLoad";
import { useBankGroupAccounts } from "../../lib/useBankGroupAccounts";
import { ListPage } from "../../templates/ListPage";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { ChoiceField, LookupField, SwitchField, TextField } from "../../templates/parts/Field";
import { ReadOnlyCheck } from "../../templates/parts/Cells";

const useStyles = makeStyles({ body: { display: "grid", rowGap: tokens.spacingVerticalS, marginTop: tokens.spacingVerticalM } });

type TargetKind = "gl_account" | "customer" | "vendor" | "bank_account";

export function TextRulesPage() {
  const s = useStyles();
  const { book = "" } = useParams();
  const [reload, setReload] = useState(0);
  const loaded = useLoad(() => Promise.all([bankApi.textRules(book), glApi.accounts(book)]), [book, reload]);
  const [selected, setSelected] = useState<number | null>(null);
  const [dialog, setDialog] = useState<"new" | "delete" | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [text, setText] = useState("");
  const [wholeWord, setWholeWord] = useState(false);
  const [side, setSide] = useState<RuleSide>("any");
  const [min, setMin] = useState("");
  const [max, setMax] = useState("");
  const [kind, setKind] = useState<TargetKind>("gl_account");
  const [inflow, setInflow] = useState<number | null>(null);
  const [outflow, setOutflow] = useState<number | null>(null);
  const [party, setParty] = useState("");
  const [priority, setPriority] = useState("10");
  const [newError, setNewError] = useState<string | null>(null);
  const bankGroupAccounts = useBankGroupAccounts(book);

  const [rules, accounts] = loaded.data ?? [[], []];
  const accountById = new Map(accounts.map((a) => [a.id, a]));
  const rows = [...rules].sort((a, b) => a.priority - b.priority || a.rule_no - b.rule_no);
  const current = rows.find((r) => r.rule_no === selected) ?? rows[0] ?? null;
  const options = accounts
    .filter((a) => a.kind === "posting" && !a.blocked && !bankGroupAccounts.has(a.id))
    .map((a) => ({ id: a.id, code: a.code, name: a.name }));
  const missing = (t: string) => {
    const a = accounts.find((x) => x.code.toLowerCase() === t.toLowerCase());
    if (a && bankGroupAccounts.has(a.id))
      return `G/L account ${a.code} ${a.name} is the account of a bank account posting group. To match statement lines to a bank account, set Bal. Source Type to Bank Account.`;
    if (a && a.blocked) return `G/L account ${a.code} ${a.name} is blocked.`;
    if (a) return `G/L account ${a.code} ${a.name} is a heading or total account. Choose a posting account.`;
    return `There is no G/L account ${t}. Choose an account from the list.`;
  };
  const code = (id: number | null) => {
    if (id === null) return "";
    const a = accountById.get(id);
    return a ? `${a.code} · ${a.name}` : "";
  };

  const run = async (what: () => Promise<unknown>) => {
    setBusy(true);
    setError(null);
    try {
      await what();
      setReload((n) => n + 1);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
      setDialog(null);
    }
  };
  const create = async () => {
    setBusy(true);
    setNewError(null);
    try {
      await bankApi.createTextRule(book, body());
      setDialog(null);
      setReload((n) => n + 1);
    } catch (e) {
      setNewError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };
  const body = (): NewTextRule => ({
    match_pattern: text.trim(),
    whole_word: wholeWord,
    side,
    min_amount: min.trim() || null,
    max_amount: max.trim() || null,
    target:
      kind === "gl_account"
        ? { gl_account: { inflow_account: inflow, outflow_account: outflow, dimensions: [] } }
        : { party_hint: { party_kind: kind, party_code: party.trim() } },
    priority: Number(priority) || 0,
    enabled: true,
  });
  const ok =
    text.trim() !== "" &&
    (min.trim() === "" || isDecimal(min)) &&
    (max.trim() === "" || isDecimal(max)) &&
    /^\d+$/.test(priority.trim()) &&
    (kind === "gl_account" ? inflow !== null || outflow !== null : party.trim() !== "");

  const columns: Column<TextRule>[] = [
    { id: "text", header: "Mapping Text", width: 200, render: (r) => r.match_pattern },
    { id: "whole", header: "Whole Word", width: 80, render: (r) => <ReadOnlyCheck checked={r.whole_word} label="Whole Word" /> },
    {
      id: "side",
      header: "Direction",
      width: 90,
      render: (r) => (r.side === "debit" ? "Money in" : r.side === "credit" ? "Money out" : label(r.side)),
    },
    { id: "min", header: "Min. Amount", width: 100, align: "end", render: (r) => amount(r.min_amount) },
    { id: "max", header: "Max. Amount", width: 100, align: "end", render: (r) => amount(r.max_amount) },
    {
      id: "debit",
      header: "Debit Account",
      width: 190,
      render: (r) => ("gl_account" in r.target ? code(r.target.gl_account.inflow_account) : ""),
    },
    {
      id: "credit",
      header: "Credit Account",
      width: 190,
      render: (r) => ("gl_account" in r.target ? code(r.target.gl_account.outflow_account) : ""),
    },
    {
      id: "srctype",
      header: "Bal. Source Type",
      width: 110,
      render: (r) => ("party_hint" in r.target ? label(r.target.party_hint.party_kind) : "G/L Account"),
    },
    {
      id: "srcno",
      header: "Bal. Source No.",
      width: 110,
      render: (r) => ("party_hint" in r.target ? r.target.party_hint.party_code : ""),
    },
    { id: "prio", header: "Priority", width: 70, align: "end", render: (r) => String(r.priority) },
    {
      id: "enabled",
      header: "Enabled",
      width: 70,
      render: (r) => (
        <Checkbox
          checked={r.enabled}
          disabled={busy}
          aria-label="Enabled"
          onChange={(_, v) => void run(() => bankApi.toggleTextRule(book, r.rule_no, v.checked === true))}
        />
      ),
    },
  ];

  return (
    <>
      <ListPage
        caption="Text-to-Account Mapping"
        title="Text-to-Account Mapping"
        quick={[
          {
            label: "New",
            icon: <AddRegular />,
            onClick: () => {
              setText("");
              setWholeWord(false);
              setSide("any");
              setMin("");
              setMax("");
              setKind("gl_account");
              setInflow(null);
              setOutflow(null);
              setParty("");
              setPriority("10");
              setNewError(null);
              setDialog("new");
            },
          },
          { label: "Delete", icon: <DeleteRegular />, disabled: !current || busy, onClick: () => setDialog("delete") },
        ]}
        loading={loaded.loading && !loaded.data}
        error={loaded.error}
      >
        {error && (
          <MessageBar intent="error">
            <MessageBarBody>{error}</MessageBarBody>
          </MessageBar>
        )}
        <DataTable
          label="Text-to-Account Mapping"
          rows={rows}
          columns={columns}
          rowKey={(r) => r.rule_no}
          selectedKey={current?.rule_no ?? null}
          onSelect={(r) => setSelected(r.rule_no)}
        />
      </ListPage>
      <ConfirmDialog
        open={dialog === "new"}
        title="Text-to-Account Mapping"
        busy={busy}
        yesLabel="Save"
        noLabel="Cancel"
        canConfirm={ok}
        onYes={() => void create()}
        onNo={() => setDialog(null)}
      >
        {"New mapping"}
        <div className={s.body}>
          {newError && (
            <MessageBar intent="error">
              <MessageBarBody>{newError}</MessageBarBody>
            </MessageBar>
          )}
          <TextField label="Mapping Text" value={text} onChange={setText} />
          <SwitchField label="Whole Word" checked={wholeWord} onChange={setWholeWord} />
          <ChoiceField
            label="Direction"
            value={side}
            choices={[
              { value: "any", text: "Any" },
              { value: "debit", text: "Money in" },
              { value: "credit", text: "Money out" },
            ]}
            onChange={(v) => setSide(v as RuleSide)}
          />
          <TextField label="Min. Amount" value={min} onChange={setMin} number />
          <TextField label="Max. Amount" value={max} onChange={setMax} number />
          <ChoiceField
            label="Bal. Source Type"
            value={kind}
            choices={[
              { value: "gl_account", text: "G/L Account" },
              { value: "customer", text: "Customer" },
              { value: "vendor", text: "Vendor" },
              { value: "bank_account", text: "Bank Account" },
            ]}
            onChange={(v) => setKind(v as TargetKind)}
          />
          {kind === "gl_account" ? (
            <>
              <LookupField label="Debit Acc. No." options={options} value={inflow} onPick={(v) => setInflow(Number(v))} explainMissing={missing} />
              <LookupField label="Credit Acc. No." options={options} value={outflow} onPick={(v) => setOutflow(Number(v))} explainMissing={missing} />
            </>
          ) : (
            <TextField label="Bal. Source No." value={party} onChange={setParty} />
          )}
          <TextField label="Priority" value={priority} onChange={setPriority} number />
        </div>
      </ConfirmDialog>
      <ConfirmDialog
        open={dialog === "delete"}
        title="Delete"
        busy={busy}
        onYes={() => current && void run(() => bankApi.deleteTextRule(book, current.rule_no))}
        onNo={() => setDialog(null)}
      >
        {`Do you want to delete the mapping "${current?.match_pattern ?? ""}"?`}
      </ConfirmDialog>
    </>
  );
}
