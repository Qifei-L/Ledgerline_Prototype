import { useMemo, useRef, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Checkbox, MessageBar, MessageBarBody } from "@fluentui/react-components";
import { BookRegular, CopyRegular, FolderRegular, SettingsRegular } from "@fluentui/react-icons";
import { CardPage } from "../../templates/CardPage";
import { NumberSeriesTab } from "../settings/NumberSeriesTab";
import { FastTab } from "../../templates/parts/FastTab";
import { ChoiceField, FieldGrid, SwitchField, TextField } from "../../templates/parts/Field";
import type { SaveState } from "../../templates/parts/PageHeader";
import {
  assetsApi,
  type DepreciationBook,
  type DeprBookSummary,
  type FaSetup,
  DEPR_METHODS,
  deprMethod,
  deprMethodText,
  type FaClass,
  type FaPostingGroup,
  type PostingTypeFlags,
  type PostingTypeSetup,
} from "../../api/assets";
import { glApi } from "../../api/gl";
import { foundationApi } from "../../api/foundation";
import { ACCT_CLASSES, accountOptions } from "../../lib/accountFilter";
import { label } from "../../lib/format";
import { useLoad } from "../../lib/useLoad";
import { useBankGroupAccounts } from "../../lib/useBankGroupAccounts";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { RecordDialog, SetupList, bool, num, str, type Form } from "../settings/SetupList";
import { today } from "../../lib/period";
import { ReadOnlyCheck } from "../../templates/parts/Cells";

const yes = (v: boolean, l: string) => <ReadOnlyCheck checked={v} label={l} />;

const BC_DEPR_LIKE: PostingTypeFlags = {
  part_of_book_value: true,
  part_of_depreciable_basis: false,
  include_in_depr_calculation: true,
  include_in_gain_loss_calc: true,
  reverse_before_disposal: false,
  depreciation_type: true,
};

const BC_APPRECIATION: PostingTypeFlags = {
  part_of_book_value: true,
  part_of_depreciable_basis: true,
  include_in_depr_calculation: true,
  include_in_gain_loss_calc: false,
  reverse_before_disposal: false,
  depreciation_type: false,
};

const BC_POSTING_TYPE_SETUP: PostingTypeSetup = {
  write_down: BC_DEPR_LIKE,
  appreciation: BC_APPRECIATION,
  custom1: BC_DEPR_LIKE,
  custom2: BC_DEPR_LIKE,
};

const PT_TYPES: { key: keyof PostingTypeSetup; label: string }[] = [
  { key: "write_down", label: "Write-Down" },
  { key: "appreciation", label: "Appreciation" },
  { key: "custom1", label: "Custom 1" },
  { key: "custom2", label: "Custom 2" },
];

const PT_FLAGS: { key: keyof PostingTypeFlags; label: string }[] = [
  { key: "part_of_book_value", label: "Part of Book Value" },
  { key: "part_of_depreciable_basis", label: "Part of Depreciable Basis" },
  { key: "include_in_depr_calculation", label: "Include in Depr. Calculation" },
  { key: "include_in_gain_loss_calc", label: "Include in Gain/Loss Calc." },
  { key: "reverse_before_disposal", label: "Reverse before Disposal" },
  { key: "depreciation_type", label: "Depreciation Type" },
];

const ptKey = (t: string, f: string) => `pts.${t}.${f}`;

function ptForm(setup: PostingTypeSetup): Form {
  const form: Form = {};
  for (const t of PT_TYPES) for (const f of PT_FLAGS) form[ptKey(t.key, f.key)] = setup[t.key][f.key];
  return form;
}

function ptValue(form: Form): PostingTypeSetup {
  const flags = (t: keyof PostingTypeSetup) =>
    Object.fromEntries(PT_FLAGS.map((f) => [f.key, form[ptKey(t, f.key)] === true])) as unknown as PostingTypeFlags;
  return { write_down: flags("write_down"), appreciation: flags("appreciation"), custom1: flags("custom1"), custom2: flags("custom2") };
}

