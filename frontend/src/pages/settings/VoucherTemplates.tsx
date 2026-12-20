import { isDecimal } from "../../lib/decimal";
import { useRef, useState } from "react";
import { Link, MessageBar, MessageBarBody, makeStyles } from "@fluentui/react-components";
import { AddRegular, BookOpenRegular, DeleteRegular } from "@fluentui/react-icons";
import { useNavigate, useParams } from "react-router-dom";
import { setupApi, type VoucherTemplate, type VoucherTemplateLine } from "../../api/setup";
import { useLoad } from "../../lib/useLoad";
import { accountTypeText } from "../../lib/voucher";
import { CardPage } from "../../templates/CardPage";
import { ActionBar } from "../../templates/parts/ActionBar";
import { CellLookup, CellText } from "../../templates/parts/Cells";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FastTab } from "../../templates/parts/FastTab";
import { FieldGrid, TextField } from "../../templates/parts/Field";
import type { SaveState } from "../../templates/parts/PageHeader";
import { useAccounts } from "./GlSetup";
import { SetupList, str } from "./SetupList";

const useStyles = makeStyles({ link: { fontWeight: "inherit" } });

export function VoucherTemplatesPage() {
  const s = useStyles();
  const { book = "" } = useParams();
  const navigate = useNavigate();
  const [n, setN] = useState(0);
  const loaded = useLoad(() => setupApi.voucherTemplates(book), [book, n]);
  const open = (t: VoucherTemplate) => navigate(`/b/${encodeURIComponent(book)}/settings/voucher-templates/${t.id}`);
  const columns: Column<VoucherTemplate>[] = [
    {
      id: "code",
      header: "Code",
      width: 140,
      render: (t) => (
        <Link className={s.link} onClick={() => open(t)}>
          {t.name}
        </Link>
      ),
    },
    { id: "desc", header: "Description", width: 360, render: (t) => t.description },
    { id: "lines", header: "No. of Lines", width: 90, align: "end", render: (t) => String(t.lines.length) },
  ];
  return (
    <SetupList<VoucherTemplate>
      title="Standard General Journals"
      rows={loaded.data ?? []}
      rowKey={(t) => t.id}
      columns={columns}
      search={(t) => `${t.name} ${t.description}`}
      fields={[
        { key: "name", label: "Code", required: true },
        { key: "description", label: "Description" },
      ]}
      toForm={() => ({ name: "", description: "" })}
      onCreate={async (f) => {
        const made = await setupApi.createVoucherTemplate(book, {
          name: str(f, "name"),
          description: str(f, "description"),
          lines: [],
        });
        open(made);
      }}
      onDelete={(t) => setupApi.deleteVoucherTemplate(book, t.id)}
      groups={(c) => [
        {
          label: "Standard",
          actions: [{ label: "Show Journal", icon: <BookOpenRegular />, disabled: !c, onClick: () => c && open(c) }],
        },
      ]}
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    />
  );
}

