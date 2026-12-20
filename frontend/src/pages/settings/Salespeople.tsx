import { useState } from "react";
import { useParams } from "react-router-dom";
import { arApApi, type Salesperson } from "../../api/arAp";
import { useLoad } from "../../lib/useLoad";
import type { Column } from "../../templates/parts/DataTable";
import { SetupList, bool, str, type Form } from "./SetupList";

export function SalespeoplePage() {
  const { book = "" } = useParams();
  const [n, setN] = useState(0);
  const loaded = useLoad(() => arApApi.salespeople(book), [book, n]);
  const rows = loaded.data ?? [];
  const columns: Column<Salesperson>[] = [
    { id: "code", header: "Code", width: 120, sortValue: (r) => r.code, render: (r) => r.code },
    { id: "name", header: "Name", width: 240, sortValue: (r) => r.name, render: (r) => r.name },
    { id: "phone", header: "Phone No.", width: 150, render: (r) => r.phone_no ?? "" },
    { id: "email", header: "E-Mail", width: 220, render: (r) => r.email ?? "" },
    { id: "blocked", header: "Blocked", width: 80, render: (r) => (r.blocked ? "Yes" : "No") },
  ];
  const body = (f: Form, code: string) => ({
    code,
    name: str(f, "name"),
    email: str(f, "email") || null,
    phone_no: str(f, "phone_no") || null,
    blocked: bool(f, "blocked"),
  });
  return (
    <SetupList<Salesperson>
      title="Salespeople/Purchasers"
      rows={rows}
      rowKey={(r) => r.code}
      columns={columns}
      search={(r) => `${r.code} ${r.name} ${r.email ?? ""}`}
      fields={[
        { key: "code", label: "Code", required: true, createOnly: true },
        { key: "name", label: "Name", required: true },
        { key: "phone_no", label: "Phone No." },
        { key: "email", label: "E-Mail" },
        { key: "blocked", label: "Blocked", kind: "bool" },
      ]}
      toForm={(r) => ({
        code: r?.code ?? "",
        name: r?.name ?? "",
        phone_no: r?.phone_no ?? "",
        email: r?.email ?? "",
        blocked: r?.blocked ?? false,
      })}
      onCreate={(f) => arApApi.putSalesperson(book, body(f, str(f, "code").toUpperCase()))}
      onUpdate={(r, f) => arApApi.putSalesperson(book, body(f, r.code))}
      onDelete={(r) => arApApi.deleteSalesperson(book, r.code)}
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    />
  );
}
