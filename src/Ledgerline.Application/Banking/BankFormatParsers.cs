using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Ledgerline.Domain.Banking;

namespace Ledgerline.Application.Banking;

/// Single normalized bank transaction parsed from any supported statement format.
public sealed class ParsedBankLine
{
    public int LineNo { get; set; }
    public DateTime BookingDate { get; set; }
    public DateTime? ValueDate { get; set; }
    /// Signed amount (+ inflow/credit, - outflow/debit).
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "";
    public string Reference { get; set; } = "";
    public string Counterparty { get; set; } = "";
    public string Description { get; set; } = "";
    public string ExternalId { get; set; } = "";
}

/// Unified parsed bank statement produced by MT940, OFX/QFX, ISO 20022 CAMT.053, or CSV parsers.
public sealed class ParsedBankStatement
{
    public BankStatementFormat Format { get; set; }
    public string ExternalAccountNo { get; set; } = "";
    public string StatementRef { get; set; } = "";
    public string? Currency { get; set; }
    public DateTime? StatementDate { get; set; }
    public decimal? OpeningBalance { get; set; }
    public decimal? ClosingBalance { get; set; }
    public List<ParsedBankLine> Lines { get; set; } = [];
}

/// Pure parsers for SWIFT MT940, OFX/QFX (SGML & XML), ISO 20022 CAMT.053, and flexible bilingual CSV bank statements,
/// plus canonical SHA-256 deduplication fingerprinting.
public static class BankFormatParsers
{
    static readonly string[] KnownCurrencyCodes =
        ["USD", "KHR", "EUR", "GBP", "CNY", "RMB", "THB", "VND", "SGD", "HKD", "AUD", "JPY", "MYR", "IDR", "PHP"];

    static readonly string[] CsvDateFormats =
    [
        "yyyy-MM-dd", "yyyy/MM/dd", "yyyyMMdd", "yyyy.MM.dd",
        "yyyy-M-d", "yyyy/M/d", L.InChinese("Written date format yyyy-M-d"), L.InChinese("Written date format yyyy-MM-dd"),
        "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "d-M-yyyy",
        "MM/dd/yyyy", "M/d/yyyy", "dd-MMM-yyyy", "d-MMM-yyyy", "dd MMM yyyy", "d MMM yyyy",
        "yyyy-MM-dd HH:mm:ss", "yyyy/MM/dd HH:mm:ss"
    ];

    /// Auto-detects the statement format from payload content and optional file name.
    public static BankStatementFormat DetectFormat(string content, string? fileName = null)
    {
        var text = StripBom(content ?? "").TrimStart();
        var upper = text.ToUpperInvariant();

        if (upper.Contains("<OFX>") || upper.Contains("OFXHEADER:") || upper.Contains("<STMTTRN>"))
            return BankStatementFormat.Ofx;

        if (upper.Contains("<BKTOCSTMRSTMT")
            || upper.Contains("CAMT.053")
            || (upper.Contains("<STMT>") && (upper.Contains("<NTRY>") || upper.Contains("<BAL>"))))
            return BankStatementFormat.Camt053;

        if (HasMt940Tags(text))
            return BankStatementFormat.Mt940;

        if (!string.IsNullOrWhiteSpace(fileName))
        {
            var ext = Path.GetExtension(fileName).ToLowerInvariant();
            if (ext is ".sta" or ".mt940" or ".940") return BankStatementFormat.Mt940;
            if (ext is ".ofx" or ".qfx") return BankStatementFormat.Ofx;
            if (ext is ".xml") return BankStatementFormat.Camt053;
            if (ext is ".csv" or ".tsv") return BankStatementFormat.Csv;
        }

        return BankStatementFormat.Csv;
    }

    /// Resolves an explicit format string (or auto-detects when null/blank/"auto").
    public static BankStatementFormat ParseFormat(string? format, string content, string? fileName = null)
    {
        if (string.IsNullOrWhiteSpace(format) || format.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase))
            return DetectFormat(content, fileName);

