import { useRef, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Caption1, MessageBar, MessageBarBody } from "@fluentui/react-components";
import { AddRegular, DeleteRegular, EditRegular, EyeRegular, GridRegular } from "@fluentui/react-icons";
import {
  TAX_KINDS,
  taxApi,
  type AccountSource,
  type AllocationDirection,
  type TaxAllocation,
  type TaxCalcType,
  type TaxKind,
  type TaxType,
} from "../../api/tax";
import { ACCOUNT_LOOKUP_HEADERS, withAccountColumns } from "../../lib/accountFilter";
import { isDecimal } from "../../lib/decimal";
import { withTrailingBlank } from "../../lib/lineKeys";
import {
  ACCOUNT_SOURCE_TEXT,
  CALC_TYPE_TEXT,
  MISSING_ACCOUNT,
  TAX_KIND_TEXT,
  UNBALANCED_LEAVE_QST,
  allocationMissing,
  allocationSummary,
  allocationTotals,
  allocationsBalanced,
  calcTypesFor,
  typeMissingAccount,
} from "../../lib/taxSetup";
import { useLeaveGuard } from "../../lib/useLeaveGuard";
import { useLoad } from "../../lib/useLoad";
import { CardPage } from "../../templates/CardPage";
import { ListPage } from "../../templates/ListPage";
import { ActionBar } from "../../templates/parts/ActionBar";
import { CellChoice, CellLookup, CellText, ReadOnlyCheck, StyledText } from "../../templates/parts/Cells";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FastTab } from "../../templates/parts/FastTab";
import { ChoiceField, FieldGrid, SwitchField, TextField } from "../../templates/parts/Field";
import { LinesGrid, type LineColumn } from "../../templates/parts/LinesGrid";
import type { SaveState } from "../../templates/parts/PageHeader";
import { useAccounts } from "../settings/GlSetup";

const SAVE_DELAY_MS = 600;
const base = (book: string) => `/b/${encodeURIComponent(book)}/tax/types`;

const missingText = <StyledText look="unfavorable">{MISSING_ACCOUNT}</StyledText>;

