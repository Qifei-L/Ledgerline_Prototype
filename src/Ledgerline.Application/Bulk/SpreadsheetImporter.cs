using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Xml.Linq;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;
using Microsoft.Extensions.Configuration;

namespace Ledgerline.Application.Bulk;

/// Batch importer supporting RFC 4180 CSV and Excel SpreadsheetML XML for Accounts, Contacts, Items, ExchangeRates, and OpeningBalances.
/// Only does the technical work: permissions and audit are in the application layer InfraIoApp. Reading a file (Parse) does not touch the ledger; writing to the ledger (Apply) only uses the ledger handed over by the unified entry,
/// It does not fetch the ledger, take locks or save by itself.
public sealed class SpreadsheetImporter : ISpreadsheetImporter
{
    const int MaxPreviewLines = 50;

    public IReadOnlyList<SpreadsheetRow> Parse(string content)
    {
        if (string.IsNullOrWhiteSpace(content))
            throw new ArgumentException(L.T("The import content cannot be empty"));

        var rows = ParseTabularContent(content);
        if (rows.Count == 0)
            throw new ArgumentException(L.T("No data rows were parsed (make sure there is a header row and at least one data row)"));

        return rows.Select(r => new SpreadsheetRow(r.RowNumber, r.Values)).ToList();
    }

    public SpreadsheetImportResult Apply(GlBook gl, ImportEntityKind kind, IReadOnlyList<SpreadsheetRow> rows, bool dryRun)
    {
        var parsed = rows.Select(r => new ParsedRow(r.RowNumber, r.Values)).ToList();
        return kind switch
        {
            ImportEntityKind.Accounts => ImportAccounts(gl, parsed, dryRun),
            ImportEntityKind.Contacts => ImportContacts(gl, parsed, dryRun),
            ImportEntityKind.Items => ImportItems(gl, parsed, dryRun),
            ImportEntityKind.ExchangeRates => ImportExchangeRates(gl, parsed, dryRun),
            ImportEntityKind.OpeningBalances => ImportOpeningBalances(gl, parsed, dryRun),
            _ => throw new ArgumentException(L.T("Unsupported import type: {0}", kind))
        };
    }

    // =========================================================================
    // Entity Importers
    // =========================================================================

