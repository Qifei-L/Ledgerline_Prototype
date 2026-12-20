import { useRef, useState } from "react";
import { useNavigate, useParams, useSearchParams } from "react-router-dom";
import { Checkbox, MessageBar, MessageBarBody } from "@fluentui/react-components";
import {
  AddRegular,
  ArrowDownRegular,
  ArrowUpRegular,
  BoxRegular,
  BuildingRegular,
  DeleteRegular,
  EditRegular,
  ReceiptRegular,
} from "@fluentui/react-icons";
import { taxApi, type SetupTax, type TaxType, type VatGroup, type VatPostingSetupRow } from "../../api/tax";
import { withTrailingBlank } from "../../lib/lineKeys";
import { CALC_TYPE_TEXT, MISSING_ACCOUNT, TAX_KIND_TEXT, taxChain, typeMissingAccount } from "../../lib/taxSetup";
import { useLoad } from "../../lib/useLoad";
import { CardPage } from "../../templates/CardPage";
import { ListPage } from "../../templates/ListPage";
import { ActionBar } from "../../templates/parts/ActionBar";
import { CellLink, CellLookup, ReadOnlyCheck, StyledText } from "../../templates/parts/Cells";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FastTab } from "../../templates/parts/FastTab";
import { FieldGrid, LookupField, SwitchField, TextField } from "../../templates/parts/Field";
import { LinesGrid, type LineColumn } from "../../templates/parts/LinesGrid";
import type { SaveState } from "../../templates/parts/PageHeader";

const root = (book: string) => `/b/${encodeURIComponent(book)}/tax/vat-posting-setup`;
const cellPath = (book: string, bus: string, prod: string) =>
  `${root(book)}/${encodeURIComponent(bus)}/${encodeURIComponent(prod)}`;

const cellMissing = (cell: VatPostingSetupRow, types: TaxType[]) =>
  cell.taxes.some((t) => {
    const type = types.find((x) => x.code === t.tax_type);
    return type ? typeMissingAccount(type) : false;
  });

type View = "matrix" | "list";