export function TaxTypesPage() {
  const { book = "" } = useParams();
  const navigate = useNavigate();
  const [n, setN] = useState(0);
  const loaded = useLoad(() => taxApi.taxTypes(book), [book, n]);
  const accounts = useAccounts(book);
  const [query, setQuery] = useState("");
  const [selected, setSelected] = useState<string | null>(null);
  const [deleting, setDeleting] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const code = (id: number | null) => (id == null ? "" : (accounts.all.find((a) => a.id === id)?.code ?? ""));
  const q = query.trim().toLowerCase();
  const rows = (loaded.data ?? []).filter((r) => q === "" || `${r.code} ${r.description}`.toLowerCase().includes(q));
  const current = rows.find((r) => r.code === selected) ?? rows[0] ?? null;
  const open = (r: TaxType) => navigate(`${base(book)}/${encodeURIComponent(r.code)}`);
  const missing = (loaded.data ?? []).filter(typeMissingAccount);
  const side = (r: TaxType, d: AllocationDirection) =>
    allocationSummary(
      r.allocations.filter((a) => a.direction === d),
      code,
    );
  const columns: Column<TaxType>[] = [
    { id: "code", header: "Code", width: 110, render: (r) => r.code },
    { id: "description", header: "Description", width: 220, render: (r) => r.description },
    { id: "kind", header: "Kind", width: 70, render: (r) => TAX_KIND_TEXT[r.kind] ?? r.kind },
    { id: "rate", header: "Tax %", width: 70, align: "end", render: (r) => r.rate_pct },
    { id: "calc", header: "Calculation Type", width: 150, render: (r) => CALC_TYPE_TEXT[r.calc_type] ?? r.calc_type },
    {
      id: "unrealized",
      header: "Unrealized VAT",
      width: 90,
      render: (r) => <ReadOnlyCheck checked={r.unrealized} label="Unrealized VAT" />,
    },
    {
      id: "register",
      header: "In Tax Register",
      width: 90,
      render: (r) => <ReadOnlyCheck checked={r.in_register} label="In Tax Register" />,
    },
    { id: "sales", header: "Sales Allocation", width: 200, render: (r) => side(r, "sales") },
    { id: "purchase", header: "Purchase Allocation", width: 200, render: (r) => side(r, "purchase") },
    { id: "status", header: "Status", width: 140, render: (r) => (typeMissingAccount(r) ? missingText : "") },
    { id: "blocked", header: "Blocked", width: 70, render: (r) => <ReadOnlyCheck checked={r.blocked} label="Blocked" /> },
  ];
  return (
    <>
      <ListPage
        caption="Tax Types"
        title="Tax Types"
        search={{ value: query, onChange: setQuery }}
        quick={[
          { label: "New", icon: <AddRegular />, onClick: () => navigate(`${base(book)}/new`) },
          { label: "Edit", icon: <EditRegular />, disabled: !current, onClick: () => current && open(current) },
          { label: "View", icon: <EyeRegular />, disabled: !current, onClick: () => current && open(current) },
          { label: "Delete", icon: <DeleteRegular />, disabled: !current, onClick: () => setDeleting(true) },
        ]}
        groups={[
          {
            label: "Process",
            actions: [
              {
                label: "VAT Posting Setup",
                icon: <GridRegular />,
                onClick: () => navigate(`/b/${encodeURIComponent(book)}/tax/vat-posting-setup`),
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
        {missing.length > 0 && (
          <MessageBar intent="warning">
            <MessageBarBody>
              {`${MISSING_ACCOUNT} on ${missing.map((t) => t.code).join(", ")}. Open the tax type and choose an account on each allocation line marked ${MISSING_ACCOUNT}.`}
            </MessageBarBody>
          </MessageBar>
        )}
        <DataTable
          label="Tax Types"
          rows={rows}
          columns={columns}
          rowKey={(r) => r.code}
          selectedKey={current?.code ?? null}
          onSelect={(r) => setSelected(r.code)}
          onOpen={open}
        />
      </ListPage>
      <ConfirmDialog
        open={deleting}
        title="Delete - Tax Types"
        busy={busy}
        onYes={async () => {
          if (!current) return;
          setBusy(true);
          try {
            await taxApi.deleteTaxType(book, current.code);
            setError(null);
            setN((x) => x + 1);
          } catch (e) {
            setError(e instanceof Error ? e.message : String(e));
          } finally {
            setBusy(false);
            setDeleting(false);
          }
        }}
        onNo={() => setDeleting(false)}
      >
        {current ? `Delete tax type ${current.code}?` : ""}
      </ConfirmDialog>
    </>
  );
}

type Draft = Omit<TaxType, "version">;

const NEW_TYPE: Draft = {
  code: "",
  description: "",
  kind: "vat",
  rate_pct: "0",
  calc_type: "normal",
  unrealized: false,
  in_register: true,
  blocked: false,
  allocations: [],
};

const isBlank = (a: TaxAllocation) =>
  a.pct.trim() === "" && a.account == null && a.unrealized_account == null && a.account_source === "fixed";

const blank = (lineNo: number, direction: AllocationDirection): TaxAllocation => ({
  line_no: lineNo,
  direction,
  pct: "",
  account_source: "fixed",
  account: null,
  unrealized_account: null,
});

const lineOk = (a: TaxAllocation) => isDecimal(a.pct.trim());

export function TaxTypeCardPage() {
  const navigate = useNavigate();
  const { book = "", code } = useParams();
  const isNew = code === undefined;
  const loaded = useLoad(() => (isNew ? Promise.resolve(null) : taxApi.taxType(book, code)), [book, code]);
  const accounts = useAccounts(book);
  const [rec, setRec] = useState<Draft | null>(null);
  const [save, setSave] = useState<SaveState>("saved");
  const [error, setError] = useState<string | null>(null);
  const [selected, setSelected] = useState<{ dir: AllocationDirection; line: number } | null>(null);
  const [deleting, setDeleting] = useState(false);
  const [busy, setBusy] = useState(false);
  const version = useRef<number | null>(null);
  const savedCode = useRef<string | null>(null);
  const latest = useRef<Draft | null>(null);
  const timer = useRef<number | undefined>(undefined);
  const queue = useRef<Promise<void>>(Promise.resolve());
  const savedAlloc = useRef<TaxAllocation[]>([]);

  if (loaded.data && version.current === null && savedCode.current === null) {
    version.current = loaded.data.version;
    savedCode.current = loaded.data.code;
    savedAlloc.current = loaded.data.allocations;
  }
  const shown: Draft | null = rec ?? (isNew ? NEW_TYPE : (loaded.data ?? null));
  const filled = (shown?.allocations ?? []).filter((a) => !isBlank(a));
  const sideOk = (dir: AllocationDirection) => allocationsBalanced(filled.filter((a) => a.direction === dir));
  const balanced = sideOk("sales") && sideOk("purchase");
  const guard = useLeaveGuard(!balanced);
  const glOptions = withAccountColumns(accounts.options, accounts.all);
  const nameOf = (id: number | null) => (id == null ? "" : (accounts.all.find((a) => a.id === id)?.name ?? ""));

  const runSave = () => {
    queue.current = queue.current.then(async () => {
      const d = latest.current;
      if (!d) return;
      const typed = d.allocations.filter((a) => !isBlank(a));
      const ok = typed.every(lineOk) && allocationsBalanced(typed.filter((a) => a.direction === "sales")) &&
        allocationsBalanced(typed.filter((a) => a.direction === "purchase"));
      const lines = ok ? typed : savedAlloc.current;
      if (d.code.trim() === "" || !isDecimal(d.rate_pct.trim())) {
        setSave("error");
        setError("Fill in Code and Tax %.");
        return;
      }
      const body = {
        code: d.code.trim().toUpperCase(),
        description: d.description,
        kind: d.kind,
        calc_type: d.calc_type,
        in_register: d.in_register,
        blocked: d.blocked,
        rate_pct: d.rate_pct.trim(),
        unrealized: d.kind === "vat" && d.unrealized,
        allocations: lines.map((a) => ({
          ...a,
          pct: a.pct.trim(),
          account: a.account_source === "fixed" ? a.account : null,
          unrealized_account: d.kind === "vat" && d.unrealized ? a.unrealized_account : null,
        })),
      };
      try {
        const saved =
          savedCode.current === null
            ? await taxApi.createTaxType(book, { ...body, expected_version: null })
            : await taxApi.updateTaxType(book, savedCode.current, { ...body, expected_version: version.current });
        version.current = saved.version;
        savedAlloc.current = saved.allocations;
        const wasNew = savedCode.current === null;
        savedCode.current = saved.code;
        setSave("saved");
        setError(null);
        if (wasNew) guard.allowNext();
        if (wasNew) navigate(`${base(book)}/${encodeURIComponent(saved.code)}`, { replace: true });
      } catch (e) {
        setSave("error");
        setError(e instanceof Error ? e.message : String(e));
      }
    });
  };

  const update = (next: Draft) => {
    setRec(next);
    latest.current = next;
    setSave("saving");
    window.clearTimeout(timer.current);
    timer.current = window.setTimeout(runSave, SAVE_DELAY_MS);
  };

  if (!shown) {
    return (
      <CardPage caption="Tax Type Card" title={code ?? ""} loading={loaded.loading} error={loaded.error}>
        {null}
      </CardPage>
    );
  }

  const vat = shown.kind === "vat";
  const unreal = vat && shown.unrealized;
  const nextLineNo = () => Math.max(0, ...shown.allocations.map((a) => a.line_no)) + 1;
  const setLine = (dir: AllocationDirection, lineNo: number, patch: Partial<TaxAllocation>) => {
    const exists = shown.allocations.some((a) => a.line_no === lineNo);
    const allocations = exists
      ? shown.allocations.map((a) => (a.line_no === lineNo ? { ...a, ...patch } : a))
      : [...shown.allocations, { ...blank(lineNo, dir), ...patch }];
    update({ ...shown, allocations });
  };
  const removeLine = (lineNo: number) =>
    update({ ...shown, allocations: shown.allocations.filter((a) => a.line_no !== lineNo) });

  const grid = (dir: AllocationDirection, title: string) => {
    const own = shown.allocations.filter((a) => a.direction === dir);
    const rows = withTrailingBlank(own, isBlank, () => blank(nextLineNo(), dir));
    const totals = allocationTotals(own);
    const totalsText = `Positive lines total ${totals.plus}% (must be 0 or 100). Negative lines total ${totals.minus}% (must be 0 or -100).`;
    const sel = selected?.dir === dir ? selected.line : null;
    const focus = (a: TaxAllocation) => () => setSelected({ dir, line: a.line_no });
    const accountCell = (a: TaxAllocation, key: "account" | "unrealized_account", label: string) => (
      <CellLookup
        label={label}
        options={glOptions}
        headers={ACCOUNT_LOOKUP_HEADERS}
        listTitle="G/L Accounts"
        value={a[key]}
        onPick={(id) => setLine(dir, a.line_no, { [key]: Number(id) })}
        onFocus={focus(a)}
        disabled={key === "account" && a.account_source === "line_account"}
      />
    );
    const columns: LineColumn<TaxAllocation>[] = [
      {
        id: "pct",
        header: "Allocation %",
        width: 100,
        align: "end",
        render: (a) => (
          <CellText
            label="Allocation %"
            number
            value={a.pct}
            invalid={!isBlank(a) && !lineOk(a)}
            onChange={(v) => setLine(dir, a.line_no, { pct: v })}
            onFocus={focus(a)}
          />
        ),
      },
      {
        id: "source",
        header: "Account Source",
        width: 130,
        render: (a) => (
          <CellChoice
            label="Account Source"
            value={a.account_source}
            choices={(["fixed", "line_account"] as AccountSource[]).map((v) => ({ value: v, text: ACCOUNT_SOURCE_TEXT[v] }))}
            onChange={(v) =>
              setLine(dir, a.line_no, { account_source: v as AccountSource, account: v === "fixed" ? a.account : null })
            }
            onFocus={focus(a)}
          />
        ),
      },
      { id: "account", header: "Account No.", width: 120, render: (a) => accountCell(a, "account", "Account No.") },
      { id: "name", header: "Account Name", width: 200, render: (a) => nameOf(a.account) },
      ...(unreal
        ? [
            {
              id: "unreal",
              header: "Unrealized Account No.",
              width: 130,
              render: (a: TaxAllocation) => accountCell(a, "unrealized_account", "Unrealized Account No."),
            },
          ]
        : []),
      {
        id: "status",
        header: "Status",
        width: 140,
        render: (a) => (!isBlank(a) && allocationMissing(shown, a) ? missingText : ""),
      },
    ];
    return (
      <FastTab title={title} summary={[`+${totals.plus} / ${totals.minus}`]}>
        <ActionBar
          groups={[
            {
              label: "Line",
              actions: [
                {
                  label: "Delete Line",
                  icon: <DeleteRegular />,
                  disabled: sel === null || !own.some((a) => a.line_no === sel),
                  onClick: () => sel !== null && removeLine(sel),
                },
              ],
            },
          ]}
          part
        />
        <LinesGrid
          label={title}
          rows={rows}
          columns={columns}
          rowKey={(a) => a.line_no}
          selectedKey={sel}
          onSelect={(a) => setSelected({ dir, line: a.line_no })}
          minRows={3}
          keys={{
            onDeleteRow: (idx) => {
              const a = rows[idx];
              if (a && own.some((x) => x.line_no === a.line_no)) removeLine(a.line_no);
            },
          }}
        />
        {sideOk(dir) ? (
          <Caption1>{totalsText}</Caption1>
        ) : (
          <MessageBar intent="warning">
            <MessageBarBody>{`${totalsText} The allocation lines are not saved until they add up.`}</MessageBarBody>
          </MessageBar>
        )}
      </FastTab>
    );
  };

  return (
    <CardPage
      caption="Tax Type Card"
      title={isNew && savedCode.current === null ? "New" : `${shown.code} · ${shown.description}`}
      save={save}
      groups={[
        {
          label: "Process",
          actions: [
            {
              label: "Delete",
              icon: <DeleteRegular />,
              disabled: savedCode.current === null,
              onClick: () => setDeleting(true),
            },
            {
              label: "VAT Posting Setup",
              icon: <GridRegular />,
              onClick: () => navigate(`/b/${encodeURIComponent(book)}/tax/vat-posting-setup`),
            },
          ],
        },
      ]}
      loading={false}
      error={null}
    >
      {error && (
        <MessageBar intent="error">
          <MessageBarBody>{error}</MessageBarBody>
        </MessageBar>
      )}
      {typeMissingAccount({ ...shown, version: 0 }) && (
        <MessageBar intent="warning">
          <MessageBarBody>{`${MISSING_ACCOUNT}. Choose an account on each allocation line marked ${MISSING_ACCOUNT}.`}</MessageBarBody>
        </MessageBar>
      )}
      <FastTab title="General" summary={[shown.code, shown.description]}>
        <FieldGrid
          left={
            <>
              <TextField
                label="Code"
                required
                value={shown.code}
                readOnly={savedCode.current !== null}
                onChange={(v) => setRec({ ...shown, code: v.toUpperCase() })}
                onCommit={() => shown.code.trim() !== "" && update(shown)}
              />
              <TextField
                label="Description"
                value={shown.description}
                onChange={(v) => setRec({ ...shown, description: v })}
                onCommit={() => update(shown)}
              />
              <ChoiceField
                label="Kind"
                value={shown.kind}
                choices={TAX_KINDS.map((k) => ({ value: k, text: TAX_KIND_TEXT[k] }))}
                onChange={(v) => {
                  const kind = v as TaxKind;
                  const calc = calcTypesFor(kind, "normal").includes(shown.calc_type) ? shown.calc_type : "normal";
                  update({ ...shown, kind, calc_type: calc, unrealized: kind === "vat" && shown.unrealized });
                }}
              />
              <TextField
                label="Tax %"
                required
                number
                value={shown.rate_pct}
                onChange={(v) => setRec({ ...shown, rate_pct: v })}
                onCommit={() => update(shown)}
              />
              <ChoiceField
                label="Calculation Type"
                value={shown.calc_type}
                choices={calcTypesFor(shown.kind, shown.calc_type).map((c) => ({ value: c, text: CALC_TYPE_TEXT[c] }))}
                onChange={(v) => update({ ...shown, calc_type: v as TaxCalcType })}
              />
            </>
          }
          right={
            <>
              {vat && (
                <SwitchField
                  label="Unrealized VAT"
                  checked={shown.unrealized}
                  onChange={(v) => update({ ...shown, unrealized: v })}
                />
              )}
              <SwitchField
                label="In Tax Register"
                checked={shown.in_register}
                onChange={(v) => update({ ...shown, in_register: v })}
              />
              <SwitchField label="Blocked" checked={shown.blocked} onChange={(v) => update({ ...shown, blocked: v })} />
            </>
          }
        />
      </FastTab>
      {grid("sales", "Sales Allocation")}
      {grid("purchase", "Purchase Allocation")}
      <ConfirmDialog
        open={guard.asking}
        title="Tax Type Card"
        onYes={() => {
          const next = { ...shown, allocations: savedAlloc.current };
          setRec(next);
          latest.current = next;
          guard.leave();
        }}
        onNo={guard.stay}
      >
        {UNBALANCED_LEAVE_QST}
      </ConfirmDialog>
      <ConfirmDialog
        open={deleting}
        title="Delete - Tax Type"
        busy={busy}
        onYes={async () => {
          if (savedCode.current === null) return;
          setBusy(true);
          try {
            await taxApi.deleteTaxType(book, savedCode.current);
            guard.allowNext();
            navigate(base(book), { replace: true });
          } catch (e) {
            setError(e instanceof Error ? e.message : String(e));
          } finally {
            setBusy(false);
            setDeleting(false);
          }
        }}
        onNo={() => setDeleting(false)}
      >
        {`Delete tax type ${shown.code}?`}
      </ConfirmDialog>
    </CardPage>
  );
}
