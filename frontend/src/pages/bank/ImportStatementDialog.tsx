import { useEffect, useRef, useState } from "react";
import {
  Button,
  Dialog,
  DialogActions,
  DialogBody,
  DialogContent,
  DialogSurface,
  DialogTitle,
  MessageBar,
  MessageBarBody,
  Text,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import { DocumentArrowUpRegular } from "@fluentui/react-icons";
import {
  bankApi,
  type CsvDateFormat,
  type CsvDecimalSeparator,
  type CsvImportConfig,
  type CsvSeparator,
  type ParsedStatement,
  type ParsedStatementLine,
  type StatementFormat,
} from "../../api/bank";
import { setupApi } from "../../api/setup";
import { scaleOfCurrency } from "../../lib/decimal";
import { amount, currencyScale, date, parseDecimal } from "../../lib/format";
import { useLoad } from "../../lib/useLoad";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { ChoiceField, FieldGrid, SwitchField, TextField } from "../../templates/parts/Field";

const useStyles = makeStyles({
  surface: { maxWidth: "1000px", width: "90vw" },
  body: { display: "grid", rowGap: tokens.spacingVerticalM },
  file: {
    display: "flex",
    alignItems: "center",
    columnGap: tokens.spacingHorizontalM,
  },
  hidden: { display: "none" },
  bad: { color: tokens.colorPaletteRedForeground1 },
});

const FORMATS: { value: StatementFormat; text: string }[] = [
  { value: "csv", text: "CSV" },
  { value: "mt940", text: "MT940" },
  { value: "camt053", text: "CAMT.053" },
  { value: "ofx", text: "OFX" },
];
const SEPARATORS: { value: CsvSeparator; text: string }[] = [
  { value: "comma", text: "Comma" },
  { value: "semicolon", text: "Semicolon" },
  { value: "tab", text: "Tab" },
  { value: "pipe", text: "Pipe" },
];
const DATE_FORMATS: { value: CsvDateFormat; text: string }[] = [
  { value: "auto", text: "Automatic" },
  { value: "iso_ymd", text: "YYYY-MM-DD" },
  { value: "dmy_slash", text: "DD/MM/YYYY" },
  { value: "mdy_slash", text: "MM/DD/YYYY" },
  { value: "ymd_slash", text: "YYYY/MM/DD" },
  { value: "dmy_dash", text: "DD-MM-YYYY" },
  { value: "mdy_dash", text: "MM-DD-YYYY" },
  { value: "dmy_dot", text: "DD.MM.YYYY" },
  { value: "ymd_dot", text: "YYYY.MM.DD" },
  { value: "named_month", text: "DD-MMM-YYYY" },
];
const DECIMALS: { value: CsvDecimalSeparator | ""; text: string }[] = [
  { value: "", text: "Automatic" },
  { value: "point", text: "Point (1,234.56)" },
  { value: "comma", text: "Comma (1.234,56)" },
];

const decimalsOf = (v: string): number => {
  try {
    const d = parseDecimal(v);
    let units = d.units < 0n ? -d.units : d.units;
    let scale = d.scale;
    while (scale > 0 && units % 10n === 0n) {
      units /= 10n;
      scale -= 1;
    }
    return scale;
  } catch {
    return 0;
  }
};

const col = (v: string): number | null => (/^\d+$/.test(v.trim()) && Number(v) > 0 ? Number(v) : null);

export function ImportStatementDialog(props: {
  book: string;
  open: boolean;
  draftNo?: number;
  bankAccountId?: number;
  onImport?: (statement: ParsedStatement) => Promise<string>;
  currency: string;
  onDone: (message: string) => void;
  onClose: () => void;
}) {
  const s = useStyles();
  const input = useRef<HTMLInputElement>(null);
  const [format, setFormat] = useState<StatementFormat>("csv");
  const [fileName, setFileName] = useState("");
  const [content, setContent] = useState("");
  const [separator, setSeparator] = useState<CsvSeparator>("comma");
  const [headerLines, setHeaderLines] = useState("1");
  const [dateCol, setDateCol] = useState("1");
  const [dateFormat, setDateFormat] = useState<CsvDateFormat>("auto");
  const [decimals, setDecimals] = useState<CsvDecimalSeparator | "">("");
  const [descCol, setDescCol] = useState("2");
  const [refCol, setRefCol] = useState("");
  const [amountCol, setAmountCol] = useState("3");
  const [debitCol, setDebitCol] = useState("");
  const [creditCol, setCreditCol] = useState("");
  const [separate, setSeparate] = useState(false);
  const [parsed, setParsed] = useState<ParsedStatement | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [ambiguous, setAmbiguous] = useState<string[] | null>(null);
  const currencies = useLoad(() => setupApi.currencies(props.book).catch(() => null), [props.book]);

  useEffect(() => {
    if (!props.open) return;
    setParsed(null);
    setError(null);
    setAmbiguous(null);
    setContent("");
    setFileName("");
    setDateFormat("auto");
    setDecimals("");
  }, [props.open]);

  // BACKEND-GAP(field): the bank account has no saved statement import setup (BC Bank Statement Import Format),
  // so the CSV settings are sent with every read and Date Format / Decimal Separator go back to Automatic per file.
  const csvConfig = (): CsvImportConfig => ({
    separator,
    header_lines: Number(headerLines) || 0,
    date_column: col(dateCol) ?? 1,
    date_format: dateFormat,
    description_column: col(descCol) ?? 2,
    reference_column: col(refCol),
    related_party_column: null,
    additional_info_column: null,
    amount_columns: separate
      ? {
          separate_debit_credit: {
            debit_column: col(debitCol) ?? 0,
            credit_column: col(creditCol) ?? 0,
            debit_is_outflow: true,
          },
        }
      : { signed: { column: col(amountCol) ?? 3, multiplier: "1" } },
    balance_column: null,
    currency_column: null,
    external_account_no: null,
    default_currency: props.currency || null,
    decimal_separator: decimals === "" ? null : decimals,
  });

  const run = async (what: () => Promise<void>) => {
    setBusy(true);
    setError(null);
    try {
      await what();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };
  const read = (config?: CsvImportConfig) =>
    run(async () => {
      setParsed(null);
      setAmbiguous(null);
      let csv = format === "csv" ? (config ?? csvConfig()) : null;
      if (csv && csv.decimal_separator === null) {
        const seen = decimalEvidence(content, csv);
        if (seen.decided) csv = { ...csv, decimal_separator: seen.decided };
        else if (seen.ambiguous.length > 0) {
          setAmbiguous(seen.ambiguous);
          return;
        }
      }
      setParsed(
        await bankApi.parseStatement(props.book, {
          format,
          content,
          csv_config: csv,
          bank_account_id: props.bankAccountId ?? null,
        }),
      );
    });
  const dateProblem =
    format === "csv" && error !== null && /choose a date format|invalid date|not supported/i.test(error)
      ? "Choose the date format that the file uses. The file is read again."
      : null;
  const decimalProblem =
    format === "csv" && ambiguous !== null
      ? "Choose how the file writes decimals. The file is read again."
      : format === "csv" && error !== null && /decimal separator|decimal point or a decimal comma|one way of writing amounts|not an amount written with/i.test(error)
        ? "Choose how the file writes decimals. The file is read again."
        : null;
  const importLines = () =>
    run(async () => {
      if (!parsed) return;
      if (props.onImport) {
        props.onDone(await props.onImport(parsed));
        return;
      }
      if (props.draftNo === undefined) return;
      const r = await bankApi.importLines(props.book, props.draftNo, {
        statement: parsed,
        deduplicate: true,
      });
      props.onDone(`${r.imported_count} line(s) imported, ${r.skipped_duplicates} already there.`);
    });

  const statementCurrency = parsed?.currency || props.currency;
  const scale = scaleOfCurrency(currencies.data, statementCurrency) ?? currencyScale(statementCurrency) ?? 2;
  const tooPrecise = (l: ParsedStatementLine) => decimalsOf(l.signed_amount) > scale;
  const preciseLines = (parsed?.lines ?? []).filter(tooPrecise);
  const precisionProblem =
    preciseLines.length === 0
      ? null
      : `${preciseLines
          .slice(0, 5)
          .map((l) => `Statement line ${l.line_no} has amount ${l.signed_amount}`)
          .join(
            "; ",
          )}${preciseLines.length > 5 ? ` and ${preciseLines.length - 5} more` : ""}. ${statementCurrency || "The currency"} allows ${scale === 0 ? "no decimal places" : `${scale} decimal places`}. Choose the decimal separator the file uses, or correct the file, then read it again.`;
  const lineNoHint =
    error !== null && /at line \d+/i.test(error)
      ? "The line number counts every line of the file, header lines included."
      : error !== null && /statement line \d+/i.test(error)
        ? "The statement line number is the Statement Line No. in the preview below."
        : null;

  const columns: Column<ParsedStatementLine>[] = [
    {
      id: "no",
      header: "Statement Line No.",
      width: 80,
      align: "end",
      render: (l) => String(l.line_no),
    },
    {
      id: "date",
      header: "Transaction Date",
      width: 110,
      render: (l) => date(l.transaction_date),
    },
    {
      id: "ref",
      header: "Document No.",
      width: 110,
      render: (l) => l.reference,
    },
    {
      id: "desc",
      header: "Description",
      width: 260,
      render: (l) => l.description,
    },
    {
      id: "amount",
      header: "Statement Amount",
      width: 120,
      align: "end",
      render: (l) =>
        tooPrecise(l) ? (
          <Text className={s.bad}>{amount(l.signed_amount)}</Text>
        ) : (
          amount(l.signed_amount, statementCurrency)
        ),
    },
  ];

  return (
    <Dialog open={props.open} onOpenChange={(_, v) => !v.open && props.onClose()}>
      <DialogSurface className={s.surface}>
        <DialogBody>
          <DialogTitle>Import Bank Statement</DialogTitle>
          <DialogContent className={s.body}>
            {error && (
              <MessageBar intent="error" layout="multiline">
                <MessageBarBody>
                  {error}
                  {lineNoHint && <div>{lineNoHint}</div>}
                </MessageBarBody>
              </MessageBar>
            )}
            {ambiguous && (
              <MessageBar intent="warning" layout="multiline">
                <MessageBarBody>
                  {`The file has ${ambiguous.length === 1 ? "an amount" : "amounts"} such as ${ambiguous.slice(0, 3).join(", ")}, and nothing else in the file shows whether ${ambiguous[0].includes(".") ? "the point" : "the comma"} is a decimal separator or a thousands separator. ${ambiguous[0]} could be ${ambiguous[0].replace(/[^\d.,]/g, "").replace(",", ".")} or ${ambiguous[0].replace(/[^\d]/g, "")}. Choose the Decimal Separator the file uses; the file is then read again.`}
                </MessageBarBody>
              </MessageBar>
            )}
            {precisionProblem && (
              <MessageBar intent="error" layout="multiline">
                <MessageBarBody>{precisionProblem}</MessageBarBody>
              </MessageBar>
            )}
            {fileName !== "" && content.trim() === "" && (
              <MessageBar intent="warning">
                <MessageBarBody>{`The file ${fileName} is empty. Choose a bank statement file that has statement lines.`}</MessageBarBody>
              </MessageBar>
            )}
            {parsed && parsed.lines.length === 0 && (
              <MessageBar intent="warning">
                <MessageBarBody>
                  {format === "csv"
                    ? `There are no statement lines in ${fileName}. Check that the file has data rows below the header, and check Header Lines and the column numbers.`
                    : `There are no statement lines in ${fileName}.`}
                </MessageBarBody>
              </MessageBar>
            )}
            <div className={s.file}>
              <input
                ref={input}
                className={s.hidden}
                type="file"
                accept=".csv,.txt,.sta,.mt940,.xml,.ofx,.qfx"
                onChange={(e) => {
                  const f = e.target.files?.[0];
                  if (!f) return;
                  setFileName(f.name);
                  setParsed(null);
                  setError(null);
                  setDateFormat("auto");
                  setDecimals("");
                  setAmbiguous(null);
                  e.target.value = "";
                  void f.text().then((text) => {
                    setContent(text);
                    const guess = guessColumns(text);
                    if (!guess) return;
                    setSeparator(guess.separator);
                    setHeaderLines("1");
                    if (guess.date) setDateCol(guess.date);
                    if (guess.description) setDescCol(guess.description);
                    setRefCol(guess.reference ?? "");
                    if (guess.amount) {
                      setSeparate(false);
                      setAmountCol(guess.amount);
                    } else if (guess.debit && guess.credit) {
                      setSeparate(true);
                      setDebitCol(guess.debit);
                      setCreditCol(guess.credit);
                    }
                  });
                }}
              />
              <Button icon={<DocumentArrowUpRegular />} onClick={() => input.current?.click()}>
                Choose File...
              </Button>
              <Text>{fileName}</Text>
            </div>
            <FieldGrid
              left={
                <>
                  <ChoiceField
                    label="Format"
                    value={format}
                    choices={FORMATS}
                    onChange={(v) => {
                      setFormat(v as StatementFormat);
                      setParsed(null);
                    }}
                  />
                  {format === "csv" && (
                    <>
                      <ChoiceField
                        label="Column Separator"
                        value={separator}
                        choices={SEPARATORS}
                        onChange={(v) => setSeparator(v as CsvSeparator)}
                      />
                      <TextField label="Header Lines" value={headerLines} onChange={setHeaderLines} number />
                      <ChoiceField
                        label="Date Format"
                        value={dateFormat}
                        choices={DATE_FORMATS}
                        problem={dateProblem}
                        onChange={(v) => {
                          setDateFormat(v as CsvDateFormat);
                          if (content.trim() !== "")
                            void read({
                              ...csvConfig(),
                              date_format: v as CsvDateFormat,
                            });
                        }}
                      />
                      <ChoiceField
                        label="Decimal Separator"
                        value={decimals}
                        choices={DECIMALS}
                        problem={decimalProblem}
                        onChange={(v) => {
                          const next = v as CsvDecimalSeparator | "";
                          setDecimals(next);
                          if (content.trim() !== "")
                            void read({
                              ...csvConfig(),
                              decimal_separator: next === "" ? null : next,
                            });
                        }}
                      />
                    </>
                  )}
                </>
              }
              right={
                format === "csv" && (
                  <>
                    <TextField label="Date Column" value={dateCol} onChange={setDateCol} number />
                    <TextField label="Description Column" value={descCol} onChange={setDescCol} number />
                    <TextField label="Document No. Column" value={refCol} onChange={setRefCol} number />
                    <SwitchField label="Separate Debit and Credit" checked={separate} onChange={setSeparate} />
                    {separate ? (
                      <>
                        <TextField label="Debit Column" value={debitCol} onChange={setDebitCol} number />
                        <TextField label="Credit Column" value={creditCol} onChange={setCreditCol} number />
                      </>
                    ) : (
                      <TextField label="Amount Column" value={amountCol} onChange={setAmountCol} number />
                    )}
                  </>
                )
              }
            />
            {parsed && parsed.lines.length > 0 && (
              <DataTable label="Statement lines" rows={parsed.lines} columns={columns} rowKey={(l) => l.line_no} />
            )}
          </DialogContent>
          <DialogActions>
            <Button disabled={busy || content === ""} onClick={() => void read()}>
              Read File
            </Button>
            <Button
              appearance="primary"
              disabled={busy || !parsed || parsed.lines.length === 0 || precisionProblem !== null}
              onClick={() => void importLines()}
            >
              Import
            </Button>
            <Button disabled={busy} onClick={props.onClose}>
              Cancel
            </Button>
          </DialogActions>
        </DialogBody>
      </DialogSurface>
    </Dialog>
  );
}

const SEPARATOR_CHARS: [CsvSeparator, string][] = [
  ["comma", ","],
  ["semicolon", ";"],
  ["tab", "\t"],
  ["pipe", "|"],
];

function guessColumns(text: string) {
  const first = text.split(/\r?\n/).find((l) => l.trim() !== "");
  if (!first) return null;
  const count = (ch: string) => first.split(ch).length - 1;
  const [separator, ch] = SEPARATOR_CHARS.reduce((best, c) => (count(c[1]) > count(best[1]) ? c : best), SEPARATOR_CHARS[0]);
  const cells = first.split(ch).map((c) => c.trim().replace(/^"|"$/g, "").trim().toLowerCase());
  const taken = new Set<number>();
  const find = (re: RegExp) => {
    const i = cells.findIndex((c, idx) => !taken.has(idx) && re.test(c));
    if (i < 0) return null;
    taken.add(i);
    return String(i + 1);
  };
  const amount = find(/amount|\bamt\b/);
  const debit = amount ? null : find(/debit|withdraw|money out|paid out/);
  const credit = amount ? null : find(/credit|deposit|money in|paid in/);
  const date = find(/date/);
  if (!date && !amount && !(debit && credit)) return null;
  const description = find(/desc|memo|narrat|detail|particular|payee|text/);
  const reference = find(/ref|doc|cheque|check|^no\.?$|number/);
  return { separator, date, amount, debit, credit, description, reference };
}

function splitCells(line: string, ch: string): string[] {
  const out: string[] = [];
  let cur = "";
  let quoted = false;
  for (let i = 0; i < line.length; i++) {
    const c = line[i];
    if (c === '"') {
      if (quoted && line[i + 1] === '"') {
        cur += '"';
        i++;
      } else quoted = !quoted;
    } else if (c === ch && !quoted) {
      out.push(cur);
      cur = "";
    } else cur += c;
  }
  out.push(cur);
  return out;
}

function decimalEvidence(text: string, cfg: CsvImportConfig): { decided: CsvDecimalSeparator | null; ambiguous: string[] } {
  const ch = SEPARATOR_CHARS.find(([k]) => k === cfg.separator)?.[1] ?? ",";
  const cols =
    "signed" in cfg.amount_columns
      ? [cfg.amount_columns.signed.column]
      : [cfg.amount_columns.separate_debit_credit.debit_column, cfg.amount_columns.separate_debit_credit.credit_column];
  const lines = text.split(/\r?\n/).slice(cfg.header_lines).filter((l) => l.trim() !== "");
  let point = false;
  let comma = false;
  const ambiguous: string[] = [];
  for (const line of lines) {
    const cells = splitCells(line, ch);
    for (const c of cols) {
      const raw = (cells[c - 1] ?? "").trim();
      const v = raw.replace(/[^\d.,]/g, "");
      if (!/\d/.test(v)) continue;
      const dots = v.split(".").length - 1;
      const commas = v.split(",").length - 1;
      if (dots > 0 && commas > 0) {
        if (v.lastIndexOf(".") > v.lastIndexOf(",")) point = true;
        else comma = true;
      } else if (dots > 1) comma = true;
      else if (commas > 1) point = true;
      else if (dots === 1) {
        if (/\.\d{3}$/.test(v) && !/^0\./.test(v)) ambiguous.push(raw);
        else point = true;
      } else if (commas === 1) {
        if (/,\d{3}$/.test(v) && !/^0,/.test(v)) ambiguous.push(raw);
        else comma = true;
      }
    }
  }
  if (point !== comma) return { decided: point ? "point" : "comma", ambiguous };
  return { decided: null, ambiguous: point && comma ? [] : ambiguous };
}
