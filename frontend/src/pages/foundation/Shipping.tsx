import { useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { VehicleTruckProfileRegular } from "@fluentui/react-icons";
import {
  foundationApi,
  type ShipmentMethod,
  type ShippingAgent,
  type ShippingAgentInput,
  type ShippingAgentService,
  type ShippingAgentServiceInput,
} from "../../api/foundation";
import { useLoad } from "../../lib/useLoad";
import type { Column } from "../../templates/parts/DataTable";
import { SetupList, str, type Form } from "../settings/SetupList";

const toAgentInput = (f: Form): ShippingAgentInput => ({
  code: str(f, "code").toUpperCase(),
  name: str(f, "name"),
  internet_address: str(f, "internet"),
  account_no: str(f, "account"),
});

export function ShippingAgentsPage() {
  const { book = "" } = useParams();
  const navigate = useNavigate();
  const [n, setN] = useState(0);
  const loaded = useLoad(() => foundationApi.shippingAgents(book), [book, n]);
  const columns: Column<ShippingAgent>[] = [
    { id: "code", header: "Code", width: 120, render: (r) => r.code },
    { id: "name", header: "Name", width: 240, render: (r) => r.name },
    { id: "internet", header: "Internet Address", width: 300, render: (r) => r.internet_address },
    { id: "account", header: "Account No.", width: 160, render: (r) => r.account_no },
  ];
  const services = (r: ShippingAgent) =>
    navigate(`/b/${encodeURIComponent(book)}/settings/shipping-agents/${encodeURIComponent(r.code)}/services`);
  return (
    <SetupList<ShippingAgent>
      title="Shipping Agents"
      rows={loaded.data ?? []}
      rowKey={(r) => r.code}
      columns={columns}
      search={(r) => `${r.code} ${r.name} ${r.account_no}`}
      fields={[
        { key: "code", label: "Code", required: true, createOnly: true },
        { key: "name", label: "Name" },
        { key: "internet", label: "Internet Address" },
        { key: "account", label: "Account No." },
      ]}
      toForm={(r) => ({
        code: r?.code ?? "",
        name: r?.name ?? "",
        internet: r?.internet_address ?? "",
        account: r?.account_no ?? "",
      })}
      onCreate={(f) => foundationApi.createShippingAgent(book, toAgentInput(f))}
      onUpdate={(r, f) => foundationApi.updateShippingAgent(book, r, toAgentInput(f))}
      onDelete={(r) => foundationApi.deleteShippingAgent(book, r)}
      deleteText={(r) => `Do you want to delete the shipping agent ${r.code} and its services?`}
      groups={(current) => [
        {
          label: "Shipping Agent",
          actions: [
            {
              label: "Shipping Agent Services",
              icon: <VehicleTruckProfileRegular />,
              disabled: !current,
              onClick: () => current && services(current),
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

const toServiceInput = (f: Form): ShippingAgentServiceInput => ({
  code: str(f, "code").toUpperCase(),
  description: str(f, "description"),
  shipping_time: str(f, "time").toUpperCase() || "0D",
});

export function ShippingAgentServicesPage() {
  const { book = "", agent = "" } = useParams();
  const [n, setN] = useState(0);
  const loaded = useLoad(() => foundationApi.shippingAgentServices(book, agent), [book, agent, n]);
  const columns: Column<ShippingAgentService>[] = [
    { id: "code", header: "Code", width: 120, render: (r) => r.code },
    { id: "desc", header: "Description", width: 320, render: (r) => r.description },
    { id: "time", header: "Shipping Time", width: 130, render: (r) => r.shipping_time },
  ];
  return (
    <SetupList<ShippingAgentService>
      caption={`${agent} ∙ Shipping Agent Services`}
      title="Shipping Agent Services"
      rows={loaded.data ?? []}
      rowKey={(r) => r.code}
      columns={columns}
      search={(r) => `${r.code} ${r.description}`}
      fields={[
        { key: "code", label: "Code", required: true, createOnly: true },
        { key: "description", label: "Description" },
        { key: "time", label: "Shipping Time", info: "A date formula such as 1D, 2W or 1M." },
      ]}
      toForm={(r) => ({ code: r?.code ?? "", description: r?.description ?? "", time: r?.shipping_time ?? "" })}
      onCreate={(f) => foundationApi.createShippingAgentService(book, agent, toServiceInput(f))}
      onUpdate={(r, f) => foundationApi.updateShippingAgentService(book, r, toServiceInput(f))}
      onDelete={(r) => foundationApi.deleteShippingAgentService(book, r)}
      deleteText={(r) => `Do you want to delete the service ${r.code} of shipping agent ${r.agent_code}?`}
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    />
  );
}

export function ShipmentMethodsPage() {
  const { book = "" } = useParams();
  const [n, setN] = useState(0);
  const loaded = useLoad(() => foundationApi.shipmentMethods(book), [book, n]);
  const columns: Column<ShipmentMethod>[] = [
    { id: "code", header: "Code", width: 120, render: (r) => r.code },
    { id: "desc", header: "Description", width: 360, render: (r) => r.description },
  ];
  return (
    <SetupList<ShipmentMethod>
      title="Shipment Methods"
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
        foundationApi.createShipmentMethod(book, { code: str(f, "code").toUpperCase(), description: str(f, "description") })
      }
      onUpdate={(r, f) => foundationApi.updateShipmentMethod(book, r, str(f, "description"))}
      onDelete={(r) => foundationApi.deleteShipmentMethod(book, r)}
      deleteText={(r) => `Do you want to delete the shipment method ${r.code}?`}
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    />
  );
}
