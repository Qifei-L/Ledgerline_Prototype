using System.Text.Json;
using Ledgerline.Api;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Approval;
using Ledgerline.Domain.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
namespace Ledgerline.Prototypes.GeneralLedger;

/// 模块开关: module = Trade / Inventory / Manufacturing / ... or its Chinese name.
public record ModuleSwitchReq(string Module, bool On);

/// Local JSON API for the append-only G/L.
public static class GlApi
{
    static IResult Do(HttpContext http, string perm, Func<GlBook, object?> f) => ApiExecutor.Read(http, perm, f);
    static IResult W(HttpContext http, string perm, Func<GlBook, PostingApprovalCheck?> approval, Func<GlBook, object?> f) =>
        ApiExecutor.Write(http, perm, ApprovalRequirement.Check(approval), f);
    static IResult WExempt(HttpContext http, string perm, string reason, Func<GlBook, object?> f) =>
        ApiExecutor.Write(http, perm, ApprovalRequirement.Exempt(reason), f);

    static PostingApprovalCheck? DocApproval(GlBook gl, DocReq r)
    {
        ApprovalDocType? docType = r.Type switch
        {
            "sale" => ApprovalDocType.SalesInvoice,
            "purchase" => ApprovalDocType.PurchaseInvoice,
            "manual" => ApprovalDocType.Voucher,
            "receipt" => ApprovalDocType.PurchaseOrder,
            _ => null
        };
        if (docType is not { } dt) return null;
        var amount = (r.Lines ?? []).Sum(l =>
        {
            if (l.Debit != 0) return Math.Abs(l.Debit);
            var price = l.Price;
            if (price == 0 && !string.IsNullOrWhiteSpace(l.Item))
            {
                var item = gl.M.Items.FirstOrDefault(x => x.Name == l.Item || x.No == l.Item);
                if (item != null)
                {
                    price = r.Type == "sale"
                        ? gl.EffectivePrice(item)
                        : (gl.LastDirectCost(item) > 0 ? gl.LastDirectCost(item) : item.StandardCost);
                }
            }
            return Math.Abs(l.Qty * price);
        });
        var currency = string.IsNullOrWhiteSpace(r.CurrencyCode) ? gl.M.Company.Currency : r.CurrencyCode;
        return new PostingApprovalCheck(dt, r.ExternalDocNo ?? "", amount, currency);
    }

    static PostingApprovalCheck WhtPaymentApproval(GlBook gl, WhtPaymentReq r)
    {
        var inv = gl.Doc(r.Invoice);
        var amount = r.Amount ?? (inv != null
            ? Math.Abs(gl.CvEntries.Where(e => e.DocId == inv.Id && e.DocNo == inv.No).Sum(e => e.Remaining))
            : 0m);
        var currency = inv != null && !string.IsNullOrWhiteSpace(inv.Currency) ? inv.Currency : gl.M.Company.Currency;
        return new PostingApprovalCheck(ApprovalDocType.DirectPayment, r.DocNo ?? r.Invoice, amount, currency);
    }

    static string DocPermission(string? type) => type switch
    {
        "sale" => Permissions.ArWrite,
        "purchase" => Permissions.ApWrite,
        "receipt" or "adjustment" or "transfer" => Permissions.InventoryWrite,
        _ => Permissions.GlPost
    };

    static string ContactWritePermission(ContactReq r) =>
        r.Customer == true && r.Vendor != true ? Permissions.ArWrite
        : r.Vendor == true && r.Customer != true ? Permissions.ApWrite
        : Permissions.SettingsManage;

    static object DocOut(GlBook gl, GlDoc d) => new
    {
        no = d.No, type = d.Kind.Text(), date = d.Date.ToString("yyyy-MM-dd"),
        currency = d.Currency == "" ? null : d.Currency, currencyRate = d.Currency == "" ? (decimal?)null : d.Rate, dueDate = d.DueDate?.ToString("yyyy-MM-dd"),
        pmtDiscountDate = d.PmtDiscDate?.ToString("yyyy-MM-dd"), pmtDiscountPercent = d.PmtDiscPct, externalDocumentNo = d.ExtDocNo == "" ? null : d.ExtDocNo,
        comment = d.Comment == "" ? null : d.Comment,
        ledgerEntries = gl.CvEntries.Where(e => e.DocId == d.Id && e.DocNo == d.No).Select(e => FinanceApi.CvOut(gl, e)),
        contact = gl.M.ContactById(d.ContactId)?.Name, location = d.LocationId == 0 ? null : gl.M.LocName(d.LocationId),
        toLocation = d.ToLocationId == 0 ? null : gl.M.LocName(d.ToLocationId),
        corrects = d.AppliesToDocId == 0 ? null : gl.Doc(d.AppliesToDocId)?.No, correctedBy = gl.CorrectedBy(d)?.No,
        register = d.RegisterNo, vatDate = (d.VatDate ?? d.Date).ToString("yyyy-MM-dd"),
        vatEntries = gl.VatEntries.Where(v => v.DocId == d.Id && v.DocNo == d.No).Select(v => VatOut(gl, v)),
        lines = d.Lines.Select(l => new
        {
            item = gl.M.ItemById(l.ItemId)?.Name, itemCharge = l.ChargeNo, qty = l.Qty, price = l.Price,
            receipt = l.ReceiptIleNo == 0 ? null : gl.Iles[l.ReceiptIleNo - 1].DocNo, receiptItemLedgerEntryNo = l.ReceiptIleNo == 0 ? (int?)null : l.ReceiptIleNo,
            assignmentMethod = l.ChargeNo == null ? null : InventoryCostOps.MethodText(l.AssignMethod),
            assignments = l.ChargeNo == null ? null : l.Assign.Select(a => new { itemLedgerEntryNo = a.IleNo, doc = gl.Iles[a.IleNo - 1].DocNo, item = gl.M.ItemById(gl.Iles[a.IleNo - 1].ItemId)?.Name, qtyToAssign = a.Qty, amountToAssign = a.Amount }),
            taxes = l.TaxIds.Select(id => gl.M.Tax(id)?.Code).Where(x => x != null).ToList(),
            lotNo = l.LotNo, serialNo = l.SerialNo, expiry = l.Expiry?.ToString("yyyy-MM-dd"),
            account = l.AccountId == 0 ? null : gl.M.AccLabel(l.AccountId), debit = l.Debit, credit = l.Credit
        }),
        entries = gl.Entries.Where(e => e.DocId == d.Id).Select(e => EntryOut(gl, e))
    };

    static object VatOut(GlBook gl, VatEntry v) => new
    {
        no = v.No, postingDate = v.PostingDate.ToString("yyyy-MM-dd"), vatDate = v.VatDate.ToString("yyyy-MM-dd"), docType = v.DocType, docNo = v.DocNo,
        type = v.Type.Text(), @base = v.Base, amount = v.Amount, nonDeductibleAmount = v.NonDeductible,
        taxId = v.TaxId, taxCode = gl.TaxCodeOf(v), taxName = v.TaxName, amountType = v.AmountType.Text(),
        billToPayTo = gl.M.ContactById(v.ContactId)?.Name, vatRegistrationNo = v.VatRegNo, account = gl.M.AccLabel(v.AccountId),
        closed = v.Closed, closedByEntryNo = v.ClosedByNo == 0 ? (int?)null : v.ClosedByNo,
        reversed = v.Reversed, reversalOf = v.ReversalOfNo == 0 ? (int?)null : v.ReversalOfNo, transaction = v.TransactionNo,
        repartitionLine = v.RepIndex + 1, tags = v.Tags,
        unrealizedBase = v.IsUnrealized ? v.UnrealizedBase : (decimal?)null, unrealizedAmount = v.IsUnrealized ? v.UnrealizedAmount : (decimal?)null,
        remainingUnrealizedAmount = v.IsUnrealized ? v.RemainingUnrealizedAmount : (decimal?)null,
        realizesAccount = v.IsUnrealized ? gl.M.AccLabel(v.RealAccountId) : null,
        unrealizedEntryNo = v.UnrealizedEntryNo == 0 ? (int?)null : v.UnrealizedEntryNo, paidWith = v.PaidWith == "" ? null : v.PaidWith
    };

