import { useRef, useState } from "react";
import { rememberBookTimeZone } from "../../lib/period";
import { useNavigate, useParams } from "react-router-dom";
import {
  Button,
  Dialog,
  DialogActions,
  DialogBody,
  DialogContent,
  DialogSurface,
  DialogTitle,
  Image,
  MessageBar,
  MessageBarBody,
  Tooltip,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import {
  AppsRegular,
  BookRegular,
  DeleteRegular,
  DocumentPrintRegular,
  GlobeRegular,
  ImageAddRegular,
  MoneyRegular,
  NumberSymbolRegular,
  SettingsRegular,
  TagRegular,
} from "@fluentui/react-icons";
import { inventoryApi } from "../../api/inventory";
import { setupApi, type CompanyInfo } from "../../api/setup";
import {
  LANGUAGE_CHOICES,
  TIMEZONE_CHOICES,
  invalidateCompanyCache,
  useEntityTranslations,
} from "../../lib/localLanguage";
import { addressFieldsOf, addressOf, emptyAddress, findRegion, formatAddress, regionLanguage, useRegions } from "../../lib/address";
import { ADDRESS_FIELDS, type FixedAddress } from "../../api/regions";
import { addressFieldNodes, localOrder } from "../../templates/parts/AddressFields";
import { useLoad } from "../../lib/useLoad";
import { CardPage } from "../../templates/CardPage";
import { FastTab } from "../../templates/parts/FastTab";
import {
  ChoiceField,
  Field,
  FieldGrid,
  LocalLanguageSection,
  LocalTextField,
  LookupField,
  TextField,
} from "../../templates/parts/Field";
import type { SaveState } from "../../templates/parts/PageHeader";

const useStyles = makeStyles({
  picture: {
    display: "flex",
    alignItems: "center",
    flexWrap: "wrap",
    columnGap: tokens.spacingHorizontalS,
    rowGap: tokens.spacingVerticalXS,
  },
  logoBtn: {
    padding: "4px",
    border: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke1}`,
    backgroundColor: tokens.colorNeutralBackground1,
    cursor: "pointer",
    display: "inline-flex",
    alignItems: "center",
    justifyContent: "center",
    ":hover": { border: `${tokens.strokeWidthThin} solid ${tokens.colorBrandStroke1}` },
  },
  logo: { maxHeight: "84px", maxWidth: "200px", display: "block" },
  previewImg: { maxWidth: "100%", maxHeight: "70vh", display: "block", margin: "0 auto" },
  file: { display: "none" },
});

const MAX_LOGO_BYTES = 512 * 1024;

function logoDataUri(raw: string | null): string | null {
  if (!raw) return null;
  const s = raw.trim();
  if (!s) return null;
  if (s.startsWith("data:")) return s;
  const mime = s.startsWith("/9j/") ? "image/jpeg" : "image/png";
  return `data:${mime};base64,${s}`;
}

async function readLogoDataUrl(file: File): Promise<string> {
  if (file.type !== "image/png" && file.type !== "image/jpeg") {
    throw new Error("Logo must be a PNG or JPEG image.");
  }
  const readRaw = () =>
    new Promise<string>((resolve, reject) => {
      const reader = new FileReader();
      reader.onload = () => resolve(String(reader.result ?? ""));
      reader.onerror = () => reject(new Error("Could not read image file."));
      reader.readAsDataURL(file);
    });
  if (file.size <= MAX_LOGO_BYTES) return readRaw();

  const bitmap = await createImageBitmap(file);
  try {
    const maxDim = 600;
    const scale = Math.min(1, maxDim / Math.max(bitmap.width, bitmap.height));
    const w = Math.max(1, Math.round(bitmap.width * scale));
    const h = Math.max(1, Math.round(bitmap.height * scale));
    const canvas = document.createElement("canvas");
    canvas.width = w;
    canvas.height = h;
    const ctx = canvas.getContext("2d");
    if (!ctx) throw new Error("Could not process image.");
    ctx.drawImage(bitmap, 0, 0, w, h);
    const mime = file.type === "image/png" ? "image/png" : "image/jpeg";
    let dataUrl = canvas.toDataURL(mime, 0.85);
    if (dataUrl.length * 0.75 > MAX_LOGO_BYTES) {
      dataUrl = canvas.toDataURL("image/jpeg", 0.75);
    }
    if (dataUrl.length * 0.75 > MAX_LOGO_BYTES) {
      throw new Error("Logo image exceeds the 512 KB limit even after resizing.");
    }
    return dataUrl;
  } finally {
    bitmap.close();
  }
}

function legacyParts(a: FixedAddress): Record<string, string> {
  const out: Record<string, string> = {};
  const map: [string, keyof FixedAddress][] = [
    ["street", "address_line1"],
    ["commune", "dependent_locality"],
    ["district", "locality"],
    ["province", "admin_area"],
    ["postal_code", "postal_code"],
  ];
  for (const [k, f] of map) if (a[f].trim()) out[k] = a[f];
  return out;
}

export function CompanyInfoPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const loaded = useLoad(
    () => Promise.all([setupApi.company(book), inventoryApi.locations(book).catch(() => [])]),
    [book],
  );
  const [rec, setRec] = useState<CompanyInfo | null>(null);
  const [save, setSave] = useState<SaveState>("saved");
  const [error, setError] = useState<string | null>(null);
  const [importingLogo, setImportingLogo] = useState(false);
  const [logoPreviewOpen, setLogoPreviewOpen] = useState(false);
  const latest = useRef<CompanyInfo | null>(null);
  const queue = useRef<Promise<void>>(Promise.resolve());
  const timer = useRef<number | undefined>(undefined);
  const file = useRef<HTMLInputElement>(null);
  const [info, locations] = loaded.data ?? [null, []];
  const shown = rec ?? info;

  const regions = useRegions(book);
  const region = findRegion(regions, shown?.country);
  const addrSpecs = addressFieldsOf(region);
  const localLang = regionLanguage(region);
  const tr = useEntityTranslations(book, "company", "company");
  const localName = localLang ? tr.get("company", "name", localLang.tag) : "";
  const localAddr = emptyAddress();
  if (localLang) for (const f of ADDRESS_FIELDS) localAddr[f] = tr.get("company", f, localLang.tag);
  const localRef = useRef<{ name: string; addr: FixedAddress }>({ name: "", addr: emptyAddress() });
  localRef.current = { name: localName, addr: localAddr };
  const setLocal = (field: string, v: string) => {
    if (localLang) tr.set("company", field, localLang.tag, v);
  };

  const update = (next: CompanyInfo, now = false) => {
    setRec(next);
    latest.current = next;
    setSave("saving");
    window.clearTimeout(timer.current);
    timer.current = window.setTimeout(
      () => {
        queue.current = queue.current.then(async () => {
          const c = latest.current;
          if (!c) return;
          try {
            await tr.flush();
            const l = localRef.current;
            const payload: CompanyInfo = {
              ...c,
              local_name: l.name,
              local_address: formatAddress(l.addr),
              local_address_parts: legacyParts(l.addr),
            };
            await setupApi.updateCompany(book, payload);
            invalidateCompanyCache(book);
            if (latest.current === c) setSave("saved");
            setError(null);
          } catch (e) {
            setSave("error");
            setError(e instanceof Error ? e.message : String(e));
          }
        });
      },
      now ? 0 : 600,
    );
  };

  const addr = addressOf(shown);
  const addrNodes = addressFieldNodes({
    specs: addrSpecs,
    value: addr,
    onChange: (f, v) => shown && update({ ...shown, [f]: v }),
  });
  const localNodes = localLang
    ? addressFieldNodes({
        specs: localOrder(addrSpecs, region?.address_local_format),
        value: localAddr,
        onChange: setLocal,
        local: localLang,
      })
    : [];
  const localSplit = Math.ceil((localNodes.length + 1) / 2) - 1;

  const field = (key: keyof CompanyInfo, label: string, opts?: { required?: boolean }) =>
    shown && (
      <TextField
        label={label}
        required={opts?.required}
        value={String(shown[key] ?? "")}
        onChange={(v) => update({ ...shown, [key]: v })}
      />
    );

  return (
    <CardPage
      caption="Company Information"
      title={shown?.name || "Company Information"}
      save={save}
      groups={[
        {
          label: "Related",
          actions: [
            {
              label: "General Ledger Setup",
              icon: <BookRegular />,
              onClick: () => navigate(`${bookPath}/settings/gl-setup`),
            },
            {
              label: "No. Series",
              icon: <NumberSymbolRegular />,
              onClick: () => navigate(`${bookPath}/settings/no-series`),
            },
            {
              label: "Currencies",
              icon: <MoneyRegular />,
              onClick: () => navigate(`${bookPath}/settings/currencies`),
            },
            {
              label: "Countries/Regions",
              icon: <GlobeRegular />,
              onClick: () => navigate(`${bookPath}/settings/countries-regions`),
            },
            {
              label: "Reason Codes",
              icon: <TagRegular />,
              onClick: () => navigate(`${bookPath}/settings/reason-codes`),
            },
            {
              label: "Print & Excel Templates",
              icon: <DocumentPrintRegular />,
              onClick: () => navigate(`${bookPath}/settings/templates`),
            },
            {
              label: "Modules",
              icon: <AppsRegular />,
              onClick: () => navigate(`${bookPath}/settings/modules`),
            },
            {
              label: "Manual Setup",
              icon: <SettingsRegular />,
              onClick: () => navigate(`${bookPath}/settings`),
            },
          ],
        },
      ]}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    >
      {(error ?? tr.error) && (
        <MessageBar intent="error">
          <MessageBarBody>{error ?? tr.error}</MessageBarBody>
        </MessageBar>
      )}
      {shown && (
        <>
          <input
            ref={file}
            className={s.file}
            type="file"
            accept="image/png,image/jpeg"
            onChange={(e) => {
              const f = e.target.files?.[0];
              e.target.value = "";
              if (!f || !shown) return;
              setImportingLogo(true);
              setError(null);
              void readLogoDataUrl(f)
                .then((dataUrl) => update({ ...shown, logo_base64: dataUrl }, true))
                .catch((err) => setError(err instanceof Error ? err.message : String(err)))
                .finally(() => setImportingLogo(false));
            }}
          />
          <FastTab
            title="General"
            summary={[shown.name, shown.vat_registration_no, shown.country]}
          >
            <FieldGrid
              left={
                <>
                  {field("name", "Name", { required: true })}
                  {field("name_2", "Name 2")}
                  <LookupField
                    label="Country/Region Code"
                    required
                    listTitle="Countries/Regions"
                    headers={["Code", "Name"]}
                    display="code"
                    options={regions.map((r) => ({ id: r.code, code: r.code, name: r.name, localName: r.native_name }))}
                    value={shown.country.trim().toUpperCase() || null}
                    onPick={(v) => update({ ...shown, country: String(v) }, true)}
                  />
                  {addrNodes}
                </>
              }
              right={
                <>
                  {field("phone_no", "Phone No.")}
                  {field("vat_registration_no", "VAT Registration No.")}
                  {field("registration_no", "Registration No.")}
                  <ChoiceField
                    label="Time Zone"
                    value={shown.time_zone}
                    choices={
                      shown.time_zone && !TIMEZONE_CHOICES.some((c) => c.value === shown.time_zone)
                        ? [...TIMEZONE_CHOICES, { value: shown.time_zone, text: shown.time_zone }]
                        : TIMEZONE_CHOICES
                    }
                    onChange={(v) => {
                      rememberBookTimeZone(book, v);
                      update({ ...shown, time_zone: v }, true);
                    }}
                  />
                  <Field label="Picture">
                    {() => (
                      <div className={s.picture}>
                        {logoDataUri(shown.logo_base64) && (
                          <Tooltip content="Click to preview" relationship="label">
                            <button
                              type="button"
                              className={s.logoBtn}
                              aria-label="Preview logo"
                              onClick={() => setLogoPreviewOpen(true)}
                            >
                              <Image className={s.logo} src={logoDataUri(shown.logo_base64)!} alt="Company logo" />
                            </button>
                          </Tooltip>
                        )}
                        <Button
                          type="button"
                          size="small"
                          icon={<ImageAddRegular />}
                          disabled={importingLogo}
                          onClick={(e) => {
                            e.stopPropagation();
                            file.current?.click();
                          }}
                        >
                          {importingLogo ? "Importing..." : "Import"}
                        </Button>
                        <Button
                          type="button"
                          size="small"
                          icon={<DeleteRegular />}
                          disabled={!shown.logo_base64 || importingLogo}
                          onClick={() => update({ ...shown, logo_base64: null }, true)}
                        >
                          Delete
                        </Button>
                      </div>
                    )}
                  </Field>
                </>
              }
            />
          </FastTab>
          {localLang && (
            <LocalLanguageSection
              lang={localLang}
              summary={[localName, formatAddress(localAddr, region?.address_local_format ?? region?.address_format)]}
            >
              <FieldGrid
                left={
                  <>
                    <LocalTextField label="Name" lang={localLang} value={localName} onChange={(v) => setLocal("name", v)} />
                    {localNodes.slice(0, localSplit)}
                  </>
                }
                right={<>{localNodes.slice(localSplit)}</>}
              />
            </LocalLanguageSection>
          )}
          <FastTab title="Communication" summary={[shown.phone_no, shown.email]}>
            <FieldGrid
              left={
                <>
                  {field("phone_no", "Phone No.")}
                  {field("email", "Email")}
                </>
              }
              right={
                <>
                  {field("home_page", "Home Page")}
                  <ChoiceField
                    label="Language"
                    value={shown.language}
                    choices={
                      shown.language && !LANGUAGE_CHOICES.some((c) => c.value === shown.language)
                        ? [...LANGUAGE_CHOICES, { value: shown.language, text: shown.language }]
                        : LANGUAGE_CHOICES
                    }
                    onChange={(v) => update({ ...shown, language: v }, true)}
                  />
                </>
              }
            />
          </FastTab>
          <FastTab title="Payments" summary={[shown.bank_name, shown.bank_account_no]}>
            <FieldGrid
              left={
                <>
                  {field("bank_name", "Bank Name")}
                  {field("bank_branch_no", "Bank Branch No.")}
                  {field("bank_account_no", "Bank Account No.")}
                </>
              }
              right={
                <>
                  {field("swift_code", "SWIFT Code")}
                  {field("iban", "IBAN")}
                </>
              }
            />
          </FastTab>
          <FastTab title="Shipping">
            <FieldGrid
              left={
                <LookupField
                  label="Location Code"
                  options={locations.map((l) => ({ id: l.id, code: l.code, name: l.name }))}
                  value={shown.default_location}
                  onPick={(v) => update({ ...shown, default_location: Number(v) }, true)}
                  onClear={() => update({ ...shown, default_location: null }, true)}
                />
              }
              right={null}
            />
          </FastTab>
        </>
      )}
      <Dialog open={logoPreviewOpen} onOpenChange={(_, d) => setLogoPreviewOpen(d.open)}>
        <DialogSurface>
          <DialogBody>
            <DialogTitle>Picture</DialogTitle>
            <DialogContent>
              {shown && logoDataUri(shown.logo_base64) && (
                <img className={s.previewImg} src={logoDataUri(shown.logo_base64)!} alt="Company logo" />
              )}
            </DialogContent>
            <DialogActions>
              <Button appearance="secondary" onClick={() => setLogoPreviewOpen(false)}>
                Close
              </Button>
            </DialogActions>
          </DialogBody>
        </DialogSurface>
      </Dialog>
    </CardPage>
  );
}