export function VatPostingSetupPage() {
  const { book = "" } = useParams();
  const navigate = useNavigate();
  const [n, setN] = useState(0);
  const loaded = useLoad(() => Promise.all([taxApi.vatPostingMatrix(book), taxApi.taxTypes(book)]), [book, n]);
  const [matrix, types] = loaded.data ?? [null, [] as TaxType[]];
  const [view, setView] = useState<View>("matrix");
  const [query, setQuery] = useState("");
  const [selBus, setSelBus] = useState<string | null>(null);
  const [selCell, setSelCell] = useState<string | null>(null);
  const [deleting, setDeleting] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const cells = matrix?.cells ?? [];
  const busGroups = matrix?.bus_groups ?? [];
  const prodGroups = matrix?.prod_groups ?? [];
  const find = (bus: string, prod: string) => cells.find((c) => c.bus === bus && c.prod === prod) ?? null;
  const open = (bus: string, prod: string) =>
    find(bus, prod) ? navigate(cellPath(book, bus, prod)) : navigate(`${root(book)}/new?bus=${encodeURIComponent(bus)}&prod=${encodeURIComponent(prod)}`);
  const missingCells = cells.filter((c) => cellMissing(c, types));
  const q = query.trim().toLowerCase();
  const key = (c: VatPostingSetupRow) => `${c.bus}\u0000${c.prod}`;
  const listRows = cells.filter((c) => q === "" || `${c.bus} ${c.prod} ${c.description} ${taxChain(c.taxes)}`.toLowerCase().includes(q));
  const busRows = busGroups.filter((b) => q === "" || `${b.code} ${b.description}`.toLowerCase().includes(q));
  const currentCell = listRows.find((c) => key(c) === selCell) ?? listRows[0] ?? null;

  const chainCell = (c: VatPostingSetupRow) => {
    const text = c.taxes.length === 0 ? "No tax" : taxChain(c.taxes);
    const look = cellMissing(c, types) ? "unfavorable" : c.blocked ? "attention" : "standard";
    return (
      <CellLink look={look} onClick={() => navigate(cellPath(book, c.bus, c.prod))}>
        {text}
      </CellLink>
    );
  };

  const matrixColumns: Column<VatGroup>[] = [
    { id: "bus", header: "VAT Bus. Posting Group", width: 150, render: (b) => b.code },
    ...prodGroups.map(
      (p): Column<VatGroup> => ({
        id: `p:${p.code}`,
        header: p.code,
        width: 150,
        render: (b) => {
          const c = find(b.code, p.code);
          return c ? chainCell(c) : "";
        },
      }),
    ),
  ];

  const listColumns: Column<VatPostingSetupRow>[] = [
    { id: "bus", header: "VAT Bus. Posting Group", width: 140, render: (c) => c.bus },
    { id: "prod", header: "VAT Prod. Posting Group", width: 140, render: (c) => c.prod },
    { id: "description", header: "Description", width: 200, render: (c) => c.description },
    { id: "blocked", header: "Blocked", width: 70, render: (c) => <ReadOnlyCheck checked={c.blocked} label="Blocked" /> },
    { id: "identifier", header: "VAT Identifier", width: 120, render: (c) => c.vat_identifier },
    { id: "taxes", header: "Taxes", width: 200, render: chainCell },
    { id: "clause", header: "VAT Clause Code", width: 120, render: (c) => c.vat_clause_code ?? "" },
    {
      id: "pmtdisc",
      header: "Adjust for Payment Discount",
      width: 110,
      render: (c) => <ReadOnlyCheck checked={c.adjust_for_payment_discount} label="Adjust for Payment Discount" />,
    },
    { id: "status", header: "Status", width: 140, render: (c) => (cellMissing(c, types) ? <StyledText look="unfavorable">{MISSING_ACCOUNT}</StyledText> : "") },
  ];

  return (
    <>
      <ListPage
        caption="VAT Posting Setup"
        title="VAT Posting Setup"
        views={[
          { id: "matrix", label: "Matrix" },
          { id: "list", label: "List" },
        ]}
        activeView={view}
        onSelectView={(v) => setView(v === "list" ? "list" : "matrix")}
        search={{ value: query, onChange: setQuery }}
        quick={[
          { label: "New", icon: <AddRegular />, onClick: () => navigate(`${root(book)}/new`) },
          ...(view === "list"
            ? [
                {
                  label: "Edit",
                  icon: <EditRegular />,
                  disabled: !currentCell,
                  onClick: () => currentCell && navigate(cellPath(book, currentCell.bus, currentCell.prod)),
                },
                { label: "Delete", icon: <DeleteRegular />, disabled: !currentCell, onClick: () => setDeleting(true) },
              ]
            : []),
        ]}
        groups={[
          {
            label: "Related",
            actions: [
              {
                label: "VAT Business Posting Groups",
                icon: <BuildingRegular />,
                onClick: () => navigate(`/b/${encodeURIComponent(book)}/tax/vat-bus-groups`),
              },
              {
                label: "VAT Product Posting Groups",
                icon: <BoxRegular />,
                onClick: () => navigate(`/b/${encodeURIComponent(book)}/tax/vat-prod-groups`),
              },
              { label: "Tax Types", icon: <ReceiptRegular />, onClick: () => navigate(`/b/${encodeURIComponent(book)}/tax/types`) },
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
        {missingCells.length > 0 && (
          <MessageBar intent="warning">
            <MessageBarBody>
              {`${MISSING_ACCOUNT} on a tax type used by ${missingCells.map((c) => `${c.bus} / ${c.prod}`).join(", ")}. Fix the allocation lines in Tax Types.`}
            </MessageBarBody>
          </MessageBar>
        )}
        {view === "matrix" ? (
          <DataTable
            label="VAT Posting Setup"
            rows={busRows}
            columns={matrixColumns}
            rowKey={(b) => b.code}
            selectedKey={selBus ?? busRows[0]?.code ?? null}
            onSelect={(b) => setSelBus(b.code)}
            emptyTitle="No VAT business posting groups"
          />
        ) : (
          <DataTable
            label="VAT Posting Setup"
            rows={listRows}
            columns={listColumns}
            rowKey={key}
            selectedKey={currentCell ? key(currentCell) : null}
            onSelect={(c) => setSelCell(key(c))}
            onOpen={(c) => open(c.bus, c.prod)}
          />
        )}
      </ListPage>
      <ConfirmDialog
        open={deleting}
        title="Delete - VAT Posting Setup"
        busy={busy}
        onYes={async () => {
          if (!currentCell) return;
          setBusy(true);
          try {
            await taxApi.vatPostingSetup(book, currentCell.bus, currentCell.prod);
            await taxApi.deleteVatPostingSetup(book, currentCell.bus, currentCell.prod);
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
        {currentCell ? `Delete VAT posting setup ${currentCell.bus} / ${currentCell.prod}?` : ""}
      </ConfirmDialog>
    </>
  );
}

type Draft = Omit<VatPostingSetupRow, "version">;

interface TaxLine extends SetupTax {
  key: number;
}

const SAVE_DELAY_MS = 600;

export function VatPostingSetupCardPage() {
  const navigate = useNavigate();
  const { book = "", bus, prod } = useParams();
  const [params] = useSearchParams();
  const isNew = bus === undefined || prod === undefined;
  const loaded = useLoad(
    () =>
      Promise.all([
        isNew ? Promise.resolve(null) : taxApi.vatPostingSetup(book, bus, prod),
        taxApi.taxTypes(book),
        taxApi.vatGroups(book, "bus"),
        taxApi.vatGroups(book, "prod"),
      ]),
    [book, bus, prod],
  );
  const [cell, types = [], busGroups = [], prodGroups = []] = loaded.data ?? [];
  const [rec, setRec] = useState<Draft | null>(null);
  const [save, setSave] = useState<SaveState>("saved");
  const [error, setError] = useState<string | null>(null);
  const [selected, setSelected] = useState<number | null>(null);
  const [deleting, setDeleting] = useState(false);
  const [busy, setBusy] = useState(false);
  const version = useRef<number | null>(null);
  const savedKey = useRef<{ bus: string; prod: string } | null>(null);
  const latest = useRef<Draft | null>(null);
  const timer = useRef<number | undefined>(undefined);
  const queue = useRef<Promise<void>>(Promise.resolve());

  if (cell && savedKey.current === null) {
    version.current = cell.version;
    savedKey.current = { bus: cell.bus, prod: cell.prod };
  }
  const fresh: Draft = {
    bus: params.get("bus") ?? "",
    prod: params.get("prod") ?? "",
    description: "",
    blocked: false,
    vat_identifier: "",
    vat_clause_code: null,
    adjust_for_payment_discount: false,
    taxes: [],
  };
  const shown: Draft | null = rec ?? (isNew ? fresh : (cell ?? null));

  const runSave = () => {
    queue.current = queue.current.then(async () => {
      const d = latest.current;
      if (!d || d.bus === "" || d.prod === "") return;
      const taxes = d.taxes
        .filter((t) => t.tax_type !== "")
        .map((t, i) => ({ seq: i + 1, tax_type: t.tax_type, affects_subsequent_base: t.affects_subsequent_base }));
      const target = savedKey.current ?? { bus: d.bus, prod: d.prod };
      try {
        const saved = await taxApi.putVatPostingSetup(book, target.bus, target.prod, {
          description: d.description,
          blocked: d.blocked,
          vat_identifier: d.vat_identifier,
          vat_clause_code: d.vat_clause_code,
          adjust_for_payment_discount: d.adjust_for_payment_discount,
          taxes,
          expected_version: version.current,
        });
        version.current = saved.version;
        const wasNew = savedKey.current === null;
        savedKey.current = { bus: saved.bus, prod: saved.prod };
        setSave("saved");
        setError(null);
        if (wasNew) navigate(cellPath(book, saved.bus, saved.prod), { replace: true });
      } catch (e) {
        setSave("error");
        setError(e instanceof Error ? e.message : String(e));
      }
    });
  };

  const update = (next: Draft, now = false) => {
    setRec(next);
    latest.current = next;
    if (next.bus === "" || next.prod === "") return;
    setSave("saving");
    window.clearTimeout(timer.current);
    timer.current = window.setTimeout(runSave, now ? 0 : SAVE_DELAY_MS);
  };

  if (!shown || !loaded.data) {
    return (
      <CardPage caption="VAT Posting Setup Card" title="" loading={loaded.loading} error={loaded.error}>
        {null}
      </CardPage>
    );
  }

  const keyed: TaxLine[] = [...shown.taxes].sort((a, b) => a.seq - b.seq).map((t, i) => ({ ...t, key: i + 1 }));
  const rows = withTrailingBlank<TaxLine>(
    keyed,
    (t) => t.tax_type === "",
    (ls) => ({ key: ls.length + 1, seq: ls.length + 1, tax_type: "", affects_subsequent_base: false }),
  );
  const setTaxes = (lines: TaxLine[]) =>
    update({
      ...shown,
      taxes: lines.map((t, i) => ({ seq: i + 1, tax_type: t.tax_type, affects_subsequent_base: t.affects_subsequent_base })),
    });
  const setLine = (key: number, patch: Partial<SetupTax>) => {
    const exists = keyed.some((t) => t.key === key);
    setTaxes(
      exists
        ? keyed.map((t) => (t.key === key ? { ...t, ...patch } : t))
        : [...keyed, { key, seq: key, tax_type: "", affects_subsequent_base: false, ...patch }],
    );
  };
  const sel = keyed.findIndex((t) => t.key === selected);
  const move = (by: -1 | 1) => {
    const to = sel + by;
    if (sel < 0 || to < 0 || to >= keyed.length) return;
    const next = [...keyed];
    [next[sel], next[to]] = [next[to], next[sel]];
    setTaxes(next);
    setSelected(to + 1);
  };
  const typeOf = (code: string) => types.find((t) => t.code === code) ?? null;
  const typeOptions = types
    .filter((t) => !t.blocked || shown.taxes.some((x) => x.tax_type === t.code))
    .map((t) => ({
      id: t.code,
      code: t.code,
      name: t.description,
      extra: [TAX_KIND_TEXT[t.kind] ?? t.kind, t.rate_pct, CALC_TYPE_TEXT[t.calc_type] ?? t.calc_type],
    }));
  const groupOptions = (list: VatGroup[]) => list.map((g) => ({ id: g.code, code: g.code, name: g.description }));
  const created = savedKey.current !== null;
  const missing = keyed.some((t) => {
    const type = typeOf(t.tax_type);
    return type ? typeMissingAccount(type) : false;
  });

  const columns: LineColumn<TaxLine>[] = [
    { id: "seq", header: "Sequence", width: 70, align: "end", render: (t) => (t.tax_type === "" ? "" : String(t.key)) },
    {
      id: "type",
      header: "Tax Type",
      width: 130,
      render: (t) => (
        <CellLookup
          label="Tax Type"
          options={typeOptions}
          headers={["Code", "Description", "Kind", "Tax %", "Calculation Type"]}
          listTitle="Tax Types"
          value={t.tax_type === "" ? null : t.tax_type}
          onPick={(id) => setLine(t.key, { tax_type: String(id) })}
          onFocus={() => setSelected(t.key)}
        />
      ),
    },
    { id: "description", header: "Description", width: 200, render: (t) => typeOf(t.tax_type)?.description ?? "" },
    {
      id: "kind",
      header: "Kind",
      width: 70,
      render: (t) => {
        const x = typeOf(t.tax_type);
        return x ? (TAX_KIND_TEXT[x.kind] ?? x.kind) : "";
      },
    },
    { id: "rate", header: "Tax %", width: 70, align: "end", render: (t) => typeOf(t.tax_type)?.rate_pct ?? "" },
    {
      id: "calc",
      header: "Calculation Type",
      width: 150,
      render: (t) => {
        const x = typeOf(t.tax_type);
        return x ? (CALC_TYPE_TEXT[x.calc_type] ?? x.calc_type) : "";
      },
    },
    {
      id: "affects",
      header: "Affects Subsequent Base",
      width: 110,
      render: (t) =>
        t.tax_type === "" ? null : (
          <Checkbox
            aria-label="Affects Subsequent Base"
            checked={t.affects_subsequent_base}
            onChange={(_, d) => setLine(t.key, { affects_subsequent_base: d.checked === true })}
            onFocus={() => setSelected(t.key)}
          />
        ),
    },
    {
      id: "status",
      header: "Status",
      width: 140,
      render: (t) => {
        const x = typeOf(t.tax_type);
        return x && typeMissingAccount(x) ? <StyledText look="unfavorable">{MISSING_ACCOUNT}</StyledText> : "";
      },
    },
  ];

  return (
    <CardPage
      caption="VAT Posting Setup Card"
      title={created ? `${shown.bus} · ${shown.prod}` : "New"}
      save={save}
      groups={[
        {
          label: "Process",
          actions: [
            { label: "Delete", icon: <DeleteRegular />, disabled: !created, onClick: () => setDeleting(true) },
            { label: "Tax Types", icon: <ReceiptRegular />, onClick: () => navigate(`/b/${encodeURIComponent(book)}/tax/types`) },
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
      {missing && (
        <MessageBar intent="warning">
          <MessageBarBody>{`${MISSING_ACCOUNT} on a tax type in this setup. Fix its allocation lines in Tax Types.`}</MessageBarBody>
        </MessageBar>
      )}
      <FastTab title="General" summary={[shown.bus, shown.prod, taxChain(shown.taxes)]}>
        <FieldGrid
          left={
            <>
              <LookupField
                label="VAT Bus. Posting Group"
                required
                options={groupOptions(busGroups)}
                value={shown.bus === "" ? null : shown.bus}
                onPick={created ? undefined : (v) => update({ ...shown, bus: String(v) }, true)}
                headers={["Code", "Description"]}
              />
              <LookupField
                label="VAT Prod. Posting Group"
                required
                options={groupOptions(prodGroups)}
                value={shown.prod === "" ? null : shown.prod}
                onPick={created ? undefined : (v) => update({ ...shown, prod: String(v) }, true)}
                headers={["Code", "Description"]}
              />
              <TextField
                label="Description"
                value={shown.description}
                onChange={(v) => setRec({ ...shown, description: v })}
                onCommit={() => update(shown)}
              />
              <SwitchField label="Blocked" checked={shown.blocked} onChange={(v) => update({ ...shown, blocked: v })} />
            </>
          }
          right={
            <>
              <TextField
                label="VAT Identifier"
                value={shown.vat_identifier}
                onChange={(v) => setRec({ ...shown, vat_identifier: v.toUpperCase() })}
                onCommit={() => update(shown)}
              />
              <TextField label="VAT Clause Code" value={shown.vat_clause_code ?? ""} readOnly />
              <SwitchField
                label="Adjust for Payment Discount"
                checked={shown.adjust_for_payment_discount}
                onChange={(v) => update({ ...shown, adjust_for_payment_discount: v })}
              />
            </>
          }
        />
      </FastTab>
      <FastTab title="Taxes" summary={[taxChain(shown.taxes)]}>
        <ActionBar
          groups={[
            {
              label: "Line",
              actions: [
                { label: "Move Up", icon: <ArrowUpRegular />, disabled: sel <= 0, onClick: () => move(-1) },
                {
                  label: "Move Down",
                  icon: <ArrowDownRegular />,
                  disabled: sel < 0 || sel >= keyed.length - 1,
                  onClick: () => move(1),
                },
                {
                  label: "Delete Line",
                  icon: <DeleteRegular />,
                  disabled: sel < 0,
                  onClick: () => setTaxes(keyed.filter((t) => t.key !== selected)),
                },
              ],
            },
          ]}
          part
        />
        <LinesGrid
          label="Taxes"
          rows={rows}
          columns={columns}
          rowKey={(t) => t.key}
          selectedKey={selected}
          onSelect={(t) => setSelected(t.key)}
          minRows={3}
        />
      </FastTab>
      <ConfirmDialog
        open={deleting}
        title="Delete - VAT Posting Setup"
        busy={busy}
        onYes={async () => {
          const k = savedKey.current;
          if (!k) return;
          setBusy(true);
          try {
            await taxApi.deleteVatPostingSetup(book, k.bus, k.prod);
            navigate(root(book), { replace: true });
          } catch (e) {
            setError(e instanceof Error ? e.message : String(e));
          } finally {
            setBusy(false);
            setDeleting(false);
          }
        }}
        onNo={() => setDeleting(false)}
      >
        {`Delete VAT posting setup ${shown.bus} / ${shown.prod}?`}
      </ConfirmDialog>
    </CardPage>
  );
}