    public static object RepOut(GlBook gl, TaxRep r) => new
    {
        use = r.Use.Text(), doc = r.Doc.Text(), percent = r.Percent, account = r.AccountId == 0 ? "（本行科目）" : gl.M.AccLabel(r.AccountId),
        nonDeductible = r.IsNonDeductible, unrealized = r.Unrealized, tags = r.Tags
    };

    static object CalcOut(GlBook gl, LineTaxResult res) => new
    {
        netAmount = res.NetAmount, charged = res.Charged, intoLine = res.IntoLine, total = res.NetAmount + res.Charged,
        taxes = res.Calcs.Select(c => new
        {
            taxId = c.Tax.Id, code = c.Tax.Code, name = c.Tax.Name, amountType = c.Tax.AmountType.Text(),
            use = c.Use.Text(), doc = c.Doc.Text(), @base = c.Base, tax = c.TaxAmount, charged = c.Charged, intoLine = c.IntoLine,
            trigger = c.Tax.Trigger.Text(),
            parts = c.Parts.Select(p => new
            {
                line = p.Index + 1, percent = p.Rep.Percent, entryType = p.EntryType.Text(), @base = p.Base, amount = p.Amount,
                account = p.Rep.AccountId == 0 ? "（本行科目）" : gl.M.AccLabel(p.Rep.AccountId), nonDeductible = p.Rep.IsNonDeductible,
                waitsOn = c.Tax.Trigger != TaxTrigger.Invoice && p.Rep.Unrealized
                    ? gl.M.AccLabel(c.Use == TaxUse.Sale ? c.Tax.UnrealizedSalesAccountId : c.Tax.UnrealizedPurchAccountId) : null,
                tags = p.Rep.Tags
            })
        })
    };

    static object TaxOut(GlBook gl, Tax t) => new
    {
        id = t.Id, code = t.Code, name = t.Name, category = t.Category.Text(), scope = t.Scope.Text(),
        amountType = t.AmountType.Text(), rate = t.AmountType == TaxAmountType.Fixed ? t.Rate : t.Rate * 100,
        priceIncluded = t.PriceIncluded, includeBaseAmount = t.IncludeBaseAmount, sequence = t.Sequence,
        trigger = t.Trigger.Text(), unrealizedSalesAccount = gl.M.Code(t.UnrealizedSalesAccountId), unrealizedPurchaseAccount = gl.M.Code(t.UnrealizedPurchAccountId),
        taxPaymentForm = t.TaxPaymentForm == "" ? null : t.TaxPaymentForm,
        returnForm = t.ReturnForm == "" ? null : t.ReturnForm, revenueType = t.RevenueType == "" ? null : t.RevenueType,
        salesAccount = gl.M.Code(t.SalesAccountId), purchaseAccount = gl.M.Code(t.PurchaseAccountId),
        reverseChargeAccount = gl.M.Code(t.ReverseChargeAccountId), nonDeductiblePercent = t.NonDeductiblePercent,
        repartition = t.Repartition.Select(r => RepOut(gl, r)), clause = t.Clause, blocked = t.Blocked
    };

    static object FiscalPositionOut(GlBook gl, FiscalPosition fp) => new
    {
        id = fp.Id, code = fp.Code, name = fp.Name, description = fp.Description,
        taxMaps = fp.TaxMaps.Select(m => new
        {
            sourceTaxId = m.SourceTaxId == 0 ? (int?)null : m.SourceTaxId,
            sourceTax = m.SourceTaxId == 0 ? "*" : gl.M.Tax(m.SourceTaxId)?.Code,
            sourceCategory = m.SourceCategory?.Text(),
            destTaxId = m.DestTaxId,
            destTax = m.DestTaxId is int d ? gl.M.Tax(d)?.Code : null
        })
    };

    static object VatSettingsOut(GlBook gl) => new
    {
        vatRounding = gl.M.Vat.Rounding, maxVatDifference = gl.M.Vat.MaxVatDifference, useVatDate = gl.M.Vat.UseVatDate,
        vatSettlementAccount = gl.M.AccLabel(gl.M.Vat.SettlementAccountId)
    };

    static object StmtLineOut(VatStatementLine l, decimal? amount = null, bool withAmount = false) => new
    {
        lineNo = l.LineNo, rowNo = l.RowNo, description = l.Description, type = l.Type.Text(), accountTotaling = l.AccountTotaling,
        postingType = l.PostingType?.Text(), taxCodes = l.TaxCodes, amountType = l.AmountType.Text(),
        rowTotaling = l.RowTotaling, tags = l.Tags, formula = l.Formula, carryBox = l.CarryBox, calcOppositeSign = l.CalcOpposite, print = l.Print, boxNo = l.BoxNo,
        amount = withAmount ? amount : null
    };

    static object ReturnOut(GlBook gl, VatReturn r) => new
    {
        no = r.No, period = r.PeriodNo, start = r.Start.ToString("yyyy-MM-dd"), end = r.End.ToString("yyyy-MM-dd"),
        statement = $"{r.Template} / {r.Statement}", selection = r.Selection, status = r.Status.Text(),
        suggestedAt = r.SuggestedAt?.ToString("yyyy-MM-dd HH:mm"), releasedAt = r.ReleasedAt?.ToString("yyyy-MM-dd HH:mm"), submittedAt = r.SubmittedAt?.ToString("yyyy-MM-dd HH:mm"),
        currency = r.Currency, rate = r.Rate, rateDate = r.RateDate?.ToString("yyyy-MM-dd"), rateSource = r.RateSource == "" ? null : r.RateSource,
        lines = r.Lines.Select(l => new { boxNo = l.BoxNo, rowNo = l.RowNo, description = l.Description, amount = l.Amount, amountLcy = l.AmountLcy })
    };

    static object PeriodOut(VatReturnPeriod p) => new
    {
        no = p.No, start = p.Start.ToString("yyyy-MM-dd"), end = p.End.ToString("yyyy-MM-dd"), due = p.Due.ToString("yyyy-MM-dd"),
        status = p.Status.Text(), vatReturn = p.ReturnNo
    };

    static object SettleOut(GlBook gl, SettleResult s) => new
    {
        docNo = s.DocNo, posted = s.Register != null, netVatPayable = s.NetPayable,
        lines = s.Lines.Select(x => new
        {
            account = gl.M.AccLabel(x.AccountId), taxId = x.TaxId, taxCode = x.TaxCode, type = x.Type.Text(),
            amountType = x.AmountType.Text(), @base = x.Base, amount = x.Amount, entries = x.Count
        }),
        register = s.Register == null ? null : RegOut(gl, s.Register)
    };

    static object Settings(GlBook gl) => new
    {
        showReversed = gl.ShowReversed, correctionDefault = gl.CorrectionDefault ? "红字" : "反方向", allowFrom = gl.AllowFrom.ToString("yyyy-MM-dd"), allowTo = gl.AllowTo.ToString("yyyy-MM-dd")
    };

    static object RegOut(GlBook gl, GlRegister r) => new
    {
        register = r.No, what = r.What, sourceCode = r.SourceCode, from = r.From, to = r.To,
        entries = gl.Entries.Skip(r.From - 1).Take(r.To - r.From + 1).Select(e => EntryOut(gl, e))
    };

