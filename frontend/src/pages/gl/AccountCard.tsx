import { useEffect, useRef, useState } from "react";
import { useNavigate, useParams, useSearchParams } from "react-router-dom";
import { Link, MessageBar, MessageBarBody, makeStyles } from "@fluentui/react-components";
import { DeleteRegular } from "@fluentui/react-icons";
import { ApiError } from "../../api/client";
import { glApi, type AccountClass, type GlAccount, type UpdateAccountReq } from "../../api/gl";
import { translationsApi } from "../../api/translations";
import {
  CLASSES,
  EMPTY_ACCOUNT,
  categoriesFor,
  toCreateReq,
  toUpdateReq,
  valuationText,
  type NewAccount,
} from "../../lib/account";
import { ROOT_ORDER, accountRoot, categoryName, classOfRoot, firstCategoryOf, rootOf } from "../../lib/coa";
import { amount, amountBlankZero, label } from "../../lib/format";
import { useBookLocalLanguage, useEntityTranslations } from "../../lib/localLanguage";
import { drillPath } from "../../lib/drill";
import { taxApi, type VatGroup } from "../../api/tax";
import { bankApi, type BankPostingGroup } from "../../api/bank";
import { useLoad } from "../../lib/useLoad";
import { CardPage } from "../../templates/CardPage";
import { accountCardGroups } from "./accountActions";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { StatusBadge } from "../../templates/parts/UiStates";
import { FactBox, FactBoxPane, FactRows } from "../../templates/parts/FactBox";
import { FastTab } from "../../templates/parts/FastTab";
import {
  ChoiceField,
  Field,
  FieldGrid,
  LocalLanguageSection,
  LocalTextField,
  SwitchField,
  TextField,
  type Choice,
} from "../../templates/parts/Field";
import type { SaveState } from "../../templates/parts/PageHeader";
import { TranslationGlobe } from "../../templates/parts/TranslationGlobe";

const useStyles = makeStyles({ drill: { justifySelf: "end" } });

const incomeBalance = (cls: AccountClass | null): string =>
  cls === null ? "" : cls === "revenue" || cls === "expense" ? "Income Statement" : "Balance Sheet";

