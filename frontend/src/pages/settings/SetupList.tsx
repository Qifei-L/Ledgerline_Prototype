import { useEffect, useState, type ReactNode } from "react";
import { useSearchParams } from "react-router-dom";
import { MessageBar, MessageBarBody, makeStyles, tokens } from "@fluentui/react-components";
import { AddRegular, DeleteRegular, EditRegular } from "@fluentui/react-icons";
import { ListPage } from "../../templates/ListPage";
import type { ActionGroup } from "../../templates/parts/ActionBar";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { ChoiceField, FieldGrid, LookupField, MonthYearField, SwitchField, TextField, type Choice } from "../../templates/parts/Field";
import { isDecimal } from "../../lib/decimal";

const useStyles = makeStyles({
  body: {
    display: "grid",
    rowGap: tokens.spacingVerticalS,
    marginTop: tokens.spacingVerticalM,
    minWidth: 0,
    maxWidth: "100%",
  },
  errBar: {
    minWidth: 0,
    maxWidth: "100%",
    overflowWrap: "anywhere",
    whiteSpace: "normal",
  },
});

export type FormValue = string | boolean | number | null;
export type Form = Record<string, FormValue>;

export interface SetupField {
  key: string;
  label: string;
  kind?: "text" | "decimal" | "integer" | "spin" | "monthYear" | "date" | "bool" | "choice" | "lookup" | "password";
  choices?: Choice[] | ((form: Form) => Choice[]);
  options?: { id: number | string; code: string; name: string }[] | ((form: Form) => { id: number | string; code: string; name: string }[]);
  min?: number;
  max?: number;
  monthKey?: string;
  required?: boolean;
  readOnly?: boolean;
  createOnly?: boolean;
  newOnly?: boolean;
  info?: string;
  derive?: (value: FormValue, form: Form) => Form;
  when?: (form: Form) => boolean;
}

const filled = (v: FormValue) => v !== null && v !== "" && v !== undefined;

function valid(f: SetupField, v: FormValue): boolean {
  if (!filled(v)) return !f.required;
  if (f.kind === "decimal") return typeof v === "string" && isDecimal(v);
  if (f.kind === "integer") return typeof v === "string" && /^\d+$/.test(v.trim());
  return true;
}

function FieldList(props: {
  fields: SetupField[];
  form: Form;
  editing: boolean;
  set: (k: string, v: FormValue) => void;
  singleColumn?: boolean;
}) {
  const one = (f: SetupField) => {
    const v = props.form[f.key] ?? null;
    const ro = (props.editing && f.createOnly) || f.readOnly;
    const change = ro
      ? undefined
      : (x: FormValue) => {
          props.set(f.key, x);
          if (f.derive) for (const [k, dv] of Object.entries(f.derive(x, props.form))) props.set(k, dv);
        };
    switch (f.kind) {
      case "bool":
        return <SwitchField key={f.key} label={f.label} checked={v === true} onChange={change} />;
      case "choice":
        return (
          <ChoiceField
            key={f.key}
            label={f.label}
            required={f.required}
            value={String(v ?? "")}
            choices={typeof f.choices === "function" ? f.choices(props.form) : (f.choices ?? [])}
            onChange={change}
            info={f.info}
          />
        );
      case "monthYear":
        return (
          <MonthYearField
            key={f.key}
            label={f.label}
            year={String(v ?? "")}
            month={String(props.form[f.monthKey ?? "month"] ?? "")}
            months={typeof f.choices === "function" ? f.choices(props.form) : (f.choices ?? [])}
            min={f.min}
            max={f.max}
            onYear={change ? (year) => props.set(f.key, year) : undefined}
            onMonth={change ? (month) => props.set(f.monthKey ?? "month", month) : undefined}
          />
        );
      case "lookup":
        return (
          <LookupField
            key={f.key}
            label={f.label}
            required={f.required}
            options={typeof f.options === "function" ? f.options(props.form) : (f.options ?? [])}
            value={v as number | string | null}
            onPick={change}
            onClear={f.required || !change ? undefined : () => props.set(f.key, null)}
          />
        );
      default:
        return (
          <TextField
            key={f.key}
            label={f.label}
            required={f.required}
            type={f.kind === "date" || f.kind === "password" ? f.kind : "text"}
            number={f.kind === "decimal" || f.kind === "integer"}
            value={String(v ?? "")}
            readOnly={ro}
            invalid={!valid(f, v)}
            onChange={change}
            info={f.info}
          />
        );
    }
  };
  const shown = props.fields.filter((f) => !(props.editing && f.newOnly) && (f.when?.(props.form) ?? true));
  if (props.singleColumn || shown.length <= 7) return <>{shown.map(one)}</>;
  const half = Math.ceil(shown.length / 2);
  return <FieldGrid left={<>{shown.slice(0, half).map(one)}</>} right={<>{shown.slice(half).map(one)}</>} />;
}