    static object EntryOut(GlBook gl, GlEntry e) => new
    {
        no = e.No, date = e.Date.ToString("yyyy-MM-dd"), doc = e.DocNo, account = gl.M.AccLabel(e.AccountId),
        debit = e.Debit, credit = e.Credit, contact = gl.M.ContactById(e.ContactId)?.Name,
        location = e.LocationId == 0 ? null : gl.M.LocName(e.LocationId), memo = e.Memo, source = e.Source, register = e.RegisterNo,
        dept = e.Dept, project = e.Project, transaction = e.TransactionNo,
        sourceCode = e.SourceCode, reasonCode = e.ReasonCode, correction = e.Correction,
        genPostingType = e.GenPostingType?.Text(), taxCode = e.TaxCode, vatAmount = e.VatAmount == 0 ? (decimal?)null : e.VatAmount,
        reversedBy = e.ReversedByNo == 0 ? (int?)null : e.ReversedByNo, reversalOf = e.ReversalOfNo == 0 ? (int?)null : e.ReversalOfNo,
        closing = e.Closing,
        // 交易币种 and the amount in it (blank on a LCY line); 平行币种金额 by currency.
        currency = e.Currency == "" ? null : e.Currency, amountFcy = e.Currency == "" ? (decimal?)null : e.AmountFcy,
        parallel = e.Parallel?.ToDictionary(kv => gl.ParallelOf(kv.Key).Currency, kv => kv.Value), parallelOnly = e.ParallelOnly
    };

    /// Post through the domain and report how long it took and how much was appended.
    static object Timed(GlBook gl, Func<GlDoc> post)
    {
        var e0 = gl.Entries.Count; var v0 = gl.Values.Count;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var d = post();
        return new { ms = sw.ElapsedMilliseconds, glEntriesAppended = gl.Entries.Count - e0, valueEntriesAppended = gl.Values.Count - v0, document = DocOut(gl, d) };
    }

    static object ItemOut(GlBook gl, Item i) => new
    {
        id = i.Id, no = i.No, item = i.Name, type = i.Type.Text(), baseUnit = i.Unit, categoryId = i.CategoryId, category = i.Category, costingMethod = i.Costing.Text(),
        genProdPostingGroup = i.GenProd, inventoryPostingGroup = i.InvGroup,
        salesTaxes = i.SalesTaxIds.Select(id => gl.M.Tax(id)?.Code).Where(x => x != null).ToList(),
        purchaseTaxes = i.PurchaseTaxIds.Select(id => gl.M.Tax(id)?.Code).Where(x => x != null).ToList(),
        unitCost = gl.UnitCost(i), lastDirectCost = gl.LastDirectCost(i), standardCost = i.StandardCost, indirectCostPercent = i.IndirectCostPercent,
        costIsAdjusted = gl.CostAdjusted(i),
        unitPrice = i.UnitPrice, profitPercent = gl.ShownProfitPercent(i), priceProfitCalc = i.PriceCalc.Text(), priceForSales = gl.EffectivePrice(i),
        blocked = i.Blocked, salesBlocked = i.SalesBlocked, purchaseBlocked = i.PurchaseBlocked, trackingCode = i.Tracking.Text(),
        tracking = gl.OnHand(i.Id).Select(x => new { lot = x.Lot, serial = x.Serial, location = gl.M.LocName(x.Location), qty = x.Qty, expiry = x.Expiry?.ToString("yyyy-MM-dd") }),
        inventory = gl.ItemQty(i.Id), value = gl.ItemValue(i.Id), grossWeight = i.GrossWeight, netWeight = i.NetWeight, unitVolume = i.UnitVolume, barcode = i.Barcode
    };

    static object ContactOut(GlBook gl, Contact c) => new
    {
        id = c.Id, code = c.Code, name = c.Name, customer = c.IsCustomer, vendor = c.IsVendor, genBusPostingGroup = c.GenBus,
        fiscalPosition = gl.M.FiscalPositionById(c.FiscalPositionId)?.Code,
        customerPostingGroup = c.CustomerGroup, vendorPostingGroup = c.VendorGroup, vatRegistrationNo = c.VatRegNo, country = c.Country,
        currencyCode = c.Currency == "" ? null : c.Currency, paymentTermsCode = c.PaymentTerms == "" ? null : c.PaymentTerms,
        reminderTermsCode = c.ReminderTerms == "" ? null : c.ReminderTerms, finChargeTermsCode = c.FinChargeTerms == "" ? null : c.FinChargeTerms,
        creditLimit = c.CreditLimit, applicationMethod = c.ApplyToOldest ? "apply-to-oldest" : "manual"
    };

    static object CompanyOut(CompanyInfo c) => new
    {
        code = c.Code, name = c.Name, country = c.Country, currency = c.Currency, amountDecimals = c.AmountDecimals, vatDueDay = c.VatDueDay,
        returnCurrency = c.ReturnCurrency == "" ? c.Currency : c.ReturnCurrency, returnCurrencyDecimals = c.ReturnCurrency == "" ? c.AmountDecimals : c.ReturnCurrencyDecimals,
        returnRateSource = c.ReturnRateSource == "" ? null : c.ReturnRateSource
    };

    static object WhtOut(GlBook gl, WhtEntry w) => new
    {
        no = w.No, date = w.Date.ToString("yyyy-MM-dd"), type = w.Type.Text(), doc = w.DocNo, invoice = w.InvoiceNo, contact = gl.M.ContactById(w.ContactId)?.Name,
        vatRegistrationNo = w.VatRegNo, taxId = w.TaxId, taxCode = gl.TaxCodeOf(w), returnForm = w.ReturnForm, revenueType = w.RevenueType,
        @base = w.Base, percent = w.Percent, amount = w.Amount, account = gl.M.AccLabel(w.AccountId), certificateNo = w.CertificateNo == "" ? null : w.CertificateNo,
        transaction = w.TransactionNo, tags = w.Tags
    };

    static Dictionary<string, string> ViewFilters(GlBook gl, string page, string name) =>
        ItemFilter.Predefined.FirstOrDefault(p => p.Name == name).Filters
        ?? gl.Views.FirstOrDefault(v => v.Page == page && v.Name == name)?.Filters
        ?? throw new ArgumentException($"没有视图：{name}");

    static object ViewsOf(GlBook gl, string page) =>
        (page == "items" ? ItemFilter.Predefined.Select(p => new { name = p.Name, predefined = true, filters = p.Filters }) : [])
        .Concat(gl.Views.Where(v => v.Page == page).Select(v => new { name = v.Name, predefined = false, filters = v.Filters })).ToList();

    public static void MapGlApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        // ---------- companies (BC: one company per country) ----------
        api.MapGet("/companies", (HttpContext http) => Do(http, Permissions.BooksRead, gl => gl.Companies.Select(c => new
        {
            code = c.Code, name = c.Name, country = c.Country, currency = c.Currency, amountDecimals = c.Decimals,
            open = c.Code == gl.Company.Code, created = c.Code == gl.Company.Code || gl.CompanyExists(c.Code)
        }).ToList()));
        api.MapGet("/company", (HttpContext http) => Do(http, Permissions.BooksRead, gl => CompanyOut(gl.Company)));
        api.MapPost("/companies/{code}/open", (HttpContext http, string code) => WExempt(http, Permissions.BooksManage, "账套管理", gl => { gl.OpenCompany(code); return CompanyOut(gl.Company); }));