function PostingTypeSetupTable(props: { form: Form; patch: (values: Form) => void }) {
  return (
    <FastTab title="FA Posting Type Setup">
      <DataTable
        label="FA Posting Type Setup"
        rows={PT_TYPES}
        rowKey={(t) => t.key}
        columns={[
          { id: "type", header: "FA Posting Type", width: 120, render: (t) => t.label },
          ...PT_FLAGS.map((f) => ({
            id: f.key,
            header: f.label,
            width: 110,
            render: (t: (typeof PT_TYPES)[number]) => (
              <Checkbox
                aria-label={`${t.label} - ${f.label}`}
                checked={props.form[ptKey(t.key, f.key)] === true}
                onChange={(_, d) => props.patch({ [ptKey(t.key, f.key)]: d.checked === true })}
              />
            ),
          })),
        ]}
      />
    </FastTab>
  );
}

type DbBool = { [K in keyof DepreciationBook]: DepreciationBook[K] extends boolean ? K : never }[keyof DepreciationBook];

const DB_SWITCHES: { key: DbBool; label: string; integration?: boolean }[] = [
  { key: "default_book", label: "Default Depr. Book" },
  { key: "subtract_disc_in_purch_inv", label: "Subtract Disc. in Purch. Inv." },
  { key: "allow_indexation", label: "Allow Indexation" },
  { key: "allow_depr_below_zero", label: "Allow Depr. below Zero" },
  { key: "use_rounding_in_periodic_depr", label: "Use Rounding in Periodic Depr." },
  { key: "use_360_day_year", label: "Use 360-Day Year" },
  { key: "part_of_duplication_list", label: "Part of Duplication List" },
  { key: "vat_on_net_disposal_entries", label: "VAT on Net Disposal Entries" },
  { key: "gl_integration_acq_cost", label: "G/L Integration - Acq. Cost", integration: true },
  { key: "gl_integration_depreciation", label: "G/L Integration - Depreciation", integration: true },
  { key: "gl_integration_write_down", label: "G/L Integration - Write-Down", integration: true },
  { key: "gl_integration_appreciation", label: "G/L Integration - Appreciation", integration: true },
  { key: "gl_integration_custom1", label: "G/L Integration - Custom 1", integration: true },
  { key: "gl_integration_custom2", label: "G/L Integration - Custom 2", integration: true },
  { key: "gl_integration_disposal", label: "G/L Integration - Disposal", integration: true },
  { key: "gl_integration_maintenance", label: "G/L Integration - Maintenance", integration: true },
];

