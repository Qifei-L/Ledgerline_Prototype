import { useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { GridRegular } from "@fluentui/react-icons";
import { taxApi, type VatGroup, type VatGroupKind } from "../../api/tax";
import { useLoad } from "../../lib/useLoad";
import { ReadOnlyCheck } from "../../templates/parts/Cells";
import type { Column } from "../../templates/parts/DataTable";
import { SetupList, bool, str } from "../settings/SetupList";

const TITLES: Record<VatGroupKind, string> = {
  bus: "VAT Business Posting Groups",
  prod: "VAT Product Posting Groups",
};

function VatGroupsPage(props: { kind: VatGroupKind }) {
  const { book = "" } = useParams();
  const navigate = useNavigate();
  const [n, setN] = useState(0);
  const loaded = useLoad(() => taxApi.vatGroups(book, props.kind), [book, props.kind, n]);
  const title = TITLES[props.kind];
  const columns: Column<VatGroup>[] = [
    { id: "code", header: "Code", width: 140, render: (r) => r.code },
    { id: "description", header: "Description", width: 320, render: (r) => r.description },
    { id: "blocked", header: "Blocked", width: 80, render: (r) => <ReadOnlyCheck checked={r.blocked} label="Blocked" /> },
  ];
  return (
    <SetupList<VatGroup>
      title={title}
      rows={loaded.data ?? []}
      rowKey={(r) => r.code}
      columns={columns}
      search={(r) => `${r.code} ${r.description}`}
      fields={[
        { key: "code", label: "Code", required: true, createOnly: true },
        { key: "description", label: "Description" },
        { key: "blocked", label: "Blocked", kind: "bool" },
      ]}
      toForm={(r) =>
        r ? { code: r.code, description: r.description, blocked: r.blocked } : { code: "", description: "", blocked: false }
      }
      onCreate={(f) =>
        taxApi.createVatGroup(book, props.kind, {
          code: str(f, "code").toUpperCase(),
          description: str(f, "description"),
          blocked: bool(f, "blocked"),
        })
      }
      onUpdate={(r, f) =>
        taxApi.updateVatGroup(book, props.kind, r.code, {
          description: str(f, "description"),
          blocked: bool(f, "blocked"),
          expected_version: r.version,
        })
      }
      onDelete={(r) => taxApi.deleteVatGroup(book, props.kind, r.code)}
      deleteText={(r) => `Delete ${props.kind === "bus" ? "VAT business posting group" : "VAT product posting group"} ${r.code}?`}
      groups={() => [
        {
          label: "Process",
          actions: [
            {
              label: "Setup",
              icon: <GridRegular />,
              onClick: () => navigate(`/b/${encodeURIComponent(book)}/tax/vat-posting-setup`),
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

export function VatBusGroupsPage() {
  return <VatGroupsPage key="bus" kind="bus" />;
}

export function VatProdGroupsPage() {
  return <VatGroupsPage key="prod" kind="prod" />;
}
