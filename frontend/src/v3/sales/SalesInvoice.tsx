import { useEffect, useMemo, useRef, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import {
  Button,
  Dialog,
  DialogActions,
  DialogBody,
  DialogContent,
  DialogSurface,
  DialogTitle,
  Field,
  Input,
  Link,
  MessageBar,
  MessageBarBody,
  Spinner,
  Text,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import { ArrowLeftRegular } from "@fluentui/react-icons";
import { ApiError } from "../../api/client";
import { arApApi, type Party } from "../../api/arAp";
import { glApi } from "../../api/gl";
import { inventoryApi } from "../../api/inventory";
import { tradeApi, type DraftRow, type TradeDocument, type TradePreview } from "../../api/trade";
import { ACCT_CLASSES, accountOptions } from "../../lib/accountFilter";
import { amount } from "../../lib/format";
import { withTrailingBlank } from "../../lib/lineKeys";
import { today } from "../../lib/period";
import { selectAfterPost } from "../../lib/selectAfterPost";
import {
  LINE_STEP,
  PARTY_DEFAULTED,
  addDays,
  changeLineType,
  formOf,
  inputOf,
  isBlankLine,
  lineProblem,
  newForm,
  newLine,
  nextLineNo,
  partyBalance,
  withSavedLineDiscounts,
  type DocForm,
  type LineForm,
} from "../../lib/trade";
import { useLoad } from "../../lib/useLoad";
import { useDraftAutosave } from "../useDraftAutosave";
import { LookupCombo } from "../LookupCombo";
import { InvoiceLines, type LineKind } from "./InvoiceLines";
import { PostingPreviewDialog } from "./PostingPreviewDialog";
import { foundationApi } from "../../api/foundation";

const useStyles = makeStyles({
  head: {
    display: "flex",
    alignItems: "center",
    columnGap: tokens.spacingHorizontalM,
    marginBottom: tokens.spacingVerticalL,
  },
  title: { display: "flex", alignItems: "baseline", columnGap: tokens.spacingHorizontalS, flex: 1, minWidth: 0 },
  docNo: { color: tokens.colorNeutralForeground2 },
  status: { color: tokens.colorNeutralForeground3, whiteSpace: "nowrap" },
  statusError: { color: tokens.colorPaletteRedForeground1, whiteSpace: "nowrap" },
  actions: { display: "flex", columnGap: tokens.spacingHorizontalS, marginLeft: tokens.spacingHorizontalL },
  body: {
    display: "grid",
    gridTemplateColumns: "minmax(0, 1fr) 248px",
    columnGap: tokens.spacingHorizontalXL,
    alignItems: "start",
  },
  card: {
    backgroundColor: tokens.colorNeutralBackground1,
    borderRadius: tokens.borderRadiusXLarge,
    boxShadow: tokens.shadow2,
    paddingTop: tokens.spacingVerticalXL,
    paddingBottom: tokens.spacingVerticalXL,
    paddingLeft: tokens.spacingHorizontalXXL,
    paddingRight: tokens.spacingHorizontalXXL,
  },
  header: {
    display: "grid",
    gridTemplateColumns: "2fr 1fr 1fr 1.4fr",
    columnGap: tokens.spacingHorizontalL,
    marginBottom: tokens.spacingVerticalXXL,
  },
  sectionTitle: {
    display: "block",
    fontWeight: tokens.fontWeightSemibold,
    marginBottom: tokens.spacingVerticalS,
  },
  totals: {
    display: "grid",
    gridTemplateColumns: "auto 160px",
    columnGap: tokens.spacingHorizontalXXL,
    rowGap: tokens.spacingVerticalS,
    justifyContent: "end",
    marginTop: tokens.spacingVerticalXL,
    paddingRight: "40px",
  },
  totalLabel: { color: tokens.colorNeutralForeground2, textAlign: "right" },
  totalValue: { textAlign: "right", fontVariantNumeric: "tabular-nums" },
  grandLabel: {
    textAlign: "right",
    fontWeight: tokens.fontWeightSemibold,
    paddingTop: tokens.spacingVerticalS,
    borderTop: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke1}`,
  },
  grandValue: {
    textAlign: "right",
    fontVariantNumeric: "tabular-nums",
    fontWeight: tokens.fontWeightSemibold,
    fontSize: tokens.fontSizeBase400,
    paddingTop: tokens.spacingVerticalS,
    borderTop: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke1}`,
  },
  message: { marginBottom: tokens.spacingVerticalL },
  side: { display: "flex", flexDirection: "column", rowGap: tokens.spacingVerticalS },
  sideName: { fontWeight: tokens.fontWeightSemibold, fontSize: tokens.fontSizeBase400 },
  sideAddress: { whiteSpace: "pre-line", color: tokens.colorNeutralForeground2 },
  sideBalance: {
    display: "flex",
    justifyContent: "space-between",
    marginTop: tokens.spacingVerticalM,
    paddingTop: tokens.spacingVerticalM,
    borderTop: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
  },
  sideFigure: { fontVariantNumeric: "tabular-nums", fontWeight: tokens.fontWeightSemibold },
});

function plainError(e: unknown): string {
  if (e instanceof ApiError && e.code === "Book.VersionConflict")
    return "Someone else changed this invoice. Reload the page to see the latest version.";
  const raw = e instanceof Error ? e.message : String(e);
  return raw.charAt(0).toUpperCase() + raw.slice(1);
}

function addressOf(p: Party): string {
  const parts = [
    p.address_line1 || p.address,
    p.address_line2,
    [p.postal_code, p.city || p.locality].filter(Boolean).join(" "),
    p.country,
  ];
  return parts.filter((x) => x && x.trim()).join("\n");
}

function blankAfterFor(defaultLoc: number | null) {
  return (ls: LineForm[]): LineForm =>
    changeLineType(
      newLine(ls.length ? nextLineNo(ls) : LINE_STEP),
      ls.length && ls[ls.length - 1].type === "gl_account" ? "gl_account" : "item",
      defaultLoc,
    );
}

function linesProblem(f: DocForm): string | null {
  if (f.party === null) return "Choose the customer.";
  if (!f.posting_date || !f.due_date) return "Enter the Invoice Date and the Due Date.";
  const filled = f.lines.filter((l) => !isBlankLine(l));
  for (const l of filled) {
    const p = lineProblem(l);
    if (p) return `Line ${f.lines.indexOf(l) + 1}: ${p}`;
  }
  if (filled.length === 0) return "Add at least one line.";
  return null;
}

export default function SalesInvoicePage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "", no = "new" } = useParams();
  const isNew = no === "new";
  const v1Base = `/b/${encodeURIComponent(book)}`;
  const selfPath = `/v3/b/${encodeURIComponent(book)}/sales/invoices`;

  const loaded = useLoad(
    () =>
      Promise.all([
        isNew ? Promise.resolve(null) : tradeApi.draft(book, "sales", Number(no)),
        arApApi.parties(book, "customer"),
        glApi.accounts(book),
        inventoryApi.items(book).catch(() => []),
        inventoryApi.locations(book).catch(() => []),
        glApi.currencies(book),
        arApApi.salespeople(book).catch(() => []),
        foundationApi.paymentTerms(book).catch(() => []),
      ]),
    [book, no],
  );
  const [draft, parties = [], accounts = [], items = [], locations = [], currencies, salespeople = [], paymentTerms = []] =
    loaded.data ?? [];

  const [form, setForm] = useState<DocForm | null>(null);
  const [docNo, setDocNo] = useState<string>("");
  const [totals, setTotals] = useState<TradePreview | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [preview, setPreview] = useState<{ data: TradePreview; mode: "preview" | "post" } | null>(null);
  const [posting, setPosting] = useState(false);
  const [confirmDelete, setConfirmDelete] = useState(false);
  const savedDoc = useRef<TradeDocument | null>(null);

  const defaultLoc = locations.find((x) => !x.blocked && !x.in_transit)?.id ?? null;

  const refreshTotals = async (f: DocForm, draftNo: number, saved: TradeDocument | null) => {
    try {
      setTotals(await tradeApi.preview(book, "sales", withSavedLineDiscounts(inputOf(f), saved), draftNo));
      setError(null);
    } catch (e) {
      setTotals(null);
      setError(plainError(e));
    }
  };

  const autosave = useDraftAutosave({
    book,
    draftNo: isNew ? null : Number(no),
    version: draft?.version,
    selfPath,
    onSaved: (f: DocForm, row: DraftRow) => {
      savedDoc.current = row.document;
      setDocNo(row.document.document_no);
      setForm((cur) => (cur && cur.document_no.trim() === "" ? { ...cur, document_no: row.document.document_no } : cur));
      void refreshTotals(f, row.draft_no, row.document);
    },
  });

  useEffect(() => {
    if (!loaded.data || !currencies) return;
    if (draft && (draft.document.side !== "sales" || draft.document.kind !== "invoice" || draft.document.status !== "draft")) {
      setError("This is not an open sales invoice.");
      return;
    }
    const f = draft ? formOf(draft.document) : newForm("sales", "invoice", today(), currencies.base_currency);
    f.lines = withTrailingBlank(f.lines.filter((l) => !isBlankLine(l)), isBlankLine, blankAfterFor(defaultLoc));
    setForm(f);
    if (draft) {
      savedDoc.current = draft.document;
      setDocNo(draft.document.document_no);
      void refreshTotals(f, draft.draft_no, draft.document);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [loaded.data]);

  const customerOptions = useMemo(
    () => parties.filter((p) => !p.blocked).map((p) => ({ id: p.system_id, code: p.document_no, name: p.name })),
    [parties],
  );
  const itemOptions = useMemo(
    () => items.filter((i) => !i.blocked && !i.sales_blocked).map((i) => ({ id: i.id, code: i.code, name: i.name })),
    [items],
  );
  const glOptions = useMemo(() => {
    const sales = accountOptions(accounts, { directOnly: true, classes: ACCT_CLASSES.salesLine });
    return sales.length > 0 ? sales : accountOptions(accounts, { directOnly: true });
  }, [accounts]);

  const party = form?.party != null ? parties.find((p) => p.system_id === form.party) : undefined;
  const balance = useLoad(
    () =>
      party
        ? arApApi
            .partyBalances(book, { kind: "customer", party_id: party.system_id, as_of: today() })
            .then((r) => partyBalance(r, party.system_id))
            .catch(() => null)
        : Promise.resolve(null),
    [book, party?.system_id],
  );

  if (loaded.error) {
    return (
      <MessageBar intent="error">
        <MessageBarBody>{loaded.error}</MessageBarBody>
      </MessageBar>
    );
  }
  if (!form) {
    return error ? (
      <MessageBar intent="error">
        <MessageBarBody>{error}</MessageBarBody>
      </MessageBar>
    ) : (
      <Spinner />
    );
  }

  const change = (next: DocForm) => {
    setForm(next);
    if (next.party !== null) autosave.schedule(next);
  };

  const setLines = (lines: LineForm[]) =>
    change({ ...form, lines: withTrailingBlank(lines, isBlankLine, blankAfterFor(defaultLoc)) });
  const patchLine = (line: LineForm, patch: Partial<LineForm>) =>
    setLines(form.lines.map((l) => (l.line_no === line.line_no ? { ...l, ...patch } : l)));

  const termsDays = (p: Party | undefined): number | null => {
    const id = (form.extra.payment_terms_id as number | null | undefined) ?? null;
    const terms = id !== null ? paymentTerms.find((x) => x.system_id === id) : undefined;
    return terms ? terms.due_days : p ? p.payment_terms_days : null;
  };

  const pickCustomer = (id: number) => {
    const p = parties.find((x) => x.system_id === id);
    const sp = p?.salesperson_code ? salespeople.find((x) => x.code === p.salesperson_code) : undefined;
    change({
      ...form,
      party: id,
      extra: {
        ...Object.fromEntries(Object.entries(form.extra).filter(([k]) => !PARTY_DEFAULTED.includes(k as never))),
        contact: p?.contact?.trim() || null,
        salesperson_code: sp && !sp.blocked ? sp.code : null,
        phone: p?.phone_no?.trim() || null,
        email: p?.email?.trim() || null,
      },
      currency: p?.default_currency ?? form.currency,
      due_date: p ? addDays(form.document_date || form.posting_date, p.payment_terms_days) : form.due_date,
    });
  };

  const changeInvoiceDate = (v: string) => {
    const days = termsDays(party);
    const due = days !== null && v ? addDays(v, days) : form.due_date;
    change({ ...form, posting_date: v, document_date: v, due_date: due < v ? v : due });
  };

  const changeType = (line: LineForm, type: LineKind) =>
    setLines(form.lines.map((l) => (l.line_no === line.line_no ? changeLineType(l, type, defaultLoc) : l)));

  const pickNo = (line: LineForm, id: number) => {
    if (line.type === "item") {
      const item = items.find((i) => i.id === id);
      const fresh = id !== line.item;
      patchLine(line, {
        item: id,
        uom: item?.base_uom ?? line.uom,
        description: fresh ? (item?.name ?? "") : line.description,
        location: line.location ?? defaultLoc,
        vat_prod_group: fresh && item ? (item.vat_prod_group ?? null) : line.vat_prod_group,
        quantity: line.quantity.trim() === "" ? "1" : line.quantity,
        unit_price:
          fresh && (line.unit_price === "0" || line.unit_price === "") ? (item?.unit_price || line.unit_price) : line.unit_price,
      });
    } else {
      const acc = accounts.find((a) => a.id === id);
      const fresh = id !== line.account;
      patchLine(line, {
        account: id,
        description: fresh ? (acc?.name ?? "") : line.description,
        vat_prod_group: fresh && acc?.vat_prod_group ? acc.vat_prod_group : line.vat_prod_group,
        quantity: line.quantity.trim() === "" ? "1" : line.quantity,
      });
    }
  };

  const deleteLine = (line: LineForm) => setLines(form.lines.filter((l) => l.line_no !== line.line_no));

  const goBack = () => {
    const idx = (window.history.state as { idx?: number } | null)?.idx ?? 0;
    if (idx > 0) navigate(-1);
    else navigate(`${v1Base}/sales/invoices`, { replace: true });
  };

  const savedDraftNo = async (): Promise<number> => {
    const ok = await autosave.flush();
    const why = linesProblem(form);
    if (why) throw new Error(why);
    if (!ok || autosave.draftNoRef.current === null) throw new Error(autosave.saveError ?? "The invoice is not saved yet.");
    return autosave.draftNoRef.current;
  };

  const run = async (what: () => Promise<void>) => {
    setBusy(true);
    setError(null);
    try {
      await what();
    } catch (e) {
      setError(plainError(e));
    } finally {
      setBusy(false);
    }
  };

  const openPreview = (mode: "preview" | "post") =>
    run(async () => {
      const n = await savedDraftNo();
      const data = await tradeApi.preview(book, "sales", withSavedLineDiscounts(inputOf(form), savedDoc.current), n);
      setPreview({ data, mode });
    });

  const post = async () => {
    setPosting(true);
    try {
      const n = await savedDraftNo();
      const posted = await tradeApi.postDraft(book, "sales", n);
      navigate(`${v1Base}/sales/posted-invoices`, selectAfterPost(String(posted.posted_no)));
    } catch (e) {
      setPreview(null);
      setError(plainError(e));
    } finally {
      setPosting(false);
    }
  };

  const remove = () =>
    run(async () => {
      setConfirmDelete(false);
      await autosave.discard();
      goBack();
    });

  const openFull = async () => {
    await autosave.flush();
    const n = autosave.draftNoRef.current;
    navigate(n !== null ? `${v1Base}/sales/invoices/${n}` : `${v1Base}/sales/invoices/new`);
  };

  const problem = autosave.saveState === "error" ? (autosave.saveError ?? linesProblem(form)) : null;
  const statusText =
    autosave.saveState === "saving" ? "Saving…" : autosave.saveState === "saved" ? "Saved" : null;
  const hasDraft = autosave.draftNo !== null;
  const currency = form.currency;

  return (
    <>
      <div className={s.head}>
        <Button appearance="subtle" icon={<ArrowLeftRegular />} aria-label="Back" onClick={goBack} />
        <div className={s.title}>
          <Text as="h1" size={600} weight="semibold">
            Sales Invoice
          </Text>
          <Text size={500} className={s.docNo}>
            {docNo || (hasDraft ? "" : "New")}
          </Text>
        </div>
        {statusText && <Text className={s.status}>{statusText}</Text>}
        {problem && <Text className={s.statusError}>Not saved</Text>}
        <Link onClick={() => void openFull()}>Open full version</Link>
        <div className={s.actions}>
          <Button appearance="primary" disabled={busy} onClick={() => void openPreview("post")}>
            Post
          </Button>
          <Button disabled={busy} onClick={() => void openPreview("preview")}>
            Preview Posting
          </Button>
          <Button disabled={busy} onClick={() => setConfirmDelete(true)}>
            Delete
          </Button>
        </div>
      </div>

      {(error || problem) && (
        <MessageBar intent="error" className={s.message}>
          <MessageBarBody>{error ?? problem}</MessageBarBody>
        </MessageBar>
      )}

      <div className={s.body}>
        <div className={s.card}>
          <div className={s.header}>
            <Field label="Customer" required>
              <LookupCombo
                label="Customer"
                show="name"
                options={customerOptions}
                value={form.party}
                onSelect={pickCustomer}
              />
            </Field>
            <Field label="Invoice Date" required>
              <Input type="date" value={form.posting_date} onChange={(_, d) => changeInvoiceDate(d.value)} />
            </Field>
            <Field label="Due Date" required>
              <Input type="date" value={form.due_date} onChange={(_, d) => change({ ...form, due_date: d.value })} />
            </Field>
            <Field label="Customer Reference">
              <Input
                value={form.external_document_no}
                onChange={(_, d) => change({ ...form, external_document_no: d.value })}
              />
            </Field>
          </div>

          <Text className={s.sectionTitle}>Lines</Text>
          <InvoiceLines
            lines={form.lines}
            items={itemOptions}
            accounts={glOptions}
            onType={changeType}
            onNo={pickNo}
            onChange={patchLine}
            onDelete={deleteLine}
          />

          <div className={s.totals}>
            <Text className={s.totalLabel}>Subtotal Excl. VAT</Text>
            <Text className={s.totalValue}>{amount(totals?.total_net ?? "0")}</Text>
            <Text className={s.totalLabel}>VAT</Text>
            <Text className={s.totalValue}>{amount(totals?.total_vat ?? "0")}</Text>
            <Text className={s.grandLabel}>{`Total Incl. VAT (${currency})`}</Text>
            <Text className={s.grandValue}>{amount(totals?.total_gross ?? "0")}</Text>
          </div>
        </div>

        {party && (
          <aside className={s.card}>
            <div className={s.side}>
              <Text className={s.sideName}>{party.name}</Text>
              {addressOf(party) && <Text className={s.sideAddress}>{addressOf(party)}</Text>}
              <div className={s.sideBalance}>
                <Text>Balance</Text>
                <Text className={s.sideFigure}>{balance.data ? amount(balance.data.balance) : ""}</Text>
              </div>
            </div>
          </aside>
        )}
      </div>

      <PostingPreviewDialog
        preview={preview?.data ?? null}
        mode={preview?.mode ?? "preview"}
        documentNo={docNo}
        posting={posting}
        onPost={() => void post()}
        onClose={() => setPreview(null)}
      />

      <Dialog open={confirmDelete} onOpenChange={(_, d) => setConfirmDelete(d.open)}>
        <DialogSurface>
          <DialogBody>
            <DialogTitle>Delete this invoice?</DialogTitle>
            <DialogContent>{docNo ? `Sales invoice ${docNo} will be deleted.` : "The invoice will be discarded."}</DialogContent>
            <DialogActions>
              <Button appearance="primary" onClick={() => void remove()}>
                Delete
              </Button>
              <Button onClick={() => setConfirmDelete(false)}>Cancel</Button>
            </DialogActions>
          </DialogBody>
        </DialogSurface>
      </Dialog>
    </>
  );
}