export function DepreciationBooksPage() {
  const { book = "" } = useParams();
  const [n, setN] = useState(0);
  const loaded = useLoad(
    () =>
      assetsApi
        .deprBooks(book)
        .then((list: DeprBookSummary[]) => Promise.all(list.map((b) => assetsApi.deprBook(book, b.system_id)))),
    [book, n],
  );
  const rows = loaded.data ?? [];
  const [copying, setCopying] = useState(false);
  const [copied, setCopied] = useState<string | null>(null);
  const copyLists = useLoad(
    () => (copying ? Promise.all([assetsApi.assets(book), foundationApi.reasonCodes(book)]) : Promise.resolve(null)),
    [book, copying],
  );
  const bookChoices = rows.map((r) => ({ value: String(r.system_id), text: `${r.document_no} · ${r.description}` }));
  const fields = (f: Form) => {
    const body = {
      document_no: str(f, "document_no").toUpperCase(),
      description: str(f, "description"),
      gl_integrated: bool(f, "gl_integrated"),
      default_final_rounding_amount: str(f, "default_final_rounding_amount") || "0",
      default_ending_book_value: str(f, "default_ending_book_value") || "0",
      disposal_calculation_method: str(f, "disposal_calculation_method") || "net",
      posting_type_setup: ptValue(f),
    } as Partial<DepreciationBook>;
    for (const x of DB_SWITCHES) body[x.key] = bool(f, x.key);
    return body;
  };

  const columns: Column<DepreciationBook>[] = [
    { id: "code", header: "Code", width: 130, render: (r) => r.document_no },
    { id: "desc", header: "Description", width: 240, render: (r) => r.description },
    { id: "gl", header: "G/L Integrated", width: 110, render: (r) => yes(r.gl_integrated, "G/L Integrated") },
    { id: "def", header: "Default Book", width: 110, render: (r) => yes(r.default_book, "Default Book") },
    { id: "disp", header: "Disposal Calculation Method", width: 150, render: (r) => label(r.disposal_calculation_method) },
    { id: "round", header: "Default Final Rounding Amount", width: 150, align: "end", defaultHidden: true, render: (r) => r.default_final_rounding_amount },
    { id: "end", header: "Default Ending Book Value", width: 150, align: "end", defaultHidden: true, render: (r) => r.default_ending_book_value },
  ];

  return (
    <SetupList<DepreciationBook>
      title="Depreciation Books"
      groups={() => [
        {
          label: "Process",
          actions: [
            {
              label: "Copy Depreciation Book...",
              icon: <CopyRegular />,
              disabled: rows.length < 2,
              onClick: () => {
                setCopied(null);
                setCopying(true);
              },
            },
          ],
        },
      ]}
      notice={
        copied && (
          <MessageBar intent="success">
            <MessageBarBody>{copied}</MessageBarBody>
          </MessageBar>
        )
      }
      extra={
        <RecordDialog
          open={copying}
          title="Copy Depreciation Book"
          editing={false}
          initial={{
            from_book: String(rows.find((r) => r.default_book)?.system_id ?? rows[0]?.system_id ?? ""),
            to_book: String(rows.find((r) => !r.default_book)?.system_id ?? ""),
            starting_date: `${today().slice(0, 4)}-01-01`,
            ending_date: today(),
            document_no: "",
            description: "",
            reason: "",
            asset: "",
            copy_acquisition_cost: true,
            copy_depreciation: true,
          }}
          fields={[
            { key: "from_book", label: "Copy from Depr. Book", kind: "choice", required: true, choices: bookChoices },
            { key: "to_book", label: "Copy to Depr. Book", kind: "choice", required: true, choices: bookChoices },
            { key: "starting_date", label: "Starting Date", kind: "date", required: true },
            { key: "ending_date", label: "Ending Date", kind: "date", required: true },
            { key: "document_no", label: "Document No.", required: true },
            { key: "description", label: "Posting Description", required: true },
            {
              key: "reason",
              label: "Reason Code",
              kind: "choice",
              choices: [
                { value: "", text: "" },
                ...(copyLists.data?.[1] ?? []).map((r) => ({ value: r.code, text: `${r.code} · ${r.description}` })),
              ],
            },
            {
              key: "asset",
              label: "Fixed Asset",
              kind: "choice",
              info: "Leave empty to copy the entries of every fixed asset.",
              choices: [
                { value: "", text: "All fixed assets" },
                ...(copyLists.data?.[0] ?? []).map((a) => ({ value: String(a.system_id), text: `${a.document_no} · ${a.name}` })),
              ],
            },
            { key: "copy_acquisition_cost", label: "Acquisition Cost", kind: "bool" },
            { key: "copy_depreciation", label: "Depreciation", kind: "bool" },
          ]}
          onClose={() => setCopying(false)}
          onSave={async (f: Form) => {
            if (str(f, "from_book") === str(f, "to_book")) throw new Error("Choose two different depreciation books.");
            if (!bool(f, "copy_acquisition_cost") && !bool(f, "copy_depreciation"))
              throw new Error("Choose Acquisition Cost, Depreciation or both.");
            const out = await assetsApi.copyDeprBook(book, {
              from_book: Number(str(f, "from_book")),
              to_book: Number(str(f, "to_book")),
              asset_filter: str(f, "asset") === "" ? null : Number(str(f, "asset")),
              starting_date: str(f, "starting_date"),
              ending_date: str(f, "ending_date"),
              copy_acquisition_cost: bool(f, "copy_acquisition_cost"),
              copy_depreciation: bool(f, "copy_depreciation"),
              document_no: str(f, "document_no"),
              reason: str(f, "reason") || null,
              description: str(f, "description"),
            });
            const from = rows.find((r) => r.system_id === Number(str(f, "from_book")))?.document_no ?? "";
            const to = rows.find((r) => r.system_id === Number(str(f, "to_book")))?.document_no ?? "";
            setCopied(
              out.length === 0
                ? `Nothing to copy: ${from} has no entries in that period.`
                : `${out.length} ${out.length === 1 ? "entry was" : "entries were"} copied from ${from} to ${to}.`,
            );
            setCopying(false);
            setN((x) => x + 1);
          }}
        />
      }
      rows={rows}
      rowKey={(r) => r.system_id}
      columns={columns}
      search={(r) => `${r.document_no} ${r.description}`}
      fields={[
        { key: "document_no", label: "Code", required: true },
        { key: "description", label: "Description", required: true },
        { key: "default_final_rounding_amount", label: "Default Final Rounding Amount", kind: "decimal" },
        { key: "default_ending_book_value", label: "Default Ending Book Value", kind: "decimal" },
        {
          key: "disposal_calculation_method",
          label: "Disposal Calculation Method",
          kind: "choice",
          choices: [
            { value: "net", text: "Net" },
            { value: "gross", text: "Gross" },
          ],
          required: true,
        },
        { key: "gl_integrated", label: "G/L Integrated", kind: "bool", info: "Post fixed asset entries to the general ledger at all. The switches below choose which kinds." },
        ...DB_SWITCHES.map((x) => ({ key: x.key, label: x.label, kind: "bool" as const })),
      ]}
      toForm={(r) => {
        if (r) {
          const form: Form = {
            document_no: r.document_no,
            description: r.description,
            default_final_rounding_amount: r.default_final_rounding_amount,
            default_ending_book_value: r.default_ending_book_value,
            disposal_calculation_method: r.disposal_calculation_method,
            gl_integrated: r.gl_integrated,
            ...ptForm(r.posting_type_setup ?? BC_POSTING_TYPE_SETUP),
          };
          for (const x of DB_SWITCHES) form[x.key] = r[x.key];
          return form;
        }
        const form: Form = {
          document_no: rows.length === 0 ? "COMPANY" : "",
          description: rows.length === 0 ? "Company Financial Book" : "",
          default_final_rounding_amount: "0",
          default_ending_book_value: "0",
          disposal_calculation_method: "net",
          gl_integrated: true,
          ...ptForm(BC_POSTING_TYPE_SETUP),
        };
        for (const x of DB_SWITCHES) form[x.key] = x.integration ? true : x.key === "default_book" ? rows.length === 0 : x.key === "use_360_day_year";
        return form;
      }}
      formExtra={(form, patch) => <PostingTypeSetupTable form={form} patch={patch} />}
      onCreate={async (f: Form) => {
        const body: Record<string, unknown> = {
          system_id: Math.max(0, ...rows.map((r) => r.system_id)) + 1,
          ...fields(f),
        };
        await assetsApi.createDeprBook(book, body);
      }}
      onUpdate={(r, f: Form) => assetsApi.updateDeprBook(book, r.system_id, { ...r, ...fields(f) })}
      // BACKEND-GAP(missing): deleting a depreciation book.
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    />
  );
}

