import { useState } from "react";
import { useParams } from "react-router-dom";
import { TextAlignLeftRegular } from "@fluentui/react-icons";
import { ADDRESS_FIELDS, regionsApi, type AddressFieldSpec, type Region } from "../../api/regions";
import { MessageBar, MessageBarBody } from "@fluentui/react-components";
import { formatAddress, invalidateRegions, languageName } from "../../lib/address";
import { useLoad } from "../../lib/useLoad";
import { CellChoice } from "../../templates/parts/Cells";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import type { Column } from "../../templates/parts/DataTable";
import { FastTab } from "../../templates/parts/FastTab";
import { LinesGrid } from "../../templates/parts/LinesGrid";
import { FactBox, FactBoxPane, FactRows } from "../../templates/parts/FactBox";
import { SetupList, opt, str, type Form, type SetupField } from "./SetupList";

const FIELD_LABELS: Record<string, string> = {
  address_line1: "Address Line 1",
  address_line2: "Address Line 2",
  dependent_locality: "Dependent Locality",
  locality: "Locality",
  admin_area: "Administrative Area",
  postal_code: "Postal Code",
};

const sample = (r: Region) => Object.fromEntries(r.address_fields.map((x) => [x.field, `[${x.caption}]`]));

const capKey = (f: string) => `cap_${f}`;

const LINES = 6;
const SLOTS = 3;

type FormatGrid = string[][];

const toGrid = (lines: string[][] | null | undefined): FormatGrid =>
  Array.from({ length: Math.max(LINES, lines?.length ?? 0) }, (_, i) =>
    Array.from({ length: SLOTS }, (_, j) => lines?.[i]?.[j] ?? ""),
  );

const fromGrid = (g: FormatGrid): string[][] => g.map((l) => l.filter(Boolean)).filter((l) => l.length > 0);

function FormatLines(props: {
  title: string;
  region: Region;
  grid: FormatGrid;
  onChange: (g: FormatGrid) => void;
}) {
  const [selected, setSelected] = useState(0);
  const caption = (f: string) =>
    props.region.address_fields.find((x) => x.field === f)?.caption ?? FIELD_LABELS[f] ?? f;
  const choices = [{ value: "", text: "" }, ...ADDRESS_FIELDS.map((f) => ({ value: f, text: caption(f) }))];
  const rows = props.grid.map((l, i) => ({ i, l }));
  const set = (i: number, j: number, v: string) =>
    props.onChange(props.grid.map((l, k) => (k === i ? l.map((x, m) => (m === j ? v : x)) : l)));
  return (
    <FastTab title={props.title} summary={[formatAddress(sample(props.region), fromGrid(props.grid))]}>
      <LinesGrid
        label={props.title}
        rows={rows}
        rowKey={(r) => r.i}
        selectedKey={selected}
        onSelect={(r) => setSelected(r.i)}
        minRows={LINES}
        columns={[
          { id: "line", header: "Line No.", width: 70, align: "end", render: (r) => String(r.i + 1) },
          ...Array.from({ length: SLOTS }, (_, j) => ({
            id: `f${j}`,
            header: `Field ${j + 1}`,
            width: 190,
            render: (r: { i: number; l: string[] }) => (
              <CellChoice
                label={`Line ${r.i + 1} Field ${j + 1}`}
                value={r.l[j] ?? ""}
                choices={choices}
                onChange={(v) => set(r.i, j, v)}
                onFocus={() => setSelected(r.i)}
              />
            ),
          })),
        ]}
      />
    </FastTab>
  );
}

function AddressFormatDialog(props: {
  book: string;
  region: Region | null;
  onClose: () => void;
  onSaved: () => void;
}) {
  const [english, setEnglish] = useState<FormatGrid>([]);
  const [local, setLocal] = useState<FormatGrid>([]);
  const [shownFor, setShownFor] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const r = props.region;
  if ((r?.code ?? null) !== shownFor) {
    setShownFor(r?.code ?? null);
    setEnglish(toGrid(r?.address_format));
    setLocal(toGrid(r?.address_local_format));
    setError(null);
  }
  return (
    <ConfirmDialog
      open={r !== null}
      wide
      title={`Custom Address Format - ${r?.code ?? ""} ${r?.name ?? ""}`}
      yesLabel="Save"
      noLabel="Cancel"
      busy={busy}
      onYes={async () => {
        if (!r) return;
        setBusy(true);
        setError(null);
        try {
          const loc = fromGrid(local);
          await regionsApi.put(props.book, r.code, {
            address_format: fromGrid(english),
            address_local_format: loc.length > 0 ? loc : null,
          });
          invalidateRegions(props.book);
          props.onSaved();
        } catch (e) {
          setError(e instanceof Error ? e.message : String(e));
        } finally {
          setBusy(false);
        }
      }}
      onNo={props.onClose}
    >
      {error && (
        <MessageBar intent="error">
          <MessageBarBody>{error}</MessageBarBody>
        </MessageBar>
      )}
      {r && (
        <>
          <FormatLines title="Address Format" region={r} grid={english} onChange={setEnglish} />
          <FormatLines title="Local Address Format" region={r} grid={local} onChange={setLocal} />
        </>
      )}
    </ConfirmDialog>
  );
}

