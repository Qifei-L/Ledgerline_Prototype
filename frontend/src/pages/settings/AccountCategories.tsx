import { useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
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
} from "@fluentui/react-components";
import {
  AddRegular,
  ArrowDownRegular,
  ArrowUpRegular,
  BookRegular,
  DeleteRegular,
  EditRegular,
  TextIndentDecreaseRegular,
  TextIndentIncreaseRegular,
  ViewDesktopRegular,
} from "@fluentui/react-icons";
import { glApi, type GlAccount, type GlCategory } from "../../api/gl";
import { CASH_FLOW_CLASSES, setupApi, type NewCategoryAt } from "../../api/setup";
import { ROOT_ORDER, categoryName } from "../../lib/coa";
import { label } from "../../lib/format";
import { useLoad } from "../../lib/useLoad";
import { ListPage } from "../../templates/ListPage";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FactBox, FactBoxPane, FactRows, NothingToShow } from "../../templates/parts/FactBox";
import { RecordDialog, bool, opt, str, type Form } from "./SetupList";
import { ReadOnlyCheck } from "../../templates/parts/Cells";

type Row = { key: string; level: number; root: string; cat: GlCategory | null };

function treeRows(all: GlCategory[]): Row[] {
  const out: Row[] = [];
  const kids = (id: number) => all.filter((c) => c.under === id).sort((a, b) => a.sequence - b.sequence);
  const walk = (c: GlCategory, level: number, root: string) => {
    out.push({ key: `c${c.id}`, level, root, cat: c });
    if (level < 20) for (const k of kids(c.id)) walk(k, level + 1, root);
  };
  for (const root of ROOT_ORDER) {
    out.push({ key: root, level: 0, root, cat: null });
    for (const c of all.filter((x) => x.root === root).sort((a, b) => a.sequence - b.sequence)) walk(c, 1, root);
  }
  return out;
}

function totaling(codes: string[], all: string[]): string {
  const want = new Set(codes);
  const parts: string[] = [];
  let run: string[] = [];
  const flush = () => {
    if (run.length === 1) parts.push(run[0]);
    else if (run.length > 1) parts.push(`${run[0]}..${run[run.length - 1]}`);
    run = [];
  };
  for (const c of all) {
    if (want.has(c)) run.push(c);
    else flush();
  }
  flush();
  return parts.join("|");
}