export function VoucherTemplateCardPage() {
  const { book = "", id = "" } = useParams();
  const loaded = useLoad(() => setupApi.voucherTemplates(book), [book]);
  const accounts = useAccounts(book);
  const [rec, setRec] = useState<VoucherTemplate | null>(null);
  const [save, setSave] = useState<SaveState>("saved");
  const [error, setError] = useState<string | null>(null);
  const [selected, setSelected] = useState<number | null>(null);
  const latest = useRef<VoucherTemplate | null>(null);
  const queue = useRef<Promise<void>>(Promise.resolve());
  const timer = useRef<number | undefined>(undefined);

  const found = (loaded.data ?? []).find((t) => t.id === Number(id)) ?? null;
  const shown = rec ?? found;

  const update = (next: VoucherTemplate) => {
    setRec(next);
    latest.current = next;
    setSave("saving");
    window.clearTimeout(timer.current);
    timer.current = window.setTimeout(() => {
      queue.current = queue.current.then(async () => {
        const t = latest.current;
        if (!t) return;
        try {
          const saved = await setupApi.saveVoucherTemplate(
            book,
            t.id,
            { name: t.name, description: t.description, lines: t.lines },
            t.version,
          );
          const now = latest.current ?? saved;
          const merged = { ...now, version: saved.version };
          latest.current = merged;
          setRec(merged);
          if (now === t) setSave("saved");
          setError(null);
        } catch (e) {
          setSave("error");
          setError(e instanceof Error ? e.message : String(e));
        }
      });
    }, 600);
  };

  const setLine = (line: VoucherTemplateLine, patch: Partial<VoucherTemplateLine>) =>
    shown && update({ ...shown, lines: shown.lines.map((l) => (l.line_no === line.line_no ? { ...l, ...patch } : l)) });
  const bad = (v: string) => v.trim() !== "" && !isDecimal(v);

  const columns: Column<VoucherTemplateLine>[] = [
    { id: "type", header: "Account Type", width: 110, render: (l) => accountTypeText(l.account_type) },
    {
      id: "acc",
      header: "Account No.",
      width: 140,
      render: (l) => (
        <CellLookup
          label="Account No."
          options={accounts.for({ directOnly: true, includeId: l.account_id })}
          value={l.account_id}
          onPick={(v) => setLine(l, { account_id: Number(v) })}
        />
      ),
    },
    {
      id: "desc",
      header: "Description",
      width: 320,
      render: (l) => (
        <CellText label="Description" value={l.description} onChange={(v) => setLine(l, { description: v })} />
      ),
    },
    {
      id: "debit",
      header: "Debit Amount",
      width: 120,
      align: "end",
      render: (l) => (
        <CellText
          label="Debit Amount"
          amount
          value={l.debit}
          invalid={bad(l.debit)}
          onChange={(v) => setLine(l, { debit: v })}
        />
      ),
    },
    {
      id: "credit",
      header: "Credit Amount",
      width: 120,
      align: "end",
      render: (l) => (
        <CellText
          label="Credit Amount"
          amount
          value={l.credit}
          invalid={bad(l.credit)}
          onChange={(v) => setLine(l, { credit: v })}
        />
      ),
    },
  ];

  const current = shown?.lines.find((l) => l.line_no === selected) ?? null;
  return (
    <CardPage
      caption="Standard General Journal"
      title={shown ? `${shown.name} · ${shown.description}` : "Standard General Journal"}
      save={save}
      loading={loaded.loading && !loaded.data}
      error={loaded.error ?? (loaded.data && !found ? "This standard journal does not exist." : null)}
    >
      {error && (
        <MessageBar intent="error">
          <MessageBarBody>{error}</MessageBarBody>
        </MessageBar>
      )}
      {shown && (
        <>
          <FastTab title="General">
            <FieldGrid
              left={<TextField label="Code" value={shown.name} onChange={(v) => update({ ...shown, name: v })} />}
              right={
                <TextField
                  label="Description"
                  value={shown.description}
                  onChange={(v) => update({ ...shown, description: v })}
                />
              }
            />
          </FastTab>
          <FastTab title="Lines">
            <ActionBar
              part
              groups={[
                {
                  label: "Manage",
                  actions: [
                    {
                      label: "New Line",
                      icon: <AddRegular />,
                      onClick: () =>
                        update({
                          ...shown,
                          lines: [
                            ...shown.lines,
                            {
                              line_no: Math.max(0, ...shown.lines.map((l) => l.line_no)) + 1,
                              account_type: "gl_account",
                              account_id: null,
                              description: "",
                              debit: "",
                              credit: "",
                            },
                          ],
                        }),
                    },
                    {
                      label: "Delete Line",
                      icon: <DeleteRegular />,
                      disabled: !current,
                      onClick: () => current && update({ ...shown, lines: shown.lines.filter((l) => l !== current) }),
                    },
                  ],
                },
              ]}
            />
            <DataTable
              label="Lines"
              rows={shown.lines}
              columns={columns}
              rowKey={(l) => l.line_no}
              selectedKey={current?.line_no ?? null}
              onSelect={(l) => setSelected(l.line_no)}
            />
          </FastTab>
        </>
      )}
    </CardPage>
  );
}