type PgKey = Exclude<keyof FaPostingGroup, "system_id" | "document_no" | "allocations">;
type PgKind = "balance" | "pnl" | "any";

const FA_PG_FIELDS: { key: PgKey; label: string; tab: string; kind: PgKind; required?: boolean }[] = [
  { key: "acquisition_cost_account", label: "Acquisition Cost Account", tab: "Posting", kind: "balance", required: true },
  { key: "accum_depr_account", label: "Accum. Depreciation Account", tab: "Posting", kind: "balance", required: true },
  { key: "write_down_account", label: "Write-Down Account", tab: "Posting", kind: "balance", required: true },
  { key: "appreciation_account", label: "Appreciation Account", tab: "Posting", kind: "balance", required: true },
  { key: "custom1_account", label: "Custom 1 Account", tab: "Posting", kind: "balance" },
  { key: "custom2_account", label: "Custom 2 Account", tab: "Posting", kind: "balance" },
  { key: "maintenance_expense_account", label: "Maintenance Expense Account", tab: "Posting", kind: "pnl", required: true },
  { key: "acq_cost_acc_on_disposal", label: "Acq. Cost Acc. on Disposal", tab: "Posting", kind: "any" },
  { key: "accum_depr_acc_on_disposal", label: "Accum. Depr. Acc. on Disposal", tab: "Posting", kind: "any" },
  { key: "write_down_acc_on_disposal", label: "Write-Down Acc. on Disposal", tab: "Posting", kind: "any" },
  { key: "appreciation_acc_on_disposal", label: "Appreciation Acc. on Disposal", tab: "Posting", kind: "any" },
  { key: "custom1_acc_on_disposal", label: "Custom 1 Account on Disposal", tab: "Posting", kind: "any" },
  { key: "custom2_acc_on_disposal", label: "Custom 2 Account on Disposal", tab: "Posting", kind: "any" },
  { key: "disposal_gain_account", label: "Gains Acc. on Disposal", tab: "Posting", kind: "pnl", required: true },
  { key: "disposal_loss_account", label: "Losses Acc. on Disposal", tab: "Posting", kind: "pnl", required: true },
  { key: "acquisition_cost_bal_account", label: "Acquisition Cost Bal. Acc.", tab: "Balancing Account", kind: "any" },
  { key: "depr_expense_account", label: "Depreciation Expense Acc.", tab: "Balancing Account", kind: "pnl", required: true },
  { key: "write_down_expense_account", label: "Write-Down Expense Acc.", tab: "Balancing Account", kind: "pnl", required: true },
  { key: "appreciation_bal_account", label: "Appreciation Bal. Account", tab: "Balancing Account", kind: "any", required: true },
  { key: "custom1_expense_account", label: "Custom 1 Expense Acc.", tab: "Balancing Account", kind: "pnl" },
  { key: "custom2_expense_account", label: "Custom 2 Expense Acc.", tab: "Balancing Account", kind: "pnl" },
  { key: "sales_bal_account", label: "Sales Bal. Acc.", tab: "Balancing Account", kind: "any" },
  { key: "maintenance_bal_account", label: "Maintenance Bal. Acc.", tab: "Balancing Account", kind: "any" },
  { key: "write_down_bal_acc_on_disposal", label: "Write-Down Bal. Acc. on Disp.", tab: "Balancing Account", kind: "any" },
  { key: "appreciation_bal_acc_on_disposal", label: "Apprec. Bal. Acc. on Disp.", tab: "Balancing Account", kind: "any" },
  { key: "custom1_bal_acc_on_disposal", label: "Custom 1 Bal. Acc. on Disposal", tab: "Balancing Account", kind: "any" },
  { key: "custom2_bal_acc_on_disposal", label: "Custom 2 Bal. Acc. on Disposal", tab: "Balancing Account", kind: "any" },
  { key: "sales_acc_on_disp_gain", label: "Sales Acc. on Disp. (Gain)", tab: "Gross Disposal", kind: "any" },
  { key: "sales_acc_on_disp_loss", label: "Sales Acc. on Disp. (Loss)", tab: "Gross Disposal", kind: "any" },
  { key: "book_val_acc_on_disp_gain", label: "Book Val. Acc. on Disp. (Gain)", tab: "Gross Disposal", kind: "any" },
  { key: "book_val_acc_on_disp_loss", label: "Book Val. Acc. on Disp. (Loss)", tab: "Gross Disposal", kind: "any" },
];