        // ---------- 纯配置化税种 (Taxes) 与 税务映射规则 (Fiscal Positions) ----------
        api.MapGet("/taxes", (HttpContext http, string? category) => Do(http, Permissions.TaxRead, gl =>
            gl.M.Taxes.Where(t => category == null || t.Category == TaxText.ParseCategory(category)).Select(t => TaxOut(gl, t)).ToList()));
        api.MapPut("/taxes", (HttpContext http, TaxReq r) => WExempt(http, Permissions.TaxManage, "税种配置", gl => TaxOut(gl, GlOps.PutTax(gl.M, r))));
        api.MapPut("/taxes/{id:int}/code", (HttpContext http, int id, RenameCodeReq r) => WExempt(http, Permissions.TaxManage, "主数据维护", gl => TaxOut(gl, GlOps.RenameTaxCode(gl.M, id, r.Code))));
        api.MapGet("/fiscal-positions", (HttpContext http) => Do(http, Permissions.TaxRead, gl => gl.M.FiscalPositions.Select(fp => FiscalPositionOut(gl, fp)).ToList()));
        api.MapPut("/fiscal-positions", (HttpContext http, FiscalPositionReq r) => WExempt(http, Permissions.TaxManage, "税种配置", gl => FiscalPositionOut(gl, GlOps.PutFiscalPosition(gl.M, r))));
        api.MapPut("/fiscal-positions/{id:int}/code", (HttpContext http, int id, RenameCodeReq r) => WExempt(http, Permissions.TaxManage, "主数据维护", gl => FiscalPositionOut(gl, GlOps.RenameFiscalPositionCode(gl.M, id, r.Code))));

        // ---------- 预扣税 (WHT) ----------
        api.MapGet("/wht/setup", (HttpContext http) => Do(http, Permissions.TaxRead, gl => gl.M.Taxes.Where(t => t.IsWithholding).Select(t => TaxOut(gl, t)).ToList()));
        api.MapPost("/wht/payments", (HttpContext http, WhtPaymentReq r) => W(http, Permissions.GlPost, gl => WhtPaymentApproval(gl, r), gl => Timed(gl, () => gl.PostWhtPayment(r))));
        api.MapPost("/payments", (HttpContext http, WhtPaymentReq r) => W(http, Permissions.GlPost, gl => WhtPaymentApproval(gl, r), gl => Timed(gl, () => gl.PostWhtPayment(r))));
        api.MapGet("/wht/entries", (HttpContext http, string? form, DateTime? from, DateTime? to) => Do(http, Permissions.TaxRead, gl =>
            gl.WhtIn(form, from ?? DateTime.MinValue, to ?? DateTime.MaxValue).Select(w => WhtOut(gl, w)).ToList()));
        api.MapGet("/wht/report", (HttpContext http, string? form, DateTime from, DateTime to) => Do(http, Permissions.TaxRead, gl => new
        {
            from = from.ToString("yyyy-MM-dd"), to = to.ToString("yyyy-MM-dd"), form,
            lines = gl.WhtReport(form, from, to),
            totals = gl.WhtIn(form, from, to).GroupBy(w => w.ReturnForm).Select(g => new { returnForm = g.Key, count = g.Count(), @base = g.Sum(x => x.Base), amount = g.Sum(x => x.Amount) })
        }));

