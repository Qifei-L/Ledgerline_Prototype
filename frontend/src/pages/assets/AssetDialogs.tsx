import { useState } from "react";
import {
  Button,
  Dialog,
  DialogActions,
  DialogBody,
  DialogContent,
  DialogSurface,
  DialogTitle,
  MessageBar,
  MessageBarBody,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import {
  DEPR_METHODS,
  assetsApi,
  deprMethod,
  type AssetPortion,
  type DepreciationBatchResult,
  type FaAsset,
} from "../../api/assets";
import { glApi } from "../../api/gl";
import { amount, label } from "../../lib/format";
import { today } from "../../lib/period";
import { useLoad } from "../../lib/useLoad";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { ChoiceField, FieldGrid, LookupField, SwitchField, TextField } from "../../templates/parts/Field";
import { SeriesNoField } from "../../templates/parts/SeriesNoField";
import { isDecimal } from "../../lib/decimal";

const useStyles = makeStyles({
  body: { display: "grid", rowGap: tokens.spacingVerticalS, marginTop: tokens.spacingVerticalM },
});

const dec = (v: string) => isDecimal(v) && !v.trim().startsWith("-");
const opt = (v: string) => (v.trim() === "" ? null : v.trim());

function useAssetSetup(book: string, open: boolean) {
  const loaded = useLoad(
    () =>
      open
        ? Promise.all([
            assetsApi.deprBooks(book),
            assetsApi.postingGroups(book),
            assetsApi.classes(book),
            assetsApi.subclasses(book),
            assetsApi.locations(book),
            glApi.accounts(book),
          ])
        : Promise.resolve(null),
    [book, open],
  );
  const [books = [], groups = [], classes = [], subclasses = [], locations = [], accounts = []] = loaded.data ?? [];
  const postable = accounts
    .filter((a) => a.kind === "posting" && !a.blocked)
    .map((a) => ({ id: a.id, code: a.code, name: a.name }));
  const defaultBook = books.find((b) => b.default_book) ?? books[0];
  return { loaded, books, groups, classes, subclasses, locations, postable, defaultBook };
}

const bookChoices = (books: { system_id: number; document_no: string; description: string }[]) =>
  books.map((b) => ({ value: String(b.system_id), text: b.document_no }));

function useCards(book: string, asset: FaAsset | null, open: boolean) {
  return useLoad(
    () => (open && asset ? assetsApi.bookCards(book, { asset: asset.document_no }) : Promise.resolve([])),
    [book, asset?.document_no, open],
  );
}

function accountText(options: { id: number | string; code: string; name: string }[], id: number | null | undefined) {
  const a = options.find((o) => o.id === id);
  return a ? `${a.code} ${a.name}` : "";
}

export function SetUpBookDialog(props: {
  book: string;
  open: boolean;
  asset: FaAsset | null;
  classId?: number | null;
  onDone: () => void;
  onClose: () => void;
}) {
  const s = useStyles();
  const setup = useAssetSetup(props.book, props.open);
  const cards = useCards(props.book, props.asset, props.open);
  const blank = {
    book: "",
    group: null as number | null,
    cls: null as number | null,
    sub: null as number | null,
    loc: null as number | null,
    method: "straight_line",
    rate: "",
    date: today(),
    months: "60",
    ending: "",
    salvage: "",
  };
  const [form, setForm] = useState(blank);
  const [seeded, setSeeded] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const used = new Set((cards.data ?? []).map((c) => c.book_id));
  const free = setup.books.filter((b) => !used.has(b.system_id));
  const fallback = free.find((b) => b.system_id === setup.defaultBook?.system_id) ?? free[0];
  const bookId = form.book || (fallback ? String(fallback.system_id) : "");
  const rateNeeded = DEPR_METHODS.find((m) => m.value === form.method)?.rate ?? false;

  const withClass = (base: typeof blank, id: number) => {
    const c = setup.classes.find((x) => x.system_id === id);
    const m = c ? (typeof c.default_method === "string" ? c.default_method : Object.keys(c.default_method)[0]) : base.method;
    return {
      ...base,
      cls: id,
      sub: null,
      group: c?.default_posting_group_id ?? base.group,
      method: DEPR_METHODS.some((x) => x.value === m) ? m : base.method,
      months: c ? String(c.default_useful_life_months) : base.months,
    };
  };
  const seedKey = props.open && setup.classes.length > 0 ? `${props.asset?.system_id}:${props.classId ?? ""}` : null;
  if (seedKey !== null && seedKey !== seeded) {
    setSeeded(seedKey);
    setError(null);
    setForm(props.classId ? withClass(blank, props.classId) : blank);
  }
  if (!props.open && seeded !== null) setSeeded(null);

  const ok =
    props.asset !== null &&
    bookId !== "" &&
    form.group !== null &&
    form.date !== "" &&
    /^\d+$/.test(form.months.trim()) &&
    (!rateNeeded || dec(form.rate)) &&
    (form.salvage.trim() === "" || dec(form.salvage));

  const save = async () => {
    if (!props.asset || form.group === null) return;
    setBusy(true);
    setError(null);
    try {
      await assetsApi.setUpCard(props.book, props.asset.system_id, Number(bookId), {
        posting_group_id: form.group,
        fa_class_id: form.cls,
        fa_subclass_id: form.sub,
        fa_location_id: form.loc,
        department: null,
        responsible_employee: null,
        method: deprMethod(form.method, form.rate),
        starting_date: form.date,
        useful_life_months: Number(form.months.trim()),
        ending_date: form.ending || null,
        salvage_value: opt(form.salvage) ?? "0",
      });
      props.onDone();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  const subclasses = setup.subclasses.filter((x) => form.cls === null || x.class_id === form.cls);
  return (
    <ConfirmDialog
      open={props.open}
      title="New Depreciation Book"
      wide
      busy={busy}
      canConfirm={ok}
      onYes={() => void save()}
      onNo={props.onClose}
    >
      {`${props.asset?.document_no ?? ""} ${props.asset?.name ?? ""}`}
      <div className={s.body}>
        {error && (
          <MessageBar intent="error">
            <MessageBarBody>{error}</MessageBarBody>
          </MessageBar>
        )}
        {props.open && setup.loaded.data !== undefined && setup.loaded.data !== null && free.length === 0 && (
          <MessageBar intent="info">
            <MessageBarBody>This fixed asset already has every depreciation book.</MessageBarBody>
          </MessageBar>
        )}
        <FieldGrid
          left={
            <>
              <ChoiceField
                label="Depreciation Book Code"
                value={bookId}
                choices={bookChoices(free)}
                onChange={(v) => setForm({ ...form, book: v })}
              />
              <LookupField
                label="FA Class Code"
                options={setup.classes.map((c) => ({ id: c.system_id, code: c.document_no, name: c.name }))}
                value={form.cls}
                onPick={(v) => setForm(withClass(form, Number(v)))}
              />
              <LookupField
                label="FA Subclass Code"
                options={subclasses.map((c) => ({ id: c.system_id, code: c.document_no, name: c.name }))}
                value={form.sub}
                onPick={(v) => setForm({ ...form, sub: Number(v) })}
              />
              <LookupField
                label="FA Location Code"
                options={setup.locations.map((c) => ({ id: c.system_id, code: c.document_no, name: c.name }))}
                value={form.loc}
                onPick={(v) => setForm({ ...form, loc: Number(v) })}
              />
              <LookupField
                label="FA Posting Group"
                options={setup.groups.map((g) => ({ id: g.system_id, code: g.document_no, name: "" }))}
                value={form.group}
                onPick={(v) => setForm({ ...form, group: Number(v) })}
              />
            </>
          }
          right={
            <>
              <ChoiceField
                label="Depreciation Method"
                value={form.method}
                choices={DEPR_METHODS.map((m) => ({ value: m.value, text: m.text }))}
                onChange={(v) => setForm({ ...form, method: v })}
              />
              {rateNeeded && (
                <TextField label="Declining-Balance %" value={form.rate} number onChange={(v) => setForm({ ...form, rate: v })} />
              )}
              <TextField
                label="Depreciation Starting Date"
                type="date"
                value={form.date}
                onChange={(v) => setForm({ ...form, date: v })}
              />
              <TextField
                label="No. of Depreciation Months"
                value={form.months}
                number
                onChange={(v) => setForm({ ...form, months: v })}
              />
              <TextField
                label="Depreciation Ending Date"
                type="date"
                value={form.ending}
                onChange={(v) => setForm({ ...form, ending: v })}
              />
              <TextField label="Salvage Value" value={form.salvage} number onChange={(v) => setForm({ ...form, salvage: v })} />
            </>
          }
        />
      </div>
    </ConfirmDialog>
  );
}

export function AcquireDialog(props: {
  book: string;
  open: boolean;
  asset: FaAsset | null;
  onDone: (entryId: number) => void;
  onClose: () => void;
}) {
  const s = useStyles();
  const setup = useAssetSetup(props.book, props.open);
  const cards = useCards(props.book, props.asset, props.open);
  const [form, setForm] = useState({
    book: "",
    group: null as number | null,
    cls: null as number | null,
    sub: null as number | null,
    loc: null as number | null,
    method: "straight_line",
    rate: "",
    date: today(),
    cost: "",
    salvage: "",
    months: "60",
    ending: "",
    document_no: "",
    description: "",
  });
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const bookId = form.book || (setup.defaultBook ? String(setup.defaultBook.system_id) : "");
  const card = (cards.data ?? []).find((c) => String(c.book_id) === bookId) ?? null;
  const groupId = card ? card.posting_group_id : form.group;
  const group = setup.groups.find((g) => g.system_id === groupId) ?? null;
  const balAccount = accountText(setup.postable, group?.acquisition_cost_bal_account);
  const rateNeeded = DEPR_METHODS.find((m) => m.value === form.method)?.rate ?? false;
  const ok =
    props.asset !== null &&
    bookId !== "" &&
    groupId !== null &&
    form.date !== "" &&
    dec(form.cost) &&
    (form.salvage.trim() === "" || dec(form.salvage)) &&
    (card !== null || (/^\d+$/.test(form.months.trim()) && (!rateNeeded || dec(form.rate)))) &&
    form.document_no.trim() !== "";

  const pickClass = (id: number) => {
    const c = setup.classes.find((x) => x.system_id === id);
    const m = c
      ? typeof c.default_method === "string"
        ? c.default_method
        : Object.keys(c.default_method)[0]
      : form.method;
    setForm({
      ...form,
      cls: id,
      sub: null,
      group: c?.default_posting_group_id ?? form.group,
      method: DEPR_METHODS.some((x) => x.value === m) ? m : form.method,
      months: c ? String(c.default_useful_life_months) : form.months,
    });
  };

  const post = async () => {
    if (!props.asset || groupId === null) return;
    setBusy(true);
    setError(null);
    try {
      if (!card) {
        await assetsApi.setUpCard(props.book, props.asset.system_id, Number(bookId), {
          posting_group_id: groupId,
          fa_class_id: form.cls,
          fa_subclass_id: form.sub,
          fa_location_id: form.loc,
          department: null,
          responsible_employee: null,
          method: deprMethod(form.method, form.rate),
          starting_date: form.date,
          useful_life_months: Number(form.months.trim()),
          ending_date: form.ending || null,
          salvage_value: "0",
        });
      }
      const r = await assetsApi.acquire(props.book, {
        asset_id: props.asset.system_id,
        book_id: Number(bookId),
        posting_date: form.date,
        amount: form.cost.trim(),
        salvage_value: opt(form.salvage) ?? "0",
        depr_until_posting_date: false,
        depr_acquisition_cost: false,
        insurance_id: null,
        budgeted_asset_id: null,
        document_no: form.document_no.trim(),
        reason: null,
        dimensions: [],
        description: form.description.trim(),
      });
      props.onDone(r.acquisition_entry.system_id);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  const subclasses = setup.subclasses.filter((x) => form.cls === null || x.class_id === form.cls);
  return (
    <ConfirmDialog
      open={props.open}
      title="Acquire Fixed Asset"
      wide
      busy={busy}
      canConfirm={ok}
      onYes={() => void post()}
      onNo={props.onClose}
    >
      {`${props.asset?.document_no ?? ""} ${props.asset?.name ?? ""}`}
      <div className={s.body}>
        {error && (
          <MessageBar intent="error">
            <MessageBarBody>{error}</MessageBarBody>
          </MessageBar>
        )}
        {group && group.acquisition_cost_bal_account == null && (
          <MessageBar intent="warning">
            <MessageBarBody>
              {`FA Posting Group ${group.document_no} has no Acquisition Cost Bal. Acc. Set it up before posting.`}
            </MessageBarBody>
          </MessageBar>
        )}
        <FieldGrid
          left={
            <>
              <ChoiceField
                label="Depreciation Book Code"
                value={bookId}
                choices={bookChoices(setup.books)}
                onChange={(v) => setForm({ ...form, book: v })}
              />
              {card ? (
                <TextField label="FA Posting Group" value={group?.document_no ?? ""} readOnly />
              ) : (
                <>
                  <LookupField
                    label="FA Class Code"
                    options={setup.classes.map((c) => ({ id: c.system_id, code: c.document_no, name: c.name }))}
                    value={form.cls}
                    onPick={(v) => pickClass(Number(v))}
                  />
                  <LookupField
                    label="FA Subclass Code"
                    options={subclasses.map((c) => ({ id: c.system_id, code: c.document_no, name: c.name }))}
                    value={form.sub}
                    onPick={(v) => setForm({ ...form, sub: Number(v) })}
                  />
                  <LookupField
                    label="FA Location Code"
                    options={setup.locations.map((c) => ({ id: c.system_id, code: c.document_no, name: c.name }))}
                    value={form.loc}
                    onPick={(v) => setForm({ ...form, loc: Number(v) })}
                  />
                  <LookupField
                    label="FA Posting Group"
                    options={setup.groups.map((g) => ({ id: g.system_id, code: g.document_no, name: "" }))}
                    value={form.group}
                    onPick={(v) => setForm({ ...form, group: Number(v) })}
                  />
                  <ChoiceField
                    label="Depreciation Method"
                    value={form.method}
                    choices={DEPR_METHODS.map((m) => ({ value: m.value, text: m.text }))}
                    onChange={(v) => setForm({ ...form, method: v })}
                  />
                  {rateNeeded && (
                    <TextField
                      label="Declining-Balance %"
                      value={form.rate}
                      number
                      onChange={(v) => setForm({ ...form, rate: v })}
                    />
                  )}
                  <TextField
                    label="No. of Depreciation Months"
                    value={form.months}
                    number
                    onChange={(v) => setForm({ ...form, months: v })}
                  />
                </>
              )}
            </>
          }
          right={
            <>
              <TextField
                label="Acquisition Date"
                type="date"
                value={form.date}
                onChange={(v) => setForm({ ...form, date: v })}
              />
              <TextField
                label="Document No."
                value={form.document_no}
                onChange={(v) => setForm({ ...form, document_no: v })}
              />
              <TextField
                label="Acquisition Cost"
                value={form.cost}
                number
                invalid={form.cost.trim() !== "" && !dec(form.cost)}
                onChange={(v) => setForm({ ...form, cost: v })}
              />
              <TextField
                label="Salvage Value"
                value={form.salvage}
                number
                onChange={(v) => setForm({ ...form, salvage: v })}
              />
              {!card && (
                <TextField
                  label="Depreciation Ending Date"
                  type="date"
                  value={form.ending}
                  onChange={(v) => setForm({ ...form, ending: v })}
                />
              )}
              <TextField label="Bal. Account No." value={balAccount} readOnly />
              <TextField
                label="Description"
                value={form.description}
                onChange={(v) => setForm({ ...form, description: v })}
              />
            </>
          }
        />
      </div>
    </ConfirmDialog>
  );
}

export function DepreciationDialog(props: {
  book: string;
  open: boolean;
  asset: FaAsset | null;
  onDone: (result: DepreciationBatchResult) => void;
  onClose: () => void;
}) {
  const s = useStyles();
  const setup = useAssetSetup(props.book, props.open);
  const [form, setForm] = useState({ book: "", date: today(), document_no: "", description: "" });
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const bookId = form.book || (setup.defaultBook ? String(setup.defaultBook.system_id) : "");
  const docNo = form.document_no;
  return (
    <ConfirmDialog
      open={props.open}
      title="Calculate Depreciation"
      busy={busy}
      canConfirm={bookId !== "" && form.date !== ""}
      onYes={async () => {
        setBusy(true);
        setError(null);
        try {
          const r = await assetsApi.runDepreciation(props.book, {
            book_id: Number(bookId),
            posting_date: form.date,
            asset_filter: props.asset?.system_id ?? null,
            document_no: docNo.trim(),
            reason: null,
            dimensions: [],
            description: form.description.trim() || `Depreciation ${form.date}`,
          });
          props.onDone(r);
        } catch (e) {
          setError(e instanceof Error ? e.message : String(e));
        } finally {
          setBusy(false);
        }
      }}
      onNo={props.onClose}
    >
      {props.asset ? `${props.asset.document_no} ${props.asset.name}` : ""}
      <div className={s.body}>
        {error && (
          <MessageBar intent="error">
            <MessageBarBody>{error}</MessageBarBody>
          </MessageBar>
        )}
        <ChoiceField
          label="Depreciation Book"
          value={bookId}
          choices={bookChoices(setup.books)}
          onChange={(v) => setForm({ ...form, book: v })}
        />
        <TextField label="Posting Date" type="date" value={form.date} onChange={(v) => setForm({ ...form, date: v })} />
        <SeriesNoField
          label="Document No."
          usage="depreciation"
          date={form.date}
          value={docNo}
          onChange={(v) => setForm({ ...form, document_no: v })}
        />
        <TextField
          label="Posting Description"
          value={form.description}
          onChange={(v) => setForm({ ...form, description: v })}
        />
      </div>
    </ConfirmDialog>
  );
}

export function AdjustmentDialog(props: {
  book: string;
  open: boolean;
  asset: FaAsset | null;
  kind: "appreciation" | "write_down";
  onDone: (entryId: number) => void;
  onClose: () => void;
}) {
  const s = useStyles();
  const setup = useAssetSetup(props.book, props.open);
  const [form, setForm] = useState({ book: "", date: today(), amount: "", document_no: "", description: "" });
  const [asking, setAsking] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const bookId = form.book || (setup.defaultBook ? String(setup.defaultBook.system_id) : "");
  const bookCode = setup.books.find((b) => String(b.system_id) === bookId)?.document_no ?? "";
  const noun = props.kind === "appreciation" ? "Appreciation" : "Write-Down";
  const ok =
    props.asset !== null &&
    bookId !== "" &&
    form.date !== "" &&
    dec(form.amount) &&
    form.amount.trim() !== "" &&
    form.document_no.trim() !== "";
  const close = () => {
    setAsking(false);
    setError(null);
    props.onClose();
  };
  const post = async () => {
    if (!props.asset) return;
    setBusy(true);
    setError(null);
    const body = {
      asset_id: props.asset.system_id,
      book_id: Number(bookId),
      posting_date: form.date,
      amount: form.amount.trim(),
      document_no: form.document_no.trim(),
      reason: null,
      dimensions: [] as [string, string][],
      description: form.description.trim() || `${noun} ${props.asset.document_no}`,
    };
    try {
      const r =
        props.kind === "appreciation"
          ? await assetsApi.appreciation(props.book, body)
          : await assetsApi.writeDown(props.book, body);
      setAsking(false);
      props.onDone(r.system_id);
    } catch (e) {
      setAsking(false);
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };
  return (
    <>
      <ConfirmDialog
        open={props.open && !asking}
        title={noun}
        yesLabel="OK"
        noLabel="Cancel"
        canConfirm={ok}
        onYes={() => setAsking(true)}
        onNo={close}
      >
        {`${props.asset?.document_no ?? ""} ${props.asset?.name ?? ""}`}
        <div className={s.body}>
          {error && (
            <MessageBar intent="error">
              <MessageBarBody>{error}</MessageBarBody>
            </MessageBar>
          )}
          <ChoiceField
            label="Depreciation Book Code"
            value={bookId}
            choices={bookChoices(setup.books)}
            onChange={(v) => setForm({ ...form, book: v })}
          />
          <TextField
            label="Posting Date"
            type="date"
            value={form.date}
            onChange={(v) => setForm({ ...form, date: v })}
          />
          <TextField
            label="Document No."
            value={form.document_no}
            onChange={(v) => setForm({ ...form, document_no: v })}
          />
          <TextField
            label="Amount"
            value={form.amount}
            number
            invalid={form.amount.trim() !== "" && !dec(form.amount)}
            onChange={(v) => setForm({ ...form, amount: v })}
          />
          <TextField
            label="Description"
            value={form.description}
            placeholder={`${noun} ${props.asset?.document_no ?? ""}`}
            onChange={(v) => setForm({ ...form, description: v })}
          />
        </div>
      </ConfirmDialog>
      <ConfirmDialog
        open={props.open && asking}
        title={`Post ${noun}`}
        busy={busy}
        onYes={() => void post()}
        onNo={() => setAsking(false)}
      >
        {`Do you want to post the ${noun.toLowerCase()} of ${amount(form.amount.trim())} for fixed asset ${
          props.asset?.document_no ?? ""
        } in depreciation book ${bookCode}?`}
      </ConfirmDialog>
    </>
  );
}

export function CopyAssetDialog(props: {
  book: string;
  open: boolean;
  asset: FaAsset | null;
  onDone: (made: FaAsset) => void;
  onClose: () => void;
}) {
  const s = useStyles();
  const [no, setNo] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const close = () => {
    setNo("");
    setError(null);
    props.onClose();
  };
  return (
    <ConfirmDialog
      open={props.open}
      title="Copy Fixed Asset"
      yesLabel="OK"
      noLabel="Cancel"
      busy={busy}
      canConfirm={props.asset !== null && no.trim() !== ""}
      onYes={async () => {
        if (!props.asset) return;
        setBusy(true);
        setError(null);
        try {
          const made = await assetsApi.copyAsset(props.book, props.asset.system_id, no.trim());
          setNo("");
          props.onDone(made);
        } catch (e) {
          setError(e instanceof Error ? e.message : String(e));
        } finally {
          setBusy(false);
        }
      }}
      onNo={close}
    >
      <div className={s.body}>
        {error && (
          <MessageBar intent="error">
            <MessageBarBody>{error}</MessageBarBody>
          </MessageBar>
        )}
        <TextField label="Copy from FA No." value={props.asset?.document_no ?? ""} readOnly />
        <TextField label="First FA No." value={no} required onChange={setNo} />
      </div>
    </ConfirmDialog>
  );
}

export function MainAssetComponentsDialog(props: {
  open: boolean;
  asset: FaAsset | null;
  assets: FaAsset[];
  onOpen: (a: FaAsset) => void;
  onClose: () => void;
}) {
  const s = useStyles();
  const rows = props.asset ? props.assets.filter((a) => a.component_of_main_asset === props.asset?.system_id) : [];
  const columns: Column<FaAsset>[] = [
    { id: "main", header: "Main Asset No.", width: 120, render: () => props.asset?.document_no ?? "" },
    { id: "no", header: "FA No.", width: 120, render: (a) => a.document_no },
    { id: "desc", header: "Description", width: 260, render: (a) => a.name },
  ];
  return (
    <Dialog open={props.open} onOpenChange={(_, d) => !d.open && props.onClose()}>
      <DialogSurface>
        <DialogBody>
          <DialogTitle>Main Asset Components</DialogTitle>
          <DialogContent>
            <div className={s.body}>
              <DataTable
                label="Main Asset Components"
                rows={rows}
                columns={columns}
                rowKey={(a) => a.system_id}
                onOpen={props.onOpen}
              />
            </div>
          </DialogContent>
          <DialogActions>
            <Button appearance="primary" onClick={props.onClose}>
              Close
            </Button>
          </DialogActions>
        </DialogBody>
      </DialogSurface>
    </Dialog>
  );
}

export function skippedText(r: DepreciationBatchResult): string {
  const n = Object.keys(r.skipped).length;
  return `Depreciation ${amount(r.total_depreciation)} posted for ${r.lines.length} asset(s)${
    n ? `; ${n} skipped (${[...new Set(Object.values(r.skipped))].map(label).join(", ")})` : ""
  }.`;
}

export function DisposeDialog(props: {
  book: string;
  open: boolean;
  asset: FaAsset | null;
  sale: boolean;
  onDone: (entryId: number) => void;
  onClose: () => void;
}) {
  const s = useStyles();
  const setup = useAssetSetup(props.book, props.open);
  const cards = useCards(props.book, props.asset, props.open);
  const [form, setForm] = useState({
    book: "",
    date: today(),
    whole: true,
    portionKind: "percentage",
    portion: "",
    proceeds: "0",
    document_no: "",
    description: "",
    quantity: "1",
    discount: "0",
    deprUntil: false,
  });
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const bookId = form.book || (setup.defaultBook ? String(setup.defaultBook.system_id) : "");
  const card = (cards.data ?? []).find((c) => String(c.book_id) === bookId) ?? null;
  const group = setup.groups.find((g) => g.system_id === card?.posting_group_id) ?? null;
  const portion: AssetPortion | null = form.whole
    ? props.sale
      ? null
      : { percentage: "100" }
    : form.portionKind === "percentage"
      ? { percentage: form.portion.trim() }
      : { fixed_cost: form.portion.trim() };
  const ok =
    props.asset !== null &&
    bookId !== "" &&
    form.date !== "" &&
    form.document_no.trim() !== "" &&
    dec(form.proceeds) &&
    (form.whole || dec(form.portion)) &&
    (!props.sale || (dec(form.quantity) && dec(form.discount)));

  return (
    <ConfirmDialog
      open={props.open}
      title={props.sale ? "Dispose from Sale" : "Dispose Fixed Asset"}
      busy={busy}
      canConfirm={ok}
      onYes={async () => {
        if (!props.asset) return;
        setBusy(true);
        setError(null);
        const common = {
          asset_id: props.asset.system_id,
          disposal_date: form.date,
          reason: null,
          dimensions: [] as [string, string][],
          description: form.description.trim(),
          depr_until_disposal_date: form.deprUntil,
        };
        try {
          const r = props.sale
            ? await assetsApi.disposeFromSale(props.book, {
                ...common,
                book_id: Number(bookId),
                portion,
                quantity: form.quantity.trim(),
                unit_price: form.proceeds.trim(),
                discount_pct: form.discount.trim(),
                sales_document_no: form.document_no.trim(),
              })
            : await assetsApi.dispose(props.book, {
                ...common,
                book_id: Number(bookId),
                portion: portion ?? { percentage: "100" },
                proceeds: form.proceeds.trim(),
                document_no: form.document_no.trim(),
              });
          props.onDone(r.entry.system_id);
        } catch (e) {
          setError(e instanceof Error ? e.message : String(e));
        } finally {
          setBusy(false);
        }
      }}
      onNo={props.onClose}
    >
      {`${props.asset?.document_no ?? ""} ${props.asset?.name ?? ""}`}
      <div className={s.body}>
        {error && (
          <MessageBar intent="error">
            <MessageBarBody>{error}</MessageBarBody>
          </MessageBar>
        )}
        <ChoiceField
          label="Depreciation Book Code"
          value={bookId}
          choices={bookChoices(setup.books)}
          onChange={(v) => setForm({ ...form, book: v })}
        />
        <TextField
          label="Disposal Date"
          type="date"
          value={form.date}
          onChange={(v) => setForm({ ...form, date: v })}
        />
        <TextField
          label={props.sale ? "Sales Invoice No." : "Document No."}
          value={form.document_no}
          onChange={(v) => setForm({ ...form, document_no: v })}
        />
        <SwitchField
          label="Depr. until FA Posting Date"
          checked={form.deprUntil}
          onChange={(v) => setForm({ ...form, deprUntil: v })}
        />
        <SwitchField
          label="Dispose of Whole Asset"
          checked={form.whole}
          onChange={(v) => setForm({ ...form, whole: v })}
        />
        {!form.whole && (
          <>
            <ChoiceField
              label="Portion"
              value={form.portionKind}
              choices={[
                { value: "percentage", text: "Percentage" },
                { value: "fixed_cost", text: "Acquisition Cost" },
              ]}
              onChange={(v) => setForm({ ...form, portionKind: v })}
            />
            <TextField
              label="Portion Value"
              value={form.portion}
              number
              onChange={(v) => setForm({ ...form, portion: v })}
            />
          </>
        )}
        {props.sale && (
          <TextField
            label="Quantity"
            value={form.quantity}
            number
            onChange={(v) => setForm({ ...form, quantity: v })}
          />
        )}
        <TextField
          label={props.sale ? "Unit Price" : "Proceeds on Disposal"}
          value={form.proceeds}
          number
          invalid={!dec(form.proceeds)}
          onChange={(v) => setForm({ ...form, proceeds: v })}
        />
        {props.sale && (
          <TextField
            label="Line Discount %"
            value={form.discount}
            number
            onChange={(v) => setForm({ ...form, discount: v })}
          />
        )}
        <TextField
          label="Sales Bal. Acc."
          value={accountText(setup.postable, group?.sales_bal_account)}
          readOnly
        />
        <TextField
          label="Description"
          value={form.description}
          onChange={(v) => setForm({ ...form, description: v })}
        />
      </div>
    </ConfirmDialog>
  );
}