export function FaPostingGroupsPage() {
  const { book = "" } = useParams();
  const [n, setN] = useState(0);
  const loaded = useLoad(
    () => Promise.all([assetsApi.postingGroups(book), glApi.accounts(book)]),
    [book, n],
  );
  const [rows, accounts] = loaded.data ?? [[], []];
  const accountById = useMemo(() => new Map(accounts.map((a) => [a.id, a])), [accounts]);
  const bankGroupAccounts = useBankGroupAccounts(book);
  const options = useMemo(
    () => ({
      balance: accountOptions(accounts, {
        classes: [...ACCT_CLASSES.asset, ...ACCT_CLASSES.liability],
        exclude: bankGroupAccounts,
      }),
      pnl: accountOptions(accounts, { classes: ACCT_CLASSES.pnl, exclude: bankGroupAccounts }),
      any: accountOptions(accounts, { exclude: bankGroupAccounts }),
    }),
    [accounts, bankGroupAccounts],
  );
  const acct = (id: number | null | undefined) => {
    if (id == null) return "";
    const a = accountById.get(id);
    return a ? `${a.code} · ${a.name}` : String(id);
  };

  const columns: Column<FaPostingGroup>[] = [
    { id: "code", header: "Code", width: 120, render: (r) => r.document_no },
    ...FA_PG_FIELDS.map((f, i) => ({
      id: f.key,
      header: f.label,
      width: 200,
      defaultHidden: i > 7 && !f.required,
      render: (r: FaPostingGroup) => acct(r[f.key] as number | null | undefined),
    })),
  ];

  return (
    <SetupList<FaPostingGroup>
      title="FA Posting Groups"
      rows={rows}
      rowKey={(r) => r.system_id}
      columns={columns}
      search={(r) => r.document_no}
      fields={[
        { key: "document_no", label: "Code", required: true },
        ...FA_PG_FIELDS.map((f) => ({
          key: f.key,
          label: f.label,
          kind: "lookup" as const,
          options: options[f.kind],
          required: f.required,
          info: f.tab === "Posting" ? undefined : `${f.tab} (BC)`,
        })),
      ]}
      toForm={(r) => {
        const form: Form = { document_no: r?.document_no ?? "" };
        for (const f of FA_PG_FIELDS) form[f.key] = (r?.[f.key] as number | null | undefined) ?? null;
        return form;
      }}
      onCreate={async (f: Form) => {
        const body: Record<string, unknown> = {
          system_id: Math.max(0, ...rows.map((r) => r.system_id)) + 1,
          document_no: str(f, "document_no").toUpperCase(),
          allocations: [],
        };
        for (const x of FA_PG_FIELDS) body[x.key] = num(f, x.key);
        await assetsApi.createPostingGroup(book, body);
      }}
      onDelete={(r) => assetsApi.deletePostingGroup(book, r.system_id)}
      deleteText={(r) => `Do you want to delete FA posting group ${r.document_no}?`}
      onUpdate={(r, f: Form) => {
        const body: FaPostingGroup = { ...r, document_no: str(f, "document_no").toUpperCase() };
        for (const x of FA_PG_FIELDS) (body as unknown as Record<string, number | null>)[x.key] = num(f, x.key);
        return assetsApi.updatePostingGroup(book, r.system_id, body);
      }}
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    />
  );
}

