using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Xml.Linq;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Ledgerline.Prototypes.GeneralLedger;
using Microsoft.Extensions.Configuration;

namespace Ledgerline.Infrastructure.IO;

/// Batch importer supporting RFC 4180 CSV and Excel SpreadsheetML XML for Accounts, Contacts, Items, ExchangeRates, and OpeningBalances.
public sealed class SpreadsheetImporter(
    MultiBookManager books,
    AccessControlService access) : ISpreadsheetImporter
{
    const int MaxPreviewLines = 50;

    public SpreadsheetImportResult Import(
        int actorUserId,
        int bookId,
        ImportEntityKind kind,
        string content,
        bool dryRun = true)
    {
        var actor = access.RequireActiveUser(actorUserId);
        RequireImportPermission(actorUserId, bookId, kind);

        var rec = books.FindRecord(bookId)
            ?? throw new NotFoundDomainException($"账套不存在：#{bookId}");

        if (string.IsNullOrWhiteSpace(content))
            throw new ArgumentException("导入内容不能为空");

        var rows = ParseTabularContent(content);
        if (rows.Count == 0)
            throw new ArgumentException("未解析到任何数据行（请确认包含表头行和至少一行数据）");

        var gl = books.GetLiveBook(bookId);
        SpreadsheetImportResult result;

        lock (gl)
        {
            result = kind switch
            {
                ImportEntityKind.Accounts => ImportAccounts(gl, rows, dryRun),
                ImportEntityKind.Contacts => ImportContacts(gl, rows, dryRun),
                ImportEntityKind.Items => ImportItems(gl, rows, dryRun),
                ImportEntityKind.ExchangeRates => ImportExchangeRates(gl, rows, dryRun),
                ImportEntityKind.OpeningBalances => ImportOpeningBalances(gl, rows, dryRun),
                _ => throw new ArgumentException($"不支持的导入类型：{kind}")
            };

            if (!dryRun && result.ImportedCount > 0)
                gl.Save();
        }

        if (!dryRun)
        {
            access.Log(actor, bookId, $"import.{kind.ToString().ToLowerInvariant()}", rec.Code,
                $"批量导入 {kind}：总计 {result.TotalRows} 行，有效 {result.ValidRows}，已导入 {result.ImportedCount}，跳过 {result.SkippedCount}，错误 {result.Errors.Count}",
                result.Errors.Count == 0, null);
        }

        return result;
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
            var code = row.Get("code", "accountcode", "accountno", "no", "科目代码", "科目编号", "代码");
            var name = row.Get("name", "accountname", "科目名称", "名称");
            var type = row.Get("type", "accounttype", "科目类型", "类型");
            var totaling = row.Get("totaling", "合计范围");
            var dept = row.Get("dept", "department", "部门");
            var project = row.Get("project", "项目");

            var rowHasError = false;
            if (string.IsNullOrWhiteSpace(code))
            {
                errors.Add(new ImportRowError(row.RowNumber, "Code", "科目代码必填"));
                rowHasError = true;
            }
            if (string.IsNullOrWhiteSpace(name))
            {
                errors.Add(new ImportRowError(row.RowNumber, "Name", "科目名称必填"));
                rowHasError = true;
            }

            AccType parsedType = AccType.Posting;
            if (!string.IsNullOrWhiteSpace(type) && !TryParseAccType(type, out parsedType))
            {
                errors.Add(new ImportRowError(row.RowNumber, "Type", $"科目类型无效：{type}（可选 posting / heading / begin-total / end-total / total）"));
                rowHasError = true;
            }

            if (rowHasError) continue;

            if (existing.Contains(code!) || !seenInBatch.Add(code!))
            {
                skipped++;
                AddPreview(preview, $"Row {row.RowNumber}: [SKIP] Account {code} {name}（已存在或重复）");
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
        var existingNames = gl.M.Contacts.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var existingCodes = gl.M.Contacts.Select(c => c.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        int valid = 0, imported = 0, skipped = 0;

        foreach (var row in rows)
        {
            var name = row.Get("name", "contactname", "partyname", "往来方", "往来方名称", "名称");
            var code = row.Get("code", "contactcode", "no", "代码", "编号");
            var customerRaw = row.Get("customer", "iscustomer", "客户", "是否客户");
            var vendorRaw = row.Get("vendor", "isvendor", "供应商", "是否供应商");
            var genBus = row.Get("genbuspostinggroup", "genbus", "一般业务过账组");
            var custGrp = row.Get("customerpostinggroup", "customergroup", "客户过账组");
            var vendGrp = row.Get("vendorpostinggroup", "vendorgroup", "供应商过账组");
            var vatRegNo = row.Get("vatregistrationno", "vatregno", "taxid", "税号", "增值税登记号");
            var country = row.Get("country", "国家");
            var fiscalPos = row.Get("fiscalposition", "税务映射规则");
            var currency = row.Get("currencycode", "currency", "币种");
            var payTerms = row.Get("paymenttermscode", "paymentterms", "付款条件");
            var creditLimitRaw = row.Get("creditlimit", "信用额度");
            var email = row.Get("email", "邮箱");
            var phone = row.Get("phone", "电话");

            var rowHasError = false;
            if (string.IsNullOrWhiteSpace(name))
            {
                errors.Add(new ImportRowError(row.RowNumber, "Name", "往来方名称必填"));
                rowHasError = true;
            }

            bool? isCustomer = null;
            if (!string.IsNullOrWhiteSpace(customerRaw))
            {
                if (!TryParseBool(customerRaw, out var b))
                {
                    errors.Add(new ImportRowError(row.RowNumber, "Customer", $"无法解析布尔值：{customerRaw}"));
                    rowHasError = true;
                }
                else isCustomer = b;
            }

            bool? isVendor = null;
            if (!string.IsNullOrWhiteSpace(vendorRaw))
            {
                if (!TryParseBool(vendorRaw, out var b))
                {
                    errors.Add(new ImportRowError(row.RowNumber, "Vendor", $"无法解析布尔值：{vendorRaw}"));
                    rowHasError = true;
                }
                else isVendor = b;
            }

            decimal? creditLimit = null;
            if (!string.IsNullOrWhiteSpace(creditLimitRaw))
            {
                if (!TryParseDecimal(creditLimitRaw, out var cl) || cl < 0)
                {
                    errors.Add(new ImportRowError(row.RowNumber, "CreditLimit", $"信用额度无效：{creditLimitRaw}"));
                    rowHasError = true;
                }
                else creditLimit = cl;
            }

            if (!string.IsNullOrWhiteSpace(custGrp) && gl.M.CustomerGroups.All(g => g.Code != custGrp))
            {
                errors.Add(new ImportRowError(row.RowNumber, "CustomerPostingGroup", $"找不到客户过账组：{custGrp}"));
                rowHasError = true;
            }
            if (!string.IsNullOrWhiteSpace(vendGrp) && gl.M.VendorGroups.All(g => g.Code != vendGrp))
            {
                errors.Add(new ImportRowError(row.RowNumber, "VendorPostingGroup", $"找不到供应商过账组：{vendGrp}"));
                rowHasError = true;
            }
            if (!string.IsNullOrWhiteSpace(fiscalPos) &&
                gl.M.FiscalPositions.All(f => !f.Code.Equals(fiscalPos, StringComparison.OrdinalIgnoreCase)))
            {
                errors.Add(new ImportRowError(row.RowNumber, "FiscalPosition", $"找不到税务映射规则：{fiscalPos}"));
                rowHasError = true;
            }
            if (!string.IsNullOrWhiteSpace(currency) &&
                !currency.Equals(gl.M.Company.Currency, StringComparison.OrdinalIgnoreCase) &&
                gl.M.Currencies.All(c => !c.Code.Equals(currency, StringComparison.OrdinalIgnoreCase)))
            {
                errors.Add(new ImportRowError(row.RowNumber, "CurrencyCode", $"找不到币种：{currency}"));
                rowHasError = true;
            }
            if (!string.IsNullOrWhiteSpace(payTerms) &&
                gl.M.PaymentTermsList.All(p => !p.Code.Equals(payTerms, StringComparison.OrdinalIgnoreCase)))
            {
                errors.Add(new ImportRowError(row.RowNumber, "PaymentTermsCode", $"找不到付款条件：{payTerms}"));
                rowHasError = true;
            }

            if (rowHasError) continue;

            if (existingNames.Contains(name!) || !seenNames.Add(name!) ||
                (!string.IsNullOrWhiteSpace(code) && (existingCodes.Contains(code!) || !seenCodes.Add(code!))))
            {
                skipped++;
                AddPreview(preview, $"Row {row.RowNumber}: [SKIP] Contact {name}（已存在或重复）");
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
        var existingNames = gl.M.Items.Select(i => i.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        int valid = 0, imported = 0, skipped = 0;

        foreach (var row in rows)
        {
            var name = row.Get("name", "itemname", "商品名称", "名称");
            var unit = row.Get("unit", "baseunit", "单位", "基本计量单位");
            var type = row.Get("type", "itemtype", "类型", "商品类型");
            var category = row.Get("category", "itemcategory", "类别", "商品类别");
            var costing = row.Get("costingmethod", "costing", "计价方法");
            var genProd = row.Get("genprodpostinggroup", "genprod", "一般产品过账组");
            var invGrp = row.Get("inventorypostinggroup", "invgroup", "存货过账组");
            var priceRaw = row.Get("unitprice", "price", "单价");
            var stdCostRaw = row.Get("standardcost", "cost", "标准成本");
            var taxesRaw = row.Get("taxes", "tax", "税种");
            var salesTaxesRaw = row.Get("salestaxes", "销售税种");
            var purchaseTaxesRaw = row.Get("purchasetaxes", "采购税种");

            var rowHasError = false;
            if (string.IsNullOrWhiteSpace(name))
            {
                errors.Add(new ImportRowError(row.RowNumber, "Name", "商品名称必填"));
                rowHasError = true;
            }

            decimal? unitPrice = null;
            if (!string.IsNullOrWhiteSpace(priceRaw))
            {
                if (!TryParseDecimal(priceRaw, out var p) || p < 0)
                {
                    errors.Add(new ImportRowError(row.RowNumber, "UnitPrice", $"单价无效：{priceRaw}"));
                    rowHasError = true;
                }
                else unitPrice = p;
            }

            decimal? stdCost = null;
            if (!string.IsNullOrWhiteSpace(stdCostRaw))
            {
                if (!TryParseDecimal(stdCostRaw, out var c) || c < 0)
                {
                    errors.Add(new ImportRowError(row.RowNumber, "StandardCost", $"标准成本无效：{stdCostRaw}"));
                    rowHasError = true;
                }
                else stdCost = c;
            }

            if (!string.IsNullOrWhiteSpace(category) && gl.M.Categories.All(c => c.Code != category))
            {
                errors.Add(new ImportRowError(row.RowNumber, "Category", $"找不到商品类别：{category}"));
                rowHasError = true;
            }

            CostingMethod? costingMethod = null;
            if (!string.IsNullOrWhiteSpace(costing))
            {
                if (CodeEnum.TryParse<CostingMethod>(costing, out var cm)) costingMethod = cm;
                else
                {
                    errors.Add(new ImportRowError(row.RowNumber, "CostingMethod", $"计价方法无效：{costing}（average / fifo / standard / specific）"));
                    rowHasError = true;
                }
            }

            ItemType? itemType = null;
            if (!string.IsNullOrWhiteSpace(type))
            {
                if (CodeEnum.TryParse<ItemType>(type, out var it)) itemType = it;
                else
                {
                    errors.Add(new ImportRowError(row.RowNumber, "Type", $"商品类型无效：{type}（inventory / service / non-inventory）"));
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
                    errors.Add(new ImportRowError(row.RowNumber, "Taxes", $"找不到税种：{code}"));
                    rowHasError = true;
                }
            }

            if (rowHasError) continue;

            if (existingNames.Contains(name!) || !seenNames.Add(name!))
            {
                skipped++;
                AddPreview(preview, $"Row {row.RowNumber}: [SKIP] Item {name}（已存在或重复）");
                continue;
            }

            valid++;
            AddPreview(preview, $"Row {row.RowNumber}: [ADD] Item {name} (Unit={unit ?? "件"}, Price={unitPrice?.ToString("0.##") ?? "0"})");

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
            var cur = row.Get("currency", "currencycode", "code", "币种", "货币")?.ToUpperInvariant();
            var dateRaw = row.Get("startingdate", "date", "effectivedate", "起始日期", "日期");
            var rateRaw = row.Get("rate", "exchangerate", "汇率");
            var adjRaw = row.Get("adjustmentrate", "adjrate", "调整汇率");

            var rowHasError = false;
            if (string.IsNullOrWhiteSpace(cur))
            {
                errors.Add(new ImportRowError(row.RowNumber, "Currency", "币种代码必填"));
                rowHasError = true;
            }
            else if (cur.Equals(gl.M.Company.Currency, StringComparison.OrdinalIgnoreCase))
            {
                skipped++;
                AddPreview(preview, $"Row {row.RowNumber}: [SKIP] {cur} 是本位币");
                continue;
            }
            else if (gl.M.Currencies.All(c => !c.Code.Equals(cur, StringComparison.OrdinalIgnoreCase)))
            {
                errors.Add(new ImportRowError(row.RowNumber, "Currency", $"账套中尚未维护币种：{cur}"));
                rowHasError = true;
            }

            DateTime startDate = default;
            if (string.IsNullOrWhiteSpace(dateRaw) || !TryParseDate(dateRaw, out startDate))
            {
                errors.Add(new ImportRowError(row.RowNumber, "StartingDate", $"日期格式无效：{dateRaw}"));
                rowHasError = true;
            }

            decimal rate = 0m;
            if (string.IsNullOrWhiteSpace(rateRaw) || !TryParseDecimal(rateRaw, out rate) || rate <= 0)
            {
                errors.Add(new ImportRowError(row.RowNumber, "Rate", $"汇率必须为大于 0 的数字：{rateRaw}"));
                rowHasError = true;
            }

            decimal? adjRate = null;
            if (!string.IsNullOrWhiteSpace(adjRaw))
            {
                if (!TryParseDecimal(adjRaw, out var ar) || ar <= 0)
                {
                    errors.Add(new ImportRowError(row.RowNumber, "AdjustmentRate", $"调整汇率必须大于 0：{adjRaw}"));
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
            var accCode = row.Get("account", "accountcode", "code", "科目", "科目代码");
            var drRaw = row.Get("debit", "dr", "借方", "借方金额");
            var crRaw = row.Get("credit", "cr", "贷方", "贷方金额");
            var dateRaw = row.Get("date", "postingdate", "日期", "过账日期");
            var memo = row.Get("memo", "description", "摘要") ?? "期初余额导入 Opening Balance";
            var dept = row.Get("dept", "department", "部门");
            var project = row.Get("project", "项目");

            var rowHasError = false;
            if (string.IsNullOrWhiteSpace(accCode))
            {
                errors.Add(new ImportRowError(row.RowNumber, "Account", "科目代码必填"));
                rowHasError = true;
            }
            else
            {
                var acc = gl.M.Accounts.FirstOrDefault(a => a.Code.Equals(accCode, StringComparison.OrdinalIgnoreCase));
                if (acc == null)
                {
                    errors.Add(new ImportRowError(row.RowNumber, "Account", $"找不到科目：{accCode}"));
                    rowHasError = true;
                }
                else if (gl.InfoOf(acc.Id).Type != AccType.Posting)
                {
                    errors.Add(new ImportRowError(row.RowNumber, "Account", $"科目 {acc.Code} 不是过账科目"));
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
                errors.Add(new ImportRowError(row.RowNumber, "Debit", $"借方金额无效：{drRaw}"));
                rowHasError = true;
            }
            if (!string.IsNullOrWhiteSpace(crRaw) && (!TryParseDecimal(crRaw, out cr) || cr < 0))
            {
                errors.Add(new ImportRowError(row.RowNumber, "Credit", $"贷方金额无效：{crRaw}"));
                rowHasError = true;
            }
            if (!rowHasError && dr > 0 && cr > 0)
            {
                errors.Add(new ImportRowError(row.RowNumber, "Debit/Credit", "同一行不能同时填写借方和贷方金额"));
                rowHasError = true;
            }

            if (!string.IsNullOrWhiteSpace(dateRaw))
            {
                if (!TryParseDate(dateRaw, out var parsedDate))
                {
                    errors.Add(new ImportRowError(row.RowNumber, "Date", $"日期格式无效：{dateRaw}"));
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
                AddPreview(preview, $"Row {row.RowNumber}: [SKIP] {accCode} 借贷均为 0");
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
                $"期初余额借贷不平衡：借方合计 {totalDr:N2} ≠ 贷方合计 {totalCr:N2}（差额 {totalDr - totalCr:N2}）"));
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
            throw new ArgumentException($"Excel SpreadsheetML XML 解析失败：{ex.Message}");
        }

        var table = doc.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals("Table", StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException("Excel XML 中缺少 <Table> 节点");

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

    void RequireImportPermission(int actorUserId, int bookId, ImportEntityKind kind)
    {
        if (kind == ImportEntityKind.Contacts)
        {
            if (!access.HasPermission(actorUserId, bookId, Permissions.SettingsManage) &&
                !access.HasPermission(actorUserId, bookId, Permissions.ArWrite) &&
                !access.HasPermission(actorUserId, bookId, Permissions.ApWrite))
            {
                throw new ForbiddenDomainException($"缺少所需权限：{Permissions.SettingsManage}", Permissions.SettingsManage);
            }
            return;
        }

        var required = kind switch
        {
            ImportEntityKind.Accounts => Permissions.GlCoaManage,
            ImportEntityKind.Items => Permissions.InventoryWrite,
            ImportEntityKind.ExchangeRates => Permissions.SettingsManage,
            ImportEntityKind.OpeningBalances => Permissions.GlPost,
            _ => Permissions.SettingsManage
        };
        access.RequirePermission(actorUserId, bookId, required);
    }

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
        switch (s.Trim().ToLowerInvariant())
        {
            case "posting" or "过账":
                type = AccType.Posting; return true;
            case "heading" or "标题":
                type = AccType.Heading; return true;
            case "begin-total" or "begintotal" or "合计起":
                type = AccType.BeginTotal; return true;
            case "end-total" or "endtotal" or "合计止":
                type = AccType.EndTotal; return true;
            case "total" or "合计":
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
        switch (raw.Trim().ToLowerInvariant())
        {
            case "true" or "1" or "yes" or "y" or "是":
                value = true; return true;
            case "false" or "0" or "no" or "n" or "否":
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

    sealed record ParsedRow(int RowNumber, Dictionary<string, string> Values)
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

/// Renders HTML documents to native PDF using local headless Edge/Chrome (full Noto Sans Khmer & CJK support),
/// and gracefully falls back to print-ready A4 HTML bytes when headless rendering is unavailable or disabled.
public sealed class HtmlAndHeadlessPdfRenderer : IPdfRenderer
{
    readonly bool _enableHeadless;
    readonly string? _configuredBrowserPath;
    readonly TimeSpan _timeout;

    public HtmlAndHeadlessPdfRenderer(IConfiguration? configuration = null)
    {
        _enableHeadless = !string.Equals(
            configuration?["Pdf:EnableHeadlessBrowser"] ?? Environment.GetEnvironmentVariable("LEDGERLINE_PDF_HEADLESS"),
            "false",
            StringComparison.OrdinalIgnoreCase);

        _configuredBrowserPath = configuration?["Pdf:ExecutablePath"]
            ?? Environment.GetEnvironmentVariable("LEDGERLINE_PDF_BROWSER");

        var timeoutSec = 20;
        if (int.TryParse(configuration?["Pdf:TimeoutSeconds"], out var configuredSec) && configuredSec is >= 3 and <= 120)
            timeoutSec = configuredSec;
        _timeout = TimeSpan.FromSeconds(timeoutSec);
    }

    public async Task<PdfRenderResult> RenderHtmlAsync(
        string html,
        PdfRenderOptions? options = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(html))
            throw new ArgumentException("待渲染的 HTML 内容不能为空");

        var opts = options ?? new PdfRenderOptions();
        var preparedHtml = PreparePrintHtml(html, opts);

        if (_enableHeadless)
        {
            var browserPath = ResolveHeadlessBrowserPath();
            if (browserPath != null)
            {
                var pdfBytes = await TryRenderWithHeadlessBrowserAsync(browserPath, preparedHtml, ct);
                if (pdfBytes != null)
                {
                    return new PdfRenderResult(
                        Format: "pdf",
                        ContentType: "application/pdf",
                        Bytes: pdfBytes,
                        NativePdfUsed: true,
                        EngineName: Path.GetFileNameWithoutExtension(browserPath));
                }
            }
        }

        return new PdfRenderResult(
            Format: "html",
            ContentType: "text/html; charset=utf-8",
            Bytes: Encoding.UTF8.GetBytes(preparedHtml),
            NativePdfUsed: false,
            EngineName: "html-print-fallback");
    }

    string? ResolveHeadlessBrowserPath()
    {
        if (!string.IsNullOrWhiteSpace(_configuredBrowserPath) && File.Exists(_configuredBrowserPath))
            return _configuredBrowserPath;

        var candidates = new List<string>();
        if (OperatingSystem.IsWindows())
        {
            var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            if (!string.IsNullOrEmpty(pf86))
            {
                candidates.Add(Path.Combine(pf86, "Microsoft", "Edge", "Application", "msedge.exe"));
                candidates.Add(Path.Combine(pf86, "Google", "Chrome", "Application", "chrome.exe"));
            }
            if (!string.IsNullOrEmpty(pf))
            {
                candidates.Add(Path.Combine(pf, "Microsoft", "Edge", "Application", "msedge.exe"));
                candidates.Add(Path.Combine(pf, "Google", "Chrome", "Application", "chrome.exe"));
            }
            if (!string.IsNullOrEmpty(localApp))
            {
                candidates.Add(Path.Combine(localApp, "Google", "Chrome", "Application", "chrome.exe"));
                candidates.Add(Path.Combine(localApp, "Microsoft", "Edge", "Application", "msedge.exe"));
            }
        }
        else if (OperatingSystem.IsMacOS())
        {
            candidates.Add("/Applications/Google Chrome.app/Contents/MacOS/Google Chrome");
            candidates.Add("/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge");
        }
        else
        {
            candidates.Add("/usr/bin/chromium");
            candidates.Add("/usr/bin/chromium-browser");
            candidates.Add("/usr/bin/google-chrome");
            candidates.Add("/usr/bin/microsoft-edge");
        }

        return candidates.FirstOrDefault(File.Exists);
    }

    async Task<byte[]?> TryRenderWithHeadlessBrowserAsync(string browserPath, string html, CancellationToken ct)
    {
        var workDir = Path.Combine(Path.GetTempPath(), $"ledgerline-pdf-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(workDir);
            var inputPath = Path.Combine(workDir, "input.html");
            var outputPath = Path.Combine(workDir, "output.pdf");
            var profileDir = Path.Combine(workDir, "profile");

            await File.WriteAllTextAsync(inputPath, html, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), ct);

            var psi = new ProcessStartInfo
            {
                FileName = browserPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("--headless");
            psi.ArgumentList.Add("--disable-gpu");
            psi.ArgumentList.Add("--no-sandbox");
            psi.ArgumentList.Add("--disable-extensions");
            psi.ArgumentList.Add("--no-first-run");
            psi.ArgumentList.Add("--disable-dev-shm-usage");
            psi.ArgumentList.Add("--no-pdf-header-footer");
            psi.ArgumentList.Add($"--user-data-dir={profileDir}");
            psi.ArgumentList.Add($"--print-to-pdf={outputPath}");
            psi.ArgumentList.Add(new Uri(inputPath).AbsoluteUri);

            using var proc = Process.Start(psi);
            if (proc == null) return null;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(_timeout);

            try
            {
                await proc.WaitForExitAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                try { proc.Kill(entireProcessTree: true); } catch { /* best-effort cleanup */ }
                return null;
            }

            if (proc.ExitCode != 0 || !File.Exists(outputPath))
                return null;

            var bytes = await File.ReadAllBytesAsync(outputPath, ct);
            if (bytes.Length < 5 || bytes[0] != (byte)'%' || bytes[1] != (byte)'P' || bytes[2] != (byte)'D' || bytes[3] != (byte)'F')
                return null;

            return bytes;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
        finally
        {
            try
            {
                if (Directory.Exists(workDir))
                    Directory.Delete(workDir, recursive: true);
            }
            catch
            {
                // Ignore temp cleanup races
            }
        }
    }

    static string PreparePrintHtml(string html, PdfRenderOptions opts)
    {
        var pageSize = string.IsNullOrWhiteSpace(opts.PageSize) ? "A4" : opts.PageSize.Trim();
        var orientation = opts.Landscape ? "landscape" : "portrait";

        var printCss = new StringBuilder();
        printCss.AppendLine("<style data-ledgerline-pdf=\"true\">");
        printCss.AppendLine($"@page {{ size: {pageSize} {orientation}; margin: 14mm 12mm; }}");
        printCss.AppendLine("body { font-family: 'Noto Sans Khmer', 'Inter', 'PingFang SC', 'Hiragino Sans GB', 'Microsoft YaHei', system-ui, -apple-system, sans-serif; }");
        printCss.AppendLine(".ll-pdf-banner { font-size: 10px; color: #475569; border-bottom: 1px solid #cbd5e1; padding-bottom: 4px; margin-bottom: 10px; }");
        printCss.AppendLine(".ll-pdf-footer { font-size: 10px; color: #64748b; border-top: 1px solid #cbd5e1; padding-top: 6px; margin-top: 14px; text-align: right; }");
        printCss.AppendLine("@media print { .no-print { display: none !important; } }");
        printCss.AppendLine("</style>");

        var headerHtml = string.IsNullOrWhiteSpace(opts.HeaderText)
            ? ""
            : $"<div class=\"ll-pdf-banner\">{WebUtility.HtmlEncode(opts.HeaderText)}</div>";
        var footerHtml = string.IsNullOrWhiteSpace(opts.FooterText)
            ? ""
            : $"<div class=\"ll-pdf-footer\">{WebUtility.HtmlEncode(opts.FooterText)}</div>";

        var trimmed = html.TrimStart();
        var isFullDoc = trimmed.StartsWith("<!DOCTYPE", StringComparison.OrdinalIgnoreCase)
                        || trimmed.StartsWith("<html", StringComparison.OrdinalIgnoreCase);

        if (!isFullDoc)
        {
            return $"<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"UTF-8\">{printCss}</head><body>{headerHtml}{html}{footerHtml}</body></html>";
        }

        var result = html;
        var headEnd = result.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        if (headEnd >= 0)
            result = result.Insert(headEnd, printCss.ToString());

        if (!string.IsNullOrEmpty(headerHtml))
        {
            var bodyStart = result.IndexOf("<body", StringComparison.OrdinalIgnoreCase);
            if (bodyStart >= 0)
            {
                var bodyCloseBracket = result.IndexOf('>', bodyStart);
                if (bodyCloseBracket >= 0)
                    result = result.Insert(bodyCloseBracket + 1, headerHtml);
            }
        }

        if (!string.IsNullOrEmpty(footerHtml))
        {
            var bodyEnd = result.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
            if (bodyEnd >= 0)
                result = result.Insert(bodyEnd, footerHtml);
        }

        return result;
    }
}