        // ---------- write ----------
        api.MapPost("/reset", (HttpContext http, ResetReq? r) => WExempt(http, Permissions.BooksManage, "账套管理", gl =>
        {
            gl.Reset(r?.Empty ?? false);
            return new { company = gl.Company.Code, book = r?.Empty == true ? "空账（只有基础设置）" : "演示账簿" };
        }));
        api.MapPost("/accounts", (HttpContext http, AccountReq r) => WExempt(http, Permissions.GlCoaManage, "主数据维护", gl => { var a = GlOps.AddGlAccount(gl, r); return new { id = a.Id, code = a.Code, name = a.Name, label = a.Label }; }));
        api.MapPut("/accounts/{code}", (HttpContext http, string code, RenameReq r) => WExempt(http, Permissions.GlCoaManage, "主数据维护", gl => GlOps.RenameAccount(gl.M, code, r.Name).Label));
        api.MapPut("/accounts/{code}/settings", (HttpContext http, string code, AccountSettingsReq r) => WExempt(http, Permissions.GlCoaManage, "主数据维护", gl =>
        {
            var i = GlOps.SetAccountSettings(gl, code, r);
            return new { code, blocked = i.Blocked, directPosting = i.DirectPosting, fxValuationAccount = i.FxValuationAccountId == 0 ? null : gl.M.Code(i.FxValuationAccountId) };
        }));
        api.MapPut("/accounts/{id:int}/code", (HttpContext http, int id, RenameCodeReq r) => WExempt(http, Permissions.GlCoaManage, "主数据维护", gl => { var a = GlOps.RenameAccountCode(gl.M, id, r.Code); return new { id = a.Id, code = a.Code, name = a.Name }; }));
        // 删除科目: refused when it has entries, or (检查科目使用情况 on) when a setup still points to it.
        api.MapDelete("/accounts/{code}", (HttpContext http, string code) => WExempt(http, Permissions.GlCoaManage, "主数据维护", gl => { var a = GlOps.DeleteAccount(gl, code); return new { deleted = a.Label }; }));
        // 模块开关 (per book): 总账、税务、应收应付、银行 always on; the rest can be turned off.
        api.MapGet("/setup/modules", (HttpContext http) => Do(http, Permissions.SettingsRead, gl =>
            Enum.GetValues<BookModule>().Select(m => new { module = m.ToString(), name = m.Text(), on = gl.M.ModuleOn(m) }).ToList()));
        api.MapPut("/setup/modules", (HttpContext http, ModuleSwitchReq r) => WExempt(http, Permissions.SettingsManage, "设置变更", gl =>
        {
            var m = BookModuleText.Parse(r.Module);
            gl.M.SetModule(m, r.On);
            return new { module = m.ToString(), name = m.Text(), on = gl.M.ModuleOn(m) };
        }));
        // 用户过账时间登记 (总账设置 / 用户设置 · 登记时间).
        api.MapGet("/setup/time-register", (HttpContext http, string? user) => Do(http, Permissions.SettingsRead, gl =>
            gl.M.TimeRegister.Where(e => user == null || e.User == user).OrderBy(e => e.Date).ThenBy(e => e.User)
                .Select(e => new { user = e.User, date = e.Date.ToString("yyyy-MM-dd"), firstAt = e.FirstAt.ToString("HH:mm:ss"), lastAt = e.LastAt.ToString("HH:mm:ss"), minutes = e.Minutes, postings = e.Postings })
                .ToList()));
        api.MapPost("/locations", (HttpContext http, LocationReq r) => WExempt(http, Permissions.SettingsManage, "主数据维护", gl => GlOps.AddLocation(gl.M, r)));
        api.MapPut("/locations/{id:int}", (HttpContext http, int id, LocationReq r) => WExempt(http, Permissions.SettingsManage, "主数据维护", gl => GlOps.SetLocation(gl.M, id, r)));
        api.MapPut("/locations/{id:int}/code", (HttpContext http, int id, RenameCodeReq r) => WExempt(http, Permissions.SettingsManage, "主数据维护", gl => { var l = GlOps.RenameLocationCode(gl.M, id, r.Code); return new { id = l.Id, code = l.Code, name = l.Name }; }));
        api.MapPost("/contacts", (HttpContext http, ContactReq r) => WExempt(http, ContactWritePermission(r), "主数据维护", gl =>
        {
            var c = GlOps.AddContact(gl.M, r);
            if (r.Dept != null || r.Project != null) gl.ContactDims[c.Id] = (r.Dept, r.Project);
            return ContactOut(gl, c);
        }));
        api.MapPut("/contacts/{id:int}/code", (HttpContext http, int id, RenameCodeReq r) => WExempt(http, Permissions.SettingsManage, "主数据维护", gl => ContactOut(gl, GlOps.RenameContactCode(gl.M, id, r.Code))));
        api.MapPut("/contacts/{name}", (HttpContext http, string name, ContactReq r) => WExempt(http, ContactWritePermission(r), "主数据维护", gl =>
        {
            var c = GlOps.Named(gl.M.Contacts, x => x.Name, name, "往来方");
            GlOps.SetContact(gl.M, c, r);
            return ContactOut(gl, c);
        }));
        api.MapPost("/item-categories", (HttpContext http, CategoryReq r) => WExempt(http, Permissions.SettingsManage, "主数据维护", gl => GlOps.AddCategory(gl.M, r).Code));
        api.MapPut("/item-categories/{id:int}", (HttpContext http, int id, CategoryReq r) => WExempt(http, Permissions.SettingsManage, "主数据维护", gl => GlOps.SetCategory(gl.M, id, r).Code));
        api.MapDelete("/item-categories/{id:int}", (HttpContext http, int id) => WExempt(http, Permissions.SettingsManage, "主数据维护", gl => new { deleted = GlOps.DeleteCategory(gl.M, id).Code }));
        api.MapGet("/item-categories", (HttpContext http) => Do(http, Permissions.InventoryRead, gl =>
        {
            var (direct, total) = gl.M.CategoryCounts();
            return gl.M.CategoryTree().Select(x => new
            {
                id = x.Cat.Id, code = x.Cat.Code, description = x.Cat.Description, parentId = x.Cat.ParentId, parent = x.Cat.Parent, level = x.Depth,
                items = direct.GetValueOrDefault(x.Cat.Code), itemsIncludingChildren = total.GetValueOrDefault(x.Cat.Code)
            }).ToList();
        }));
        api.MapPost("/item-templates", (HttpContext http, TemplateReq r) => WExempt(http, Permissions.SettingsManage, "主数据维护", gl => GlOps.PutTemplate(gl.M, r).Code));
        api.MapDelete("/item-templates/{id:int}", (HttpContext http, int id) => WExempt(http, Permissions.SettingsManage, "主数据维护", gl => new { deleted = GlOps.DeleteTemplate(gl.M, id).Code }));
        api.MapPost("/items", (HttpContext http, ItemReq r) => WExempt(http, Permissions.InventoryWrite, "主数据维护", gl =>
        {
            var i = GlOps.AddItem(gl.M, r);
            if (r.Dept != null || r.Project != null) gl.ItemDims[i.Id] = (r.Dept, r.Project);
            return ItemOut(gl, i);
        }));
        api.MapPut("/items/{id:int}/code", (HttpContext http, int id, RenameCodeReq r) => WExempt(http, Permissions.InventoryWrite, "主数据维护", gl => ItemOut(gl, GlOps.RenameItemCode(gl.M, id, r.Code))));
        api.MapDelete("/items/{id:int}", (HttpContext http, int id) => WExempt(http, Permissions.InventoryWrite, "主数据维护", gl =>
        {
            var i = GlOps.DeleteItem(gl, id);
            return new { deleted = $"{i.No} {i.Name}" };
        }));
        api.MapGet("/items/{name}", (HttpContext http, string name) => Do(http, Permissions.InventoryRead, gl => ItemOut(gl, GlOps.FindItem(gl.M, name))));
        api.MapPut("/items/{name}", (HttpContext http, string name, ItemReq r) => WExempt(http, Permissions.InventoryWrite, "主数据维护", gl =>
        {
            var i = GlOps.FindItem(gl.M, name);
            GlOps.SetItem(gl.M, i, r);
            return new { item = ItemOut(gl, i), note = "只影响以后过账" };
        }));
        // Posting setup tables (one row per exact combination; PUT creates or replaces the row)
        api.MapGet("/setup/general", (HttpContext http) => Do(http, Permissions.SettingsRead, gl => gl.M.GeneralSetups
            .OrderBy(g => g.GenBus, StringComparer.Ordinal).ThenBy(g => g.GenProd, StringComparer.Ordinal)
            .Select(g => new
            {
                genBusPostingGroup = g.GenBus, genProdPostingGroup = g.GenProd,
                sales = gl.M.Code(g.SalesAccountId), cogs = gl.M.Code(g.CogsAccountId), purchase = gl.M.Code(g.PurchaseAccountId),
                inventoryAdjustment = gl.M.Code(g.InvAdjAccountId), directCostApplied = gl.M.Code(g.DirectCostAppliedAccountId),
                overheadApplied = gl.M.Code(g.OverheadAppliedAccountId), invtAccrualInterim = gl.M.Code(g.InvtAccrualInterimAccountId),
                cogsInterim = gl.M.Code(g.CogsInterimAccountId), purchaseVariance = gl.M.Code(g.PurchaseVarianceAccountId),
                inventoryVariance = gl.M.Code(g.InventoryVarianceAccountId), mfgVariance = gl.M.Code(g.MfgVarianceAccountId)
            }).ToList()));
        api.MapPut("/setup/general", (HttpContext http, GeneralSetupReq r) => WExempt(http, Permissions.SettingsManage, "设置变更", gl => { GlOps.PutGeneralSetup(gl.M, r); return gl.M.GeneralSetups.Count; }));
        api.MapPut("/setup/inventory", (HttpContext http, InventorySetupReq r) => WExempt(http, Permissions.SettingsManage, "设置变更", gl => { GlOps.PutInventorySetup(gl.M, r); return gl.M.InventorySetups.Count; }));
        api.MapPut("/posting-groups", (HttpContext http, GroupReq r) => WExempt(http, Permissions.SettingsManage, "设置变更", gl => GlOps.PutGroup(gl.M, r)));
        api.MapPut("/setup/customer-groups", (HttpContext http, PartyGroupReq r) => WExempt(http, Permissions.SettingsManage, "设置变更", gl => GlOps.PutPartyGroup(gl.M, gl.M.CustomerGroups, r).Code));
        api.MapPut("/setup/vendor-groups", (HttpContext http, PartyGroupReq r) => WExempt(http, Permissions.SettingsManage, "设置变更", gl => GlOps.PutPartyGroup(gl.M, gl.M.VendorGroups, r).Code));
        api.MapPost("/documents", (HttpContext http, DocReq r) => W(http, DocPermission(r.Type), gl => DocApproval(gl, r), gl => Timed(gl, () => GlOps.Post(gl, r))));
        api.MapPost("/documents/{no}/reverse", (HttpContext http, string no, ReverseReq? r) => WExempt(http, Permissions.GlReverse, "凭证冲销", gl => Timed(gl, () => GlOps.Reverse(gl, no, r))));
        api.MapPost("/adjust-cost", (HttpContext http, AdjustCostReq? r) => WExempt(http, Permissions.InventoryCost, "成本调整", gl =>
        {
            var e0 = gl.Entries.Count;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var n = gl.AdjustCost(r?.Items is { Count: > 0 } its ? its.Select(x => GlOps.FindItem(gl.M, x).Id).ToHashSet() : null);
            return new { ms = sw.ElapsedMilliseconds, valueEntriesAppended = n, glEntriesAppended = gl.Entries.Count - e0, register = n == 0 ? (int?)null : gl.Registers.Last().No };
        }));

        api.MapGet("/settings", (HttpContext http) => Do(http, Permissions.SettingsRead, gl => Settings(gl)));
        api.MapPut("/settings", (HttpContext http, SettingsReq r) => WExempt(http, Permissions.SettingsManage, "设置变更", gl =>
        {
            GlOps.SetSettings(gl, r);
            return Settings(gl);
        }));
        api.MapGet("/change-log", (HttpContext http, string? table, string? record, DateTime? from, DateTime? to) => Do(http, Permissions.SettingsRead, gl => gl.M.ChangeLog
            .Where(c => (table == null || c.Table == table) && (record == null || c.Record.Contains(record)))
            .Where(c => (from == null || c.Time >= from) && (to == null || c.Time < to.Value.AddDays(1)))
            .Select(c => new { c.No, time = c.Time.ToString("yyyy-MM-dd HH:mm"), c.User, c.Table, c.Record, c.Field, c.Old, c.New, c.Type }).ToList()));

