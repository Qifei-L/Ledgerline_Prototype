import { useEffect, useRef, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { MessageBar, MessageBarBody, makeStyles, tokens } from "@fluentui/react-components";
import {
  ArrowRoutingRegular,
  BoxMultipleRegular,
  CopyRegular,
  DeleteRegular,
  SettingsRegular,
  TextBulletListSquareRegular,
} from "@fluentui/react-icons";
import { ApiError } from "../../api/client";
import { inventoryApi, type Location, type UpdateLocationReq } from "../../api/inventory";
import { useLoad } from "../../lib/useLoad";
import { CardPage } from "../../templates/CardPage";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { FastTab } from "../../templates/parts/FastTab";
import { FieldGrid, SwitchField, TextField } from "../../templates/parts/Field";
import type { SaveState } from "../../templates/parts/PageHeader";

const useStyles = makeStyles({ body: { display: "grid", rowGap: tokens.spacingVerticalS, marginTop: tokens.spacingVerticalM } });

const toUpdate = (l: Location): UpdateLocationReq => ({
  code: l.code,
  name: l.name,
  in_transit: l.in_transit,
  blocked: l.blocked,
  require_receive: l.require_receive ?? false,
  require_shipment: l.require_shipment ?? false,
});

export function LocationCardPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "", id = "new" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const isNew = id === "new";
  const loaded = useLoad(() => (isNew ? Promise.resolve(null) : inventoryApi.location(book, Number(id))), [book, id]);
  const [rec, setRec] = useState<Location | null>(null);
  const [form, setForm] = useState({ code: "", name: "", in_transit: false });
  const [save, setSave] = useState<SaveState>("saved");
  const [error, setError] = useState<string | null>(null);
  const [confirmDelete, setConfirmDelete] = useState(false);
  const [blockFallback, setBlockFallback] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [copy, setCopy] = useState<{ code: string; name: string } | null>(null);
  const latest = useRef<Location | null>(null);
  const queue = useRef<Promise<void>>(Promise.resolve());
  const createKey = useRef(crypto.randomUUID());

  const show = (l: Location) => {
    latest.current = l;
    setRec(l);
    setForm({ code: l.code, name: l.name, in_transit: l.in_transit });
  };
  useEffect(() => {
    if (loaded.data) show(loaded.data);
  }, [loaded.data]);

  const fail = (e: unknown) => {
    setSave("error");
    setError(e instanceof Error ? e.message : String(e));
  };
  const commit = (patch: Partial<UpdateLocationReq>) => {
    queue.current = queue.current.then(async () => {
      const current = latest.current;
      if (!current) return;
      const before = toUpdate(current);
      const body = { ...before, ...patch };
      if (JSON.stringify(body) === JSON.stringify(before)) return;
      setSave("saving");
      try {
        show(await inventoryApi.updateLocation(book, current.id, { ...body, expected_version: current.version }));
        setSave("saved");
        setError(null);
      } catch (e) {
        fail(e);
      }
    });
  };
  const commitNew = (next: typeof form) => {
    setForm(next);
    if (!next.code.trim() || !next.name.trim()) return;
    queue.current = queue.current.then(async () => {
      setSave("saving");
      try {
        const made = await inventoryApi.createLocation(
          book,
          { code: next.code.trim(), name: next.name.trim(), in_transit: next.in_transit },
          createKey.current,
        );
        navigate(`${bookPath}/inventory/locations/${made.id}`, { replace: true });
      } catch (e) {
        fail(e);
      }
    });
  };
  const field = (k: "code" | "name") => ({
    value: form[k],
    onChange: (v: string) => setForm({ ...form, [k]: v }),
    onCommit: () => (rec ? commit({ [k]: form[k].trim() }) : commitNew(form)),
  });

  const remove = async () => {
    if (!rec) return;
    setBusy(true);
    setError(null);
    try {
      await inventoryApi.deleteLocation(book, rec.id);
      navigate(`${bookPath}/inventory/locations`, { replace: true });
    } catch (e) {
      setConfirmDelete(false);
      if (e instanceof ApiError && (e.status === 409 || e.code === "Book.RecordInUse")) {
        setBlockFallback(e.message);
      } else {
        fail(e);
      }
    } finally {
      setBusy(false);
    }
  };

  return (
    <CardPage
      caption="Location Card"
      title={rec ? `${rec.code} · ${rec.name}` : ""}
      save={rec || save !== "saved" ? save : undefined}
      // BACKEND-GAP(missing): Zones, Online Map, Dimensions (page 5703): locations have no zones, address or default dimensions.
      groups={[
        {
          label: "Home",
          actions: [
            {
              label: "Copy Location",
              icon: <CopyRegular />,
              disabled: !rec || busy,
              onClick: () => rec && setCopy({ code: "", name: rec.name }),
            },
          ],
        },
        {
          label: "Location",
          actions: [
            {
              label: "Bins",
              icon: <BoxMultipleRegular />,
              disabled: !rec,
              onClick: () => rec && navigate(`${bookPath}/inventory/bins?location=${rec.id}`),
            },
            {
              label: "Item Ledger Entries",
              icon: <TextBulletListSquareRegular />,
              disabled: !rec,
              onClick: () => rec && navigate(`${bookPath}/inventory/item-entries?location=${rec.id}`),
            },
            {
              label: "Transfer Routes",
              icon: <ArrowRoutingRegular />,
              disabled: !rec,
              onClick: () => rec && navigate(`${bookPath}/inventory/transfer-routes?from=${rec.id}`),
            },
            {
              label: "Inventory Posting Setup",
              icon: <SettingsRegular />,
              disabled: !rec,
              onClick: () => rec && navigate(`${bookPath}/settings/inventory-posting-setup?location=${rec.id}`),
            },
            {
              label: "Delete",
              icon: <DeleteRegular />,
              disabled: !rec || busy,
              onClick: () => setConfirmDelete(true),
            },
          ],
        },
      ]}
      loading={loaded.loading && !loaded.data && !isNew}
      error={loaded.error}
    >
      {error && (
        <MessageBar intent="error">
          <MessageBarBody>{error}</MessageBarBody>
        </MessageBar>
      )}
      {/* BACKEND-GAP(field): Address, Communication, Bin Policies and the rest of the Warehouse
          FastTab (Require Put-away/Pick, Default Bin, handling times) (page 5703): a location has
          none of them. */}
      <FastTab title="General">
        <FieldGrid
          left={
            <>
              <TextField label="Code" {...field("code")} />
              <TextField label="Name" {...field("name")} />
            </>
          }
          right={
            <>
              <SwitchField
                label="Use As In-Transit"
                checked={form.in_transit}
                onChange={(v) => (rec ? commit({ in_transit: v }) : commitNew({ ...form, in_transit: v }))}
              />
              <SwitchField
                label="Blocked"
                checked={rec?.blocked ?? false}
                onChange={rec ? (v) => commit({ blocked: v }) : undefined}
              />
            </>
          }
        />
      </FastTab>
      <FastTab title="Warehouse">
        <FieldGrid
          left={
            <SwitchField
              label="Require Receive"
              checked={rec?.require_receive ?? false}
              onChange={rec ? (v) => commit({ require_receive: v }) : undefined}
            />
          }
          right={
            <SwitchField
              label="Require Shipment"
              checked={rec?.require_shipment ?? false}
              onChange={rec ? (v) => commit({ require_shipment: v }) : undefined}
            />
          }
        />
      </FastTab>
      <ConfirmDialog
        open={confirmDelete}
        title="Delete Location"
        busy={busy}
        onNo={() => setConfirmDelete(false)}
        onYes={() => void remove()}
      >
        {rec ? `Delete location ${rec.code} (${rec.name})?` : ""}
      </ConfirmDialog>
      <ConfirmDialog
        open={copy !== null}
        title="Copy Location"
        busy={busy}
        yesLabel="OK"
        noLabel="Cancel"
        canConfirm={!!copy && copy.code.trim() !== "" && copy.name.trim() !== ""}
        onNo={() => setCopy(null)}
        onYes={async () => {
          if (!rec || !copy) return;
          setBusy(true);
          try {
            const made = await inventoryApi.createLocation(
              book,
              { code: copy.code.trim().toUpperCase(), name: copy.name.trim(), in_transit: rec.in_transit },
              crypto.randomUUID(),
            );
            if (rec.require_receive || rec.require_shipment) {
              await inventoryApi.updateLocation(book, made.id, {
                ...toUpdate(made),
                require_receive: rec.require_receive ?? false,
                require_shipment: rec.require_shipment ?? false,
                expected_version: made.version,
              });
            }
            setCopy(null);
            navigate(`${bookPath}/inventory/locations/${made.id}`);
          } catch (e) {
            setCopy(null);
            fail(e);
          } finally {
            setBusy(false);
          }
        }}
      >
        <div className={s.body}>
          {`Copy location ${rec?.code ?? ""} with its settings to a new location.`}
          <TextField label="New Location Code" required value={copy?.code ?? ""} onChange={(v) => copy && setCopy({ ...copy, code: v })} />
          <TextField label="Name" required value={copy?.name ?? ""} onChange={(v) => copy && setCopy({ ...copy, name: v })} />
        </div>
      </ConfirmDialog>
      <ConfirmDialog
        open={blockFallback !== null}
        title="Cannot Delete Location — Block Instead?"
        busy={busy}
        yesLabel="Block"
        noLabel="Cancel"
        onNo={() => setBlockFallback(null)}
        onYes={() => {
          setBlockFallback(null);
          commit({ blocked: true });
        }}
      >
        {blockFallback || "This location has posted entries and cannot be deleted. Block it instead?"}
      </ConfirmDialog>
    </CardPage>
  );
}