        return format.Trim().ToLowerInvariant() switch
        {
            "csv" or "tsv" => BankStatementFormat.Csv,
            "mt940" or "swift" or "sta" or "940" => BankStatementFormat.Mt940,
            "ofx" or "qfx" => BankStatementFormat.Ofx,
            "camt053" or "camt.053" or "iso20022" or "xml" => BankStatementFormat.Camt053,
            _ => throw new ArgumentException(L.T("Unsupported bank statement format: {0} (supported: auto / csv / mt940 / ofx / camt053)", format))
        };
    }

    /// Parses a bank statement payload according to the specified format.
    public static ParsedBankStatement Parse(string content, BankStatementFormat format, string? defaultCurrency = null)
    {
        if (string.IsNullOrWhiteSpace(content))
            throw new ArgumentException(L.T("The statement content cannot be empty"));

        var parsed = format switch
        {
            BankStatementFormat.Mt940 => ParseMt940(content),
            BankStatementFormat.Ofx => ParseOfx(content),
            BankStatementFormat.Camt053 => ParseCamt053(content),
            BankStatementFormat.Csv => ParseCsv(content),
            _ => throw new ArgumentException(L.T("Unsupported bank statement format: {0}", format))
        };

        var fallbackCcy = !string.IsNullOrWhiteSpace(parsed.Currency)
            ? parsed.Currency!.Trim().ToUpperInvariant()
            : (defaultCurrency?.Trim().ToUpperInvariant() ?? "");

        parsed.Currency ??= string.IsNullOrEmpty(fallbackCcy) ? null : fallbackCcy;
        foreach (var line in parsed.Lines)
        {
            if (string.IsNullOrWhiteSpace(line.Currency))
                line.Currency = fallbackCcy;
            else
                line.Currency = line.Currency.Trim().ToUpperInvariant();
        }

        return parsed;
    }

    /// Computes canonical SHA-256 deduplication fingerprint:
    /// bankCode|date|amount|currency|externalId|ref|desc
    public static string ComputeFingerprint(
        string bankAccountCode,
        DateTime bookingDate,
        decimal amount,
        string currency,
        string externalId,
        string reference,
        string description)
    {
        var canonical = string.Join('|',
            NormalizeUpper(bankAccountCode),
            bookingDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            NormalizeDecimalString(amount),
            NormalizeUpper(currency),
            NormalizeUpper(externalId),
            NormalizeKeyText(reference),
            NormalizeKeyText(description));

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    // =========================================================================
    // 1. SWIFT MT940 Parser
    // =========================================================================

    sealed record Mt940Field(string Tag, string Value, int LineNum);
    sealed record Mt940Balance(DateTime Date, string Currency, decimal SignedAmount);

    static bool HasMt940Tags(string text)
    {
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r').TrimStart();
            if (TryParseMt940TagPrefix(line, out var tag, out _)
                && tag is "20" or "25" or "60F" or "60M" or "61" or "62F" or "62M")
                return true;
        }
        return false;
    }

    public static ParsedBankStatement ParseMt940(string input)
    {
        var fields = SplitMt940Fields(input);
        if (fields.Count == 0)
            throw new ArgumentException(L.T("MT940 parse failed: no valid SWIFT tag field found"));

        var stmt = new ParsedBankStatement { Format = BankStatementFormat.Mt940 };

        foreach (var f in fields)
        {
            switch (f.Tag)
            {
                case "20":
                    if (string.IsNullOrEmpty(stmt.StatementRef))
                        stmt.StatementRef = f.Value.Trim();
                    break;
                case "28C":
                case "28":
                    var v28 = f.Value.Trim();
                    if (!string.IsNullOrEmpty(v28))
                        stmt.StatementRef = v28;
                    break;
                case "25":
                    stmt.ExternalAccountNo = f.Value.Trim().TrimStart('/');
                    break;
                case "60F":
                case "60M":
                {
                    var bal = ParseMt940Balance(f.Value, f.LineNum);
                    stmt.OpeningBalance ??= bal.SignedAmount;
                    stmt.Currency ??= bal.Currency;
                    stmt.StatementDate ??= bal.Date;
                    break;
                }
                case "61":
                {
                    var line = ParseMt940Line61(f.Value, stmt.Lines.Count + 1, f.LineNum);
                    if (!string.IsNullOrEmpty(stmt.Currency))
                        line.Currency = stmt.Currency!;
                    stmt.Lines.Add(line);
                    break;
                }
                case "86":
                    if (stmt.Lines.Count > 0)
                        AttachMt940Narrative(stmt.Lines[^1], f.Value);
                    break;
                case "62F":
                case "62M":
                {
                    var bal = ParseMt940Balance(f.Value, f.LineNum);
                    stmt.ClosingBalance = bal.SignedAmount;
                    stmt.StatementDate = bal.Date;
                    stmt.Currency ??= bal.Currency;
                    break;
                }
            }
        }

        if (stmt.OpeningBalance == null && stmt.ClosingBalance == null && stmt.Lines.Count == 0)
            throw new ArgumentException(L.T("MT940 parse failed: no opening/closing balance or :61: transaction line found"));

        stmt.StatementDate ??= stmt.Lines.Count > 0 ? stmt.Lines.Max(l => l.BookingDate) : null;
        return stmt;
    }

    static List<Mt940Field> SplitMt940Fields(string input)
    {
        var fields = new List<Mt940Field>();
        var rawLines = StripBom(input).Split('\n');
        for (var i = 0; i < rawLines.Length; i++)
        {
            var line = rawLines[i].TrimEnd('\r');
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed == "-" || trimmed == "-}" || trimmed.StartsWith('{'))
                continue;

            if (TryParseMt940TagPrefix(line, out var tag, out var rest))
            {
                fields.Add(new Mt940Field(tag, rest, i + 1));
            }
            else if (fields.Count > 0)
            {
                var last = fields[^1];
                var appended = string.IsNullOrEmpty(last.Value) ? line : $"{last.Value}\n{line}";
                fields[^1] = last with { Value = appended };
            }
        }
        return fields;
    }

    static bool TryParseMt940TagPrefix(string line, out string tag, out string rest)
    {
        tag = "";
        rest = "";
        if (line.Length < 4 || line[0] != ':') return false;
        var secondColon = line.IndexOf(':', 1);
        if (secondColon < 3 || secondColon > 4) return false;
        var candidate = line[1..secondColon];
        if (!candidate.All(char.IsAsciiLetterOrDigit)) return false;
        tag = candidate.ToUpperInvariant();
        rest = line[(secondColon + 1)..];
        return true;
    }

    static Mt940Balance ParseMt940Balance(string val, int lineNum)
    {
        var s = val.Trim();
        if (s.Length < 11)
            throw new ArgumentException(L.T("MT940 line {0}: the balance field format is too short: {1}", lineNum, s));

        var sign = s[0] switch
        {
            'C' or 'c' => 1m,
            'D' or 'd' => -1m,
            _ => throw new ArgumentException(L.T("MT940 line {0}: invalid debit/credit mark '{1}'", lineNum, s[0]))
        };

        var dateRaw = s[1..7];
        var date = ParseYyMmDd(dateRaw)
            ?? throw new ArgumentException(L.T("MT940 line {0}: invalid balance date '{1}'", lineNum, dateRaw));

        var ccy = s[7..10].Trim().ToUpperInvariant();
        var amtRaw = s[10..];
        var mag = ParseMt940Amount(amtRaw)
            ?? throw new ArgumentException(L.T("MT940 line {0}: invalid balance amount '{1}'", lineNum, amtRaw));

        return new Mt940Balance(date, ccy, mag * sign);
    }

    static decimal? ParseMt940Amount(string raw)
    {
        var clean = raw.Trim().Replace(',', '.');
        if (clean.Length == 0 || !clean.All(c => char.IsAsciiDigit(c) || c == '.'))
            return null;
        return decimal.TryParse(clean, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d)
            ? d
            : null;
    }

    static ParsedBankLine ParseMt940Line61(string val, int lineNo, int lineNum)
    {
        var split = val.Split('\n', 2);
        var first = split[0].Trim();
        var supp = split.Length > 1 ? split[1].Trim() : "";

        if (first.Length < 8)
            throw new ArgumentException(L.T("MT940 line {0}: the :61: field is too short: {1}", lineNum, first));

        var valRaw = first[..6];
        var valueDate = ParseYyMmDd(valRaw)
            ?? throw new ArgumentException(L.T("MT940 line {0}: invalid :61: value date '{1}'", lineNum, valRaw));

        var rest = first[6..];
        DateTime bookingDate;
        if (rest.Length >= 4 && rest[..4].All(char.IsAsciiDigit))
        {
            var mmdd = rest[..4];
            bookingDate = ResolveEntryDate(valueDate, mmdd)
                ?? throw new ArgumentException(L.T("MT940 line {0}: invalid :61: booking date '{1}'", lineNum, mmdd));
            rest = rest[4..];
        }
        else
        {
            bookingDate = valueDate;
        }

        if (!TryParseMt940DcMark(rest, out var sign, out var afterDc))
            throw new ArgumentException(L.T("MT940 line {0}: invalid :61: debit/credit mark '{1}'", lineNum, first));

        var amtEnd = 0;
        while (amtEnd < afterDc.Length && (char.IsAsciiDigit(afterDc[amtEnd]) || afterDc[amtEnd] is ',' or '.'))
            amtEnd++;

        var amtRaw = afterDc[..amtEnd];
        var mag = ParseMt940Amount(amtRaw)
            ?? throw new ArgumentException(L.T("MT940 line {0}: invalid :61: amount '{1}'", lineNum, amtRaw));
        var signedAmount = mag * sign;

        var tail = afterDc[amtEnd..];
        // Skip 4-char SWIFT transaction type identification code (e.g. NTRF, NMSC, FCHG)
        var afterTxCode = tail.Length >= 4 ? tail[4..] : "";
        string custRef;
        string? bankRef = null;
        var sepIdx = afterTxCode.IndexOf("//", StringComparison.Ordinal);
        if (sepIdx >= 0)
        {
            custRef = afterTxCode[..sepIdx].Trim();
            bankRef = afterTxCode[(sepIdx + 2)..].Trim();
        }
        else
        {
            custRef = afterTxCode.Trim();
        }

        var externalId = !string.IsNullOrWhiteSpace(bankRef) && !bankRef.Equals("NONREF", StringComparison.OrdinalIgnoreCase)
            ? bankRef
            : "";
        var reference = custRef.Equals("NONREF", StringComparison.OrdinalIgnoreCase) ? "" : custRef;

        return new ParsedBankLine
        {
            LineNo = lineNo,
            BookingDate = bookingDate,
            ValueDate = valueDate,
            Amount = signedAmount,
            Reference = reference,
            ExternalId = externalId,
            Description = supp
        };
    }

    static bool TryParseMt940DcMark(string rest, out decimal sign, out string after)
    {
        sign = 0;
        after = "";
        if (rest.Length == 0) return false;
        var upper = rest.ToUpperInvariant();
        if (upper.StartsWith("RC", StringComparison.Ordinal))
        {
            sign = -1m;
            after = rest[2..];
        }
        else if (upper.StartsWith("RD", StringComparison.Ordinal))
        {
            sign = 1m;
            after = rest[2..];
        }
        else if (upper[0] == 'C')
        {
            sign = 1m;
            after = rest[1..];
        }
        else if (upper[0] == 'D')
        {
            sign = -1m;
            after = rest[1..];
        }
        else
        {
            return false;
        }

        // Optional single-letter SWIFT funds code (3rd letter of currency)
        if (after.Length > 0 && char.IsAsciiLetter(after[0]))
            after = after[1..];

        return true;
    }

    static DateTime? ResolveEntryDate(DateTime valueDate, string mmdd)
    {
        if (mmdd.Length != 4
            || !int.TryParse(mmdd[..2], NumberStyles.None, CultureInfo.InvariantCulture, out var month)
            || !int.TryParse(mmdd[2..4], NumberStyles.None, CultureInfo.InvariantCulture, out var day))
            return null;

        var year = valueDate.Year;
        if (valueDate.Month == 12 && month == 1) year++;
        else if (valueDate.Month == 1 && month == 12) year--;

        if (month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month))
            return null;

        return new DateTime(year, month, day);
    }

    static void AttachMt940Narrative(ParsedBankLine line, string raw)
    {
        var joined = string.Join(' ',
            raw.Split('\n').Select(l => l.Trim('\r', ' ', '\t')).Where(l => l.Length > 0));
        if (joined.Length == 0) return;

        // Structured /NAME/ and /REMI/ tags
        var name = ExtractSlashTag(joined, "/NAME/");
        if (!string.IsNullOrEmpty(name) && string.IsNullOrEmpty(line.Counterparty))
            line.Counterparty = name;

        var eref = ExtractSlashTag(joined, "/EREF/");
        if (!string.IsNullOrEmpty(eref) && string.IsNullOrEmpty(line.Reference))
            line.Reference = eref;

        var remi = ExtractSlashTag(joined, "/REMI/");
        if (!string.IsNullOrEmpty(remi))
        {
            line.Description = remi;
            return;
        }

        // Structured German SEPA ?32/?33 counterparty and ?20-?29 remittance subfields
        if (joined.Contains("?32", StringComparison.Ordinal) || joined.Contains("?20", StringComparison.Ordinal))
        {
            var sepaName = ExtractSepaSubfields(joined, ["32", "33"]);
            if (!string.IsNullOrEmpty(sepaName) && string.IsNullOrEmpty(line.Counterparty))
                line.Counterparty = sepaName;

            var sepaRemi = ExtractSepaSubfields(joined, ["20", "21", "22", "23", "24", "25", "26", "27", "28", "29"]);
            if (!string.IsNullOrEmpty(sepaRemi))
            {
                line.Description = sepaRemi;
                return;
            }
        }

        line.Description = string.IsNullOrEmpty(line.Description)
            ? joined
            : $"{line.Description} | {joined}";
    }

    static string? ExtractSlashTag(string text, string marker)
    {
        var idx = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return null;
        var start = idx + marker.Length;
        var tail = text[start..];
        var end = tail.IndexOf('/');
        var val = (end >= 0 ? tail[..end] : tail).Trim();
        return val.Length > 0 ? val : null;
    }

    static string ExtractSepaSubfields(string text, string[] codes)
    {
        var parts = new List<string>();
        foreach (var code in codes)
        {
            var marker = "?" + code;
            var idx = text.IndexOf(marker, StringComparison.Ordinal);
            if (idx < 0) continue;
            var start = idx + marker.Length;
            var end = text.IndexOf('?', start);
            var val = (end >= 0 ? text[start..end] : text[start..]).Trim();
            if (val.Length > 0) parts.Add(val);
        }
        return string.Join(' ', parts).Trim();
    }

    // =========================================================================
    // 2. OFX / QFX Parser (SGML 1.x & XML 2.x)
    // =========================================================================

    public static ParsedBankStatement ParseOfx(string input)
    {
        var body = StripBom(input);
        var ofxStart = body.IndexOf("<OFX>", StringComparison.OrdinalIgnoreCase);
        if (ofxStart < 0)
            throw new ArgumentException(L.T("OFX parse failed: the <OFX> root node is missing"));

        var ofx = body[ofxStart..];
        var stmtBlock = OfxFindBlock(ofx, "STMTRS")
            ?? OfxFindBlock(ofx, "CCSTMTRS")
            ?? ofx;

        var currency = OfxLeaf(stmtBlock, "CURDEF")?.ToUpperInvariant();
        var accountNo = OfxLeaf(stmtBlock, "ACCTID") ?? "";

        var lines = new List<ParsedBankLine>();
        foreach (var trn in OfxAllTrnBlocks(stmtBlock))
        {
            var lineNo = lines.Count + 1;
            var dtRaw = OfxLeaf(trn, "DTPOSTED")
                ?? throw new ArgumentException(L.T("OFX transaction {0}: <DTPOSTED> is missing from <STMTTRN>", lineNo));
            var bookingDate = ParseYyyyMmDdPrefix(dtRaw)
                ?? throw new ArgumentException(L.T("OFX transaction {0}: invalid <DTPOSTED> '{1}'", lineNo, dtRaw));

            var amtRaw = OfxLeaf(trn, "TRNAMT")
                ?? throw new ArgumentException(L.T("OFX transaction {0}: <TRNAMT> is missing from <STMTTRN>", lineNo));
            var amount = ParseDecimalAmount(amtRaw)
                ?? throw new ArgumentException(L.T("OFX transaction {0}: invalid <TRNAMT> '{1}'", lineNo, amtRaw));

            var fitid = OfxLeaf(trn, "FITID") ?? "";
            var name = OfxLeaf(trn, "NAME") ?? "";
            var memo = OfxLeaf(trn, "MEMO") ?? "";
            var checkOrRef = OfxLeaf(trn, "CHECKNUM")
                ?? OfxLeaf(trn, "REFNUM")
                ?? fitid;

            var description = (string.IsNullOrEmpty(name), string.IsNullOrEmpty(memo)) switch
            {
                (false, false) when !memo.Equals(name, StringComparison.OrdinalIgnoreCase) => $"{name} - {memo}",
                (false, _) => name,
                (true, false) => memo,
                _ => OfxLeaf(trn, "TRNTYPE") ?? ""
            };

            lines.Add(new ParsedBankLine
            {
                LineNo = lineNo,
                BookingDate = bookingDate,
                ValueDate = null,
                Amount = amount,
                Currency = currency ?? "",
                Reference = checkOrRef,
                Counterparty = name,
                Description = description,
                ExternalId = fitid
            });
        }

        decimal? closingBalance = null;
        DateTime? balDate = null;
        var ledgerBal = OfxFindBlock(stmtBlock, "LEDGERBAL");
        if (ledgerBal != null)
        {
            var balAmtRaw = OfxLeaf(ledgerBal, "BALAMT");
            if (!string.IsNullOrEmpty(balAmtRaw))
            {
                closingBalance = ParseDecimalAmount(balAmtRaw)
                    ?? throw new ArgumentException(L.T("OFX: invalid <BALAMT> '{0}'", balAmtRaw));
            }
            var dtAsOf = OfxLeaf(ledgerBal, "DTASOF");
            if (!string.IsNullOrEmpty(dtAsOf))
                balDate = ParseYyyyMmDdPrefix(dtAsOf);
        }

        if (closingBalance == null && lines.Count == 0)
            throw new ArgumentException(L.T("OFX parse failed: no <STMTTRN> transaction records or <LEDGERBAL> balance found"));

        var linesSum = lines.Sum(l => l.Amount);
        decimal? openingBalance = closingBalance is decimal end ? end - linesSum : null;
        var dtEnd = OfxLeaf(stmtBlock, "DTEND") is { } rawEnd ? ParseYyyyMmDdPrefix(rawEnd) : null;
        var statementDate = balDate ?? dtEnd ?? (lines.Count > 0 ? lines.Max(l => l.BookingDate) : null);

        return new ParsedBankStatement
        {
            Format = BankStatementFormat.Ofx,
            ExternalAccountNo = accountNo,
            Currency = currency,
            StatementDate = statementDate,
            OpeningBalance = openingBalance,
            ClosingBalance = closingBalance,
            Lines = lines
        };
    }

    static string? OfxFindBlock(string text, string tag)
    {
        var open = $"<{tag}>";
        var close = $"</{tag}>";
        var startIdx = text.IndexOf(open, StringComparison.OrdinalIgnoreCase);
        if (startIdx < 0) return null;
        var bodyStart = startIdx + open.Length;
        var endIdx = text.IndexOf(close, bodyStart, StringComparison.OrdinalIgnoreCase);
        return endIdx >= 0 ? text[bodyStart..endIdx] : text[bodyStart..];
    }

    static List<string> OfxAllTrnBlocks(string text)
    {
        var result = new List<string>();
        const string open = "<STMTTRN>";
        const string close = "</STMTTRN>";
        var cursor = 0;

        while (cursor < text.Length)
        {
            var startIdx = text.IndexOf(open, cursor, StringComparison.OrdinalIgnoreCase);
            if (startIdx < 0) break;
            var bodyStart = startIdx + open.Length;

            var closeIdx = text.IndexOf(close, bodyStart, StringComparison.OrdinalIgnoreCase);
            var nextOpenIdx = text.IndexOf(open, bodyStart, StringComparison.OrdinalIgnoreCase);
            var listCloseIdx = text.IndexOf("</BANKTRANLIST>", bodyStart, StringComparison.OrdinalIgnoreCase);

            int bodyEnd;
            int nextCursor;

            if (closeIdx >= 0 && (nextOpenIdx < 0 || closeIdx < nextOpenIdx))
            {
                bodyEnd = closeIdx;
                nextCursor = closeIdx + close.Length;
            }
            else if (nextOpenIdx >= 0)
            {
                bodyEnd = nextOpenIdx;
                nextCursor = nextOpenIdx;
            }
            else if (listCloseIdx >= 0)
            {
                bodyEnd = listCloseIdx;
                nextCursor = listCloseIdx;
            }
            else
            {
                bodyEnd = text.Length;
                nextCursor = text.Length;
            }

            result.Add(text[bodyStart..bodyEnd]);
            cursor = nextCursor;
        }

        return result;
    }

    static string? OfxLeaf(string block, string tag)
    {
        var open = $"<{tag}>";
        var idx = block.IndexOf(open, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return null;
        var start = idx + open.Length;
        var end = block.IndexOfAny(['<', '\r', '\n'], start);
        var raw = end >= 0 ? block[start..end] : block[start..];
        var val = XmlUnescape(raw);
        return val.Length > 0 ? val : null;
    }

    // =========================================================================
    // 3. ISO 20022 CAMT.053 Parser (XML Namespace-Agnostic)
    // =========================================================================

    public static ParsedBankStatement ParseCamt053(string input)
    {
        XDocument doc;
        try
        {
            doc = XDocument.Parse(StripBom(input).Trim(), LoadOptions.None);
        }
        catch (Exception ex)
        {
            throw new ArgumentException(L.T("CAMT.053 XML parse failed: {0}", ex.Message));
        }

        var root = doc.Root ?? throw new ArgumentException(L.T("The CAMT.053 XML has no root element"));
        var stmtElems = DescendantsLocal(root, "Stmt").ToList();
        if (stmtElems.Count == 0)
        {
            // Support direct <Ntry> fragment if wrapped in custom root
            if (!DescendantsLocal(root, "Ntry").Any())
                throw new ArgumentException(L.T("CAMT.053 parse failed: no <Stmt> element found"));
            stmtElems = [root];
        }

        var result = new ParsedBankStatement { Format = BankStatementFormat.Camt053 };

        foreach (var stmtElem in stmtElems)
        {
            if (string.IsNullOrEmpty(result.StatementRef))
                result.StatementRef = DirectChildValue(stmtElem, "Id") ?? "";

            var creDt = DirectChildValue(stmtElem, "CreDtTm") is { } creRaw ? ParseIsoDate(creRaw) : null;

            var acctElem = DirectChild(stmtElem, "Acct");
            if (acctElem != null)
            {
                if (string.IsNullOrEmpty(result.ExternalAccountNo))
                {
                    result.ExternalAccountNo = FirstDescendantValue(acctElem, "IBAN")
                        ?? (DescendantsLocal(acctElem, "Othr").FirstOrDefault() is { } othr
                            ? FirstDescendantValue(othr, "Id")
                            : null)
                        ?? "";
                }
                result.Currency ??= FirstDescendantValue(acctElem, "Ccy")?.ToUpperInvariant();
            }

            DateTime? closingDate = null;
            foreach (var balElem in DirectChildren(stmtElem, "Bal"))
            {
                var code = (FirstDescendantValue(balElem, "Cd") ?? "").ToUpperInvariant();
                var (signedBal, balCcy) = ParseCamtSignedAmount(balElem, 0);
                result.Currency ??= balCcy;

                var dtElem = DirectChild(balElem, "Dt");
                var balDate = dtElem != null ? ParseCamtDateBlock(dtElem) : null;

                if (code is "OPBD" or "PRCD")
                {
                    result.OpeningBalance ??= signedBal;
                }
                else if (code is "CLBD" or "CLAV")
                {
                    result.ClosingBalance = signedBal;
                    if (balDate != null) closingDate = balDate;
                }
            }

            foreach (var ntryElem in DirectChildren(stmtElem, "Ntry"))
            {
                var lineNo = result.Lines.Count + 1;
                var (signedAmount, ntryCcy) = ParseCamtSignedAmount(ntryElem, lineNo);
                result.Currency ??= ntryCcy;

                var bookingDate = DirectChild(ntryElem, "BookgDt") is { } bdt ? ParseCamtDateBlock(bdt) : null;
                var valueDate = DirectChild(ntryElem, "ValDt") is { } vdt ? ParseCamtDateBlock(vdt) : null;
                var effectiveDate = bookingDate ?? valueDate ?? closingDate ?? creDt
                    ?? throw new ArgumentException(L.T("CAMT.053 <Ntry> {0}: <BookgDt> or <ValDt> is missing", lineNo));

                var acctSvcrRef = DirectChildValue(ntryElem, "AcctSvcrRef");
                var ntryRef = DirectChildValue(ntryElem, "NtryRef");
                var addtlInf = DirectChildValue(ntryElem, "AddtlNtryInf") ?? "";

                var txDtls = DescendantsLocal(ntryElem, "TxDtls").FirstOrDefault();
                var endToEnd = txDtls != null ? CleanNotProvided(FirstDescendantValue(txDtls, "EndToEndId")) : null;
                var txId = txDtls != null ? CleanNotProvided(FirstDescendantValue(txDtls, "TxId")) : null;

                var ustrdParts = (txDtls != null ? DescendantsLocal(txDtls, "Ustrd") : DescendantsLocal(ntryElem, "Ustrd"))
                    .Select(e => e.Value.Trim())
                    .Where(s => s.Length > 0)
                    .ToList();
                var ustrd = string.Join(' ', ustrdParts);

                var primaryPartyTag = signedAmount >= 0 ? "Dbtr" : "Cdtr";
                var fallbackPartyTag = signedAmount >= 0 ? "Cdtr" : "Dbtr";
                var partyScope = txDtls ?? ntryElem;
                var counterparty = ExtractCamtPartyName(partyScope, primaryPartyTag)
                    ?? ExtractCamtPartyName(partyScope, fallbackPartyTag)
                    ?? "";

                var reference = endToEnd ?? txId ?? ntryRef ?? "";
                var externalId = CleanNotProvided(acctSvcrRef) ?? txId ?? endToEnd ?? ntryRef ?? "";
                var description = !string.IsNullOrEmpty(ustrd) ? ustrd : addtlInf;

                result.Lines.Add(new ParsedBankLine
                {
                    LineNo = lineNo,
                    BookingDate = effectiveDate,
                    ValueDate = valueDate,
                    Amount = signedAmount,
                    Currency = ntryCcy ?? result.Currency ?? "",
                    Reference = reference,
                    Counterparty = counterparty,
                    Description = description,
                    ExternalId = externalId
                });
            }

            result.StatementDate ??= closingDate
                ?? (result.Lines.Count > 0 ? (DateTime?)result.Lines.Max(l => l.BookingDate) : null)
                ?? creDt;
        }

        return result;
    }

    static (decimal SignedAmount, string? Currency) ParseCamtSignedAmount(XElement container, int lineNo)
    {
        var amtElem = DirectChild(container, "Amt") ?? DescendantsLocal(container, "Amt").FirstOrDefault()
            ?? throw new ArgumentException(L.T("CAMT.053{0}: the <Amt> element is missing", (lineNo > 0 ? L.T(" entry {0}", lineNo) : "")));

        var mag = ParseDecimalAmount(amtElem.Value)
            ?? throw new ArgumentException(L.T("CAMT.053{0}: invalid <Amt> '{1}'", (lineNo > 0 ? L.T(" entry {0}", lineNo) : ""), amtElem.Value.Trim()));

        var ccyAttr = amtElem.Attributes().FirstOrDefault(a => a.Name.LocalName.Equals("Ccy", StringComparison.OrdinalIgnoreCase));
        var ccy = string.IsNullOrWhiteSpace(ccyAttr?.Value) ? null : ccyAttr!.Value.Trim().ToUpperInvariant();

        var ind = (DirectChildValue(container, "CdtDbtInd") ?? FirstDescendantValue(container, "CdtDbtInd") ?? "").ToUpperInvariant();
        var signed = ind switch
        {
            "CRDT" => Math.Abs(mag),
            "DBIT" => -Math.Abs(mag),
            _ => throw new ArgumentException(L.T("CAMT.053{0}: invalid <CdtDbtInd> '{1}' (should be CRDT or DBIT)", (lineNo > 0 ? L.T(" entry {0}", lineNo) : ""), ind))
        };

        return (signed, ccy);
    }

    static DateTime? ParseCamtDateBlock(XElement dateContainer)
    {
        var raw = FirstDescendantValue(dateContainer, "Dt")
            ?? FirstDescendantValue(dateContainer, "DtTm")
            ?? dateContainer.Value.Trim();
        return ParseIsoDate(raw);
    }

    static string? ExtractCamtPartyName(XElement scope, string partyTag)
    {
        var partyElem = DescendantsLocal(scope, partyTag).FirstOrDefault();
        if (partyElem == null) return null;
        return FirstDescendantValue(partyElem, "Nm");
    }

    static string? CleanNotProvided(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim();
        return v.Equals("NOTPROVIDED", StringComparison.OrdinalIgnoreCase) ? null : v;
    }

    static IEnumerable<XElement> DirectChildren(XElement parent, string localName) =>
        parent.Elements().Where(e => e.Name.LocalName.Equals(localName, StringComparison.OrdinalIgnoreCase));

    static XElement? DirectChild(XElement parent, string localName) =>
        DirectChildren(parent, localName).FirstOrDefault();

    static string? DirectChildValue(XElement parent, string localName)
    {
        var v = DirectChild(parent, localName)?.Value.Trim();
        return string.IsNullOrEmpty(v) ? null : v;
    }

    static IEnumerable<XElement> DescendantsLocal(XContainer parent, string localName) =>
        parent.Descendants().Where(e => e.Name.LocalName.Equals(localName, StringComparison.OrdinalIgnoreCase));

    static string? FirstDescendantValue(XContainer parent, string localName)
    {
        var v = DescendantsLocal(parent, localName).FirstOrDefault()?.Value.Trim();
        return string.IsNullOrEmpty(v) ? null : v;
    }

    // =========================================================================
    // 4. Flexible Bilingual CSV Parser
    // =========================================================================

    public static ParsedBankStatement ParseCsv(string input)
    {
        var rawLines = StripBom(input)
            .Split('\n')
            .Select(l => l.TrimEnd('\r'))
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .ToList();

        if (rawLines.Count < 2)
            throw new ArgumentException(L.T("A CSV statement needs at least a header row and one transaction row"));

        var sep = DetectCsvDelimiter(rawLines[0]);
        var headers = SplitCsvLine(rawLines[0], sep)
            .Select(NormalizeHeader)
            .ToList();

        var dateCol = FindHeader(headers, "date", "bookingdate", "transactiondate", "postingdate", "txdate", L.InChinese("Date"), L.InChinese("Transaction date"), L.InChinese("Booking date"), L.InChinese("Credit date"));
        var valueDateCol = FindHeader(headers, "valuedate", L.InChinese("Value date"), L.InChinese("Valuation date"));
        var amountCol = FindHeader(headers, "amount", "signedamount", "amt", L.InChinese("Amount"), L.InChinese("Amount incurred"), L.InChinese("Transaction amount"));
        var debitCol = FindHeader(headers, "debit", "withdrawal", "outflow", "dr", L.InChinese("Debit"), L.InChinese("Expenditure"), L.InChinese("Paid out"), L.InChinese("Expenditure amount"), L.InChinese("Debit amount"));
        var creditCol = FindHeader(headers, "credit", "deposit", "inflow", "cr", L.InChinese("Credit"), L.InChinese("Income"), L.InChinese("Deposited"), L.InChinese("Income amount"), L.InChinese("Credit amount"));
        var currencyCol = FindHeader(headers, "currency", "ccy", "curr", L.InChinese("Currency"), L.InChinese("Currency (alternative name)"));
        var refCol = FindHeader(headers, "reference", "ref", "docno", "checknum", L.InChinese("Reference no."), L.InChinese("Voucher no."), L.InChinese("Receipt slip no."), L.InChinese("Transaction reference no."));
        var extIdCol = FindHeader(headers, "externalid", "fitid", "txid", "transactionid", L.InChinese("Sequence no."), L.InChinese("Bank sequence no."), L.InChinese("Transaction sequence no."));
        var partyCol = FindHeader(headers, "counterparty", "name", "party", "payee", "payer", "relatedparty", L.InChinese("Counterparty account name"), L.InChinese("Counterparty name"), L.InChinese("Customer/vendor"), L.InChinese("Counterparty"), L.InChinese("Account holder name"));
        var descCol = FindHeader(headers, "description", "memo", "narrative", "details", "remark", "remarks", L.InChinese("Summary"), L.InChinese("Purpose"), L.InChinese("Remark"), L.InChinese("Postscript"), L.InChinese("Transaction summary"));
        var balCol = FindHeader(headers, "balance", "runningbalance", "endingbalance", L.InChinese("Balance"), L.InChinese("Account balance"));

        if (dateCol < 0)
            throw new ArgumentException(L.T("The CSV header has no date column (e.g. Date / Transaction date)"));
        if (amountCol < 0 && debitCol < 0 && creditCol < 0)
            throw new ArgumentException(L.T("The CSV header has no amount column (e.g. Amount, or Debit + Credit)"));

        var lines = new List<ParsedBankLine>();
        string? statementCurrency = null;
        (decimal Bal, decimal Amt)? firstBalance = null;
        decimal? lastBalance = null;

        for (var i = 1; i < rawLines.Count; i++)
        {
            var lineNum = i + 1;
            var cells = SplitCsvLine(rawLines[i], sep);
            if (cells.All(string.IsNullOrWhiteSpace)) continue;

            var dateRaw = CellAt(cells, dateCol);
            var bookingDate = ParseFlexibleDate(dateRaw)
                ?? throw new ArgumentException(L.T("CSV line {0}: invalid date '{1}'", lineNum, dateRaw));

            DateTime? valueDate = null;
            if (valueDateCol >= 0)
            {
                var vdRaw = CellAt(cells, valueDateCol);
                if (!string.IsNullOrWhiteSpace(vdRaw))
                    valueDate = ParseFlexibleDate(vdRaw);
            }

            decimal signedAmount;
            if (amountCol >= 0)
            {
                var amtRaw = CellAt(cells, amountCol);
                signedAmount = ParseDecimalAmount(amtRaw)
                    ?? throw new ArgumentException(L.T("CSV line {0}: invalid amount '{1}'", lineNum, amtRaw));
            }
            else
            {
                var debitRaw = CellAt(cells, debitCol);
                var creditRaw = CellAt(cells, creditCol);
                var debit = ParseDecimalAmount(debitRaw)
                    ?? throw new ArgumentException(L.T("CSV line {0}: invalid debit/expenditure amount '{1}'", lineNum, debitRaw));
                var credit = ParseDecimalAmount(creditRaw)
                    ?? throw new ArgumentException(L.T("CSV line {0}: invalid credit/income amount '{1}'", lineNum, creditRaw));
                // Standard bank statement convention: credit = inflow (+), debit = outflow (-)
                signedAmount = Math.Abs(credit) - Math.Abs(debit);
            }

            var lineCcy = CellAt(cells, currencyCol).ToUpperInvariant();
            if (!string.IsNullOrEmpty(lineCcy) && statementCurrency == null)
                statementCurrency = lineCcy;

            if (balCol >= 0)
            {
                var balRaw = CellAt(cells, balCol);
                if (!string.IsNullOrWhiteSpace(balRaw))
                {
                    var bal = ParseDecimalAmount(balRaw)
                        ?? throw new ArgumentException(L.T("CSV line {0}: invalid balance '{1}'", lineNum, balRaw));
                    firstBalance ??= (bal, signedAmount);
                    lastBalance = bal;
                }
            }

            lines.Add(new ParsedBankLine
            {
                LineNo = lines.Count + 1,
                BookingDate = bookingDate,
                ValueDate = valueDate,
                Amount = signedAmount,
                Currency = lineCcy,
                Reference = CellAt(cells, refCol),
                Counterparty = CellAt(cells, partyCol),
                Description = CellAt(cells, descCol),
                ExternalId = CellAt(cells, extIdCol)
            });
        }

        decimal? openingBalance = firstBalance is { } fb ? fb.Bal - fb.Amt : null;
        var statementDate = lines.Count > 0 ? lines.Max(l => l.BookingDate) : (DateTime?)null;

        return new ParsedBankStatement
        {
            Format = BankStatementFormat.Csv,
            Currency = statementCurrency,
            StatementDate = statementDate,
            OpeningBalance = openingBalance,
            ClosingBalance = lastBalance,
            Lines = lines
        };
    }

    static char DetectCsvDelimiter(string headerLine)
    {
        char[] candidates = [',', ';', '\t', '|'];
        char best = ',';
        var bestCount = -1;
        foreach (var sep in candidates)
        {
            var count = CountUnquoted(headerLine, sep);
            if (count > bestCount)
            {
                bestCount = count;
                best = sep;
            }
        }
        return bestCount > 0 ? best : ',';
    }

    static int CountUnquoted(string line, char target)
    {
        var count = 0;
        var inQuotes = false;
        foreach (var c in line)
        {
            if (c == '"') inQuotes = !inQuotes;
            else if (c == target && !inQuotes) count++;
        }
        return count;
    }

    static List<string> SplitCsvLine(string line, char sep)
    {
        var cells = new List<string>();
        var sb = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    sb.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (c == sep && !inQuotes)
            {
                cells.Add(sb.ToString().Trim());
                sb.Clear();
            }
            else
            {
                sb.Append(c);
            }
        }
        cells.Add(sb.ToString().Trim());
        return cells;
    }

    static string NormalizeHeader(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        foreach (var c in raw.Trim())
        {
            if (c is ' ' or '_' or '-' or '\t' or '"' or '\'') continue;
            sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    static int FindHeader(List<string> headers, params string[] aliases)
    {
        foreach (var alias in aliases)
        {
            var idx = headers.IndexOf(alias);
            if (idx >= 0) return idx;
        }
        return -1;
    }

    static string CellAt(List<string> cells, int idx) =>
        idx >= 0 && idx < cells.Count ? cells[idx].Trim() : "";

    // =========================================================================
    // Shared Parsing & Normalization Helpers
    // =========================================================================

    static string StripBom(string input) =>
        input.Length > 0 && input[0] == '\uFEFF' ? input[1..] : input;

    static DateTime? ParseYyMmDd(string raw)
    {
        if (raw.Length != 6 || !raw.All(char.IsAsciiDigit)) return null;
        var yy = int.Parse(raw[..2], CultureInfo.InvariantCulture);
        var mm = int.Parse(raw[2..4], CultureInfo.InvariantCulture);
        var dd = int.Parse(raw[4..6], CultureInfo.InvariantCulture);
        var year = yy >= 80 ? 1900 + yy : 2000 + yy;
        if (mm is < 1 or > 12 || dd < 1 || dd > DateTime.DaysInMonth(year, mm)) return null;
        return new DateTime(year, mm, dd);
    }

    static DateTime? ParseYyyyMmDdPrefix(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.Length < 8) return null;
        var prefix = trimmed[..8];
        if (!prefix.All(char.IsAsciiDigit)) return null;
        var year = int.Parse(prefix[..4], CultureInfo.InvariantCulture);
        var month = int.Parse(prefix[4..6], CultureInfo.InvariantCulture);
        var day = int.Parse(prefix[6..8], CultureInfo.InvariantCulture);
        if (month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month)) return null;
        return new DateTime(year, month, day);
    }

    static DateTime? ParseIsoDate(string raw)
    {
        var s = raw.Trim();
        if (s.Length >= 10 && DateTime.TryParseExact(s[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            return d;
        return ParseFlexibleDate(s);
    }

    static DateTime? ParseFlexibleDate(string raw)
    {
        var s = raw.Trim();
        if (s.Length == 0) return null;
        if (DateTime.TryParseExact(s, CsvDateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var exact))
            return exact.Date;
        if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var parsed))
            return parsed.Date;
        return null;
    }

    /// Parses hardened bank statement decimals (currency symbols, ISO prefixes/suffixes,
    /// parenthesized negatives, thousands separators, dash placeholders, and EU comma decimals).
    public static decimal? ParseDecimalAmount(string raw)
    {
        var s = raw.Trim().Trim('\u00A0').Trim();
        if (s.Length == 0 || s is "-" or "—" or "–")
            return 0m;

        var neg = false;
        if (s.StartsWith('(') && s.EndsWith(')') && s.Length >= 2)
        {
            neg = true;
            s = s[1..^1].Trim();
        }
        if (s.StartsWith('-')) { neg = !neg; s = s[1..].Trim(); }
        else if (s.StartsWith('+')) { s = s[1..].Trim(); }

        s = StripCurrencyDecorations(s);

        if (s.StartsWith('-')) { neg = !neg; s = s[1..].Trim(); }
        else if (s.StartsWith('+')) { s = s[1..].Trim(); }

        var normalized = NormalizeDecimalSeparators(s);
        if (normalized == null) return null;

        if (!decimal.TryParse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed))
            return null;

        return neg ? -parsed : parsed;
    }

    static string StripCurrencyDecorations(string s)
    {
        char[] symbols = ['$', '€', '£', '¥', '\uFFE5', '៛', ' ', '\u00A0'];
        while (true)
        {
            var before = s;
            s = s.Trim(symbols);
            var upper = s.ToUpperInvariant();
            foreach (var code in KnownCurrencyCodes)
            {
                if (upper.StartsWith(code, StringComparison.Ordinal) && s.Length > code.Length)
                {
                    var rest = s[code.Length..].Trim();
                    if (rest.Length > 0 && (char.IsAsciiDigit(rest[0]) || rest[0] is '+' or '-' or '.' or '$' or '€' or '£' or '¥' or '\uFFE5' or '៛'))
                    {
                        s = rest;
                        break;
                    }
                }
                if (upper.EndsWith(code, StringComparison.Ordinal) && s.Length > code.Length)
                {
                    var rest = s[..^code.Length].Trim();
                    if (rest.Length > 0 && char.IsAsciiDigit(rest[^1]))
                    {
                        s = rest;
                        break;
                    }
                }
            }
            if (s == before) break;
        }
        return s;
    }

    static string? NormalizeDecimalSeparators(string s)
    {
        var compact = new string(s.Where(c => c is not (' ' or '\u00A0')).ToArray());
        if (compact.Length == 0) return null;

        var lastDot = compact.LastIndexOf('.');
        var lastComma = compact.LastIndexOf(',');
        string clean;

        if (lastDot >= 0 && lastComma >= 0 && lastComma > lastDot)
        {
            // European format: 1.234,56
            clean = compact.Replace(".", "").Replace(',', '.');
        }
        else if (lastDot < 0 && lastComma >= 0)
        {
            var afterLen = compact.Length - lastComma - 1;
            var commaCount = compact.Count(c => c == ',');
            clean = commaCount == 1 && afterLen is 1 or 2
                ? compact.Replace(',', '.')
                : compact.Replace(",", "");
        }
        else
        {
            clean = compact.Replace(",", "");
        }

        if (clean.Length == 0 || !clean.All(c => char.IsAsciiDigit(c) || c == '.'))
            return null;

        return clean;
    }

    static string XmlUnescape(string raw)
    {
        var t = raw.Trim();
        if (t.StartsWith("<![CDATA[", StringComparison.Ordinal) && t.EndsWith("]]>", StringComparison.Ordinal))
            t = t[9..^3];

        return t.Replace("&amp;", "&", StringComparison.Ordinal)
            .Replace("&lt;", "<", StringComparison.Ordinal)
            .Replace("&gt;", ">", StringComparison.Ordinal)
            .Replace("&quot;", "\"", StringComparison.Ordinal)
            .Replace("&apos;", "'", StringComparison.Ordinal);
    }

    static string NormalizeUpper(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "" : value.Trim().ToUpperInvariant();

    static string NormalizeKeyText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        return string.Join(' ', raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
    }

    static string NormalizeDecimalString(decimal value)
    {
        if (value == 0m) return "0";
        var s = value.ToString(CultureInfo.InvariantCulture);
        if (s.Contains('.'))
            s = s.TrimEnd('0').TrimEnd('.');
        return s == "-0" ? "0" : s;
    }
}