        // ---------- G/L features ----------
        api.MapPut("/dimensions/defaults", (HttpContext http, DimDefaultReq r) => WExempt(http, Permissions.SettingsManage, "设置变更", gl => GlOps.SetDefaultDims(gl, r)));
        api.MapPost("/gl-entries/{no:int}/reverse-transaction", (HttpContext http, int no, ReverseReq? r) => WExempt(http, Permissions.GlReverse, "凭证冲销", gl => RegOut(gl, gl.ReverseTransaction(no, r?.Correction, r?.ReasonCode))));
        api.MapPost("/registers/{no:int}/reverse", (HttpContext http, int no, ReverseReq? r) => WExempt(http, Permissions.GlReverse, "凭证冲销", gl => RegOut(gl, gl.ReverseRegister(no, r?.Correction, r?.ReasonCode))));
        api.MapPost("/close-year", (HttpContext http, CloseYearReq r) => WExempt(http, Permissions.GlClose, "期间管理", gl =>
            RegOut(gl, gl.CloseYear(r.Year, r.Account == null ? gl.RetainedEarningsId : gl.M.AccByCode(r.Account)))));
        api.MapPut("/budget", (HttpContext http, List<BudgetReq> rows) => WExempt(http, Permissions.SettingsManage, "设置变更", gl => { foreach (var b in rows) GlOps.SetBudget(gl, b); return new { rows = rows.Count }; }));
        api.MapGet("/chart", (HttpContext http, DateTime? from, DateTime? to) => Do(http, Permissions.GlRead, gl =>
        {
            DateTime f = from ?? DateTime.MinValue, t = to ?? DateTime.MaxValue;
            var (net, bal) = gl.Sums(f, t, false);
            return gl.Chart().Select(x => { var (n, b) = gl.Amounts(x.Acc, f, t, false, net, bal); return new { id = x.Acc.Id, code = x.Acc.Code, name = x.Acc.Name, type = x.Info.Type.Text(), totaling = x.Info.Totaling, indent = x.Indent, blocked = x.Info.Blocked, directPosting = x.Info.DirectPosting, fxValuationAccount = x.Info.FxValuationAccountId == 0 ? null : gl.M.Code(x.Info.FxValuationAccountId), netChange = n, balance = b }; }).ToList();
        }));
        api.MapGet("/navigate", (HttpContext http, string doc, DateTime? date) => Do(http, Permissions.GlRead, gl => new
        {
            doc, date = date?.ToString("yyyy-MM-dd"),
            glEntries = gl.Entries.Count(e => e.DocNo == doc && (date == null || e.Date == date)),
            itemLedgerEntries = gl.Iles.Count(e => e.DocNo == doc && (date == null || e.Date == date)),
            valueEntries = gl.Values.Count(v => v.DocNo == doc || gl.Iles[v.IleNo - 1].DocNo == doc),
            contactEntries = gl.Entries.Count(e => e.DocNo == doc && gl.M.PartyAccounts().Contains(e.AccountId)),
            vatEntries = gl.VatEntries.Count(v => v.DocNo == doc && (date == null || v.PostingDate == date))
        }));

        // ---------- 税务 (Purely Configurable Taxes) ----------
        api.MapGet("/vat/setup", (HttpContext http) => Do(http, Permissions.TaxRead, gl => new
        {
            settings = VatSettingsOut(gl),
            taxes = gl.M.Taxes.Select(t => TaxOut(gl, t)),
            fiscalPositions = gl.M.FiscalPositions.Select(fp => FiscalPositionOut(gl, fp))
        }));
        api.MapPut("/vat/settings", (HttpContext http, VatSettingsReq r) => WExempt(http, Permissions.TaxManage, "设置变更", gl => { GlOps.SetVatSettings(gl.M, r); return VatSettingsOut(gl); }));
        api.MapPost("/vat/compute", (HttpContext http, TaxCalcReq r) => Do(http, Permissions.TaxRead, gl =>
        {
            var taxes = r.Taxes.Select(gl.M.TaxByCode).ToList();
            return CalcOut(gl, TaxEngine.ComputeAll(taxes, TaxText.ParseUse(r.Use), TaxText.ParseDoc(r.Doc), r.Amount, r.Qty, r.AmountIncludesTax, r.FullTaxBase));
        }));
        api.MapPost("/vat/tax-payments", (HttpContext http, TaxPaymentReq r) => WExempt(http, Permissions.TaxReturn, "税务申报", gl => DocOut(gl, gl.PostTaxPayment(r))));
        api.MapGet("/vat/return-currency", (HttpContext http) => Do(http, Permissions.TaxRead, gl => new
        {
            company = CompanyOut(gl.Company),
            rates = gl.M.ReturnRates.Select(x => new { currency = x.Currency, date = x.Date.ToString("yyyy-MM-dd"), rate = x.Rate, source = x.Source })
        }));
        api.MapPut("/vat/return-currency", (HttpContext http, ReturnCurrencyReq r) => WExempt(http, Permissions.TaxManage, "设置变更", gl => CompanyOut(GlOps.SetReturnCurrency(gl.M, r))));
        api.MapGet("/vat/entries", (HttpContext http, DateTime? from, DateTime? to, string? type, string? taxCode, bool? closed, string? doc, string? tag) => Do(http, Permissions.TaxRead, gl =>
            gl.VatEntries.Where(v => (from == null || v.VatDate >= from) && (to == null || v.VatDate <= to))
                .Where(v => (type == null || v.Type.Text() == type || v.Type.ToString().Equals(type, StringComparison.OrdinalIgnoreCase))
                    && (taxCode == null || gl.TaxCodeOf(v).Equals(taxCode, StringComparison.OrdinalIgnoreCase))
                    && (closed == null || v.Closed == closed) && (doc == null || v.DocNo == doc) && (tag == null || v.Tags.Contains(tag)))
                .Select(v => VatOut(gl, v)).ToList()));
        api.MapGet("/vat/statements", (HttpContext http) => Do(http, Permissions.TaxRead, gl => gl.M.VatStatementNames.Select(n => new
        {
            template = n.Template, name = n.Name, description = n.Description, lines = gl.StatementLines(n.Template, n.Name).Select(l => StmtLineOut(l))
        }).ToList()));
        api.MapPut("/vat/statements/{template}/{name}", (HttpContext http, string template, string name, VatStatementReq r) => WExempt(http, Permissions.TaxManage, "税种配置", gl =>
            GlOps.PutVatStatement(gl.M, template, name, r).Select(l => StmtLineOut(l)).ToList()));
        api.MapGet("/vat/statements/{template}/{name}/preview", (HttpContext http, string template, string name, DateTime from, DateTime to, string? selection, bool? returnCurrency) => Do(http, Permissions.TaxRead, gl =>
        {
            var conv = returnCurrency == true ? gl.ReturnConversion(to) : null;
            return new
            {
                template, name, from = from.ToString("yyyy-MM-dd"), to = to.ToString("yyyy-MM-dd"), selection = selection ?? "all",
                currency = conv?.Currency ?? gl.Company.Currency, rate = conv?.Rate,
                lines = gl.CalcStatement(template, name, from, to, selection ?? "all", conv).Select(x => StmtLineOut(x.Line, x.Amount, true))
            };
        }));
        api.MapGet("/vat/statements/{template}/{name}/lines/{lineNo:int}/entries", (HttpContext http, string template, string name, int lineNo, DateTime from, DateTime to, string? selection) =>
            Do(http, Permissions.TaxRead, gl => gl.DrillStatement(template, name, lineNo, from, to, selection ?? "all").Select(v => VatOut(gl, v)).ToList()));
        api.MapGet("/vat/periods", (HttpContext http) => Do(http, Permissions.TaxRead, gl => gl.VatPeriods.Select(PeriodOut).ToList()));
        api.MapPost("/vat/periods", (HttpContext http, VatPeriodsReq r) => WExempt(http, Permissions.TaxReturn, "期间管理", gl => gl.CreateVatPeriods(r.Year).Select(PeriodOut).ToList()));
        api.MapGet("/vat/returns", (HttpContext http) => Do(http, Permissions.TaxRead, gl => gl.VatReturns.Select(r => ReturnOut(gl, r)).ToList()));
        api.MapGet("/vat/returns/{no}", (HttpContext http, string no) => Do(http, Permissions.TaxRead, gl => ReturnOut(gl, gl.Return(no))));
        api.MapPost("/vat/returns", (HttpContext http, VatReturnReq r) => WExempt(http, Permissions.TaxReturn, "税务申报", gl => ReturnOut(gl, gl.CreateVatReturn(r.Period, r.Template, r.Statement))));
        api.MapPost("/vat/returns/{no}/{action}", (HttpContext http, string no, string action) => WExempt(http, Permissions.TaxReturn, "税务申报", gl => ReturnOut(gl, action switch
        {
            "suggest" => gl.SuggestReturnLines(no), "release" => gl.ReleaseReturn(no), "reopen" => gl.ReopenReturn(no), "submit" => gl.SubmitReturn(no),
            _ => throw new ArgumentException($"动作看不懂：{action}（suggest / release / reopen / submit）")
        })));
        api.MapGet("/vat/returns/{no}/boxes/{box}/entries", (HttpContext http, string no, string box) => Do(http, Permissions.TaxRead, gl =>
        {
            var r = gl.Return(no);
            var line = gl.StatementLines(r.Template, r.Statement).FirstOrDefault(l => l.BoxNo == box) ?? throw new ArgumentException($"没有栏号 {box}");
            return gl.DrillStatement(r.Template, r.Statement, line.LineNo, r.Start, r.End, r.Selection).Select(v => VatOut(gl, v)).ToList();
        }));
        api.MapPost("/vat/settlement", (HttpContext http, VatSettleReq r) =>
            r.Post ? WExempt(http, Permissions.TaxReturn, "税务申报", gl => SettleOut(gl, gl.SettleVat(r.From, r.To, r.PostingDate ?? r.To, r.DocNo, true)))
                   : Do(http, Permissions.TaxRead, gl => SettleOut(gl, gl.SettleVat(r.From, r.To, r.PostingDate ?? r.To, r.DocNo, false))));
        api.MapGet("/vat/settlements", (HttpContext http) => Do(http, Permissions.TaxRead, gl => gl.Registers.Where(x => x.SourceCode == "VATSTMT").Select(x => RegOut(gl, x)).ToList()));

