import { useState } from "react";
import { useParams, useSearchParams } from "react-router-dom";
import { inventoryApi, type DirectTransferPosting, type TransferRoute, type TransferRouteRow } from "../../api/inventory";
import { useLoad } from "../../lib/useLoad";
import { SetupList, num, opt, type Form } from "../settings/SetupList";

const POSTING_TEXT: Record<DirectTransferPosting, string> = {
  direct_transfer: "Direct Transfer",
  receipt_and_shipment: "Receipt and Shipment",
};

export function TransferRoutesPage() {
  const { book = "" } = useParams();
  const [params] = useSearchParams();
  const only = params.get("from") ? Number(params.get("from")) : null;
  const [n, setN] = useState(0);
  const loaded = useLoad(() => Promise.all([inventoryApi.transferRoutes(book), inventoryApi.locations(book)]), [book, n]);
  const [routes, locations] = loaded.data ?? [[], []];
  const code = (id: number | null) => (id === null ? "" : (locations.find((l) => l.id === id)?.code ?? String(id)));
  const rows = (only === null ? routes : routes.filter((r) => r.from_location === only)).sort((a, b) =>
    `${code(a.from_location)}|${code(a.to_location)}`.localeCompare(`${code(b.from_location)}|${code(b.to_location)}`),
  );
  const normal = locations.filter((l) => !l.in_transit && !l.blocked).map((l) => ({ id: l.id, code: l.code, name: l.name }));
  const transit = locations.filter((l) => l.in_transit && !l.blocked).map((l) => ({ id: l.id, code: l.code, name: l.name }));
  const toRoute = (f: Form, base?: TransferRoute): TransferRoute => ({
    from_location: base?.from_location ?? num(f, "from_location")!,
    to_location: base?.to_location ?? num(f, "to_location")!,
    in_transit_location: num(f, "in_transit_location"),
    shipping_agent_code: opt(f, "shipping_agent_code"),
    shipping_agent_service_code: opt(f, "shipping_agent_service_code"),
    transit_time: opt(f, "transit_time"),
    direct_transfer_posting: (opt(f, "direct_transfer_posting") as DirectTransferPosting | null) ?? null,
  });
  return (
    <SetupList<TransferRouteRow>
      title="Transfer Routes"
      caption={only !== null ? `Transfer Routes · ${code(only)}` : undefined}
      rows={rows}
      rowKey={(r) => `${r.from_location}-${r.to_location}`}
      columns={[
        { id: "from", header: "Transfer-from Code", width: 130, render: (r) => code(r.from_location) },
        { id: "to", header: "Transfer-to Code", width: 130, render: (r) => code(r.to_location) },
        { id: "transit", header: "In-Transit Code", width: 120, render: (r) => code(r.in_transit_location) },
        { id: "agent", header: "Shipping Agent Code", width: 140, render: (r) => r.shipping_agent_code ?? "" },
        {
          id: "service",
          header: "Shipping Agent Service Code",
          width: 170,
          render: (r) => r.shipping_agent_service_code ?? "",
        },
        { id: "time", header: "Transit Time", width: 100, render: (r) => r.transit_time ?? "" },
        {
          id: "posting",
          header: "Direct Transfer Posting",
          width: 160,
          defaultHidden: true,
          render: (r) => (r.direct_transfer_posting ? POSTING_TEXT[r.direct_transfer_posting] : ""),
        },
      ]}
      search={(r) => `${code(r.from_location)} ${code(r.to_location)} ${code(r.in_transit_location)}`}
      fields={[
        { key: "from_location", label: "Transfer-from Code", kind: "lookup", options: normal, required: true, createOnly: true },
        {
          key: "to_location",
          label: "Transfer-to Code",
          kind: "lookup",
          options: (f) => normal.filter((l) => l.id !== f.from_location),
          required: true,
          createOnly: true,
        },
        { key: "in_transit_location", label: "In-Transit Code", kind: "lookup", options: transit },
        { key: "shipping_agent_code", label: "Shipping Agent Code" },
        { key: "shipping_agent_service_code", label: "Shipping Agent Service Code" },
        { key: "transit_time", label: "Transit Time", info: "A date formula, for example 2D or 1W." },
        {
          key: "direct_transfer_posting",
          label: "Direct Transfer Posting",
          kind: "choice",
          choices: [
            { value: "", text: "" },
            { value: "direct_transfer", text: "Direct Transfer" },
            { value: "receipt_and_shipment", text: "Receipt and Shipment" },
          ],
        },
      ]}
      toForm={(r) =>
        r
          ? {
              from_location: r.from_location,
              to_location: r.to_location,
              in_transit_location: r.in_transit_location,
              shipping_agent_code: r.shipping_agent_code ?? "",
              shipping_agent_service_code: r.shipping_agent_service_code ?? "",
              transit_time: r.transit_time ?? "",
              direct_transfer_posting: r.direct_transfer_posting ?? "",
            }
          : {
              from_location: only ?? normal[0]?.id ?? null,
              to_location: null,
              in_transit_location: null,
              shipping_agent_code: "",
              shipping_agent_service_code: "",
              transit_time: "",
              direct_transfer_posting: "",
            }
      }
      onCreate={(f) => inventoryApi.putTransferRoute(book, toRoute(f))}
      onUpdate={(r, f) => inventoryApi.putTransferRoute(book, toRoute(f, r))}
      onDelete={(r) => inventoryApi.deleteTransferRoute(book, r.from_location, r.to_location, r.version)}
      deleteText={(r) => `Delete the transfer route ${code(r.from_location)} → ${code(r.to_location)}?`}
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    />
  );
}
