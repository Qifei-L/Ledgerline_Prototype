import { useEffect, useMemo, useRef, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import {
  BusyIndicator,
  ComboBox,
  ComboBoxItem,
  DatePicker,
  DynamicPage,
  DynamicPageTitle,
  FlexBox,
  Form,
  FormGroup,
  FormItem,
  Input,
  Label,
  Link,
  MessageStrip,
  Option,
  Panel,
  Select,
  Switch,
  Table,
  TableCell,
  TableHeaderCell,
  TableHeaderRow,
  TableRow,
  Text,
  Title,
  Toolbar,
  ToolbarButton,
  ToolbarSeparator,
} from "@ui5/webcomponents-react";
import { arApApi, type Party } from "../../api/arAp";
import { glApi } from "../../api/gl";
import { inventoryApi } from "../../api/inventory";
import { taxApi } from "../../api/tax";
import { tradeApi, type TradePreview } from "../../api/trade";
import { ACCT_CLASSES, filterAccounts } from "../../lib/accountFilter";
import { lineAmount } from "../../lib/decimal";
import { amount } from "../../lib/format";
import {
  addDays,
  formOf,
  formProblem,
  inputOf,
  isBlankLine,
  newForm,
  newLine,
  nextLineNo,
  type DocForm,
  type LineForm,
} from "../../lib/trade";
import { useLoad } from "../../lib/useLoad";

const SAVE_DELAY_MS = 800;
const today = () => new Date().toISOString().slice(0, 10);

export default function BcSalesInvoicePage() {
  const { book = "", no = "new", state = "" } = useParams();
  const navigate = useNavigate();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const selfPath = `/v2${bookPath}/bc/sales/invoices`;
  const posted = state === "posted";
  const isNew = no === "new";

  const loaded = useLoad(
    () =>
      Promise.all([
        !posted && !isNew ? tradeApi.draft(book, "sales", Number(no)) : Promise.resolve(null),
        posted ? tradeApi.postedDoc(book, "sales", Number(no)) : Promise.resolve(null),
        arApApi.parties(book, "customer"),
        glApi.accounts(book),
        inventoryApi.items(book).catch(() => []),
        inventoryApi.locations(book).catch(() => []),
        taxApi.vatGroups(book, "prod").catch(() => []),
        glApi.currencies(book),
      ]),
    [book, no, state],
  );
  const [draftRow, postedRow, parties = [], accounts = [], items = [], locations = [], vatProdGroups = [], currencies] =
    loaded.data ?? [];

  const [form, setForm] = useState<DocForm | null>(null);
  const [saveState, setSaveState] = useState<"saved" | "saving" | "error" | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [totals, setTotals] = useState<Pick<TradePreview, "total_net" | "total_vat" | "total_gross"> | null>(null);
  const [busy, setBusy] = useState(false);
  const savedNo = useRef<number | null>(isNew || posted ? null : Number(no));
  const version = useRef<number | undefined>(undefined);
  const latest = useRef<DocForm | null>(null);
  const timer = useRef<number | undefined>(undefined);
  const queue = useRef<Promise<void>>(Promise.resolve());

  const partyById = useMemo(() => new Map<number, Party>(parties.map((p) => [p.system_id, p])), [parties]);
  const revenue = useMemo(() => {
    const r = filterAccounts(accounts, { classes: ACCT_CLASSES.revenue });
    return r.length > 0 ? r : filterAccounts(accounts);
  }, [accounts]);
  const glLines = useMemo(() => {
    const r = filterAccounts(accounts, { directOnly: true, classes: ACCT_CLASSES.salesLine });
    return r.length > 0 ? r : filterAccounts(accounts, { directOnly: true });
  }, [accounts]);
  const accountById = useMemo(() => new Map(accounts.map((a) => [a.id, a])), [accounts]);
  const activeVat = vatProdGroups.filter((v) => !v.blocked);
  const usableLocations = locations.filter((l) => !l.blocked && !l.in_transit);
  const currencyCodes = [
    ...new Set([currencies?.base_currency ?? "", ...(currencies?.currencies ?? []).map((c) => c.code)].filter(Boolean)),
  ];

  const refreshTotals = async (f: DocForm) => {
    if (formProblem(f, "Customer") !== null || inputOf(f).lines.length === 0) {
      setTotals(null);
      return;
    }
    try {
      setTotals(await tradeApi.preview(book, "sales", inputOf(f), savedNo.current));
      setError(null);
    } catch (e) {
      setTotals(null);
      setError(e instanceof Error ? e.message : String(e));
    }
  };

  useEffect(() => {
    if (!loaded.data) return;
    const doc = draftRow?.document ?? postedRow?.snapshot ?? null;
    const f = doc ? formOf(doc) : newForm("sales", "invoice", today(), currencies?.base_currency ?? "");
    if (!posted && (f.lines.length === 0 || !isBlankLine(f.lines[f.lines.length - 1]))) {
      f.lines = [...f.lines, newLine(nextLineNo(f.lines))];
    }
    latest.current = f;
    version.current = draftRow?.version;
    setForm(f);
    if (postedRow) setTotals(postedRow.posted);
    else if (doc) void refreshTotals(f);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [loaded.data]);

  useEffect(() => () => window.clearTimeout(timer.current), []);

  const saveNow = () => {
    window.clearTimeout(timer.current);
    queue.current = queue.current.then(async () => {
      const f = latest.current;
      if (!f) return;
      const why = formProblem(f, "Customer");
      const body = inputOf(f);
      if (why || (savedNo.current === null && body.lines.length === 0)) {
        setSaveState(why ? "error" : null);
        if (why && savedNo.current !== null) setError(why);
        return;
      }
      setSaveState("saving");
      try {
        if (savedNo.current === null) {
          const row = await tradeApi.createDraft(book, "sales", body);
          savedNo.current = row.draft_no;
          version.current = row.version;
          window.history.replaceState(window.history.state, "", `${selfPath}/${row.draft_no}`);
        } else {
          const row = await tradeApi.updateDraft(book, "sales", savedNo.current, {
            ...body,
            ...(version.current !== undefined ? { expected_version: version.current } : {}),
          });
          version.current = row.version;
        }
        setSaveState(latest.current === f ? "saved" : "saving");
        await refreshTotals(f);
      } catch (e) {
        setSaveState("error");
        setError(e instanceof Error ? e.message : String(e));
      }
    });
    return queue.current;
  };

  if (!form) {
    return (
      <DynamicPage titleArea={<DynamicPageTitle heading={<Title level="H3">Sales Invoice</Title>} />}>
        {loaded.error ? (
          <MessageStrip design="Negative" hideCloseButton>
            {loaded.error}
          </MessageStrip>
        ) : (
          <BusyIndicator active />
        )}
      </DynamicPage>
    );
  }

  const party = form.party !== null ? partyById.get(form.party) : undefined;

  const change = (next: DocForm) => {
    latest.current = next;
    setForm(next);
    setSaveState("saving");
    window.clearTimeout(timer.current);
    timer.current = window.setTimeout(() => void saveNow(), SAVE_DELAY_MS);
  };
  const withBlank = (lines: LineForm[]) => {
    const last = lines[lines.length - 1];
    return last && isBlankLine(last) ? lines : [...lines, newLine(nextLineNo(lines))];
  };
  const setLine = (lineNo: number, patch: Partial<LineForm>) =>
    change({ ...form, lines: withBlank(form.lines.map((l) => (l.line_no === lineNo ? { ...l, ...patch } : l))) });

  const pickCustomer = (id: number) => {
    const p = partyById.get(id);
    change({
      ...form,
      party: id,
      currency: p?.default_currency ?? form.currency,
      due_date: p ? addDays(form.document_date || form.posting_date, p.payment_terms_days) : form.due_date,
    });
  };
  const pickNo = (l: LineForm, id: number) => {
    if (l.type === "item") {
      const item = items.find((i) => i.id === id);
      setLine(l.line_no, {
        item: id,
        uom: item?.base_uom ?? l.uom,
        description: item?.name ?? l.description,
        location: l.location ?? usableLocations[0]?.id ?? null,
        vat_prod_group: item ? (item.vat_prod_group ?? null) : l.vat_prod_group,
        account: l.account ?? revenue[0]?.id ?? null,
      });
    } else {
      const acc = accountById.get(id);
      setLine(l.line_no, { account: id, description: l.description || acc?.name || "" });
    }
  };

  const run = async (job: () => Promise<void>) => {
    setBusy(true);
    setError(null);
    try {
      await job();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };
  const onPost = () =>
    run(async () => {
      await saveNow();
      if (savedNo.current === null) throw new Error(formProblem(form, "Customer") ?? "Add a line before posting.");
      const p = await tradeApi.postDraft(book, "sales", savedNo.current);
      navigate(`${selfPath}/posted/${p.posted_no}`, { replace: true });
    });
  const onDelete = () =>
    run(async () => {
      window.clearTimeout(timer.current);
      await queue.current;
      if (savedNo.current !== null) await tradeApi.deleteDraft(book, "sales", savedNo.current);
      navigate(`${bookPath}/sales/invoices`);
    });

  const ro = posted;
  const field = (label: string, control: React.ReactNode, required = false) => (
    <FormItem labelContent={<Label showColon required={required}>{label}</Label>}>{control}</FormItem>
  );
  const text = (value: string, onChange: (v: string) => void) =>
    ro ? <Text>{value}</Text> : <Input value={value} onInput={(e) => onChange(e.target.value)} />;
  const dateBox = (value: string, onChange: (v: string) => void) =>
    ro ? <Text>{value}</Text> : <DatePicker formatPattern="yyyy-MM-dd" value={value} onChange={(e) => onChange(e.target.value)} />;

  const customerBox = ro ? (
    <Link onClick={() => party && navigate(`${bookPath}/customers/${party.system_id}`)}>{party?.name ?? ""}</Link>
  ) : (
    <ComboBox
      value={party?.name ?? ""}
      placeholder="Type a customer name"
      onSelectionChange={(e) => {
        const id = Number(e.detail.item?.dataset.id);
        if (id) pickCustomer(id);
      }}
    >
      {parties.map((p) => (
        <ComboBoxItem key={p.system_id} data-id={p.system_id} text={p.name} additionalText={p.document_no} />
      ))}
    </ComboBox>
  );

  const typeCell = (l: LineForm) =>
    ro ? (
      <Text>{l.type === "item" ? "Item" : l.type === "gl_account" ? "G/L Account" : "Charge (Item)"}</Text>
    ) : (
      <Select
        value={l.type}
        onChange={(e) => {
          const v = e.detail.selectedOption.value as LineForm["type"];
          setLine(l.line_no, { type: v, item: null, account: null, location: null, uom: "", description: "" });
        }}
      >
        <Option value="item">Item</Option>
        <Option value="gl_account">G/L Account</Option>
      </Select>
    );

  const noCell = (l: LineForm) => {
    if (l.type === "item") {
      const it = l.item !== null ? items.find((i) => i.id === l.item) : undefined;
      if (ro) return <Text>{it?.code ?? ""}</Text>;
      return (
        <ComboBox
          value={it?.code ?? ""}
          onSelectionChange={(e) => {
            const id = Number(e.detail.item?.dataset.id);
            if (id) pickNo(l, id);
          }}
        >
          {items
            .filter((i) => !i.blocked)
            .map((i) => (
              <ComboBoxItem key={i.id} data-id={i.id} text={i.code} additionalText={i.name} />
            ))}
        </ComboBox>
      );
    }
    const acc = l.account !== null ? accountById.get(l.account) : undefined;
    if (ro) return <Text>{acc?.code ?? ""}</Text>;
    return (
      <ComboBox
        value={acc?.code ?? ""}
        onSelectionChange={(e) => {
          const id = Number(e.detail.item?.dataset.id);
          if (id) pickNo(l, id);
        }}
      >
        {glLines.map((a) => (
          <ComboBoxItem key={a.id} data-id={a.id} text={a.code} additionalText={a.name} />
        ))}
      </ComboBox>
    );
  };

  const num = (l: LineForm, key: "quantity" | "unit_price" | "discount_pct") =>
    ro ? (
      <Text style={{ width: "100%", textAlign: "end" }}>{key === "unit_price" ? amount(l[key]) : l[key]}</Text>
    ) : (
      <Input style={{ textAlign: "end" }} value={l[key]} onInput={(e) => setLine(l.line_no, { [key]: e.target.value })} />
    );

  const locationCell = (l: LineForm) => {
    if (l.type !== "item") return null;
    const loc = l.location !== null ? locations.find((x) => x.id === l.location) : undefined;
    if (ro) return <Text>{loc?.code ?? ""}</Text>;
    return (
      <Select
        value={l.location === null ? "" : String(l.location)}
        onChange={(e) => {
          const v = e.detail.selectedOption.value ?? "";
          setLine(l.line_no, { location: v === "" ? null : Number(v) });
        }}
      >
        <Option value="" />
        {usableLocations.map((x) => (
          <Option key={x.id} value={String(x.id)}>
            {x.code}
          </Option>
        ))}
      </Select>
    );
  };

  const vatCell = (l: LineForm) =>
    ro ? (
      <Text>{l.vat_prod_group ?? ""}</Text>
    ) : (
      <Select
        value={l.vat_prod_group ?? ""}
        onChange={(e) => {
          const v = e.detail.selectedOption.value ?? "";
          setLine(l.line_no, { vat_prod_group: v === "" ? null : v });
        }}
      >
        <Option value="" />
        {activeVat.map((v) => (
          <Option key={v.code} value={v.code}>
            {v.code}
          </Option>
        ))}
      </Select>
    );

  const lineTotal = (l: LineForm) =>
    isBlankLine(l) ? "" : amount(lineAmount(l.quantity || "0", l.unit_price || "0", l.discount_pct || "0"));

  const totalRow = (label: string, value: string, strong = false) => (
    <FlexBox justifyContent="SpaceBetween" style={{ gap: "2rem", padding: "0.25rem 0" }}>
      <Label>{label}</Label>
      <Text style={{ fontWeight: strong ? "bold" : undefined }}>{value}</Text>
    </FlexBox>
  );

  const statusText =
    saveState === "saving" ? "Saving…" : saveState === "saved" ? "Saved" : saveState === "error" ? "Not saved" : "";
  const title = [posted ? postedRow?.posted.document_no : form.document_no, party?.name].filter(Boolean).join(" · ");

  return (
    <DynamicPage
      style={{ height: "100%" }}
      titleArea={
        <DynamicPageTitle
          breadcrumbs={<Text>{posted ? "Posted Sales Invoice" : "Sales Invoice"}</Text>}
          heading={<Title level="H3">{title || "New"}</Title>}
          snappedHeading={<Title level="H4">{title || "New"}</Title>}
          actionsBar={
            <Toolbar design="Transparent">
              <ToolbarButton design="Transparent" text={statusText} disabled />
            </Toolbar>
          }
          navigationBar={
            <Toolbar design="Transparent">
              {posted ? (
                <ToolbarButton design="Transparent" text="Open in v1" onClick={() => navigate(`${bookPath}/sales/posted-invoices/${no}`)} />
              ) : (
                <>
                  <ToolbarButton design="Emphasized" icon="accept" text="Post" disabled={busy} onClick={onPost} />
                  <ToolbarSeparator />
                  <ToolbarButton design="Transparent" icon="delete" text="Delete" disabled={busy} onClick={onDelete} />
                </>
              )}
            </Toolbar>
          }
        />
      }
    >
      {error ? (
        <MessageStrip design="Negative" onClose={() => setError(null)} style={{ marginBottom: "0.5rem" }}>
          {error}
        </MessageStrip>
      ) : null}
      <FlexBox style={{ gap: "1rem" }} alignItems="Start">
        <FlexBox direction="Column" style={{ flex: 1, minWidth: 0, gap: "0.5rem" }}>
          <Panel headerText="General">
            <Form layout="S1 M2 L2 XL2" labelSpan="S12 M5 L5 XL5">
              <FormGroup>
                {field("Customer Name", customerBox, true)}
                {field("Customer No.", <Text>{party?.document_no ?? ""}</Text>)}
                {field("No.", text(form.document_no, (v) => change({ ...form, document_no: v })), true)}
                {field("External Document No.", text(form.external_document_no, (v) => change({ ...form, external_document_no: v })))}
              </FormGroup>
              <FormGroup>
                {field("Document Date", dateBox(form.document_date, (v) => change({ ...form, document_date: v })))}
                {field("Posting Date", dateBox(form.posting_date, (v) => change({ ...form, posting_date: v })), true)}
                {field("Due Date", dateBox(form.due_date, (v) => change({ ...form, due_date: v })), true)}
              </FormGroup>
            </Form>
          </Panel>
          <Panel headerText="Lines">
            <Table
              headerRow={
                <TableHeaderRow sticky>
                  <TableHeaderCell width="7.5rem">Type</TableHeaderCell>
                  <TableHeaderCell width="7.5rem">No.</TableHeaderCell>
                  <TableHeaderCell minWidth="8rem">Description</TableHeaderCell>
                  <TableHeaderCell width="5.5rem">Location Code</TableHeaderCell>
                  <TableHeaderCell width="5rem" horizontalAlign="End">Quantity</TableHeaderCell>
                  <TableHeaderCell width="4.5rem">Unit of Measure</TableHeaderCell>
                  <TableHeaderCell width="7rem" horizontalAlign="End">Unit Price Excl. VAT</TableHeaderCell>
                  <TableHeaderCell width="4.5rem" horizontalAlign="End">Line Discount %</TableHeaderCell>
                  <TableHeaderCell width="6rem">VAT Prod. Posting Group</TableHeaderCell>
                  <TableHeaderCell width="7rem" horizontalAlign="End">Line Amount Excl. VAT</TableHeaderCell>
                </TableHeaderRow>
              }
            >
              {form.lines
                .filter((l) => !ro || !isBlankLine(l))
                .map((l) => (
                  <TableRow key={l.line_no} rowKey={String(l.line_no)}>
                    <TableCell>{typeCell(l)}</TableCell>
                    <TableCell>{noCell(l)}</TableCell>
                    <TableCell>
                      {ro ? (
                        <Text>{l.description}</Text>
                      ) : (
                        <Input value={l.description} onInput={(e) => setLine(l.line_no, { description: e.target.value })} />
                      )}
                    </TableCell>
                    <TableCell>{locationCell(l)}</TableCell>
                    <TableCell>{num(l, "quantity")}</TableCell>
                    <TableCell>
                      <Text>{l.uom}</Text>
                    </TableCell>
                    <TableCell>{num(l, "unit_price")}</TableCell>
                    <TableCell>{num(l, "discount_pct")}</TableCell>
                    <TableCell>{vatCell(l)}</TableCell>
                    <TableCell>
                      <Text style={{ width: "100%", textAlign: "end" }}>{lineTotal(l)}</Text>
                    </TableCell>
                  </TableRow>
                ))}
            </Table>
            <FlexBox justifyContent="End" style={{ paddingTop: "0.75rem" }}>
              <div style={{ width: "22rem" }}>
                {totalRow(`Total Excl. VAT (${form.currency})`, totals ? amount(totals.total_net) : "")}
                {totalRow(`Total VAT (${form.currency})`, totals ? amount(totals.total_vat) : "")}
                {totalRow(`Total Incl. VAT (${form.currency})`, totals ? amount(totals.total_gross) : "", true)}
              </div>
            </FlexBox>
          </Panel>
          <Panel headerText="Invoice Details" collapsed>
            <Form layout="S1 M2 L2 XL2" labelSpan="S12 M5 L5 XL5">
              <FormGroup>
                {field(
                  "Currency Code",
                  ro ? (
                    <Text>{form.currency}</Text>
                  ) : (
                    <Select value={form.currency} onChange={(e) => change({ ...form, currency: e.detail.selectedOption.value ?? form.currency })}>
                      {currencyCodes.map((c) => (
                        <Option key={c} value={c}>
                          {c}
                        </Option>
                      ))}
                    </Select>
                  ),
                )}
                {field(
                  "Prices Including VAT",
                  <Switch checked={form.prices_include_vat} disabled={ro} onChange={(e) => change({ ...form, prices_include_vat: e.target.checked })} />,
                )}
              </FormGroup>
              <FormGroup>{field("Payment Terms", <Text>{party ? `${party.payment_terms_days} days` : ""}</Text>)}</FormGroup>
            </Form>
          </Panel>
        </FlexBox>
        <div style={{ width: "18rem", flexShrink: 0 }}>
          <Panel headerText="Customer Details">
            {party ? (
              <FlexBox direction="Column" style={{ gap: "0.25rem" }}>
                {totalRow("Customer No.", party.document_no)}
                {totalRow("Name", party.name)}
                {totalRow("Payment Terms", `${party.payment_terms_days} days`)}
                {totalRow("Credit Limit", party.credit_limit ? amount(party.credit_limit) : "")}
                <Link onClick={() => navigate(`${bookPath}/customers/${party.system_id}`)}>Open customer card</Link>
              </FlexBox>
            ) : (
              <Text>Choose a customer.</Text>
            )}
          </Panel>
        </div>
      </FlexBox>
    </DynamicPage>
  );
}