        // ---------- many items, list views, analysis mode ----------
        api.MapPost("/bulk-items", (HttpContext http, BulkItemsReq? r) => WExempt(http, Permissions.InventoryWrite, "批量导入", gl => BulkItems.Run(gl, r ?? new BulkItemsReq())));
        api.MapGet("/items", (HttpContext http, string? search, string? category, string? type, string? blocked, bool? hasStock, string? costing,
            string? genProd, string? invGroup, string? tax, string? view, string? sort, bool? desc, int? page, int? pageSize) => Do(http, Permissions.InventoryRead, gl =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var f = view != null ? ItemFilter.From(ViewFilters(gl, "items", view)) : new ItemFilter
            {
                Search = search, Category = category, Type = type, Blocked = blocked, HasStock = hasStock, Costing = costing,
                GenProd = genProd, InvGroup = invGroup, Tax = tax
            };
            var rows = f.Apply(gl);
            var values = gl.ItemValues();
            IEnumerable<Item> sorted = sort switch
            {
                null or "no" => rows.OrderBy(i => i.No),
                "name" => rows.OrderBy(i => i.Name, StringComparer.Ordinal),
                "price" => rows.OrderBy(i => i.UnitPrice),
                "inventory" => rows.OrderBy(i => gl.ItemQty(i.Id)),
                "value" => rows.OrderBy(i => values.GetValueOrDefault(i.Id)),
                "category" => rows.OrderBy(i => i.Category),
                _ => throw new ArgumentException($"排序字段看不懂：{sort}（no / name / price / inventory / value / category）")
            };
            if (desc == true) sorted = sorted.Reverse();
            var size = Math.Clamp(pageSize ?? 100, 1, 1000);
            var p = Math.Max(1, page ?? 1);
            return new
            {
                total = rows.Count, page = p, pageSize = size, filters = f.ToDict(), ms = sw.ElapsedMilliseconds,
                items = sorted.Skip((p - 1) * size).Take(size).Select(i => new
                {
                    no = i.No, item = i.Name, type = i.Type.Text(), category = i.Category, baseUnit = i.Unit, costingMethod = i.Costing.Text(),
                    genProdPostingGroup = i.GenProd, inventoryPostingGroup = i.InvGroup,
                    salesTaxes = i.SalesTaxIds.Select(id => gl.M.Tax(id)?.Code).Where(x => x != null).ToList(),
                    purchaseTaxes = i.PurchaseTaxIds.Select(id => gl.M.Tax(id)?.Code).Where(x => x != null).ToList(),
                    unitPrice = i.UnitPrice, blocked = ItemFilter.BlockText(i), trackingCode = i.Tracking.Text(),
                    inventory = gl.ItemQty(i.Id), value = values.GetValueOrDefault(i.Id)
                }).ToList()
            };
        }));
        api.MapGet("/views", (HttpContext http, string? page) => Do(http, Permissions.ReportsRead, gl => ViewsOf(gl, page ?? "items")));
        api.MapPost("/views", (HttpContext http, ViewReq r) => WExempt(http, Permissions.SettingsManage, "设置变更", gl => gl.SaveView(r.Page ?? "items", r.Name, r.Filters ?? new())));
        api.MapDelete("/views/{page}/{name}", (HttpContext http, string page, string name) => WExempt(http, Permissions.SettingsManage, "设置变更", gl => new { deleted = gl.Views.RemoveAll(v => v.Page == page && v.Name == name) }));
        api.MapGet("/analysis/fields", (HttpContext http, string page) => Do(http, Permissions.ReportsRead, gl =>
            Analysis.For(gl, page).Fields.Select(f => new { name = f.Name, numeric = f.Numeric }).ToList()));
        api.MapPost("/analysis", (HttpContext http, AnalysisReq r) => Do(http, Permissions.ReportsRead, gl =>
        {
            var set = Analysis.For(gl, r.Page);
            var layout = r.Saved != null
                ? (gl.Analyses.FirstOrDefault(a => a.Page == r.Page && a.Name == r.Saved) ?? throw new ArgumentException($"没有保存的分析：{r.Saved}")).Layout
                : r.Layout ?? new AnaLayout();
            var res = Analysis.Pivot(Analysis.RowsOf(gl, r.Page, r.Filters), set, layout);
            var vals = layout.Values.Count > 0 ? layout.Values : [new AnaValue { Field = set.Fields[0].Name, Agg = "count" }];
            object Cells(Acc[]? a) => vals.Select((v, k) => a?[k].Get(v.Agg)).ToList();
            return new
            {
                ms = res.Ms, rowsIn = res.RowCount, layout,
                values = vals.Select(v => $"{v.Field}（{Analysis.AggText(v.Agg)}）"),
                columns = res.ColumnKeys, columnsCut = res.ColumnsCut,
                groups = res.Nodes.Count, groupsShown = Math.Min(res.Nodes.Count, 2000),
                rows = res.Nodes.Take(2000).Select(n => new
                {
                    path = n.Path, depth = n.Depth,
                    cells = res.ColumnKeys.ToDictionary(c => c, c => Cells(n.Cells.GetValueOrDefault(c))),
                    total = Cells(n.Cells.GetValueOrDefault(""))
                })
            };
        }));
        api.MapGet("/analyses", (HttpContext http, string? page) => Do(http, Permissions.ReportsRead, gl => gl.Analyses.Where(a => page == null || a.Page == page).ToList()));
        api.MapPost("/analyses", (HttpContext http, SaveAnalysisReq r) => WExempt(http, Permissions.SettingsManage, "设置变更", gl => gl.SaveAnalysis(r.Page, r.Name, r.Layout)));
        api.MapDelete("/analyses/{page}/{name}", (HttpContext http, string page, string name) => WExempt(http, Permissions.SettingsManage, "设置变更", gl => new { deleted = gl.Analyses.RemoveAll(a => a.Page == page && a.Name == name) }));

        // ---------- bulk & periods ----------
        api.MapPost("/bulk", (HttpContext http, BulkReq? r) => WExempt(http, Permissions.GlPost, "批量导入", gl =>
        {
            r ??= new BulkReq();
            return Bulk.Load(gl, r, Bulk.Generate(r));
        }));
        api.MapPut("/periods", (HttpContext http, PeriodReq r) => WExempt(http, Permissions.GlClose, "期间管理", gl =>
        {
            GlOps.SetPeriod(gl, r);
            return new { from = gl.AllowFrom.ToString("yyyy-MM-dd"), to = gl.AllowTo.ToString("yyyy-MM-dd") };
        }));
        api.MapGet("/periods/closed", (HttpContext http) => Do(http, Permissions.GlRead, gl => new
        {
            closedMonths = gl.ClosedMonths.OrderBy(x => x).ToList(),
            allowFrom = gl.AllowFrom.ToString("yyyy-MM-dd"),
            allowTo = gl.AllowTo.ToString("yyyy-MM-dd")
        }));
        api.MapPost("/periods/{year:int}/{month:int}/close", (HttpContext http, int year, int month) => WExempt(http, Permissions.GlClose, "期间管理", gl =>
        {
            var ym = gl.CloseMonth(year, month);
            return new { closed = ym, closedMonths = gl.ClosedMonths.OrderBy(x => x).ToList() };
        }));
        api.MapPost("/periods/{year:int}/{month:int}/reopen", (HttpContext http, int year, int month) => WExempt(http, Permissions.GlClose, "期间管理", gl =>
        {
            var ym = gl.ReopenMonth(year, month);
            return new { reopened = ym, closedMonths = gl.ClosedMonths.OrderBy(x => x).ToList() };
        }));

        // ---------- read ----------
        api.MapGet("/gl-entries", (HttpContext http, string? account, string? doc, DateTime? from, DateTime? to, string? dept, string? project) => Do(http, Permissions.GlRead, gl => gl.Entries
            .Where(e => account == null || gl.AccountMatches(e, account))
            .Where(e => doc == null || e.DocNo == doc)
            .Where(e => (from == null || e.Date >= from) && (to == null || e.Date <= to))
            .Where(e => (dept == null || e.Dept == dept) && (project == null || e.Project == project))
            .Select(e => EntryOut(gl, e)).ToList()));
        api.MapGet("/trial-balance", (HttpContext http, DateTime? asOf, DateTime? from, DateTime? to, bool? withClosing, bool? includeZero) => Do(http, Permissions.ReportsRead, gl =>
        {
            if (from is DateTime f && to is DateTime t)
            {
                var openMap = gl.Balances(f.AddDays(-1));
                var (drTurn, crTurn) = gl.Turnover(f, t, withClosing: withClosing ?? false);
                var postingAccs = gl.M.Accounts
                    .Where(a => gl.InfoOf(a.Id).Type == AccType.Posting)
                    .OrderBy(a => a.Code, StringComparer.Ordinal)
                    .Select(a =>
                    {
                        var op = openMap.GetValueOrDefault(a.Id);
                        var drT = drTurn.GetValueOrDefault(a.Id);
                        var crT = crTurn.GetValueOrDefault(a.Id);
                        var cl = op + drT - crT;
                        return new
                        {
                            code = a.Code, name = a.Name, account = a.Label,
                            openingDebit = Math.Max(op, 0m), openingCredit = Math.Max(-op, 0m),
                            periodDebit = drT, periodCredit = crT,
                            closingDebit = Math.Max(cl, 0m), closingCredit = Math.Max(-cl, 0m),
                            debit = Math.Max(cl, 0m), credit = Math.Max(-cl, 0m)
                        };
                    })
                    .Where(r => (includeZero ?? false) || r.openingDebit != 0 || r.openingCredit != 0 || r.periodDebit != 0 || r.periodCredit != 0 || r.closingDebit != 0 || r.closingCredit != 0)
                    .ToList();
                return new
                {
                    from = f.ToString("yyyy-MM-dd"),
                    to = t.ToString("yyyy-MM-dd"),
                    asOf = t.ToString("yyyy-MM-dd"),
                    accounts = postingAccs,
                    totalOpeningDebit = postingAccs.Sum(x => x.openingDebit),
                    totalOpeningCredit = postingAccs.Sum(x => x.openingCredit),
                    totalPeriodDebit = postingAccs.Sum(x => x.periodDebit),
                    totalPeriodCredit = postingAccs.Sum(x => x.periodCredit),
                    totalClosingDebit = postingAccs.Sum(x => x.closingDebit),
                    totalClosingCredit = postingAccs.Sum(x => x.closingCredit),
                    totalDebit = postingAccs.Sum(x => x.closingDebit),
                    totalCredit = postingAccs.Sum(x => x.closingCredit)
                };
            }
            var bal = gl.Balances(asOf ?? DateTime.MaxValue).Where(kv => kv.Value != 0).OrderBy(kv => gl.M.Acc(kv.Key)?.Code).ToList();
            return new
            {
                asOf = asOf?.ToString("yyyy-MM-dd"),
                accounts = bal.Select(kv => new { account = gl.M.AccLabel(kv.Key), debit = Math.Max(kv.Value, 0), credit = Math.Max(-kv.Value, 0) }),
                totalDebit = bal.Where(x => x.Value > 0).Sum(x => x.Value),
                totalCredit = bal.Where(x => x.Value < 0).Sum(x => -x.Value)
            };
        }));
        api.MapGet("/item-ledger", (HttpContext http, string item) => Do(http, Permissions.InventoryRead, gl =>
        {
            var i = GlOps.FindItem(gl.M, item);
            return new
            {
                item = i.Name, qty = gl.ItemQty(i.Id), value = gl.ItemValue(i.Id),
                valueByAccount = gl.ItemValueByAccount(i.Id).Where(kv => kv.Value != 0).ToDictionary(kv => gl.M.AccLabel(kv.Key), kv => kv.Value),
                entries = gl.Iles.Where(e => e.ItemId == i.Id).Select(e => new
                {
                    no = e.No, date = e.Date.ToString("yyyy-MM-dd"), doc = e.DocNo, location = gl.M.LocName(e.LocationId), qty = e.Qty,
                    lotNo = e.LotNo, serialNo = e.SerialNo, expiry = e.Expiry?.ToString("yyyy-MM-dd"),
                    account = gl.M.AccLabel(e.InvAccountId),
                    invoicedQuantity = (e.FromReceipt || e.FromShipment) ? gl.Values.Where(v => v.IleNo == e.No).Sum(v => v.InvoicedQty) : e.Qty,
                    costAmountExpected = gl.Values.Where(v => v.IleNo == e.No).Sum(v => v.ExpectedAmount),
                    costAmountActual = gl.Values.Where(v => v.IleNo == e.No).Sum(v => v.ActualAmount),
                    values = gl.Values.Where(v => v.IleNo == e.No).Select(v => InventoryCostApi.ValueOut(gl, v))
                })
            };
        }));
        api.MapGet("/documents", (HttpContext http) => Do(http, Permissions.GlRead, gl => gl.Docs.Where(d => d.Posted)
            .Select(d => new { no = d.No, type = d.Kind.Text(), date = d.Date.ToString("yyyy-MM-dd"), correctedBy = gl.CorrectedBy(d)?.No }).ToList()));
        api.MapGet("/documents/{no}", (HttpContext http, string no) => Do(http, Permissions.GlRead, gl =>
            DocOut(gl, gl.Doc(no) ?? throw new ArgumentException($"找不到单据：{no}"))));
        api.MapGet("/registers", (HttpContext http) => Do(http, Permissions.GlRead, gl => gl.Registers.Select(r => new { no = r.No, what = r.What, sourceCode = r.SourceCode, from = r.From, to = r.To }).ToList()));
    }
}