export function AccountCategoriesPage() {
  const { book = "" } = useParams();
  const navigate = useNavigate();
  const [n, setN] = useState(0);
  const [uncategorized, setUncategorized] = useState(false);
  const loaded = useLoad(() => Promise.all([setupApi.categories(book), glApi.accounts(book)]), [book, n]);
  const [cats, accounts] = loaded.data ?? [[], []];
  const posting = accounts.filter((a) => a.kind === "posting").sort((a, b) => a.code.localeCompare(b.code));
  const allCodes = posting.map((a) => a.code);
  const subtree = (id: number): Set<number> => {
    const out = new Set([id]);
    let grew = true;
    while (grew) {
      grew = false;
      for (const c of cats) if (c.under !== null && out.has(c.under) && !out.has(c.id)) {
        out.add(c.id);
        grew = true;
      }
    }
    return out;
  };
  const glTotaling = (c: GlCategory) => {
    const ids = subtree(c.id);
    return totaling(
      posting.filter((a) => a.category_id !== null && ids.has(a.category_id)).map((a) => a.code),
      allCodes,
    );
  };
  const withoutCategory = posting.filter((a) => a.category_id === null);
  const [selected, setSelected] = useState<string | null>(null);
  const [dialog, setDialog] = useState<"new" | "edit" | null>(null);
  const [initial, setInitial] = useState<Form>({});
  const [deleting, setDeleting] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const rows = treeRows(cats);
  const current = rows.find((r) => r.key === selected) ?? rows[0] ?? null;
  const cat = current?.cat ?? null;
  const editable = cat !== null && !cat.system_generated;
  const reload = () => setN((x) => x + 1);
  const run = async (f: () => Promise<unknown>) => {
    setBusy(true);
    try {
      await f();
      setError(null);
      reload();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };
  const shift = (dir: "up" | "down") =>
    cat &&
    run(() =>
      setupApi.updateCategory(book, cat.id, {
        description: cat.description,
        cash_flow: cat.cash_flow,
        other_income_expense: cat.other_income_expense,
        place: null,
        shift: dir,
      }),
    );

  const siblings = cat ? cats.filter((c) => c.under === cat.under && c.root === cat.root).sort((a, b) => a.sequence - b.sequence) : [];
  const previous = cat ? siblings[siblings.findIndex((c) => c.id === cat.id) - 1] : undefined;
  const parent = cat?.under != null ? cats.find((c) => c.id === cat.under) : undefined;
  const move = (place: { under: number } | { root: string }) =>
    cat &&
    run(() =>
      setupApi.updateCategory(book, cat.id, {
        description: cat.description,
        cash_flow: cat.cash_flow,
        other_income_expense: cat.other_income_expense,
        place,
        shift: null,
      }),
    );
  const indent = () => previous && move({ under: previous.id });
  const outdent = () =>
    parent && move(parent.under !== null ? { under: parent.under } : { root: parent.root ?? current?.root ?? "" });

  const columns: Column<Row>[] = [
    {
      id: "desc",
      header: "Description",
      width: 320,
      indented: true,
      render: (r) => (r.cat ? r.cat.description : categoryName(r.root)),
    },
    {
      id: "acat",
      header: "Account Category",
      width: 140,
      render: (r) => categoryName(r.root),
    },
    {
      id: "tot",
      header: "G/L Accounts in Category",
      width: 220,
      render: (r) => (r.cat ? glTotaling(r.cat) : ""),
    },
    {
      id: "cf",
      header: "Additional Report Definition",
      width: 200,
      render: (r) => (r.cat?.cash_flow ? label(r.cat.cash_flow) : ""),
    },
    {
      id: "oie",
      header: "Other Income/Expense",
      width: 130,
      render: (r) =>
        r.cat ? <ReadOnlyCheck checked={r.cat.other_income_expense} label="Other Income/Expense" /> : "",
    },
    {
      id: "sys",
      header: "System Generated",
      width: 120,
      render: (r) =>
        r.cat ? <ReadOnlyCheck checked={r.cat.system_generated} label="System Generated" /> : "",
    },
  ];

  const placeChoices = cat
    ? [
        { value: "under", text: `Under ${cat.description}` },
        { value: "after", text: `After ${cat.description}` },
      ]
    : [{ value: "under", text: `Under ${current ? categoryName(current.root) : ""}` }];
  const cashFlow = [{ value: "", text: "" }, ...CASH_FLOW_CLASSES.map((c) => ({ value: c, text: label(c) }))];

  return (
    <>
      <ListPage
        caption="G/L Account Categories"
        title="G/L Account Categories"
        quick={[
          {
            label: "New",
            icon: <AddRegular />,
            disabled: !current,
            onClick: () => {
              setInitial({ description: "", place: "under" });
              setDialog("new");
            },
          },
          {
            label: "Edit",
            icon: <EditRegular />,
            disabled: !editable,
            onClick: () => {
              if (!cat) return;
              setInitial({
                description: cat.description,
                cash_flow: cat.cash_flow ?? "",
                oie: cat.other_income_expense,
              });
              setDialog("edit");
            },
          },
          { label: "Delete", icon: <DeleteRegular />, disabled: !editable || busy, onClick: () => setDeleting(true) },
        ]}
        groups={[
          {
            label: "Process",
            actions: [
              {
                label: "Outdent",
                icon: <TextIndentDecreaseRegular />,
                disabled: !editable || !parent || busy,
                onClick: () => void outdent(),
              },
              {
                label: "Indent",
                icon: <TextIndentIncreaseRegular />,
                disabled: !editable || !previous || busy,
                onClick: () => void indent(),
              },
              {
                label: "Move Up",
                icon: <ArrowUpRegular />,
                disabled: !editable || busy,
                onClick: () => void shift("up"),
              },
              {
                label: "Move Down",
                icon: <ArrowDownRegular />,
                disabled: !editable || busy,
                onClick: () => void shift("down"),
              },
              {
                label: "View Uncategorized Accounts",
                icon: <ViewDesktopRegular />,
                onClick: () => setUncategorized(true),
              },
              {
                label: "General Ledger Setup",
                icon: <BookRegular />,
                onClick: () => navigate(`/b/${encodeURIComponent(book)}/settings/gl-setup`),
              },
            ],
          },
        ]}
        // BACKEND-GAP(missing): Balance per category, Generate Financial Reports and Financial Reporting of page 790.
        factbox={
          <FactBoxPane>
            <FactBox title="G/L Accounts in Category">
              {cat && posting.some((a) => a.category_id === cat.id) ? (
                <FactRows
                  rows={posting.filter((a) => a.category_id === cat.id).map((a) => [a.code, a.name] as [string, string])}
                />
              ) : (
                <NothingToShow />
              )}
            </FactBox>
            <FactBox title="G/L Accounts without Category">
              {withoutCategory.length > 0 ? (
                <FactRows rows={withoutCategory.map((a) => [a.code, a.name] as [string, string])} />
              ) : (
                <NothingToShow />
              )}
            </FactBox>
          </FactBoxPane>
        }
        loading={loaded.loading && !loaded.data}
        error={loaded.error}
      >
        {error && (
          <MessageBar intent="error">
            <MessageBarBody>{error}</MessageBarBody>
          </MessageBar>
        )}
        <DataTable
          label="G/L Account Categories"
          rows={rows}
          columns={columns}
          rowKey={(r) => r.key}
          level={(r) => r.level}
          rowStrong={(r) => r.cat === null}
          selectedKey={current?.key ?? null}
          onSelect={(r) => setSelected(r.key)}
        />
      </ListPage>
      <RecordDialog
        open={dialog !== null}
        title={dialog === "new" ? "New - G/L Account Category" : "Edit - G/L Account Category"}
        editing={dialog === "edit"}
        initial={initial}
        fields={
          dialog === "new"
            ? [
                { key: "description", label: "Description", required: true },
                { key: "place", label: "Position", kind: "choice", choices: placeChoices },
              ]
            : [
                { key: "description", label: "Description", required: true },
                { key: "cash_flow", label: "Additional Report Definition", kind: "choice", choices: cashFlow },
                { key: "oie", label: "Other Income/Expense", kind: "bool" },
              ]
        }
        onClose={() => setDialog(null)}
        onSave={async (f) => {
          if (dialog === "new" && current) {
            const at: NewCategoryAt = cat
              ? str(f, "place") === "after"
                ? { after: cat.id }
                : { last_child_of: { under: cat.id } }
              : { last_child_of: { root: current.root } };
            const made = await setupApi.createCategory(book, at, str(f, "description"));
            setSelected(`c${made.id}`);
          } else if (cat) {
            await setupApi.updateCategory(book, cat.id, {
              description: str(f, "description"),
              cash_flow: opt(f, "cash_flow"),
              other_income_expense: bool(f, "oie"),
              place: null,
              shift: null,
            });
          }
          setDialog(null);
          reload();
        }}
      />
      <UncategorizedDialog open={uncategorized} accounts={withoutCategory} onClose={() => setUncategorized(false)} />
      <ConfirmDialog
        open={deleting}
        title="Delete - G/L Account Category"
        busy={busy}
        onYes={() => {
          setDeleting(false);
          if (cat) void run(() => setupApi.deleteCategory(book, cat.id));
        }}
        onNo={() => setDeleting(false)}
      >
        {`Do you want to delete ${cat?.description ?? ""}?`}
      </ConfirmDialog>
    </>
  );
}

function UncategorizedDialog(props: { open: boolean; accounts: GlAccount[]; onClose: () => void }) {
  return (
    <Dialog open={props.open} onOpenChange={(_, d) => !d.open && props.onClose()}>
      <DialogSurface>
        <DialogBody>
          <DialogTitle>Uncategorized G/L Accounts</DialogTitle>
          <DialogContent>
            <DataTable
              label="Uncategorized G/L Accounts"
              rows={props.accounts}
              rowKey={(a) => a.id}
              columns={[
                { id: "no", header: "No.", width: 100, render: (a) => a.code },
                { id: "name", header: "Name", width: 260, render: (a) => a.name },
                { id: "class", header: "Account Category", width: 140, render: (a) => label(a.class) },
              ]}
            />
          </DialogContent>
          <DialogActions>
            <Button onClick={props.onClose}>Close</Button>
          </DialogActions>
        </DialogBody>
      </DialogSurface>
    </Dialog>
  );
}