    static SpreadsheetImportResult ImportAccounts(GlBook gl, List<ParsedRow> rows, bool dryRun)
    {
        var errors = new List<ImportRowError>();
        var preview = new List<string>();
        var existing = gl.M.Accounts.Select(a => a.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var seenInBatch = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        int valid = 0, imported = 0, skipped = 0;

        foreach (var row in rows)
        {
            var code = row.Get("code", "accountcode", "accountno", "no", L.InChinese("Account code"), L.InChinese("Account number"), L.InChinese("Code"));
            var name = row.Get("name", "accountname", L.InChinese("Account name"), L.InChinese("Name"));
            var type = row.Get("type", "accounttype", L.InChinese("Account type"), L.InChinese("Type"));
            var totaling = row.Get("totaling", L.InChinese("Totaling range"));
            var dept = row.Get("dept", "department", L.InChinese("Department"));
            var project = row.Get("project", L.InChinese("Project"));

            var rowHasError = false;
            if (string.IsNullOrWhiteSpace(code))
            {
                errors.Add(new ImportRowError(row.RowNumber, "Code", L.T("Account code is required")));
                rowHasError = true;
            }
            if (string.IsNullOrWhiteSpace(name))
            {
                errors.Add(new ImportRowError(row.RowNumber, "Name", L.T("Account name is required")));
                rowHasError = true;
            }

            AccType parsedType = AccType.Posting;
            if (!string.IsNullOrWhiteSpace(type) && !TryParseAccType(type, out parsedType))
            {
                errors.Add(new ImportRowError(row.RowNumber, "Type", L.T("Invalid account type: {0} (available: posting / heading / begin-total / end-total / total)", type)));
                rowHasError = true;
            }

            if (rowHasError) continue;

            if (existing.Contains(code!) || !seenInBatch.Add(code!))
            {
                skipped++;
                AddPreview(preview, L.T("Row {0}: [SKIP] Account {1} {2} (already exists or duplicate)", row.RowNumber, code, name));
                continue;
            }

            valid++;
            AddPreview(preview, $"Row {row.RowNumber}: [ADD] Account {code} {name} ({parsedType})");

            if (!dryRun)
            {
                var req = new AccountReq(
                    code!,
                    name!,
                    EmptyToNull(type),
                    EmptyToNull(totaling),
                    EmptyToNull(dept),
                    EmptyToNull(project));
                var created = GlOps.AddAccount(gl.M, req);
                if (!string.IsNullOrWhiteSpace(type) || !string.IsNullOrWhiteSpace(totaling) ||
                    !string.IsNullOrWhiteSpace(dept) || !string.IsNullOrWhiteSpace(project))
                {
                    var info = gl.InfoOf(created.Id);
                    info.Type = parsedType;
                    info.Totaling = totaling ?? "";
                    info.Dept = EmptyToNull(dept);
                    info.Project = EmptyToNull(project);
                }
                existing.Add(created.Code);
                imported++;
            }
        }

        return new SpreadsheetImportResult(
            ImportEntityKind.Accounts, dryRun, rows.Count, valid, imported, skipped, errors, preview);
    }

    static SpreadsheetImportResult ImportContacts(GlBook gl, List<ParsedRow> rows, bool dryRun)
    {
        var errors = new List<ImportRowError>();
        var preview = new List<string>();
        var existingNames = gl.M.Contacts.ScanAll().Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var existingCodes = gl.M.Contacts.ScanAll().Select(c => c.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        int valid = 0, imported = 0, skipped = 0;

        foreach (var row in rows)
        {
            var name = row.Get("name", "contactname", "partyname", L.InChinese("Customer/vendor"), L.InChinese("Customer/vendor name"), L.InChinese("Name"));
            var code = row.Get("code", "contactcode", "no", L.InChinese("Code"), L.InChinese("Number"));
            var customerRaw = row.Get("customer", "iscustomer", L.InChinese("Customer"), L.InChinese("Is customer"));
            var vendorRaw = row.Get("vendor", "isvendor", L.InChinese("Vendor"), L.InChinese("Is vendor"));
            var genBus = row.Get("genbuspostinggroup", "genbus", L.InChinese("Gen. business posting group"));
            var custGrp = row.Get("customerpostinggroup", "customergroup", L.InChinese("Customer posting group"));
            var vendGrp = row.Get("vendorpostinggroup", "vendorgroup", L.InChinese("Vendor posting group"));
            var vatRegNo = row.Get("vatregistrationno", "vatregno", "taxid", L.InChinese("Tax no."), L.InChinese("VAT registration no."));
            var country = row.Get("country", L.InChinese("Country (alias)"));
            var fiscalPos = row.Get("fiscalposition", L.InChinese("Tax mapping rules (alias)"));
            var currency = row.Get("currencycode", "currency", L.InChinese("Currency"));
            var payTerms = row.Get("paymenttermscode", "paymentterms", L.InChinese("Payment terms (alias)"));
            var creditLimitRaw = row.Get("creditlimit", L.InChinese("Credit limit"));
            var email = row.Get("email", L.InChinese("Email address"));
            var phone = row.Get("phone", L.InChinese("Phone"));

            var rowHasError = false;
            if (string.IsNullOrWhiteSpace(name))
            {
                errors.Add(new ImportRowError(row.RowNumber, "Name", L.T("Customer/vendor name is required")));
                rowHasError = true;
            }

            bool? isCustomer = null;
            if (!string.IsNullOrWhiteSpace(customerRaw))
            {
                if (!TryParseBool(customerRaw, out var b))
                {
                    errors.Add(new ImportRowError(row.RowNumber, "Customer", L.T("Cannot parse boolean value: {0}", customerRaw)));
                    rowHasError = true;
                }
                else isCustomer = b;
            }

            bool? isVendor = null;
            if (!string.IsNullOrWhiteSpace(vendorRaw))
            {
                if (!TryParseBool(vendorRaw, out var b))
                {
                    errors.Add(new ImportRowError(row.RowNumber, "Vendor", L.T("Cannot parse boolean value: {0}", vendorRaw)));
                    rowHasError = true;
                }
                else isVendor = b;
            }

            decimal? creditLimit = null;
            if (!string.IsNullOrWhiteSpace(creditLimitRaw))
            {
                if (!TryParseDecimal(creditLimitRaw, out var cl) || cl < 0)
                {
                    errors.Add(new ImportRowError(row.RowNumber, "CreditLimit", L.T("Invalid credit limit: {0}", creditLimitRaw)));
                    rowHasError = true;
                }
                else creditLimit = cl;
            }

            if (!string.IsNullOrWhiteSpace(custGrp) && gl.M.CustomerGroups.All(g => g.Code != custGrp))
            {
                errors.Add(new ImportRowError(row.RowNumber, "CustomerPostingGroup", L.T("Customer posting group not found: {0}", custGrp)));
                rowHasError = true;
            }
            if (!string.IsNullOrWhiteSpace(vendGrp) && gl.M.VendorGroups.All(g => g.Code != vendGrp))
            {
                errors.Add(new ImportRowError(row.RowNumber, "VendorPostingGroup", L.T("Vendor posting group not found: {0}", vendGrp)));
                rowHasError = true;
            }
            if (!string.IsNullOrWhiteSpace(fiscalPos) &&
                gl.M.FiscalPositions.All(f => !f.Code.Equals(fiscalPos, StringComparison.OrdinalIgnoreCase)))
            {
                errors.Add(new ImportRowError(row.RowNumber, "FiscalPosition", L.T("Tax mapping rule not found: {0}", fiscalPos)));
                rowHasError = true;
            }
            if (!string.IsNullOrWhiteSpace(currency) &&
                !currency.Equals(gl.M.Company.Currency, StringComparison.OrdinalIgnoreCase) &&
                gl.M.Currencies.All(c => !c.Code.Equals(currency, StringComparison.OrdinalIgnoreCase)))
            {
                errors.Add(new ImportRowError(row.RowNumber, "CurrencyCode", L.T("Currency not found: {0}", currency)));
                rowHasError = true;
            }
            if (!string.IsNullOrWhiteSpace(payTerms) &&
                gl.M.PaymentTermsList.All(p => !p.Code.Equals(payTerms, StringComparison.OrdinalIgnoreCase)))
            {
                errors.Add(new ImportRowError(row.RowNumber, "PaymentTermsCode", L.T("Payment terms not found: {0}", payTerms)));
                rowHasError = true;
            }

            if (rowHasError) continue;

            if (existingNames.Contains(name!) || !seenNames.Add(name!) ||
                (!string.IsNullOrWhiteSpace(code) && (existingCodes.Contains(code!) || !seenCodes.Add(code!))))
            {
                skipped++;
                AddPreview(preview, L.T("Row {0}: [SKIP] Contact {1} (already exists or duplicate)", row.RowNumber, name));
                continue;
            }

            var normCurrency = !string.IsNullOrWhiteSpace(currency) &&
                               currency.Equals(gl.M.Company.Currency, StringComparison.OrdinalIgnoreCase)
                ? ""
                : EmptyToNull(currency);

            valid++;
            AddPreview(preview, $"Row {row.RowNumber}: [ADD] Contact {code ?? "(auto)"} {name} (Cust={isCustomer ?? (custGrp != null)}, Vend={isVendor ?? (vendGrp != null)})");

            if (!dryRun)
            {
                try
                {
                    var req = new ContactReq(
                        Name: name!,
                        Customer: isCustomer,
                        Vendor: isVendor,
                        GenBusPostingGroup: EmptyToNull(genBus),
                        CustomerPostingGroup: EmptyToNull(custGrp),
                        VendorPostingGroup: EmptyToNull(vendGrp),
                        VatRegistrationNo: EmptyToNull(vatRegNo),
                        Country: EmptyToNull(country),
                        FiscalPosition: EmptyToNull(fiscalPos),
                        CurrencyCode: normCurrency,
                        PaymentTermsCode: EmptyToNull(payTerms),
                        CreditLimit: creditLimit,
                        Code: EmptyToNull(code));
                    var created = GlOps.AddContact(gl.M, req);
                    if (!string.IsNullOrWhiteSpace(email)) created.Email = email.Trim();
                    if (!string.IsNullOrWhiteSpace(phone)) created.Phone = phone.Trim();
                    existingNames.Add(created.Name);
                    existingCodes.Add(created.Code);
                    imported++;
                }
                catch (ArgumentException ex)
                {
                    errors.Add(new ImportRowError(row.RowNumber, "Contact", ex.Message));
                }
            }
        }

        return new SpreadsheetImportResult(
            ImportEntityKind.Contacts, dryRun, rows.Count, valid, imported, skipped, errors, preview);
    }

    static SpreadsheetImportResult ImportItems(GlBook gl, List<ParsedRow> rows, bool dryRun)
    {
        var errors = new List<ImportRowError>();
        var preview = new List<string>();
        var existingNames = gl.M.Items.ScanAll().Select(i => i.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        int valid = 0, imported = 0, skipped = 0;

        foreach (var row in rows)
        {
            var name = row.Get("name", "itemname", L.InChinese("Item name"), L.InChinese("Name"));
            var unit = row.Get("unit", "baseunit", L.InChinese("Unit"), L.InChinese("Base unit of measure (alias)"));
            var type = row.Get("type", "itemtype", L.InChinese("Type"), L.InChinese("Item type"));
            var category = row.Get("category", "itemcategory", L.InChinese("Category (short)"), L.InChinese("Item category (alias)"));
            var costing = row.Get("costingmethod", "costing", L.InChinese("Costing method (alias)"));
            var genProd = row.Get("genprodpostinggroup", "genprod", L.InChinese("Gen. product posting group (alias)"));
            var invGrp = row.Get("inventorypostinggroup", "invgroup", L.InChinese("Inventory posting group (alias)"));
            var priceRaw = row.Get("unitprice", "price", L.InChinese("Unit price (alias)"));
            var stdCostRaw = row.Get("standardcost", "cost", L.InChinese("Standard cost (alias)"));
            var taxesRaw = row.Get("taxes", "tax", L.InChinese("Tax (alias)"));
            var salesTaxesRaw = row.Get("salestaxes", L.InChinese("Sales tax (alias)"));
            var purchaseTaxesRaw = row.Get("purchasetaxes", L.InChinese("Purchase tax (alias)"));

            var rowHasError = false;
            if (string.IsNullOrWhiteSpace(name))
            {
                errors.Add(new ImportRowError(row.RowNumber, "Name", L.T("Item name is required")));
                rowHasError = true;
            }

            decimal? unitPrice = null;
            if (!string.IsNullOrWhiteSpace(priceRaw))
            {
                if (!TryParseDecimal(priceRaw, out var p) || p < 0)
                {
                    errors.Add(new ImportRowError(row.RowNumber, "UnitPrice", L.T("Invalid unit price: {0}", priceRaw)));
                    rowHasError = true;
                }
                else unitPrice = p;
            }

            decimal? stdCost = null;
            if (!string.IsNullOrWhiteSpace(stdCostRaw))
            {
                if (!TryParseDecimal(stdCostRaw, out var c) || c < 0)
                {
                    errors.Add(new ImportRowError(row.RowNumber, "StandardCost", L.T("Invalid standard cost: {0}", stdCostRaw)));
                    rowHasError = true;
                }
                else stdCost = c;
            }

            if (!string.IsNullOrWhiteSpace(category) && gl.M.Categories.All(c => c.Code != category))
            {
                errors.Add(new ImportRowError(row.RowNumber, "Category", L.T("Item category not found: {0}", category)));
                rowHasError = true;
            }

            CostingMethod? costingMethod = null;
            if (!string.IsNullOrWhiteSpace(costing))
            {
                if (CodeEnum.TryParse<CostingMethod>(costing, out var cm)) costingMethod = cm;
                else
                {
                    errors.Add(new ImportRowError(row.RowNumber, "CostingMethod", L.T("Invalid costing method: {0} (average / fifo / standard / specific)", costing)));
                    rowHasError = true;
                }
            }

            ItemType? itemType = null;
            if (!string.IsNullOrWhiteSpace(type))
            {
                if (CodeEnum.TryParse<ItemType>(type, out var it)) itemType = it;
                else
                {
                    errors.Add(new ImportRowError(row.RowNumber, "Type", L.T("Invalid item type: {0} (inventory / service / non-inventory)", type)));
                    rowHasError = true;
                }
            }

            var taxes = SplitList(taxesRaw);
            var salesTaxes = SplitList(salesTaxesRaw);
            var purchaseTaxes = SplitList(purchaseTaxesRaw);
            foreach (var code in (taxes ?? []).Concat(salesTaxes ?? []).Concat(purchaseTaxes ?? []))
            {
                if (gl.M.Taxes.All(t => !t.Code.Equals(code, StringComparison.OrdinalIgnoreCase)))
                {
                    errors.Add(new ImportRowError(row.RowNumber, "Taxes", L.T("Tax type not found: {0}", code)));
                    rowHasError = true;
                }
            }

            if (rowHasError) continue;

            if (existingNames.Contains(name!) || !seenNames.Add(name!))
            {
                skipped++;
                AddPreview(preview, L.T("Row {0}: [SKIP] Item {1} (already exists or duplicate)", row.RowNumber, name));
                continue;
            }

            valid++;
            AddPreview(preview, $"Row {row.RowNumber}: [ADD] Item {name} (Unit={unit ?? L.T("Piece")}, Price={unitPrice?.ToString("0.##") ?? "0"})");

            if (!dryRun)
            {
                try
                {
                    var req = new ItemReq(
                        Name: name!,
                        Unit: EmptyToNull(unit),
                        Category: EmptyToNull(category),
                        CostingMethod: costingMethod,
                        GenProdPostingGroup: EmptyToNull(genProd),
                        InventoryPostingGroup: EmptyToNull(invGrp),
                        Type: itemType,
                        UnitPrice: unitPrice,
                        StandardCost: stdCost,
                        Taxes: taxes,
                        SalesTaxes: salesTaxes,
                        PurchaseTaxes: purchaseTaxes);
                    var created = GlOps.AddItem(gl.M, req);
                    existingNames.Add(created.Name);
                    imported++;
                }
                catch (ArgumentException ex)
                {
                    errors.Add(new ImportRowError(row.RowNumber, "Item", ex.Message));
                }
            }
        }

        return new SpreadsheetImportResult(
            ImportEntityKind.Items, dryRun, rows.Count, valid, imported, skipped, errors, preview);
    }

    static SpreadsheetImportResult ImportExchangeRates(GlBook gl, List<ParsedRow> rows, bool dryRun)
    {
        var errors = new List<ImportRowError>();
        var preview = new List<string>();
        var grouped = new Dictionary<string, List<ExchRateReq>>(StringComparer.OrdinalIgnoreCase);

        int valid = 0, imported = 0, skipped = 0;

        foreach (var row in rows)
        {
            var cur = row.Get("currency", "currencycode", "code", L.InChinese("Currency"), L.InChinese("Currency (alternative name)"))?.ToUpperInvariant();
            var dateRaw = row.Get("startingdate", "date", "effectivedate", L.InChinese("Start date"), L.InChinese("Date"));
            var rateRaw = row.Get("rate", "exchangerate", L.InChinese("Rate"));
            var adjRaw = row.Get("adjustmentrate", "adjrate", L.InChinese("Adjustment rate"));

            var rowHasError = false;
            if (string.IsNullOrWhiteSpace(cur))
            {
                errors.Add(new ImportRowError(row.RowNumber, "Currency", L.T("Currency code is required")));
                rowHasError = true;
            }
            else if (cur.Equals(gl.M.Company.Currency, StringComparison.OrdinalIgnoreCase))
            {
                skipped++;
                AddPreview(preview, L.T("Row {0}: [SKIP] {1} is the local currency", row.RowNumber, cur));
                continue;
            }
            else if (gl.M.Currencies.All(c => !c.Code.Equals(cur, StringComparison.OrdinalIgnoreCase)))
            {
                errors.Add(new ImportRowError(row.RowNumber, "Currency", L.T("The currency has not been set up in the book: {0}", cur)));
                rowHasError = true;
            }

            DateTime startDate = default;
            if (string.IsNullOrWhiteSpace(dateRaw) || !TryParseDate(dateRaw, out startDate))
            {
                errors.Add(new ImportRowError(row.RowNumber, "StartingDate", L.T("Invalid date format: {0}", dateRaw)));
                rowHasError = true;
            }

            decimal rate = 0m;
            if (string.IsNullOrWhiteSpace(rateRaw) || !TryParseDecimal(rateRaw, out rate) || rate <= 0)
            {
                errors.Add(new ImportRowError(row.RowNumber, "Rate", L.T("The exchange rate must be a number greater than 0: {0}", rateRaw)));
                rowHasError = true;
            }

            decimal? adjRate = null;
            if (!string.IsNullOrWhiteSpace(adjRaw))
            {
                if (!TryParseDecimal(adjRaw, out var ar) || ar <= 0)
                {
                    errors.Add(new ImportRowError(row.RowNumber, "AdjustmentRate", L.T("The adjustment exchange rate must be greater than 0: {0}", adjRaw)));
                    rowHasError = true;
                }
                else adjRate = ar;
            }

            if (rowHasError) continue;

            var canonicalCode = gl.M.Currencies.First(c => c.Code.Equals(cur, StringComparison.OrdinalIgnoreCase)).Code;
            if (!grouped.TryGetValue(canonicalCode, out var list))
            {
                list = [];
                grouped[canonicalCode] = list;
            }
            list.Add(new ExchRateReq(startDate.Date, rate, adjRate));
            valid++;
            AddPreview(preview, $"Row {row.RowNumber}: [RATE] {canonicalCode} @ {startDate:yyyy-MM-dd} = {rate:0.######}{(adjRate.HasValue ? $" (adj {adjRate:0.######})" : "")}");
        }

        if (!dryRun && grouped.Count > 0)
        {
            foreach (var (curCode, rateList) in grouped)
            {
                FinanceOps.PutRates(gl.M, curCode, rateList);
                imported += rateList.Count;
            }
        }

        return new SpreadsheetImportResult(
            ImportEntityKind.ExchangeRates, dryRun, rows.Count, valid, imported, skipped, errors, preview);
    }

    static SpreadsheetImportResult ImportOpeningBalances(GlBook gl, List<ParsedRow> rows, bool dryRun)
    {
        var errors = new List<ImportRowError>();
        var preview = new List<string>();
        var lineReqs = new List<LineReq>();
        var dec = Math.Clamp(gl.Company.AmountDecimals, 0, 4);

        DateTime voucherDate = gl.AllowFrom != default ? gl.AllowFrom : gl.WorkDate;
        var dateSpecified = false;
        decimal totalDr = 0m, totalCr = 0m;
        int valid = 0, imported = 0, skipped = 0;

        foreach (var row in rows)
        {
            var accCode = row.Get("account", "accountcode", "code", L.InChinese("Account (alias)"), L.InChinese("Account code"));
            var drRaw = row.Get("debit", "dr", L.InChinese("Debit"), L.InChinese("Debit amount"));
            var crRaw = row.Get("credit", "cr", L.InChinese("Credit"), L.InChinese("Credit amount"));
            var dateRaw = row.Get("date", "postingdate", L.InChinese("Date"), L.InChinese("Posting date (alias)"));
            var memo = row.Get("memo", "description", L.InChinese("Summary")) ?? L.T("Opening balance import");
            var dept = row.Get("dept", "department", L.InChinese("Department"));
            var project = row.Get("project", L.InChinese("Project"));

            var rowHasError = false;
            if (string.IsNullOrWhiteSpace(accCode))
            {
                errors.Add(new ImportRowError(row.RowNumber, "Account", L.T("Account code is required")));
                rowHasError = true;
            }
            else
            {
                var acc = gl.M.Accounts.FirstOrDefault(a => a.Code.Equals(accCode, StringComparison.OrdinalIgnoreCase));
                if (acc == null)
                {
                    errors.Add(new ImportRowError(row.RowNumber, "Account", L.T("Account not found: {0}", accCode)));
                    rowHasError = true;
                }
                else if (gl.InfoOf(acc.Id).Type != AccType.Posting)
                {
                    errors.Add(new ImportRowError(row.RowNumber, "Account", L.T("Account {0} is not a posting account", acc.Code)));
                    rowHasError = true;
                }
                else
                {
                    accCode = acc.Code;
                }
            }

            decimal dr = 0m, cr = 0m;
            if (!string.IsNullOrWhiteSpace(drRaw) && (!TryParseDecimal(drRaw, out dr) || dr < 0))
            {
                errors.Add(new ImportRowError(row.RowNumber, "Debit", L.T("Invalid debit amount: {0}", drRaw)));
                rowHasError = true;
            }
            if (!string.IsNullOrWhiteSpace(crRaw) && (!TryParseDecimal(crRaw, out cr) || cr < 0))
            {
                errors.Add(new ImportRowError(row.RowNumber, "Credit", L.T("Invalid credit amount: {0}", crRaw)));
                rowHasError = true;
            }
            if (!rowHasError && dr > 0 && cr > 0)
            {
                errors.Add(new ImportRowError(row.RowNumber, "Debit/Credit", L.T("A row cannot have both a debit and a credit amount")));
                rowHasError = true;
            }

            if (!string.IsNullOrWhiteSpace(dateRaw))
            {
                if (!TryParseDate(dateRaw, out var parsedDate))
                {
                    errors.Add(new ImportRowError(row.RowNumber, "Date", L.T("Invalid date format: {0}", dateRaw)));
                    rowHasError = true;
                }
                else if (!dateSpecified)
                {
                    voucherDate = parsedDate.Date;
                    dateSpecified = true;
                }
            }

            if (rowHasError) continue;

            dr = Math.Round(dr, dec, MidpointRounding.AwayFromZero);
            cr = Math.Round(cr, dec, MidpointRounding.AwayFromZero);

            if (dr == 0 && cr == 0)
            {
                skipped++;
                AddPreview(preview, L.T("Row {0}: [SKIP] {1} debit and credit are both 0", row.RowNumber, accCode));
                continue;
            }

            totalDr += dr;
            totalCr += cr;
            valid++;
            lineReqs.Add(new LineReq(
                Item: null,
                Qty: 0,
                Price: 0,
                Tax: null,
                Account: accCode,
                Debit: dr,
                Credit: cr,
                Memo: memo,
                Dept: EmptyToNull(dept),
                Project: EmptyToNull(project)));

            AddPreview(preview, $"Row {row.RowNumber}: [OPEN] {accCode} DR {dr:N2} / CR {cr:N2} ({memo})");
        }

        totalDr = Math.Round(totalDr, dec, MidpointRounding.AwayFromZero);
        totalCr = Math.Round(totalCr, dec, MidpointRounding.AwayFromZero);

        if (valid > 0 && totalDr != totalCr)
        {
            errors.Add(new ImportRowError(
                0,
                "Balance",
                L.T("Opening balances are unbalanced: total debit {0:N2} ≠ total credit {1:N2} (difference {2:N2})", totalDr, totalCr, totalDr - totalCr)));
        }

        if (!dryRun && errors.Count == 0 && lineReqs.Count > 0)
        {
            var doc = GlOps.Post(gl, new DocReq(
                Type: "manual",
                Date: voucherDate,
                Contact: null,
                Location: null,
                ToLocation: null,
                Lines: lineReqs));
            imported = lineReqs.Count;
            preview.Insert(0, $"Posted Opening Balance Voucher {doc.No} on {voucherDate:yyyy-MM-dd} (DR={totalDr:N2}, CR={totalCr:N2}, {lineReqs.Count} lines)");
        }
        else if (valid > 0)
        {
            preview.Insert(0, $"Summary ({voucherDate:yyyy-MM-dd}): Total DR={totalDr:N2}, Total CR={totalCr:N2}, Balanced={totalDr == totalCr}");
        }

        return new SpreadsheetImportResult(
            ImportEntityKind.OpeningBalances, dryRun, rows.Count, valid, imported, skipped, errors, preview);
    }

    // =========================================================================
    // CSV (RFC 4180) & Excel SpreadsheetML XML Parsing
    // =========================================================================

    static List<ParsedRow> ParseTabularContent(string raw)
    {
        var cleaned = raw.TrimStart('\uFEFF');
        var trimmed = cleaned.TrimStart();
        var grid = trimmed.StartsWith('<') &&
                   (trimmed.Contains("Workbook", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.Contains("Worksheet", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.Contains("<Table", StringComparison.OrdinalIgnoreCase))
            ? ParseExcelSpreadsheetMl(trimmed)
            : ParseCsvRfc4180(cleaned);

        if (grid.Count < 2)
            return [];

        // Locate header row: skip leading single-cell title/banner rows (common in Excel XML exports)
        var headerIdx = 0;
        while (headerIdx < grid.Count - 1)
        {
            var nonEmpty = grid[headerIdx].Count(c => !string.IsNullOrWhiteSpace(c));
            var nextNonEmpty = grid[headerIdx + 1].Count(c => !string.IsNullOrWhiteSpace(c));
            if (nonEmpty <= 1 && nextNonEmpty >= 2)
            {
                headerIdx++;
                continue;
            }
            break;
        }

        var rawHeaders = grid[headerIdx];
        var headers = new List<string>(rawHeaders.Count);
        for (var i = 0; i < rawHeaders.Count; i++)
            headers.Add(NormalizeHeader(rawHeaders[i]));

        var result = new List<ParsedRow>();
        for (var r = headerIdx + 1; r < grid.Count; r++)
        {
            var cells = grid[r];
            if (cells.All(string.IsNullOrWhiteSpace)) continue;

            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var c = 0; c < headers.Count && c < cells.Count; c++)
            {
                var key = headers[c];
                if (string.IsNullOrEmpty(key)) continue;
                dict[key] = cells[c].Trim();
            }

            result.Add(new ParsedRow(r + 1, dict));
        }

        return result;
    }

    static List<List<string>> ParseCsvRfc4180(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    field.Append(ch);
                }
            }
            else
            {
                if (ch == '"' && field.Length == 0)
                {
                    inQuotes = true;
                }
                else if (ch == ',')
                {
                    row.Add(field.ToString());
                    field.Clear();
                }
                else if (ch == '\r' || ch == '\n')
                {
                    if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                        i++;
                    row.Add(field.ToString());
                    field.Clear();
                    if (row.Count > 1 || (row.Count == 1 && !string.IsNullOrEmpty(row[0])))
                        rows.Add(row);
                    row = [];
                }
                else
                {
                    field.Append(ch);
                }
            }
        }

        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            if (row.Count > 1 || (row.Count == 1 && !string.IsNullOrEmpty(row[0])))
                rows.Add(row);
        }

        return rows;
    }

    static List<List<string>> ParseExcelSpreadsheetMl(string xml)
    {
        XDocument doc;
        try
        {
            doc = XDocument.Parse(xml, LoadOptions.None);
        }
        catch (Exception ex)
        {
            throw new ArgumentException(L.T("Excel SpreadsheetML XML parse failed: {0}", ex.Message));
        }

        var table = doc.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals("Table", StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException(L.T("The Excel XML has no <Table> node"));

        var grid = new List<List<string>>();
        foreach (var rowEl in table.Elements().Where(e => e.Name.LocalName.Equals("Row", StringComparison.OrdinalIgnoreCase)))
        {
            var cells = new List<string>();
            var colPos = 1;

            foreach (var cellEl in rowEl.Elements().Where(e => e.Name.LocalName.Equals("Cell", StringComparison.OrdinalIgnoreCase)))
            {
                var idxAttr = cellEl.Attributes().FirstOrDefault(a => a.Name.LocalName.Equals("Index", StringComparison.OrdinalIgnoreCase));
                if (idxAttr != null && int.TryParse(idxAttr.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var targetIdx) && targetIdx > colPos)
                {
                    while (colPos < targetIdx)
                    {
                        cells.Add("");
                        colPos++;
                    }
                }

                var dataEl = cellEl.Elements().FirstOrDefault(e => e.Name.LocalName.Equals("Data", StringComparison.OrdinalIgnoreCase));
                var val = dataEl != null ? dataEl.Value : cellEl.Value;
                cells.Add(val ?? "");
                colPos++;
            }

            if (cells.Count > 0)
                grid.Add(cells);
        }

        return grid;
    }

    // =========================================================================
    // Helpers
    // =========================================================================

    static string NormalizeHeader(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw.Trim())
        {
            if (ch is ' ' or '_' or '-' or '.' or '\t') continue;
            sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }

    static bool TryParseAccType(string s, out AccType type)
    {
        switch (L.Norm(s.Trim().ToLowerInvariant()))
        {
            case "posting" or "Posting" or "Post":
                type = AccType.Posting; return true;
            case "heading" or "Heading":
                type = AccType.Heading; return true;
            case "begin-total" or "begintotal" or "Begin-total":
                type = AccType.BeginTotal; return true;
            case "end-total" or "endtotal" or "End-total":
                type = AccType.EndTotal; return true;
            case "total" or "Total":
                type = AccType.Total; return true;
            default:
                type = AccType.Posting; return false;
        }
    }

    static bool TryParseDecimal(string raw, out decimal value)
    {
        var cleaned = raw.Trim().Replace(",", "");
        return decimal.TryParse(cleaned, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
    }

    static bool TryParseDate(string raw, out DateTime value)
    {
        var s = raw.Trim();
        string[] formats = ["yyyy-MM-dd", "yyyy/MM/dd", "dd/MM/yyyy", "MM/dd/yyyy", "yyyyMMdd"];
        if (DateTime.TryParseExact(s, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out value))
            return true;
        return DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
    }

    static bool TryParseBool(string raw, out bool value)
    {
        switch (L.Norm(raw.Trim().ToLowerInvariant()))
        {
            case "true" or "1" or "yes" or "y" or "Yes":
                value = true; return true;
            case "false" or "0" or "no" or "n" or "No":
                value = false; return true;
            default:
                value = false; return false;
        }
    }

    static List<string>? SplitList(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var items = raw.Split([',', ';', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return items.Count == 0 ? null : items;
    }

    static string? EmptyToNull(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    static void AddPreview(List<string> list, string line)
    {
        if (list.Count < MaxPreviewLines)
            list.Add(line);
    }

    sealed record ParsedRow(int RowNumber, IReadOnlyDictionary<string, string> Values)
    {
        public string? Get(params string[] aliases)
        {
            foreach (var alias in aliases)
            {
                if (Values.TryGetValue(alias, out var v) && !string.IsNullOrWhiteSpace(v))
                    return v.Trim();
            }
            return null;
        }
    }
}

