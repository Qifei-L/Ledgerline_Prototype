import { useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Link } from "@fluentui/react-components";
import { TextBulletListSquareRegular } from "@fluentui/react-icons";
import {
  inventoryApi,
  type AttributeValue,
  type ItemAttribute,
  type ItemAttributeType,
  type ItemAttributeValue,
} from "../../api/inventory";
import { useLoad } from "../../lib/useLoad";
import { SetupList, bool, str, type Form } from "../settings/SetupList";
import { attributeText } from "./ItemDialogs";
import { isDecimal } from "../../lib/decimal";
import { ReadOnlyCheck } from "../../templates/parts/Cells";

export const ATTRIBUTE_TYPES: { value: ItemAttributeType; text: string }[] = [
  { value: "option", text: "Option" },
  { value: "text", text: "Text" },
  { value: "integer", text: "Integer" },
  { value: "decimal", text: "Decimal" },
  { value: "date", text: "Date" },
];

const typeText = (t: ItemAttributeType) => ATTRIBUTE_TYPES.find((x) => x.value === t)?.text ?? t;

export function attributeValueOfText(type: ItemAttributeType, raw: string): AttributeValue | null {
  const t = raw.trim();
  if (t === "") return null;
  switch (type) {
    case "option":
      return { option: t };
    case "text":
      return { text: t };
    case "integer":
      return /^-?\d+$/.test(t) ? { integer: Number(t) } : null;
    case "decimal":
      return isDecimal(t) ? { decimal: t } : null;
    case "date":
      return /^\d{4}-\d{2}-\d{2}$/.test(t) ? { date: t } : null;
  }
}

export function attributeRawText(v: AttributeValue | null | undefined): string {
  if (!v) return "";
  if ("integer" in v) return String(v.integer);
  return Object.values(v)[0] as string;
}

export function ItemAttributesPage() {
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const [n, setN] = useState(0);
  const loaded = useLoad(async () => {
    const all = await inventoryApi.attributes(book);
    const values = await Promise.all(all.map((a) => inventoryApi.attributeValues(book, a.system_id)));
    return all.map((a, i) => ({ ...a, values: values[i] }));
  }, [book, n]);
  type Row = ItemAttribute & { values: ItemAttributeValue[] };
  const openValues = (r: Row) => navigate(`${bookPath}/inventory/attributes/${r.system_id}/values`);
  const toBody = (f: Form) => ({
    name: str(f, "name").trim(),
    attribute_type: str(f, "attribute_type") as ItemAttributeType,
    unit_of_measure: str(f, "unit_of_measure").trim() || null,
    blocked: bool(f, "blocked"),
  });
  return (
    <SetupList<Row>
      title="Item Attributes"
      rows={loaded.data ?? []}
      rowKey={(r) => r.system_id}
      columns={[
        { id: "name", header: "Name", width: 200, render: (r) => r.name },
        {
          id: "values",
          header: "Values",
          width: 280,
          render: (r) =>
            r.attribute_type === "option" ? (
              <Link onClick={() => openValues(r)}>{r.values.map((v) => attributeText(v.value)).join(", ") || "(none)"}</Link>
            ) : (
              ""
            ),
        },
        { id: "type", header: "Type", width: 100, render: (r) => typeText(r.attribute_type) },
        { id: "uom", header: "Unit of Measure", width: 120, render: (r) => r.unit_of_measure },
        {
          id: "blocked",
          header: "Blocked",
          width: 70,
          render: (r) => <ReadOnlyCheck checked={r.blocked} label="Blocked" />,
        },
      ]}
      search={(r) => `${r.name} ${r.attribute_type} ${r.unit_of_measure}`}
      fields={[
        { key: "name", label: "Name", required: true },
        {
          key: "attribute_type",
          label: "Type",
          kind: "choice",
          choices: ATTRIBUTE_TYPES,
          required: true,
        },
        {
          key: "unit_of_measure",
          label: "Unit of Measure",
          when: (f) => f.attribute_type === "integer" || f.attribute_type === "decimal",
        },
        { key: "blocked", label: "Blocked", kind: "bool" },
      ]}
      toForm={(r) =>
        r
          ? { name: r.name, attribute_type: r.attribute_type, unit_of_measure: r.unit_of_measure, blocked: r.blocked }
          : { name: "", attribute_type: "option", unit_of_measure: "", blocked: false }
      }
      onCreate={(f) => inventoryApi.addAttribute(book, toBody(f))}
      onUpdate={(r, f) => inventoryApi.updateAttribute(book, r.system_id, toBody(f))}
      onDelete={(r) => inventoryApi.deleteAttribute(book, r.system_id)}
      deleteText={(r) => `Delete item attribute ${r.name}?`}
      groups={(r) => [
        {
          label: "Attribute",
          actions: [
            {
              label: "Item Attribute Values",
              icon: <TextBulletListSquareRegular />,
              disabled: !r,
              onClick: () => r && openValues(r),
            },
          ],
        },
      ]}
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    />
  );
}

export function ItemAttributeValuesPage() {
  const { book = "", id = "" } = useParams();
  const attributeId = Number(id);
  const [n, setN] = useState(0);
  const loaded = useLoad(
    () => Promise.all([inventoryApi.attributes(book), inventoryApi.attributeValues(book, attributeId)]),
    [book, attributeId, n],
  );
  const [all, values] = loaded.data ?? [[], []];
  const attribute = all.find((a) => a.system_id === attributeId) ?? null;
  const type = attribute?.attribute_type ?? "option";
  const valueOf = (f: Form) => attributeValueOfText(type, str(f, "value"));
  return (
    <SetupList<ItemAttributeValue>
      title="Item Attribute Values"
      caption={attribute ? `Item Attribute Values · ${attribute.name}` : "Item Attribute Values"}
      rows={values}
      rowKey={(r) => r.system_id}
      columns={[
        { id: "value", header: "Value", width: 260, render: (r) => attributeText(r.value) },
        {
          id: "blocked",
          header: "Blocked",
          width: 70,
          render: (r) => <ReadOnlyCheck checked={r.blocked} label="Blocked" />,
        },
      ]}
      search={(r) => attributeText(r.value)}
      fields={[
        { key: "value", label: "Value", required: true, kind: type === "date" ? "date" : type === "decimal" ? "decimal" : "text" },
        { key: "blocked", label: "Blocked", kind: "bool" },
      ]}
      toForm={(r) => (r ? { value: attributeRawText(r.value), blocked: r.blocked } : { value: "", blocked: false })}
      onCreate={async (f) => {
        const value = valueOf(f);
        if (!value) throw new Error(`Enter a valid ${type} value.`);
        await inventoryApi.addAttributeValue(book, attributeId, { value, blocked: bool(f, "blocked") });
      }}
      onUpdate={async (r, f) => {
        const value = valueOf(f);
        if (!value) throw new Error(`Enter a valid ${type} value.`);
        await inventoryApi.updateAttributeValue(book, r.system_id, {
          attribute_id: attributeId,
          value,
          blocked: bool(f, "blocked"),
        });
      }}
      onDelete={(r) => inventoryApi.deleteAttributeValue(book, r.system_id)}
      deleteText={(r) => `Delete value ${attributeText(r.value)}?`}
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    />
  );
}