export function FaClassesPage() {
  const { book = "" } = useParams();
  const [n, setN] = useState(0);
  const loaded = useLoad(
    () => Promise.all([assetsApi.classes(book), assetsApi.postingGroups(book)]),
    [book, n],
  );
  const [rows, groups] = loaded.data ?? [[], []];
  const groupById = useMemo(() => new Map(groups.map((g) => [g.system_id, g])), [groups]);
  const groupOptions = useMemo(
    () => groups.map((g) => ({ id: g.system_id, code: g.document_no, name: g.document_no })),
    [groups],
  );

  const columns: Column<FaClass>[] = [
    { id: "code", header: "Code", width: 120, render: (r) => r.document_no },
    { id: "name", header: "Name", width: 220, render: (r) => r.name },
    {
      id: "pg",
      header: "Default FA Posting Group",
      width: 170,
      render: (r) => (r.default_posting_group_id ? (groupById.get(r.default_posting_group_id)?.document_no ?? "") : ""),
    },
    { id: "method", header: "Default Method", width: 150, render: (r) => deprMethodText(r.default_method) },
    { id: "life", header: "Useful Life (Months)", width: 140, align: "end", render: (r) => String(r.default_useful_life_months) },
  ];

  return (
    <SetupList<FaClass>
      title="FA Classes"
      rows={rows}
      rowKey={(r) => r.system_id}
      columns={columns}
      search={(r) => `${r.document_no} ${r.name}`}
      fields={[
        { key: "document_no", label: "Code", required: true },
        { key: "name", label: "Name", required: true, createOnly: true },
        {
          key: "default_posting_group_id",
          label: "Default FA Posting Group",
          kind: "lookup",
          options: groupOptions,
          createOnly: true,
        },
        {
          key: "default_method",
          label: "Default Depreciation Method",
          kind: "choice",
          choices: DEPR_METHODS.map((m) => ({ value: m.value, text: m.text })),
          required: true,
          createOnly: true,
        },
        {
          key: "rate",
          label: "Declining-Balance %",
          kind: "decimal",
          required: true,
          createOnly: true,
          when: (f) => DEPR_METHODS.find((m) => m.value === f.default_method)?.rate ?? false,
        },
        {
          key: "default_useful_life_months",
          label: "Default Useful Life (Months)",
          kind: "integer",
          required: true,
          createOnly: true,
        },
      ]}
      toForm={(r) => {
        const m = r?.default_method ?? "straight_line";
        const key = typeof m === "string" ? m : (Object.keys(m)[0] ?? "");
        const inner = typeof m === "string" ? null : (Object.values(m)[0] as { annual_rate_pct?: string });
        return {
          document_no: r?.document_no ?? "",
          name: r?.name ?? "",
          default_posting_group_id: r ? r.default_posting_group_id : (groupOptions[0]?.id ?? null),
          default_method: key,
          rate: inner?.annual_rate_pct ?? "",
          default_useful_life_months: String(r?.default_useful_life_months ?? 60),
        };
      }}
      onCreate={async (f: Form) => {
        const nextId = Math.max(0, ...rows.map((r) => r.system_id)) + 1;
        await assetsApi.createClass(book, {
          system_id: nextId,
          document_no: str(f, "document_no").toUpperCase(),
          name: str(f, "name"),
          default_posting_group_id: num(f, "default_posting_group_id"),
          default_method: deprMethod(str(f, "default_method") || "straight_line", str(f, "rate")),
          default_useful_life_months: num(f, "default_useful_life_months") ?? 60,
        });
      }}
      // BACKEND-GAP(missing): changing a class's name, default posting group, method or useful life (PUT only renames the code).
      onUpdate={(r, f: Form) => assetsApi.renameClass(book, r.system_id, str(f, "document_no").toUpperCase())}
      onDelete={(r) => assetsApi.deleteClass(book, r.system_id)}
      deleteText={(r) => `Do you want to delete FA class ${r.document_no}?`}
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    />
  );
}

