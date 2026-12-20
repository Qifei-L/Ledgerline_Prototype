import { useEffect, useRef, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Button, MessageBar, MessageBarBody, makeStyles, tokens } from "@fluentui/react-components";
import { AddRegular, DeleteRegular, TagMultipleRegular } from "@fluentui/react-icons";
import {
  inventoryApi,
  type AttributeValue,
  type ItemAttribute,
  type ItemAttributeValue,
  type ItemCategory,
} from "../../api/inventory";
import { useLoad } from "../../lib/useLoad";
import { CardPage } from "../../templates/CardPage";
import { CellChoice, CellText } from "../../templates/parts/Cells";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FastTab } from "../../templates/parts/FastTab";
import { ChoiceField, FieldGrid, SwitchField, TextField } from "../../templates/parts/Field";
import { FactRows, NothingToShow } from "../../templates/parts/FactBox";
import type { SaveState } from "../../templates/parts/PageHeader";
import { attributeRawText, attributeValueOfText } from "./ItemAttributes";
import { attributeText } from "./ItemDialogs";

const useStyles = makeStyles({
  addRow: {
    display: "grid",
    gridTemplateColumns: "minmax(160px, 240px) minmax(160px, 240px) auto",
    columnGap: tokens.spacingHorizontalS,
    alignItems: "center",
    marginTop: tokens.spacingVerticalS,
  },
  body: { display: "grid", rowGap: tokens.spacingVerticalS, marginTop: tokens.spacingVerticalM },
});

export interface CategoryAttributeLine {
  attribute: ItemAttribute;
  valueId: number;
  value: AttributeValue | null;
  inheritedFrom: string | null;
}

export interface CategoryAttributesData {
  all: ItemAttribute[];
  values: Map<number, ItemAttributeValue[]>;
  rows: CategoryAttributeLine[];
}

export async function loadCategoryAttributes(book: string, code: string): Promise<CategoryAttributesData> {
  const [all, assigned] = await Promise.all([inventoryApi.attributes(book), inventoryApi.categoryAttributes(book, code)]);
  const lists = await Promise.all(all.map((a) => inventoryApi.attributeValues(book, a.system_id)));
  const values = new Map(all.map((a, n) => [a.system_id, lists[n]]));
  const rows = assigned.flatMap((r) => {
    const attribute = all.find((a) => a.system_id === r.attribute_id);
    if (!attribute) return [];
    const value = values.get(attribute.system_id)?.find((v) => v.system_id === r.value_id)?.value ?? null;
    return [{ attribute, valueId: r.value_id, value, inheritedFrom: r.inherited_from }];
  });
  rows.sort((a, b) => a.attribute.name.localeCompare(b.attribute.name));
  return { all, values, rows };
}

export function CategoryAttributesFacts(props: { data: CategoryAttributesData | null }) {
  const rows = props.data?.rows ?? [];
  if (rows.length === 0) return <NothingToShow />;
  return (
    <FactRows
      rows={rows.map((r) => [
        r.attribute.name,
        `${attributeText(r.value)}${r.attribute.unit_of_measure ? ` ${r.attribute.unit_of_measure}` : ""}`,
      ])}
    />
  );
}

