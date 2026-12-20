import { useEffect, useMemo, useState } from "react";
import {
  Button,
  Input,
  Select,
  Switch,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import {
  ArrowSwapRegular,
  CheckmarkRegular,
  CurrencyDollarEuroRegular,
  GridRegular,
  ReceiptRegular,
} from "@fluentui/react-icons";
import {
  fmtMoney,
  v4Api,
  type L5AccountType,
  type NativeCurrency,
  type NativeDimension,
  type NativeDimensionValue,
  type NativeTaxCalcPreview,
  type NativeVatPostingSetup,
} from "../api";
import { PopupTemplate, type PopupTabItem } from "../templates";

export type AttrTabKey = "tax" | "dimensions" | "fx";

export interface LineAttributesValue {
  vatDirection: "" | "purchase" | "sales";
  vatBusGroup: string;
  vatProdGroup: string;
  pricesIncludeVat: boolean;
  dimensions: Record<string, string>;
  sourceCurrency: string;
  sourceAmount: string;
  convertedLcyAmount?: string;
}

export interface LineAttributesPopupProps {
  open: boolean;
  onClose: () => void;
  book: string;
  postingDate: string;
  accountType: L5AccountType;
  accountLabel: string;
  currentLcyAmount: number;
  initialTab?: AttrTabKey;
  initialValue: LineAttributesValue;
  taxSetups: NativeVatPostingSetup[];
  dimensions: NativeDimension[];
  dimValuesByCode: Record<string, NativeDimensionValue[]>;
  currencies: NativeCurrency[];
  onApply: (next: LineAttributesValue) => void;
}

const useStyles = makeStyles({
  section: {
    padding: "18px 24px",
    display: "flex",
    flexDirection: "column",
    rowGap: "16px",
  },
  rowGrid: {
    display: "grid",
    gridTemplateColumns: "160px minmax(0, 1fr)",
    alignItems: "center",
    columnGap: "16px",
    rowGap: "12px",
  },
  label: {
    fontSize: "12.5px",
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground2,
  },
  hint: {
    fontSize: "12px",
    color: tokens.colorNeutralForeground3,
  },
  previewBar: {
    marginTop: "6px",
    padding: "12px 16px",
    backgroundColor: "#FAFBFD",
    borderTop: `1px solid ${tokens.colorNeutralStroke2}`,
    borderBottom: `1px solid ${tokens.colorNeutralStroke2}`,
    display: "flex",
    alignItems: "center",
    justifyContent: "space-between",
    fontSize: "13px",
    columnGap: "16px",
    flexWrap: "wrap",
  },
  monoStrong: {
    fontFamily: tokens.fontFamilyMonospace,
    fontVariantNumeric: "tabular-nums",
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground1,
  },
  emptyHint: {
    padding: "32px 24px",
    color: tokens.colorNeutralForeground3,
    fontSize: "13px",
    textAlign: "center",
  },
});

export function LineAttributesPopup(props: LineAttributesPopupProps) {
  const s = useStyles();
  const [tab, setTab] = useState<AttrTabKey>("tax");

  const [vatDir, setVatDir] = useState<"" | "purchase" | "sales">("");
  const [setupKey, setSetupKey] = useState("");
  const [inclVat, setInclVat] = useState(true);
  const [taxPreview, setTaxPreview] = useState<NativeTaxCalcPreview | null>(null);

  const [dims, setDims] = useState<Record<string, string>>({});

  const [srcCcy, setSrcCcy] = useState("");
  const [srcAmt, setSrcAmt] = useState("");
  const [convertedUsd, setConvertedUsd] = useState<string>("");
  const [fxError, setFxError] = useState("");

  useEffect(() => {
    if (!props.open) return;
    setTab(props.initialTab ?? (props.accountType === "gl_account" ? "tax" : "dimensions"));
    const iv = props.initialValue;
    setVatDir(iv.vatDirection);
    setSetupKey(iv.vatBusGroup && iv.vatProdGroup ? `${iv.vatBusGroup}::${iv.vatProdGroup}` : "");
    setInclVat(iv.pricesIncludeVat);
    setDims({ ...iv.dimensions });
    setSrcCcy(iv.sourceCurrency);
    setSrcAmt(iv.sourceAmount);
    setConvertedUsd("");
    setFxError("");
  }, [props.open, props.initialTab, props.accountType, props.initialValue]);

  const activeSetup = useMemo(() => {
    if (!setupKey) return null;
    const [b, p] = setupKey.split("::");
    return props.taxSetups.find((x) => x.bus_group_code === b && x.prod_group_code === p) ?? null;
  }, [setupKey, props.taxSetups]);

  // Live VAT split calculation via backend `/api/v1/tax/calculate`
  useEffect(() => {
    if (!props.open || !vatDir || !activeSetup) {
      setTaxPreview(null);
      return;
    }
    const sampleAmt = props.currentLcyAmount > 0 ? props.currentLcyAmount : 1100;
    let alive = true;
    v4Api
      .calculateTaxPreview(props.book, {
        direction: vatDir,
        bus_group_code: activeSetup.bus_group_code,
        prod_group_code: activeSetup.prod_group_code,
        posting_date: props.postingDate,
        prices_include_vat: inclVat,
        amount: sampleAmt.toFixed(2),
      })
      .then((res) => {
        if (alive) setTaxPreview(res);
      })
      .catch(() => {
        if (alive) setTaxPreview(null);
      });
    return () => {
      alive = false;
    };
  }, [props.open, props.book, props.postingDate, props.currentLcyAmount, vatDir, activeSetup, inclVat]);

  const activeDimCount = Object.values(dims).filter(Boolean).length;
  const hasTax = Boolean(vatDir && activeSetup);
  const hasFx = Boolean(srcCcy && Number(srcAmt) > 0);

  const tabs: PopupTabItem[] = [
    {
      key: "tax",
      label: "Tax (VAT)",
      icon: <ReceiptRegular />,
      count: hasTax ? 1 : undefined,
    },
    {
      key: "dimensions",
      label: "Dimensions",
      icon: <GridRegular />,
      count: activeDimCount > 0 ? activeDimCount : undefined,
    },
    {
      key: "fx",
      label: "Currency (FX)",
      icon: <CurrencyDollarEuroRegular />,
      count: hasFx ? 1 : undefined,
    },
  ];

  const handleConvertFx = async () => {
    const cleaned = srcAmt.replace(/,/g, "").trim();
    if (!srcCcy || !cleaned || Number(cleaned) <= 0) return;
    setFxError("");
    try {
      const res = await v4Api.convertCurrency(props.book, {
        amount: cleaned,
        fromCurrency: srcCcy,
        toCurrency: "USD",
        asOfDate: props.postingDate,
      });
      setConvertedUsd(Number(res.converted_amount).toFixed(2));
    } catch (err) {
      setFxError(err instanceof Error ? err.message : String(err));
    }
  };

  const handleApply = () => {
    const cleanDims: Record<string, string> = {};
    for (const [k, v] of Object.entries(dims)) {
      if (v) cleanDims[k] = v;
    }
    props.onApply({
      vatDirection: hasTax ? vatDir : "",
      vatBusGroup: hasTax && activeSetup ? activeSetup.bus_group_code : "",
      vatProdGroup: hasTax && activeSetup ? activeSetup.prod_group_code : "",
      pricesIncludeVat: inclVat,
      dimensions: cleanDims,
      sourceCurrency: srcCcy.trim(),
      sourceAmount: srcAmt.replace(/,/g, "").trim(),
      convertedLcyAmount: convertedUsd || undefined,
    });
    props.onClose();
  };

  const foreignCurrencies = props.currencies.filter((c) => c.code !== "USD");

  return (
    <PopupTemplate
      open={props.open}
      onClose={props.onClose}
      width="md"
      title="Line Attributes"
      subtitle={props.accountLabel ? `Line: ${props.accountLabel}` : "Configure VAT splitting, dimensions & FX"}
      tabs={tabs}
      activeTab={tab}
      onTabChange={(k) => setTab(k as AttrTabKey)}
      footerLeft={
        <span>
          Active:{" "}
          <strong>
            {[
              hasTax ? `${vatDir === "purchase" ? "Input" : "Output"} VAT (${activeSetup?.prod_group_code})` : null,
              activeDimCount > 0 ? `${activeDimCount} dimension(s)` : null,
              hasFx ? `${srcAmt} ${srcCcy}` : null,
            ]
              .filter(Boolean)
              .join(" · ") || "None"}
          </strong>
        </span>
      }
      primaryAction={{
        label: "Save Attributes",
        icon: <CheckmarkRegular />,
        onClick: handleApply,
      }}
    >
      {tab === "tax" && (
        <div className={s.section}>
          {props.accountType !== "gl_account" ? (
            <div className={s.emptyHint}>
              Line-level automatic VAT extraction applies to direct <strong>G/L Account</strong> expense or revenue
              lines. Subledger lines inherit tax from commercial invoices.
            </div>
          ) : (
            <>
              <div className={s.rowGrid}>
                <span className={s.label}>Tax Direction</span>
                <Select
                  size="small"
                  appearance="underline"
                  value={vatDir}
                  onChange={(_, d) => {
                    const v = d.value as "" | "purchase" | "sales";
                    setVatDir(v);
                    if (v && !setupKey && props.taxSetups.length > 0) {
                      const first = props.taxSetups[0];
                      setSetupKey(`${first.bus_group_code}::${first.prod_group_code}`);
                    }
                  }}
                >
                  <option value="">No Tax (None)</option>
                  <option value="purchase">Input VAT (Purchase / Expense)</option>
                  <option value="sales">Output VAT (Sales / Misc. Income)</option>
                </Select>

                {vatDir && (
                  <>
                    <span className={s.label}>VAT Posting Group</span>
                    <Select
                      size="small"
                      appearance="underline"
                      value={setupKey}
                      onChange={(_, d) => setSetupKey(d.value)}
                    >
                      <option value="">Select VAT Setup…</option>
                      {props.taxSetups.map((st) => (
                        <option
                          key={`${st.bus_group_code}::${st.prod_group_code}`}
                          value={`${st.bus_group_code}::${st.prod_group_code}`}
                        >
                          {st.bus_group_code} × {st.prod_group_code} — {st.description || st.vat_identifier}
                        </option>
                      ))}
                    </Select>

                    <span className={s.label}>Tax Calculation</span>
                    <Switch
                      label={
                        inclVat
                          ? "Tax-inclusive line amount (auto-extract VAT)"
                          : "Tax-exclusive line amount"
                      }
                      checked={inclVat}
                      onChange={(_, d) => setInclVat(d.checked)}
                    />
                  </>
                )}
              </div>

              {taxPreview && vatDir && (
                <div className={s.previewBar}>
                  <span>
                    {props.currentLcyAmount > 0 ? "Live Line Split:" : "Sample Split ($1,100.00):"}
                  </span>
                  <span>
                    Net Base: <span className={s.monoStrong}>{fmtMoney(taxPreview.total_net)} USD</span>
                  </span>
                  <span>
                    VAT Entry: <span className={s.monoStrong}>{fmtMoney(taxPreview.total_tax)} USD</span>
                  </span>
                  <span>
                    Gross: <span className={s.monoStrong}>{fmtMoney(taxPreview.total_gross)} USD</span>
                  </span>
                </div>
              )}
            </>
          )}
        </div>
      )}

      {tab === "dimensions" && (
        <div className={s.section}>
          {props.dimensions.length === 0 ? (
            <div className={s.emptyHint}>No active dimensions configured in this book.</div>
          ) : (
            <div className={s.rowGrid}>
              {props.dimensions.map((dim) => {
                const vals = props.dimValuesByCode[dim.code] ?? [];
                return (
                  <div key={dim.code} style={{ display: "contents" }}>
                    <span className={s.label}>
                      {dim.name} ({dim.code})
                    </span>
                    <Select
                      size="small"
                      appearance="underline"
                      value={dims[dim.code] ?? ""}
                      onChange={(_, d) => setDims((prev) => ({ ...prev, [dim.code]: d.value }))}
                    >
                      <option value="">— None —</option>
                      {vals.map((v) => (
                        <option key={v.code} value={v.code}>
                          {v.code} · {v.name}
                        </option>
                      ))}
                    </Select>
                  </div>
                );
              })}
            </div>
          )}
        </div>
      )}

      {tab === "fx" && (
        <div className={s.section}>
          <div className={s.rowGrid}>
            <span className={s.label}>Source Currency</span>
            <Select
              size="small"
              appearance="underline"
              value={srcCcy}
              onChange={(_, d) => {
                setSrcCcy(d.value);
                setConvertedUsd("");
              }}
            >
              <option value="">Base Currency Only (USD)</option>
              {foreignCurrencies.map((c) => (
                <option key={c.code} value={c.code}>
                  {c.code} — {c.name}
                </option>
              ))}
            </Select>

            {srcCcy && (
              <>
                <span className={s.label}>Foreign Amount ({srcCcy})</span>
                <div style={{ display: "flex", alignItems: "center", columnGap: "10px" }}>
                  <Input
                    size="small"
                    appearance="underline"
                    placeholder={`Enter ${srcCcy} amount`}
                    value={srcAmt}
                    onChange={(_, d) => setSrcAmt(d.value)}
                    style={{ width: "180px", fontFamily: tokens.fontFamilyMonospace }}
                  />
                  <Button
                    size="small"
                    appearance="subtle"
                    icon={<ArrowSwapRegular />}
                    onClick={() => void handleConvertFx()}
                  >
                    Convert to USD
                  </Button>
                </div>
              </>
            )}
          </div>

          {convertedUsd && (
            <div className={s.previewBar}>
              <span>Converted at {props.postingDate} rate:</span>
              <span className={s.monoStrong}>{fmtMoney(convertedUsd)} USD (auto-fills line amount on save)</span>
            </div>
          )}
          {fxError && <span style={{ color: "#DC2626", fontSize: "12.5px" }}>{fxError}</span>}
        </div>
      )}
    </PopupTemplate>
  );
}