export function CountriesRegionsPage() {
  const { book = "" } = useParams();
  const [n, setN] = useState(0);
  const [formatOf, setFormatOf] = useState<Region | null>(null);
  const loaded = useLoad(() => regionsApi.list(book), [book, n]);
  const rows = loaded.data ?? [];
  const columns: Column<Region>[] = [
    { id: "code", header: "Code", width: 80, sortValue: (r) => r.code, render: (r) => r.code },
    { id: "name", header: "Name", width: 220, sortValue: (r) => r.name, render: (r) => r.name },
    { id: "native", header: "Native Name", width: 180, render: (r) => r.native_name },
    {
      id: "lang",
      header: "Statutory Language",
      width: 180,
      sortValue: (r) => r.statutory_language ?? "",
      render: (r) => (r.statutory_language ? `${r.statutory_language} · ${languageName(r.statutory_language)}` : ""),
    },
    { id: "currency", header: "Currency Code", width: 110, render: (r) => r.currency ?? "" },
    {
      id: "layout",
      header: "Layout Source",
      width: 130,
      sortValue: (r) => r.layout_source,
      render: (r) => (r.layout_source === "checked" ? "Country-specific" : "Generic"),
    },
    { id: "date", header: "Date Format", width: 120, render: (r) => r.date_format },
    { id: "changed", header: "Changed", width: 90, defaultHidden: true, render: (r) => (r.overridden ? "Yes" : "No") },
  ];
  const fields: SetupField[] = [
    { key: "code", label: "Code", readOnly: true },
    { key: "name", label: "Name", required: true },
    { key: "native_name", label: "Native Name" },
    { key: "statutory_language", label: "Statutory Language", info: "BCP-47 tag, for example km-KH. Leave blank if none." },
    { key: "currency", label: "Currency Code" },
    { key: "date_format", label: "Date Format" },
    { key: "decimal_separator", label: "Decimal Separator" },
    { key: "group_separator", label: "Thousands Separator" },
    ...ADDRESS_FIELDS.map((f) => ({
      key: capKey(f),
      label: `${FIELD_LABELS[f]} Caption`,
      info: "Leave blank to hide this address field for the country.",
    })),
  ];
  const toForm = (r: Region | null): Form => {
    const f: Form = {
      code: r?.code ?? "",
      name: r?.name ?? "",
      native_name: r?.native_name ?? "",
      statutory_language: r?.statutory_language ?? "",
      currency: r?.currency ?? "",
      date_format: r?.date_format ?? "",
      decimal_separator: r?.decimal_separator ?? "",
      group_separator: r?.group_separator ?? "",
    };
    for (const a of ADDRESS_FIELDS) f[capKey(a)] = r?.address_fields.find((x) => x.field === a)?.caption ?? "";
    return f;
  };
  const addressFields = (r: Region, f: Form): AddressFieldSpec[] => {
    const kept = r.address_fields
      .filter((x) => str(f, capKey(x.field)) !== "")
      .map((x) => ({ ...x, caption: str(f, capKey(x.field)) }));
    const added = ADDRESS_FIELDS.filter(
      (a) => str(f, capKey(a)) !== "" && !r.address_fields.some((x) => x.field === a),
    ).map((a) => ({ field: a, caption: str(f, capKey(a)), required: false }));
    return [...kept, ...added];
  };
  return (
    <SetupList<Region>
      title="Countries/Regions"
      rows={rows}
      rowKey={(r) => r.code}
      columns={columns}
      search={(r) => `${r.code} ${r.name} ${r.native_name} ${r.statutory_language ?? ""}`}
      fields={fields}
      toForm={toForm}
      onUpdate={async (r, f) => {
        await regionsApi.put(book, r.code, {
          name: str(f, "name"),
          native_name: str(f, "native_name"),
          statutory_language: opt(f, "statutory_language"),
          currency: opt(f, "currency"),
          date_format: str(f, "date_format") || r.date_format,
          decimal_separator: str(f, "decimal_separator") || r.decimal_separator,
          group_separator: str(f, "group_separator") || r.group_separator,
          address_fields: addressFields(r, f),
        });
        invalidateRegions(book);
      }}
      reload={() => setN((x) => x + 1)}
      // BACKEND-GAP(field): ISO Code, ISO Numeric Code, Contact Address Format, EU Country/Region Code, Intrastat Code, VAT Scheme; VAT Reg. No. Formats; creating and deleting a country (only PUT regions/{code}).
      groups={(c) => [
        {
          label: "Process",
          actions: [
            {
              label: "Custom Address Format",
              icon: <TextAlignLeftRegular />,
              disabled: !c,
              onClick: () => c && setFormatOf(c),
            },
          ],
        },
      ]}
      extra={
        <AddressFormatDialog
          book={book}
          region={formatOf}
          onClose={() => setFormatOf(null)}
          onSaved={() => {
            setFormatOf(null);
            setN((x) => x + 1);
          }}
        />
      }
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
      factbox={(r) =>
        r && (
          <FactBoxPane>
            <FactBox title="Address Layout">
              <FactRows rows={r.address_fields.map((x) => [x.caption, x.required ? "Required" : "Optional"])} />
            </FactBox>
            <FactBox title="Printed Address">
              <FactRows
                rows={[
                  ["English", formatAddress(sample(r), r.address_format)],
                  ...(r.address_local_format
                    ? [["Local", formatAddress(sample(r), r.address_local_format)] as [string, string]]
                    : []),
                ]}
              />
            </FactBox>
          </FactBoxPane>
        )
      }
    />
  );
}