export function AccountCardPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "", id } = useParams();
  const isNew = id === undefined;
  const accountId = Number(id);
  const loaded = useLoad(
    () =>
      Promise.all([
        isNew ? Promise.resolve(null) : glApi.account(book, accountId),
        glApi.categories(book),
        glApi.currencies(book),
        glApi.accounts(book),
        taxApi.vatGroups(book, "prod").catch(() => [] as VatGroup[]),
        taxApi.vatGroups(book, "bus").catch(() => [] as VatGroup[]),
        bankApi.postingGroups(book).catch(() => [] as BankPostingGroup[]),
      ]),
    [book, id],
  );

  const [rec, setRec] = useState<GlAccount | null>(null);
  const [search] = useSearchParams();
  const [draft, setDraft] = useState<NewAccount>(() => {
    const qClass = search.get("class") as AccountClass | null;
    const qCat = search.get("category");
    return {
      ...EMPTY_ACCOUNT,
      class: qClass && CLASSES.includes(qClass) ? qClass : EMPTY_ACCOUNT.class,
      category_id: qCat && /^\d+$/.test(qCat) ? Number(qCat) : EMPTY_ACCOUNT.category_id,
    };
  });
  const [code, setCode] = useState("");
  const [name, setName] = useState("");
  const [draftLocalName, setDraftLocalName] = useState("");
  const draftLocalNameRef = useRef("");
  const [save, setSave] = useState<SaveState>("saved");
  const [saveError, setSaveError] = useState<string | null>(null);
  const [confirm, setConfirm] = useState(false);
  const [blockFallback, setBlockFallback] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const { localLang } = useBookLocalLanguage(book);
  const tr = useEntityTranslations(book, "gl_account", rec ? String(rec.id) : undefined);
  const latest = useRef<GlAccount | null>(null);
  const queue = useRef<Promise<void>>(Promise.resolve());
  const createKey = useRef(crypto.randomUUID());

  const show = (a: GlAccount) => {
    latest.current = a;
    setRec(a);
    setCode(a.code);
    setName(a.name);
  };

  useEffect(() => {
    const a = loaded.data?.[0];
    if (a) show(a);
  }, [loaded.data]);

  const commit = (patch: Partial<UpdateAccountReq>) => {
    queue.current = queue.current.then(async () => {
      const current = latest.current;
      if (!current) return;
      const before = toUpdateReq(current);
      const body = { ...before, ...patch, expected_version: current.version };
      if (JSON.stringify(body) === JSON.stringify(before)) return;
      setSave("saving");
      try {
        show(await glApi.updateAccount(book, current.id, body));
        setSave("saved");
        setSaveError(null);
      } catch (e) {
        setSave("error");
        setSaveError(e instanceof Error ? e.message : String(e));
      }
    });
  };

  const draftRef = useRef(draft);
  const creating = useRef(false);
  const commitNew = (patch: Partial<NewAccount>) => {
    const next = { ...draftRef.current, ...patch };
    draftRef.current = next;
    setDraft(next);
    if (!toCreateReq(next) || creating.current) return;
    creating.current = true;
    queue.current = queue.current.then(async () => {
      setSave("saving");
      try {
        let sent = draftRef.current;
        const created = await glApi.createAccount(book, toCreateReq(sent)!, createKey.current);
        const made = { id: created.id };
        while (draftRef.current !== sent) {
          sent = draftRef.current;
          const body = toCreateReq(sent);
          if (!body) break;
          const current = await glApi.account(book, made.id);
          await glApi.updateAccount(book, made.id, {
            ...toUpdateReq(current),
            code: body.code,
            name: body.name,
            direct_posting: body.direct_posting,
            only_currency: body.only_currency,
            category_id: body.category_id,
            expected_version: current.version,
          });
        }
        if (localLang && draftLocalNameRef.current.trim()) {
          await translationsApi
            .put(book, [
              {
                entity_kind: "gl_account",
                entity_id: String(made.id),
                field_name: "name",
                lang_tag: localLang.tag,
                text: draftLocalNameRef.current.trim(),
              },
            ])
            .catch(() => undefined);
        }
        navigate(`/b/${encodeURIComponent(book)}/gl/accounts/${made.id}`, { replace: true });
      } catch (e) {
        creating.current = false;
        setSave("error");
        setSaveError(e instanceof Error ? e.message : String(e));
      }
    });
  };

  const remove = async () => {
    if (!rec) return;
    setBusy(true);
    try {
      await queue.current;
      await glApi.deleteAccount(book, rec.id);
      navigate(`/b/${encodeURIComponent(book)}/gl/accounts`, { replace: true });
    } catch (e) {
      setConfirm(false);
      if (e instanceof ApiError && (e.status === 409 || e.code === "Book.RecordInUse")) {
        setBlockFallback(e.message);
      } else {
        setSaveError(e instanceof Error ? e.message : String(e));
      }
    } finally {
      setBusy(false);
    }
  };

  const [, categories, currencies, accounts, prodGroups, busGroups, bankGroups] = loaded.data ?? [null, [], null, [], [], [], []];
  const bankGroupCodes = rec ? bankGroups.filter((g) => g.gl_account === rec.id).map((g) => g.code) : [];
  const accountMap = new Map(accounts.map((a) => [a.id, a]));
  const cls: AccountClass | null = rec ? rec.class : draft.class;
  const categoryId = rec ? rec.category_id : draft.category_id;
  const onlyCurrency = rec ? rec.only_currency : draft.only_currency;
  const directPosting = rec ? rec.direct_posting : draft.direct_posting;
  const root = cls ? accountRoot(categories, cls, categoryId) : "";
  const categoryChoices: Choice[] = [
    { value: "", text: root ? categoryName(root) : "" },
    ...(root ? categoriesFor(categories, root) : []).map((c) => ({ value: String(c.id), text: c.description })),
  ];
  const rootChoices: Choice[] = ROOT_ORDER.map((r) => ({ value: r, text: categoryName(r) }));
  const placeIn = (r: string): { class: AccountClass; category_id: number | null } | null => {
    const c = classOfRoot(r);
    if (!c) return null;
    return { class: c, category_id: r === rootOf(c) ? null : (firstCategoryOf(categories, r)?.id ?? null) };
  };
  const currencyChoices: Choice[] = [
    { value: "", text: "" },
    ...(currencies
      ? [currencies.base_currency, ...currencies.currencies.map((c) => c.code)].map((c) => ({ value: c, text: c }))
      : []),
  ];
  const ready = isNew ? currencies !== null : rec !== null;
  const openEntries = rec ? () => navigate(drillPath(book, "gl-entries", { account_ids: [rec.id] })) : undefined;
  const factbox = rec ? (
    <FactBoxPane book={book} recordKey={{ gl: { account: rec.id } }}>
      <FactBox title="G/L Account Details">
        <FactRows
          rows={[
            ["No.", rec.code],
            ["Name", rec.name],
            ["Income/Balance", incomeBalance(rec.class)],
            ["Category", categoryName(root)],
            ["Subcategory", rec.category_name || "—"],
            ["Direct Posting", rec.direct_posting ? "Yes" : "No"],
            ["Currency", rec.only_currency || "Any"],
            ["Status", <StatusBadge status={rec.blocked ? "blocked" : "active"} />],
            [
              "Balance",
              <Link onClick={openEntries}>{amountBlankZero(rec.balance) || "0.00"}</Link>,
            ],
          ]}
        />
      </FactBox>
    </FactBoxPane>
  ) : undefined;

  return (
    <>
      <CardPage
        caption="G/L Account Card"
        title={rec ? `${rec.code} · ${rec.name}` : ""}
        save={rec || save !== "saved" ? save : undefined}
        icons={[
          {
            label: "Delete",
            icon: <DeleteRegular />,
            disabled: !rec || rec.has_entries || busy,
            onClick: () => setConfirm(true),
          },
        ]}
        groups={accountCardGroups(
          openEntries,
          (path) => navigate(`/b/${encodeURIComponent(book)}/${path}`),
          rec?.id,
          rec?.code,
        )}
        factbox={factbox}
        loading={loaded.loading || (!ready && !loaded.error)}
        error={loaded.error}
      >
        {saveError && (
          <MessageBar intent="error">
            <MessageBarBody>{saveError}</MessageBarBody>
          </MessageBar>
        )}
        {/*
          BACKEND-GAP(field): Business Central's card (page 17) has these fields that
          GET gl/accounts/{id} does not return (not checked whether the core keeps them elsewhere):
            General: Debit/Credit, Totaling, No. of Blank Lines, New Page, Search Name,
              Reconciliation Account, Automatic Ext. Texts, Last Date Modified,
              Omit Default Descr. in Jnl., Review Policy. (Income/Balance follows from class.)
            Posting FastTab: Gen. Posting Type, Gen. Bus. / Gen. Prod. Posting Group,
              VAT Bus. Posting Group, Tax Group Code, Default Deferral Template.
            Revaluation FastTab: Source Currency Posting, Source Currency Code,
              Source Currency Revaluation, Unrealized Revaluation (partly only_currency / valuation).
            Consolidation, Reporting, Cost Accounting FastTabs.
          BACKEND-GAP(field): Business Central creates the account as soon as No. is filled;
          POST gl/accounts also needs Name and Account Category, so the new card waits for all three.
          A new account is always a posting account (headings are deprecated in the core).
        */}
        {ready && (
          <FastTab title="General">
            <FieldGrid
              left={
                <>
                  <TextField
                    label="No."
                    value={code}
                    onChange={setCode}
                    onCommit={() => (rec ? commit({ code: code.trim() }) : commitNew({ code }))}
                  />
                  <TextField
                    label="Name"
                    value={name}
                    onChange={setName}
                    onCommit={() => (rec ? commit({ name: name.trim() }) : commitNew({ name }))}
                    contentAfter={
                      rec ? (
                        <TranslationGlobe
                          label="Name"
                          entries={tr.allFor(rec.id, "name")}
                          excludeLangTag={localLang?.tag}
                          onChange={(langTag, text, immediate) => tr.set(rec.id, "name", langTag, text, immediate)}
                        />
                      ) : undefined
                    }
                  />
                  <TextField label="Income/Balance" value={incomeBalance(cls)} readOnly />
                  {rec ? (
                    <ChoiceField
                      label="Account Category"
                      value={root}
                      choices={rootChoices}
                      onChange={(v) => {
                        const p = v !== root ? placeIn(v) : null;
                        if (p) commit(p);
                      }}
                    />
                  ) : (
                    <ChoiceField
                      label="Account Category"
                      value={root}
                      choices={rootChoices}
                      onChange={(v) => {
                        const p = placeIn(v);
                        if (p) commitNew(p);
                      }}
                    />
                  )}
                  <ChoiceField
                    label="Account Subcategory"
                    value={categoryId === null ? "" : String(categoryId)}
                    choices={categoryChoices}
                    onChange={(v) => {
                      const category_id = v === "" ? null : Number(v);
                      if (rec) commit({ category_id });
                      else commitNew({ category_id });
                    }}
                  />
                  {rec ? (
                    <ChoiceField
                      label="Account Type"
                      value={rec.kind}
                      choices={["posting", "heading", "total"].map((k) => ({ value: k, text: label(k) }))}
                      onChange={(v) => v !== rec.kind && commit({ kind: v })}
                    />
                  ) : (
                    <TextField label="Account Type" value={label("posting")} readOnly />
                  )}
                  <ChoiceField
                    label="Currency Code"
                    value={onlyCurrency ?? ""}
                    choices={currencyChoices}
                    onChange={(v) => {
                      const only_currency = v === "" ? null : v;
                      if (rec) commit({ only_currency });
                      else commitNew({ only_currency });
                    }}
                  />
                </>
              }
              right={
                <>
                  {rec ? (
                    <Field label={`Balance (${rec.base_currency})`}>
                      {(fid) => (
                        <Link id={fid} className={s.drill} onClick={openEntries}>
                          {amount(rec.balance)}
                        </Link>
                      )}
                    </Field>
                  ) : (
                    <TextField
                      label={`Balance (${currencies?.base_currency ?? ""})`}
                      value={amount("0")}
                      readOnly
                      number
                    />
                  )}
                  <SwitchField
                    label="Direct Posting"
                    checked={directPosting}
                    onChange={
                      bankGroupCodes.length > 0
                        ? undefined
                        : (v) => (rec ? commit({ direct_posting: v }) : commitNew({ direct_posting: v }))
                    }
                    info={
                      bankGroupCodes.length > 0
                        ? `This account is the G/L account of bank account posting group ${bankGroupCodes.join(", ")}. Amounts reach it only through bank accounts, so Direct Posting stays off. To post to it directly, first choose another G/L account on the posting group.`
                        : undefined
                    }
                  />
                  <SwitchField
                    label="Blocked"
                    checked={rec ? rec.blocked : false}
                    onChange={rec ? (v) => commit({ blocked: v }) : undefined}
                  />
                  <TextField
                    label="Valuation"
                    value={rec ? valuationText(rec.valuation, accountMap) : label("none")}
                    readOnly
                  />
                </>
              }
            />
          </FastTab>
        )}
        {ready && rec && (
          <FastTab title="Posting">
            <FieldGrid
              left={
                <>
                <ChoiceField
                  label="Gen. Posting Type"
                  value={rec.gen_posting_type ?? ""}
                  choices={[
                    { value: "", text: "" },
                    { value: "purchase", text: "Purchase" },
                    { value: "sale", text: "Sale" },
                  ]}
                  onChange={(v) => commit({ gen_posting_type: v })}
                />
                <ChoiceField
                  label="VAT Bus. Posting Group"
                  value={rec.vat_bus_group ?? ""}
                  choices={[
                    { value: "", text: "" },
                    ...busGroups
                      .filter((g) => !g.blocked || g.code === rec.vat_bus_group)
                      .map((g) => ({ value: g.code, text: g.code, hint: g.description })),
                  ]}
                  onChange={(v) => commit({ vat_bus_group: v })}
                />
                <ChoiceField
                  label="VAT Prod. Posting Group"
                  value={rec.vat_prod_group ?? ""}
                  choices={[
                    { value: "", text: "" },
                    ...prodGroups
                      .filter((g) => !g.blocked || g.code === rec.vat_prod_group)
                      .map((g) => ({ value: g.code, text: g.code, hint: g.description })),
                  ]}
                  onChange={(v) => commit({ vat_prod_group: v })}
                />
                </>
              }
            />
          </FastTab>
        )}
        {ready && localLang && (
          <LocalLanguageSection
            lang={localLang}
            summary={[rec ? tr.get(rec.id, "name", localLang.tag) : draftLocalName]}
          >
            <FieldGrid
              left={
                <LocalTextField
                  label="Name"
                  lang={localLang}
                  value={rec ? tr.get(rec.id, "name", localLang.tag) : draftLocalName}
                  onChange={(v) => {
                    if (rec) tr.set(rec.id, "name", localLang.tag, v);
                    else {
                      draftLocalNameRef.current = v;
                      setDraftLocalName(v);
                    }
                  }}
                  onCommit={() => rec && void tr.flush()}
                />
              }
              right={null}
            />
          </LocalLanguageSection>
        )}
      </CardPage>
      <ConfirmDialog
        open={confirm}
        title="Delete"
        busy={busy}
        onYes={() => void remove()}
        onNo={() => setConfirm(false)}
      >
        {rec ? `Do you want to delete account ${rec.code} ${rec.name}?` : ""}
      </ConfirmDialog>
      <ConfirmDialog
        open={blockFallback !== null}
        title="Cannot Delete Account — Block Instead?"
        busy={busy}
        yesLabel="Block"
        noLabel="Cancel"
        onYes={() => {
          setBlockFallback(null);
          commit({ blocked: true });
        }}
        onNo={() => setBlockFallback(null)}
      >
        {blockFallback || "This account has posted entries and cannot be deleted. Block it instead?"}
      </ConfirmDialog>
    </>
  );
}
