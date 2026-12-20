import { useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Link, makeStyles } from "@fluentui/react-components";
import {
  AddRegular,
  ArrowRoutingRegular,
  ArrowSwapRegular,
  BoxMultipleRegular,
  EditRegular,
  SettingsRegular,
  TextBulletListSquareRegular,
  WarningRegular,
} from "@fluentui/react-icons";
import { inventoryApi, type Location } from "../../api/inventory";
import { usePagedList } from "../../lib/usePagedList";
import { ListPage } from "../../templates/ListPage";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { ReadOnlyCheck } from "../../templates/parts/Cells";

const useStyles = makeStyles({ link: { fontWeight: "inherit" } });

export function LocationsPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const list = usePagedList((q) => inventoryApi.locationsPage(book, q), [book]);
  const [selected, setSelected] = useState<number | null>(null);

  const rows = list.rows;
  const current = rows.find((l) => l.id === selected) ?? rows[0] ?? null;
  const open = (l: Location) => navigate(`${bookPath}/inventory/locations/${l.id}`);

  const columns: Column<Location>[] = [
    {
      id: "code",
      header: "Code",
      width: 110,
      render: (l) => (
        <Link className={s.link} onClick={() => open(l)}>
          {l.code}
        </Link>
      ),
    },
    { id: "name", header: "Name", width: 240, render: (l) => l.name },
    {
      id: "transit",
      header: "Use As In-Transit",
      width: 110,
      render: (l) => <ReadOnlyCheck checked={l.in_transit} label="Use As In-Transit" />,
    },
    {
      id: "blocked",
      header: "Blocked",
      width: 70,
      render: (l) => <ReadOnlyCheck checked={l.blocked} label="Blocked" />,
    },
  ];

  return (
    <ListPage
      caption="Locations"
      title="Locations"
      list={list}
      quick={[
        {
          label: "New",
          icon: <AddRegular />,
          split: true,
          onClick: () => navigate(`${bookPath}/inventory/locations/new`),
          menu: [
            { label: "Location", icon: <AddRegular />, onClick: () => navigate(`${bookPath}/inventory/locations/new`) },
            {
              label: "Transfer Order",
              icon: <ArrowSwapRegular />,
              onClick: () =>
                navigate(`${bookPath}/inventory/transfers/new${current && !current.in_transit ? `?from=${current.id}` : ""}`),
            },
          ],
        },
        { label: "Edit", icon: <EditRegular />, disabled: !current, onClick: () => current && open(current) },
      ]}
      // BACKEND-GAP(missing): Zones, Dimensions and Online Map (page 15): locations have no zones, default dimensions or address.
      groups={[
        {
          label: "Location",
          actions: [
            {
              label: "Bins",
              icon: <BoxMultipleRegular />,
              disabled: !current,
              onClick: () => current && navigate(`${bookPath}/inventory/bins?location=${current.id}`),
            },
            {
              label: "Item Ledger Entries",
              icon: <TextBulletListSquareRegular />,
              disabled: !current,
              onClick: () => current && navigate(`${bookPath}/inventory/item-entries?location=${current.id}`),
            },
            {
              label: "Transfer Routes",
              icon: <ArrowRoutingRegular />,
              disabled: !current,
              onClick: () => current && navigate(`${bookPath}/inventory/transfer-routes?from=${current.id}`),
            },
            {
              label: "Inventory Posting Setup",
              icon: <SettingsRegular />,
              disabled: !current,
              onClick: () => current && navigate(`${bookPath}/settings/inventory-posting-setup?location=${current.id}`),
            },
          ],
        },
        {
          label: "Report",
          actions: [
            {
              label: "Items with Negative Inventory",
              icon: <WarningRegular />,
              onClick: () => navigate(`${bookPath}/inventory/reports/stock-by-location?only_negative=1`),
            },
          ],
        },
      ]}
    >
      <DataTable
        label="Locations"
        rows={rows}
        columns={columns}
        rowKey={(l) => l.id}
        selectedKey={current?.id ?? null}
        onSelect={(l) => setSelected(l.id)}
        paging={list}
      />
    </ListPage>
  );
}
