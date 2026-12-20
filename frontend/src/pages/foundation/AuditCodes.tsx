import { useState } from "react";
import { useParams } from "react-router-dom";
import { foundationApi, type ReasonCode, type ReturnReason, type ReturnReasonInput } from "../../api/foundation";
import { inventoryApi } from "../../api/inventory";
import { useLoad } from "../../lib/useLoad";
import { ReadOnlyCheck } from "../../templates/parts/Cells";
import type { Column } from "../../templates/parts/DataTable";
import { SetupList, bool, num, str, type Form } from "../settings/SetupList";

export function ReasonCodesPage() {
  const { book = "" } = useParams();
  const [n, setN] = useState(0);
  const loaded = useLoad(() => foundationApi.reasonCodes(book), [book, n]);
  const columns: Column<ReasonCode>[] = [
    { id: "code", header: "Code", width: 140, render: (r) => r.code },
    { id: "desc", header: "Description", width: 360, render: (r) => r.description },
  ];
  return (
    <SetupList<ReasonCode>
      title="Reason Codes"
      rows={loaded.data ?? []}
      rowKey={(r) => r.code}
      columns={columns}
      search={(r) => `${r.code} ${r.description}`}
      fields={[
        { key: "code", label: "Code", required: true, createOnly: true },
        { key: "description", label: "Description" },
      ]}
      toForm={(r) => ({ code: r?.code ?? "", description: r?.description ?? "" })}
      onCreate={(f) =>
        foundationApi.createReasonCode(book, { code: str(f, "code").toUpperCase(), description: str(f, "description") })
      }
      onUpdate={(r, f) => foundationApi.updateReasonCode(book, r, str(f, "description"))}
      onDelete={(r) => foundationApi.deleteReasonCode(book, r)}
      deleteText={(r) => `Do you want to delete the reason code ${r.code}?`}
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    />
  );
}

const toReturnInput = (f: Form): ReturnReasonInput => ({
  code: str(f, "code").toUpperCase(),
  description: str(f, "description"),
  default_location: num(f, "location"),
  inventory_value_zero: bool(f, "zero"),
});

export function ReturnReasonsPage() {
  const { book = "" } = useParams();
  const [n, setN] = useState(0);
  const loaded = useLoad(
    () => Promise.all([foundationApi.returnReasons(book), inventoryApi.locations(book)]),
    [book, n],
  );
  const [rows = [], locations = []] = loaded.data ?? [];
  const locationCode = (id: number | null) => locations.find((l) => l.id === id)?.code ?? "";
  const columns: Column<ReturnReason>[] = [
    { id: "code", header: "Code", width: 120, render: (r) => r.code },
    { id: "desc", header: "Description", width: 300, render: (r) => r.description },
    { id: "loc", header: "Default Location Code", width: 170, render: (r) => locationCode(r.default_location) },
    {
      id: "zero",
      header: "Inventory Value Zero",
      width: 160,
      render: (r) => <ReadOnlyCheck checked={r.inventory_value_zero} label="Inventory Value Zero" />,
    },
  ];
  return (
    <SetupList<ReturnReason>
      title="Return Reasons"
      rows={rows}
      rowKey={(r) => r.code}
      columns={columns}
      search={(r) => `${r.code} ${r.description} ${locationCode(r.default_location)}`}
      fields={[
        { key: "code", label: "Code", required: true, createOnly: true },
        { key: "description", label: "Description" },
        {
          key: "location",
          label: "Default Location Code",
          kind: "lookup",
          options: locations.filter((l) => !l.in_transit).map((l) => ({ id: l.id, code: l.code, name: l.name })),
        },
        { key: "zero", label: "Inventory Value Zero", kind: "bool" },
      ]}
      toForm={(r) => ({
        code: r?.code ?? "",
        description: r?.description ?? "",
        location: r?.default_location ?? null,
        zero: r?.inventory_value_zero ?? false,
      })}
      onCreate={(f) => foundationApi.createReturnReason(book, toReturnInput(f))}
      onUpdate={(r, f) => foundationApi.updateReturnReason(book, r, toReturnInput(f))}
      onDelete={(r) => foundationApi.deleteReturnReason(book, r)}
      deleteText={(r) => `Do you want to delete the return reason ${r.code}?`}
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    />
  );
}