export function FaSetupPage() {
  const { book = "" } = useParams();
  const navigate = useNavigate();
  const loaded = useLoad(() => Promise.all([assetsApi.setup(book), assetsApi.deprBooks(book)]), [book]);
  const [rec, setRec] = useState<FaSetup | null>(null);
  const [save, setSave] = useState<SaveState>("saved");
  const [error, setError] = useState<string | null>(null);
  const queue = useRef<Promise<void>>(Promise.resolve());
  const [setup, books] = loaded.data ?? [null, []];
  const shown = rec ?? setup;
  const defaultBook = books.find((b) => b.default_book);
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const update = (next: FaSetup) => {
    setRec(next);
    setSave("saving");
    queue.current = queue.current.then(async () => {
      try {
        setRec(await assetsApi.setSetup(book, next));
        setSave("saved");
        setError(null);
      } catch (e) {
        setSave("error");
        setError(e instanceof Error ? e.message : String(e));
      }
    });
  };
  return (
    <CardPage
      caption="Fixed Asset Setup"
      title="Fixed Asset Setup"
      save={save}
      groups={[
        {
          label: "Related",
          actions: [
            { label: "Depreciation Books", icon: <BookRegular />, onClick: () => navigate(`${bookPath}/assets/depr-books`) },
            { label: "FA Posting Groups", icon: <SettingsRegular />, onClick: () => navigate(`${bookPath}/assets/posting-groups`) },
            { label: "FA Classes", icon: <FolderRegular />, onClick: () => navigate(`${bookPath}/assets/classes`) },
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
      {shown && (
        <FastTab title="General" summary={[defaultBook?.document_no ?? ""]}>
          <FieldGrid
            left={
              <>
                <TextField
                  label="Default Depr. Book"
                  value={defaultBook ? `${defaultBook.document_no} · ${defaultBook.description}` : ""}
                  readOnly
                  info="The depreciation book used when a fixed asset posting doesn't name one. It is set on the Depreciation Books page."
                />
                <SwitchField
                  label="Allow Posting to Main Assets"
                  checked={shown.allow_posting_to_main_assets}
                  onChange={(v) => update({ ...shown, allow_posting_to_main_assets: v })}
                />
              </>
            }
            right={
              <>
                <SwitchField
                  label="Automatic Insurance Posting"
                  checked={shown.automatic_insurance_posting}
                  onChange={(v) => update({ ...shown, automatic_insurance_posting: v })}
                />
                <ChoiceField
                  label="Insurance Depr. Book"
                  value={shown.insurance_depr_book_id === null ? "" : String(shown.insurance_depr_book_id)}
                  choices={[
                    { value: "", text: "" },
                    ...books.map((b) => ({ value: String(b.system_id), text: `${b.document_no} · ${b.description}` })),
                  ]}
                  onChange={(v) => update({ ...shown, insurance_depr_book_id: v === "" ? null : Number(v) })}
                />
              </>
            }
          />
        </FastTab>
      )}
      <NumberSeriesTab area="fixed_assets" />
    </CardPage>
  );
}