export function RecordDialog(props: {
  open: boolean;
  title: string;
  fields: SetupField[];
  initial: Form;
  editing: boolean;
  onSave: (form: Form) => Promise<void>;
  onClose: () => void;
  formExtra?: (form: Form, patch: (values: Form) => void) => ReactNode;
  singleColumn?: boolean;
  yesLabel?: string;
  children?: ReactNode;
}) {
  const s = useStyles();
  const [form, setForm] = useState<Form>(props.initial);
  const [wasOpen, setWasOpen] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  if (props.open !== wasOpen) {
    setWasOpen(props.open);
    if (props.open) {
      setForm(props.initial);
      setError(null);
    }
  }
  const fields = props.fields.filter((f) => !(props.editing && f.newOnly) && (f.when?.(form) ?? true));
  return (
    <ConfirmDialog
      open={props.open}
      title={props.title}
      wide={!props.singleColumn && fields.length > 7}
      busy={busy}
      yesLabel={props.yesLabel ?? "Save"}
      noLabel="Cancel"
      canConfirm={fields.every((f) => valid(f, form[f.key] ?? null))}
      onYes={async () => {
        setBusy(true);
        setError(null);
        try {
          await props.onSave(form);
        } catch (e) {
          setError(e instanceof Error ? e.message : String(e));
        } finally {
          setBusy(false);
        }
      }}
      onNo={props.onClose}
    >
      <div className={s.body}>
        {error && (
          <MessageBar intent="error" className={s.errBar}>
            <MessageBarBody className={s.errBar}>{error}</MessageBarBody>
          </MessageBar>
        )}
        {props.children}
        <FieldList
          fields={props.fields}
          form={form}
          editing={props.editing}
          set={(k, v) => setForm((prev) => ({ ...prev, [k]: v }))}
          singleColumn={props.singleColumn}
        />
        {props.formExtra?.(form, (values) => setForm((prev) => ({ ...prev, ...values })))}
      </div>
    </ConfirmDialog>
  );
}