export function CategoryCardPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "", code = "new" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const isNew = code === "new";
  const [n, setN] = useState(0);
  const loaded = useLoad(
    () =>
      Promise.all([
        inventoryApi.categories(book),
        isNew ? Promise.resolve(null) : loadCategoryAttributes(book, code),
      ]),
    [book, code, n],
  );
  const [all = [], attrs = null] = loaded.data ?? [];
  const rec = isNew ? null : (all.find((c) => c.code === code) ?? null);
  const [form, setForm] = useState<ItemCategory>({ code: "", name: "", parent: null });
  const [save, setSave] = useState<SaveState>("saved");
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [parentAsk, setParentAsk] = useState<string | null | undefined>(undefined);
  const [deleting, setDeleting] = useState(false);
  const [deleteInherited, setDeleteInherited] = useState(false);
  const [edits, setEdits] = useState<Record<number, string>>({});
  const [newAttr, setNewAttr] = useState("");
  const [newValue, setNewValue] = useState("");
  const [removing, setRemoving] = useState<CategoryAttributeLine | null>(null);
  const queue = useRef<Promise<void>>(Promise.resolve());
  const shown = useRef<string | null>(null);

  useEffect(() => {
    if (rec && shown.current !== `${rec.code}|${rec.name}|${rec.parent ?? ""}`) {
      shown.current = `${rec.code}|${rec.name}|${rec.parent ?? ""}`;
      setForm({ ...rec });
    }
  }, [rec]);

  const run = (what: () => Promise<unknown>) => {
    queue.current = queue.current.then(async () => {
      setSave("saving");
      setBusy(true);
      try {
        await what();
        setSave("saved");
        setError(null);
        setN((x) => x + 1);
      } catch (e) {
        setSave("error");
        setError(e instanceof Error ? e.message : String(e));
      } finally {
        setBusy(false);
      }
    });
  };

  const commitName = () => {
    if (isNew) {
      if (!form.code.trim() || !form.name.trim()) return;
      run(async () => {
        const made = await inventoryApi.createCategory(book, {
          code: form.code.trim().toUpperCase(),
          name: form.name.trim(),
          parent: form.parent,
        });
        navigate(`${bookPath}/inventory/categories/${encodeURIComponent(made.code)}`, { replace: true });
      });
      return;
    }
    if (!rec || form.name.trim() === rec.name || !form.name.trim()) return;
    run(() =>
      inventoryApi.updateCategoryWithAttributes(book, rec.code, {
        name: form.name.trim(),
        parent: rec.parent,
        remove_old_attributes: false,
      }),
    );
  };

  const changeParent = (v: string) => {
    const parent = v || null;
    setForm({ ...form, parent });
    if (isNew || !rec) return;
    if (parent === rec.parent) return;
    if (rec.parent && (attrs?.rows ?? []).some((r) => r.inheritedFrom !== null)) setParentAsk(parent);
    else
      run(() =>
        inventoryApi.updateCategoryWithAttributes(book, rec.code, {
          name: form.name.trim() || rec.name,
          parent,
          remove_old_attributes: false,
        }),
      );
  };

  const descendants = (c: string): Set<string> => {
    const out = new Set<string>([c]);
    let grew = true;
    while (grew) {
      grew = false;
      for (const x of all) {
        if (x.parent && out.has(x.parent) && !out.has(x.code)) {
          out.add(x.code);
          grew = true;
        }
      }
    }
    return out;
  };
  const blockedParents = rec ? descendants(rec.code) : new Set<string>();
  const parentChoices = [
    { value: "", text: "" },
    ...all.filter((c) => !blockedParents.has(c.code)).map((c) => ({ value: c.code, text: `${c.code} ${c.name}` })),
  ];

  const optionChoices = (a: ItemAttribute) =>
    (attrs?.values.get(a.system_id) ?? [])
      .filter((v) => !v.blocked && "option" in v.value)
      .map((v) => ({ value: attributeRawText(v.value), text: attributeRawText(v.value) }));

  const setValue = (a: ItemAttribute, raw: string) => {
    if (!rec) return;
    const value = attributeValueOfText(a.attribute_type, raw);
    if (!value) {
      setError(`Enter a valid ${a.attribute_type} value for ${a.name}.`);
      return;
    }
    run(() => inventoryApi.setCategoryAttribute(book, rec.code, a.system_id, value));
  };

  const editor = (a: ItemAttribute, value: string, onChange: (v: string) => void, onCommit?: () => void, label = a.name) =>
    a.attribute_type === "option" ? (
      <CellChoice label={label} value={value} choices={optionChoices(a)} onChange={onChange} />
    ) : (
      <CellText
        label={label}
        value={value}
        date={a.attribute_type === "date"}
        number={a.attribute_type === "integer" || a.attribute_type === "decimal"}
        invalid={value.trim() !== "" && !attributeValueOfText(a.attribute_type, value)}
        onChange={onChange}
        onCommit={onCommit}
      />
    );

  const columns: Column<CategoryAttributeLine>[] = [
    { id: "attr", header: "Attribute", width: 200, render: (r) => r.attribute.name },
    {
      id: "value",
      header: "Default Value",
      width: 220,
      render: (r) => {
        if (r.inheritedFrom) return attributeText(r.value);
        const v = edits[r.attribute.system_id] ?? attributeRawText(r.value);
        return editor(
          r.attribute,
          v,
          (next) => {
            setEdits({ ...edits, [r.attribute.system_id]: next });
            if (r.attribute.attribute_type === "option") setValue(r.attribute, next);
          },
          () => {
            if (v !== attributeRawText(r.value)) setValue(r.attribute, v);
          },
        );
      },
    },
    { id: "uom", header: "Unit of Measure", width: 120, render: (r) => r.attribute.unit_of_measure },
    { id: "inh", header: "Inherited From", width: 140, render: (r) => r.inheritedFrom ?? "" },
    {
      id: "del",
      header: "",
      width: 50,
      render: (r) =>
        r.inheritedFrom ? null : (
          <Button
            appearance="subtle"
            size="small"
            icon={<DeleteRegular />}
            aria-label={`Remove ${r.attribute.name}`}
            disabled={busy}
            onClick={() => setRemoving(r)}
          />
        ),
    },
  ];

  const assigned = new Set((attrs?.rows ?? []).map((r) => r.attribute.system_id));
  const free = (attrs?.all ?? []).filter((a) => !a.blocked && !assigned.has(a.system_id));
  const adding = free.find((a) => String(a.system_id) === newAttr) ?? null;

  return (
    <CardPage
      caption="Item Category Card"
      title={rec ? `${rec.code} · ${rec.name}` : isNew ? "" : code}
      save={rec || save !== "saved" ? save : undefined}
      groups={[
        {
          label: "Category",
          actions: [
            {
              label: "Item Attributes",
              icon: <TagMultipleRegular />,
              onClick: () => navigate(`${bookPath}/inventory/attributes`),
            },
            {
              label: "Delete",
              icon: <DeleteRegular />,
              disabled: !rec || busy,
              onClick: () => {
                setDeleteInherited(false);
                setDeleting(true);
              },
            },
          ],
        },
      ]}
      loading={loaded.loading && !loaded.data}
      error={loaded.error ?? (!isNew && loaded.data && !rec ? `Item category ${code} does not exist.` : null)}
    >
      {error && (
        <MessageBar intent="error">
          <MessageBarBody>{error}</MessageBarBody>
        </MessageBar>
      )}
      <FastTab title="General">
        <FieldGrid
          left={
            <>
              {isNew ? (
                <TextField
                  label="Code"
                  required
                  value={form.code}
                  onChange={(v) => setForm({ ...form, code: v })}
                  onCommit={commitName}
                />
              ) : (
                <TextField label="Code" value={form.code} readOnly />
              )}
              <TextField
                label="Description"
                required
                value={form.name}
                onChange={(v) => setForm({ ...form, name: v })}
                onCommit={commitName}
              />
            </>
          }
          right={
            <ChoiceField label="Parent Category" value={form.parent ?? ""} choices={parentChoices} onChange={changeParent} />
          }
        />
      </FastTab>
      {!isNew && (
        <FastTab title="Attributes">
          {attrs && attrs.all.length === 0 && (
            <MessageBar intent="info">
              <MessageBarBody>No item attributes are set up yet. Set them up on the Item Attributes page.</MessageBarBody>
            </MessageBar>
          )}
          <DataTable
            label="Attributes"
            rows={attrs?.rows ?? []}
            columns={columns}
            rowKey={(r) => r.attribute.system_id}
            selectedKey={null}
            onSelect={() => undefined}
            emptyTitle="This category has no attributes."
          />
          {free.length > 0 && rec && (
            <div className={s.addRow}>
              <CellChoice
                label="New attribute"
                value={newAttr}
                choices={free.map((a) => ({ value: String(a.system_id), text: a.name }))}
                onChange={(v) => {
                  setNewAttr(v);
                  setNewValue("");
                }}
              />
              {adding ? editor(adding, newValue, setNewValue, undefined, "New attribute default value") : <span />}
              <Button
                icon={<AddRegular />}
                disabled={busy || !adding || !attributeValueOfText(adding.attribute_type, newValue)}
                onClick={() => {
                  if (!adding) return;
                  const value = attributeValueOfText(adding.attribute_type, newValue);
                  if (!value) return;
                  run(async () => {
                    await inventoryApi.setCategoryAttribute(book, rec.code, adding.system_id, value);
                    setNewAttr("");
                    setNewValue("");
                  });
                }}
              >
                Add
              </Button>
            </div>
          )}
        </FastTab>
      )}
      <ConfirmDialog
        open={parentAsk !== undefined}
        title="Parent Category"
        yesLabel="Yes"
        noLabel="No"
        onYes={() => {
          const parent = parentAsk ?? null;
          setParentAsk(undefined);
          if (rec)
            run(() =>
              inventoryApi.updateCategoryWithAttributes(book, rec.code, {
                name: form.name.trim() || rec.name,
                parent,
                remove_old_attributes: true,
              }),
            );
        }}
        onNo={() => {
          const parent = parentAsk ?? null;
          setParentAsk(undefined);
          if (rec)
            run(() =>
              inventoryApi.updateCategoryWithAttributes(book, rec.code, {
                name: form.name.trim() || rec.name,
                parent,
                remove_old_attributes: false,
              }),
            );
        }}
      >
        {`Do you want to remove the attributes inherited from ${rec?.parent ?? ""} from this category and its items?`}
      </ConfirmDialog>
      <ConfirmDialog
        open={removing !== null}
        title="Remove Attribute"
        busy={busy}
        onNo={() => setRemoving(null)}
        onYes={() => {
          const r = removing;
          setRemoving(null);
          if (r && rec) run(() => inventoryApi.removeCategoryAttribute(book, rec.code, r.attribute.system_id, true));
        }}
      >
        {`Remove attribute ${removing?.attribute.name ?? ""} from category ${rec?.code ?? ""} and from the items in it?`}
      </ConfirmDialog>
      <ConfirmDialog
        open={deleting}
        title="Delete"
        busy={busy}
        onNo={() => setDeleting(false)}
        onYes={async () => {
          if (!rec) return;
          setBusy(true);
          try {
            await inventoryApi.deleteCategoryWithAttributes(book, rec.code, deleteInherited);
            navigate(`${bookPath}/inventory/categories`, { replace: true });
          } catch (e) {
            setError(e instanceof Error ? e.message : String(e));
            setDeleting(false);
          } finally {
            setBusy(false);
          }
        }}
      >
        <div className={s.body}>
          {`Delete item category ${rec?.code ?? ""}?`}
          <SwitchField
            label="Also remove its attributes from items"
            checked={deleteInherited}
            onChange={setDeleteInherited}
          />
        </div>
      </ConfirmDialog>
    </CardPage>
  );
}