export function SetupList<T>(props: {
  caption?: string;
  title: string;
  rows: T[];
  rowKey: (r: T) => string | number;
  columns: Column<T>[];
  fields: SetupField[];
  toForm: (r: T | null) => Form;
  search: (r: T) => string;
  onCreate?: (form: Form) => Promise<unknown>;
  onUpdate?: (r: T, form: Form) => Promise<unknown>;
  onDelete?: (r: T) => Promise<unknown>;
  deleteText?: (r: T) => string;
  reload: () => void;
  groups?: (current: T | null) => ActionGroup[];
  loading: boolean;
  error: string | null;
  children?: (rows: T[], current: T | null, select: (r: T) => void) => ReactNode;
  extra?: ReactNode;
  notice?: ReactNode;
  formExtra?: (form: Form, patch: (values: Form) => void) => ReactNode;
  singleColumn?: boolean;
  factbox?: (current: T | null) => ReactNode;
}) {
  const s = useStyles();
  const [query, setQuery] = useState("");
  const [selected, setSelected] = useState<string | number | null>(null);
  const [params, setParams] = useSearchParams();
  const [dialog, setDialog] = useState<{ row: T | null; initial: Form } | null>(() =>
    params.get("new") === "1" && props.onCreate ? { row: null, initial: props.toForm(null) } : null,
  );
  useEffect(() => {
    if (params.get("new") !== "1") return;
    const next = new URLSearchParams(params);
    next.delete("new");
    setParams(next, { replace: true });
  }, [params, setParams]);
  const [deleting, setDeleting] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const q = query.trim().toLowerCase();
  const rows = props.rows.filter((r) => q === "" || props.search(r).toLowerCase().includes(q));
  const current = rows.find((r) => props.rowKey(r) === selected) ?? rows[0] ?? null;
  const select = (r: T) => setSelected(props.rowKey(r));

  return (
    <>
      <ListPage
        caption={props.caption ?? props.title}
        title={props.title}
        search={{ value: query, onChange: setQuery }}
        quick={[
          ...(props.onCreate
            ? [
                {
                  label: "New",
                  icon: <AddRegular />,
                  onClick: () => setDialog({ row: null, initial: props.toForm(null) }),
                },
              ]
            : []),
          ...(props.onUpdate
            ? [
                {
                  label: "Edit",
                  icon: <EditRegular />,
                  disabled: !current,
                  onClick: () => current && setDialog({ row: current, initial: props.toForm(current) }),
                },
              ]
            : []),
          ...(props.onDelete
            ? [{ label: "Delete", icon: <DeleteRegular />, disabled: !current, onClick: () => setDeleting(true) }]
            : []),
        ]}
        groups={props.groups?.(current)}
        factbox={props.factbox?.(current)}
        loading={props.loading}
        error={props.error}
      >
        {error && (
          <MessageBar intent="error" className={s.errBar}>
            <MessageBarBody className={s.errBar}>{error}</MessageBarBody>
          </MessageBar>
        )}
        {props.notice}
        {props.children ? (
          props.children(rows, current, select)
        ) : (
          <DataTable
            label={props.title}
            rows={rows}
            columns={props.columns}
            rowKey={props.rowKey}
            selectedKey={current ? props.rowKey(current) : null}
            onSelect={select}
            onOpen={
              props.onUpdate
                ? (r) => {
                    select(r);
                    setDialog({ row: r, initial: props.toForm(r) });
                  }
                : undefined
            }
          />
        )}
      </ListPage>
      <RecordDialog
        open={dialog !== null}
        title={dialog?.row ? `Edit - ${props.title}` : `New - ${props.title}`}
        fields={props.fields}
        initial={dialog?.initial ?? {}}
        editing={dialog?.row !== null && dialog !== null}
        onClose={() => setDialog(null)}
        formExtra={props.formExtra}
        singleColumn={props.singleColumn}
        onSave={async (form) => {
          if (dialog?.row) await props.onUpdate?.(dialog.row, form);
          else await props.onCreate?.(form);
          setDialog(null);
          setError(null);
          props.reload();
        }}
      />
      <ConfirmDialog
        open={deleting}
        title={`Delete - ${props.title}`}
        busy={busy}
        onYes={async () => {
          if (!current) return;
          setBusy(true);
          try {
            await props.onDelete?.(current);
            setError(null);
            props.reload();
          } catch (e) {
            setError(e instanceof Error ? e.message : String(e));
          } finally {
            setBusy(false);
            setDeleting(false);
          }
        }}
        onNo={() => setDeleting(false)}
      >
        {(current && props.deleteText?.(current)) || "Do you want to delete the selected record?"}
      </ConfirmDialog>
      {props.extra}
    </>
  );
}

export const str = (f: Form, k: string) => (typeof f[k] === "string" ? (f[k] as string).trim() : "");
export const opt = (f: Form, k: string) => (str(f, k) === "" ? null : str(f, k));
export const num = (f: Form, k: string) => (f[k] === null || f[k] === "" ? null : Number(f[k]));
export const bool = (f: Form, k: string) => f[k] === true;
