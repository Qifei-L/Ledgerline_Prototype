using System.Text.Json;
namespace Ledgerline.Prototypes.GeneralLedger;

/// Local JSON API for the append-only G/L. No auth (prototype, local only).
public static class GlApi
{
    /// Run under one lock; domain errors become { "error": "..." }.
    static IResult Do(GlBook gl, Func<object> f)
    {
        lock (gl)
        {
            try { return Results.Ok(f()); }
            catch (ArgumentException e) { return Results.BadRequest(new { error = e.Message }); }
        }
    }

    /// A write: like Do, then the whole book is saved to data/book.json (also after a refused write, harmlessly).
    static IResult W(GlBook gl, Func<object> f)
    {
        lock (gl)
        {
            var r = Do(gl, f);
            GlStore.Save(gl);
            return r;
        }
    }

    static object DocOut(GlBook gl, GlDoc d) => new
    {
        no = d.No, type = d.Kind.Text(), date = d.Date.ToString("yyyy-MM-dd"),
        currency = d.Currency == "" ? null : d.Currency, currencyRate = d.Currency == "" ? (decimal?)null : d.Rate, dueDate = d.DueDate?.ToString("yyyy-MM-dd"),
        pmtDiscountDate = d.PmtDiscDate?.ToString("yyyy-MM-dd"), pmtDiscountPercent = d.PmtDiscPct, externalDocumentNo = d.ExtDocNo == "" ? null : d.ExtDocNo,
        ledgerEntries = gl.CvEntries.Where(e => e.DocId == d.Id && e.DocNo == d.No).Select(e => FinanceApi.CvOut(gl, e)),
        contact = gl.M.ContactById(d.ContactId)?.Name, location = d.LocationId == 0 ? null : gl.M.LocName(d.LocationId),
        toLocation = d.ToLocationId == 0 ? null : gl.M.LocName(d.ToLocationId),
        corrects = d.AppliesToDocId == 0 ? null : gl.Doc(d.AppliesToDocId)?.No, correctedBy = gl.CorrectedBy(d)?.No,
        register = d.RegisterNo, vatDate = (d.VatDate ?? d.Date).ToString("yyyy-MM-dd"),
        vatEntries = gl.VatEntries.Where(v => v.DocId == d.Id && v.DocNo == d.No).Select(v => VatOut(gl, v)),
        lines = d.Lines.Select(l => new
        {
            item = gl.M.ItemById(l.ItemId)?.Name, itemCharge = l.ChargeNo, qty = l.PriceQty, price = l.Price,
            unit = l.Uom ?? gl.M.ItemById(l.ItemId)?.Unit, qtyPerUnitOfMeasure = l.QtyPerUom, quantityBase = l.Uom == null ? (decimal?)null : l.Qty,
            receipt = l.ReceiptIleNo == 0 ? null : gl.Iles[l.ReceiptIleNo - 1].DocNo, receiptItemLedgerEntryNo = l.ReceiptIleNo == 0 ? (int?)null : l.ReceiptIleNo,
            assignmentMethod = l.ChargeNo == null ? null : InventoryCostOps.MethodText(l.AssignMethod),
            assignments = l.ChargeNo == null ? null : l.Assign.Select(a => new { itemLedgerEntryNo = a.IleNo, doc = gl.Iles[a.IleNo - 1].DocNo, item = gl.M.ItemById(gl.Iles[a.IleNo - 1].ItemId)?.Name, qtyToAssign = a.Qty, amountToAssign = a.Amount }), tax = gl.M.Tax(l.TaxCodeId)?.Code, whtProdPostingGroup = l.WhtProd,
            lotNo = l.LotNo, serialNo = l.SerialNo, expiry = l.Expiry?.ToString("yyyy-MM-dd"),
            account = l.AccountId == 0 ? null : gl.M.AccLabel(l.AccountId), debit = l.Debit, credit = l.Credit
        }),
        entries = gl.Entries.Where(e => e.DocId == d.Id).Select(e => EntryOut(gl, e))
    };

    static object JnlOut(JournalLine l) => new
    {
        lineNo = l.LineNo, date = l.Date.ToString("yyyy-MM-dd"), docType = l.DocType, docNo = l.DocNo, extDocNo = l.ExtDocNo,
        accountType = l.AccType.Text(), accountNo = l.AccNo, description = l.Description, amount = l.Amount,
        balAccountType = l.BalType?.Text(), balAccountNo = l.BalNo, dept = l.Dept, project = l.Project, reasonCode = l.ReasonCode,
        genPostingType = l.GenPostingType?.Text(), vatBusPostingGroup = l.VatBus, vatProdPostingGroup = l.VatProd,
        currency = l.Currency == "" ? null : l.Currency, appliesToDocNo = l.AppliesToDocNo, appliesToEntries = l.AppliesToEntries, dueDate = l.DueDate?.ToString("yyyy-MM-dd")
    };

    static object VatOut(GlBook gl, VatEntry v) => new
    {
        no = v.No, postingDate = v.PostingDate.ToString("yyyy-MM-dd"), vatDate = v.VatDate.ToString("yyyy-MM-dd"), docType = v.DocType, docNo = v.DocNo,
        type = v.Type.Text(), @base = v.Base, amount = v.Amount, nonDeductibleAmount = v.NonDeductible,
        vatBusPostingGroup = v.VatBus, vatProdPostingGroup = v.VatProd, vatIdentifier = v.Identifier, calcType = v.CalcType.Text(),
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

    static object CalcOut(GlBook gl, VatSetup v, TaxCalc c) => new
    {
        setup = v.Code, calcType = v.CalcType.Text(), use = c.Use.Text(), doc = c.Doc.Text(), lineAmount = c.LineAmount, @base = c.Base, tax = c.Tax,
        charged = c.Charged, intoLine = c.IntoLine, total = c.Base + c.Charged + (c.FullVat ? 0 : 0),
        unrealized = v.Unrealized.Text(),
        parts = c.Parts.Select(p => new
        {
            line = p.Index + 1, percent = p.Rep.Percent, entryType = p.EntryType.Text(), @base = p.Base, amount = p.Amount,
            account = p.Rep.AccountId == 0 ? "（本行科目）" : gl.M.AccLabel(p.Rep.AccountId), nonDeductible = p.Rep.IsNonDeductible,
            waitsOn = v.Unrealized != UnrealizedType.None && p.Rep.Unrealized
                ? gl.M.AccLabel(c.Use == TaxUse.Sale ? v.UnrealizedSalesAccountId : v.UnrealizedPurchAccountId) : null,
            tags = p.Rep.Tags
        })
    };

    static object VatSetupOut(GlBook gl, VatSetup v) => new
    {
        vatBusPostingGroup = v.VatBus, vatProdPostingGroup = v.VatProd, vatIdentifier = v.Identifier, percent = v.Rate * 100,
        calcType = v.CalcType.Text(), priceIncluded = v.PriceIncluded, division = v.Division,
        salesVat = gl.M.Code(v.SalesAccountId), purchaseVat = gl.M.Code(v.PurchaseAccountId),
        reverseChargeVat = gl.M.Code(v.ReverseChargeAccountId), nonDeductiblePercent = v.NonDeductiblePercent,
        repartition = v.Repartition.Select(r => RepOut(gl, r)),
        unrealized = v.Unrealized.Text(), unrealizedSalesAccount = gl.M.Code(v.UnrealizedSalesAccountId), unrealizedPurchaseAccount = gl.M.Code(v.UnrealizedPurchAccountId),
        taxPaymentForm = v.TaxPaymentForm == "" ? null : v.TaxPaymentForm,
        vatClause = v.Clause, blocked = v.Blocked
    };

    static object VatSettingsOut(GlBook gl) => new
    {
        vatRounding = gl.M.Vat.Rounding, maxVatDifference = gl.M.Vat.MaxVatDifference, useVatDate = gl.M.Vat.UseVatDate,
        vatSettlementAccount = gl.M.AccLabel(gl.M.Vat.SettlementAccountId)
    };

    static object StmtLineOut(VatStatementLine l, decimal? amount = null, bool withAmount = false) => new
    {
        lineNo = l.LineNo, rowNo = l.RowNo, description = l.Description, type = l.Type.Text(), accountTotaling = l.AccountTotaling,
        postingType = l.PostingType?.Text(), vatBusPostingGroup = l.VatBus, vatProdPostingGroup = l.VatProd, amountType = l.AmountType.Text(),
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
            account = gl.M.AccLabel(x.AccountId), vatBusPostingGroup = x.VatBus, vatProdPostingGroup = x.VatProd, type = x.Type.Text(),
            calcType = x.Calc.Text(), @base = x.Base, amount = x.Amount, entries = x.Count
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

    /// A G/L entry; 附加币种金额 (additionalCurrencyAmount) only on entries that have one (a book with an additional reporting currency).
    static object EntryOut(GlBook gl, GlEntry e)
    {
        var o = EntryBase(gl, e);
        if (e.AddCurrAmount is not { } acy) return o;
        var n = System.Text.Json.JsonSerializer.SerializeToNode(o)!.AsObject();
        n["additionalCurrencyAmount"] = acy;
        return n;
    }

    static object EntryBase(GlBook gl, GlEntry e) => new
    {
        no = e.No, date = e.Date.ToString("yyyy-MM-dd"), doc = e.DocNo, account = gl.M.AccLabel(e.AccountId),
        debit = e.Debit, credit = e.Credit, contact = gl.M.ContactById(e.ContactId)?.Name,
        location = e.LocationId == 0 ? null : gl.M.LocName(e.LocationId), memo = e.Memo, source = e.Source, register = e.RegisterNo,
        dept = e.Dept, project = e.Project, transaction = e.TransactionNo,
        sourceCode = e.SourceCode, reasonCode = e.ReasonCode, correction = e.Correction,
        genPostingType = e.GenPostingType?.Text(), vatBusPostingGroup = e.VatBus, vatProdPostingGroup = e.VatProd, vatAmount = e.VatAmount == 0 ? (decimal?)null : e.VatAmount,
        reversedBy = e.ReversedByNo == 0 ? (int?)null : e.ReversedByNo, reversalOf = e.ReversalOfNo == 0 ? (int?)null : e.ReversalOfNo,
        closing = e.Closing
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
        item = i.Name, type = i.Type.Text(), baseUnit = i.Unit, category = i.Category, costingMethod = i.Costing.Text(),
        genProdPostingGroup = i.GenProd, inventoryPostingGroup = i.InvGroup, vatProdPostingGroup = i.VatProd, whtProdPostingGroup = i.WhtProd,
        unitCost = gl.UnitCost(i), lastDirectCost = gl.LastDirectCost(i), standardCost = i.StandardCost, indirectCostPercent = i.IndirectCostPercent,
        costIsAdjusted = gl.CostAdjusted(i),
        unitPrice = i.UnitPrice, profitPercent = gl.ShownProfitPercent(i), priceProfitCalc = i.PriceCalc.Text(), priceForSales = gl.EffectivePrice(i),
        blocked = i.Blocked, salesBlocked = i.SalesBlocked, purchaseBlocked = i.PurchaseBlocked, trackingCode = i.Tracking.Text(),
        tracking = gl.OnHand(i.Id).Select(x => new { lot = x.Lot, serial = x.Serial, location = gl.M.LocName(x.Location), qty = x.Qty, expiry = x.Expiry?.ToString("yyyy-MM-dd") }),
        inventory = gl.ItemQty(i.Id), value = gl.ItemValue(i.Id), grossWeight = i.GrossWeight, netWeight = i.NetWeight, unitVolume = i.UnitVolume,
        unitsOfMeasure = i.Uoms.Select(u => new { code = u.Code, qtyPerUnitOfMeasure = u.QtyPer }),
        purchUnitOfMeasure = i.PurchUom == "" ? i.Unit : i.PurchUom, salesUnitOfMeasure = i.SalesUom == "" ? i.Unit : i.SalesUom
    };

    static object ContactOut(Contact c) => new
    {
        name = c.Name, customer = c.IsCustomer, vendor = c.IsVendor, genBusPostingGroup = c.GenBus, vatBusPostingGroup = c.VatBus,
        customerPostingGroup = c.CustomerGroup, vendorPostingGroup = c.VendorGroup, vatRegistrationNo = c.VatRegNo, country = c.Country,
        whtBusPostingGroup = c.WhtBus, currencyCode = c.Currency == "" ? null : c.Currency, paymentTermsCode = c.PaymentTerms == "" ? null : c.PaymentTerms,
        reminderTermsCode = c.ReminderTerms == "" ? null : c.ReminderTerms, finChargeTermsCode = c.FinChargeTerms == "" ? null : c.FinChargeTerms,
        creditLimit = c.CreditLimit, applicationMethod = c.ApplyToOldest ? "apply-to-oldest" : "manual"
    };

    static object CompanyOut(CompanyInfo c) => new
    {
        code = c.Code, name = c.Name, country = c.Country, currency = c.Currency, amountDecimals = c.AmountDecimals, vatDueDay = c.VatDueDay,
        returnCurrency = c.ReturnCurrency == "" ? c.Currency : c.ReturnCurrency, returnCurrencyDecimals = c.ReturnCurrency == "" ? c.AmountDecimals : c.ReturnCurrencyDecimals,
        returnRateSource = c.ReturnRateSource == "" ? null : c.ReturnRateSource
    };

    static object WhtSetupOut(GlBook gl, WhtSetup w) => new
    {
        whtBusPostingGroup = w.WhtBus, whtProdPostingGroup = w.WhtProd, percent = w.Percent, payableAccount = gl.M.Code(w.PayableAccountId),
        prepaidAccount = gl.M.Code(w.PrepaidAccountId), revenueType = w.RevenueType, returnForm = w.ReturnForm,
        repartition = w.Repartition.Select(r => RepOut(gl, r))
    };

    static object WhtOut(GlBook gl, WhtEntry w) => new
    {
        no = w.No, date = w.Date.ToString("yyyy-MM-dd"), type = w.Type.Text(), doc = w.DocNo, invoice = w.InvoiceNo, contact = gl.M.ContactById(w.ContactId)?.Name,
        vatRegistrationNo = w.VatRegNo, whtBusPostingGroup = w.WhtBus, whtProdPostingGroup = w.WhtProd, returnForm = w.ReturnForm, revenueType = w.RevenueType,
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
        api.MapGet("/companies", (GlBook gl) => Do(gl, () => Demo.Companies.All.Select(c => new
        {
            code = c.Code, name = c.Name, country = c.Country, currency = c.Currency, amountDecimals = c.Decimals,
            open = c.Code == gl.Company.Code, created = c.Code == gl.Company.Code || Demo.Companies.Exists(c.Code)
        }).ToList()));
        api.MapGet("/company", (GlBook gl) => Do(gl, () => CompanyOut(gl.Company)));
        api.MapPost("/companies/{code}/open", (GlBook gl, string code) => W(gl, () => { gl.OpenCompany(code); return CompanyOut(gl.Company); }));

        // ---------- 预扣税 (WHT, BC Asia-Pacific style) ----------
        api.MapGet("/wht/setup", (GlBook gl) => Do(gl, () => new
        {
            whtBusPostingGroups = gl.M.WhtBusGroups, whtProdPostingGroups = gl.M.WhtProdGroups, whtPostingSetup = gl.M.WhtSetups.Select(w => WhtSetupOut(gl, w))
        }));
        api.MapPut("/setup/wht", (GlBook gl, WhtSetupReq r) => W(gl, () => WhtSetupOut(gl, GlOps.PutWhtSetup(gl.M, r))));
        api.MapPost("/wht/payments", (GlBook gl, WhtPaymentReq r) => W(gl, () => Timed(gl, () => gl.PostWhtPayment(r))));
        api.MapPost("/payments", (GlBook gl, WhtPaymentReq r) => W(gl, () => Timed(gl, () => gl.PostWhtPayment(r))));
        api.MapGet("/wht/entries", (GlBook gl, string? form, DateTime? from, DateTime? to) => Do(gl, () =>
            gl.WhtIn(form, from ?? DateTime.MinValue, to ?? DateTime.MaxValue).Select(w => WhtOut(gl, w)).ToList()));
        api.MapGet("/wht/report", (GlBook gl, string? form, DateTime from, DateTime to) => Do(gl, () => new
        {
            from = from.ToString("yyyy-MM-dd"), to = to.ToString("yyyy-MM-dd"), form,
            lines = gl.WhtReport(form, from, to),
            totals = gl.WhtIn(form, from, to).GroupBy(w => w.ReturnForm).Select(g => new { returnForm = g.Key, count = g.Count(), @base = g.Sum(x => x.Base), amount = g.Sum(x => x.Amount) })
        }));

        // ---------- write ----------
        api.MapPost("/reset", (GlBook gl, ResetReq? r) => W(gl, () =>
        {
            gl.Reset(r?.Empty ?? false);
            return new { company = gl.Company.Code, book = r?.Empty == true ? "空账（只有基础设置）" : "演示账簿" };
        }));
        api.MapPost("/accounts", (GlBook gl, AccountReq r) => W(gl, () => GlOps.AddGlAccount(gl, r).Label));
        api.MapPut("/accounts/{code}", (GlBook gl, string code, RenameReq r) => W(gl, () => GlOps.RenameAccount(gl.M, code, r.Name).Label));
        api.MapPost("/locations", (GlBook gl, LocationReq r) => W(gl, () => GlOps.AddLocation(gl.M, r).Name));
        api.MapPost("/contacts", (GlBook gl, ContactReq r) => W(gl, () =>
        {
            var c = GlOps.AddContact(gl.M, r);
            if (r.Dept != null || r.Project != null) gl.ContactDims[c.Id] = (r.Dept, r.Project);
            return ContactOut(c);
        }));
        api.MapPut("/contacts/{name}", (GlBook gl, string name, ContactReq r) => W(gl, () =>
        {
            var c = GlOps.Named(gl.M.Contacts, x => x.Name, name, "往来方");
            GlOps.SetContact(gl.M, c, r);
            return ContactOut(c);
        }));
        api.MapPost("/item-categories", (GlBook gl, CategoryReq r) => W(gl, () => GlOps.AddCategory(gl.M, r).Code));
        api.MapGet("/item-categories", (GlBook gl) => Do(gl, () =>
        {
            var (direct, total) = gl.M.CategoryCounts();
            return gl.M.CategoryTree().Select(x => new
            {
                code = x.Cat.Code, description = x.Cat.Description, parent = x.Cat.Parent, level = x.Depth,
                items = direct.GetValueOrDefault(x.Cat.Code), itemsIncludingChildren = total.GetValueOrDefault(x.Cat.Code)
            }).ToList();
        }));
        api.MapPost("/item-templates", (GlBook gl, TemplateReq r) => W(gl, () => GlOps.PutTemplate(gl.M, r).Code));
        api.MapPost("/items", (GlBook gl, ItemReq r) => W(gl, () =>
        {
            var i = GlOps.AddItem(gl.M, r);
            if (r.Dept != null || r.Project != null) gl.ItemDims[i.Id] = (r.Dept, r.Project);
            return ItemOut(gl, i);
        }));
        api.MapGet("/items/{name}", (GlBook gl, string name) => Do(gl, () => ItemOut(gl, GlOps.FindItem(gl.M, name))));
        api.MapPut("/items/{name}", (GlBook gl, string name, ItemReq r) => W(gl, () =>
        {
            var i = GlOps.FindItem(gl.M, name);
            // 标准成本: not changed directly while there is stock (BC: revaluation journal / standard cost worksheet).
            if (r.StandardCost is { } sc) gl.CheckStandardCostChange(i, sc);
            if (r.CostingMethod is { } cm && (cm is "standard" or "标准") != (i.Costing == CostingMethod.Standard) && gl.ItemQty(i.Id) != 0)
                throw new ArgumentException($"{i.Name} 还有库存，不能改成或改掉标准成本计价（BC：有分录后不能改计价方法）");
            GlOps.SetItem(gl.M, i, r);
            return new { item = ItemOut(gl, i), note = "只影响以后过账" };
        }));
        // Posting setup tables (one row per exact combination; PUT creates or replaces the row)
        api.MapPut("/setup/general", (GlBook gl, GeneralSetupReq r) => W(gl, () => { GlOps.PutGeneralSetup(gl.M, r); return gl.M.GeneralSetups.Count; }));
        api.MapPut("/setup/inventory", (GlBook gl, InventorySetupReq r) => W(gl, () => { GlOps.PutInventorySetup(gl.M, r); return gl.M.InventorySetups.Count; }));
        api.MapPut("/setup/vat", (GlBook gl, VatSetupReq r) => W(gl, () => VatSetupOut(gl, GlOps.PutVatSetup(gl.M, r))));
        api.MapPut("/posting-groups", (GlBook gl, GroupReq r) => W(gl, () => GlOps.PutGroup(gl.M, r)));
        api.MapPut("/setup/customer-groups", (GlBook gl, PartyGroupReq r) => W(gl, () => GlOps.PutPartyGroup(gl.M, gl.M.CustomerGroups, r).Code));
        api.MapPut("/setup/vendor-groups", (GlBook gl, PartyGroupReq r) => W(gl, () => GlOps.PutPartyGroup(gl.M, gl.M.VendorGroups, r).Code));
        api.MapPost("/documents", (GlBook gl, DocReq r) => W(gl, () => Timed(gl, () => GlOps.Post(gl, r))));
        api.MapPost("/documents/{no}/reverse", (GlBook gl, string no, ReverseReq? r) => W(gl, () => Timed(gl, () => GlOps.Reverse(gl, no, r))));
        api.MapPost("/adjust-cost", (GlBook gl, AdjustCostReq? r) => W(gl, () =>
        {
            var e0 = gl.Entries.Count;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var n = gl.AdjustCost(r?.Items is { Count: > 0 } its ? its.Select(x => GlOps.FindItem(gl.M, x).Id).ToHashSet() : null);
            return new { ms = sw.ElapsedMilliseconds, valueEntriesAppended = n, glEntriesAppended = gl.Entries.Count - e0, register = n == 0 ? (int?)null : gl.Registers.Last().No };
        }));

        api.MapGet("/settings", (GlBook gl) => Do(gl, () => Settings(gl)));
        api.MapPut("/settings", (GlBook gl, SettingsReq r) => W(gl, () =>
        {
            GlOps.SetSettings(gl, r);
            return Settings(gl);
        }));
        api.MapGet("/change-log", (GlBook gl, string? table, string? record, DateTime? from, DateTime? to) => Do(gl, () => gl.M.ChangeLog
            .Where(c => (table == null || c.Table == table) && (record == null || c.Record.Contains(record)))
            .Where(c => (from == null || c.Time >= from) && (to == null || c.Time < to.Value.AddDays(1)))
            .Select(c => new { c.No, time = c.Time.ToString("yyyy-MM-dd HH:mm"), c.User, c.Table, c.Record, c.Field, c.Old, c.New, c.Type }).ToList()));

        // ---------- 一般日记账 (General Journal) ----------
        api.MapPost("/journals/{batch}/lines", (GlBook gl, string batch, System.Text.Json.JsonElement body) => W(gl, () =>
        {
            var o = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
            var reqs = body.ValueKind == System.Text.Json.JsonValueKind.Array
                ? body.Deserialize<List<JournalLineReq>>(o)! : [body.Deserialize<JournalLineReq>(o)!];
            return reqs.Select(x => JnlOut(gl.AddJournalLine(batch, x))).ToList();
        }));
        api.MapDelete("/journals/{batch}/lines/{lineNo:int}", (GlBook gl, string batch, int lineNo) => W(gl, () => { gl.DeleteJournalLine(batch, lineNo); return new { deleted = lineNo }; }));
        api.MapGet("/journals/{batch}", (GlBook gl, string batch) => Do(gl, () =>
        {
            var b = gl.Batch(batch);
            return new
            {
                template = b.Template, batch = b.Name, lines = b.Lines.Select(JnlOut),
                totalBalance = gl.Unbalanced(b.Lines), errors = gl.JournalErrors(b)
            };
        }));
        // 预览过账: the batch posted inside GlBook.DryRun (the same code as /post), so the applications' realized / unrealized gains and
        // losses, discounts and tolerance are in it; with errors, only the lines' own G/L entries (nothing can post).
        api.MapPost("/journals/{batch}/preview", (GlBook gl, string batch) => Do(gl, () =>
        {
            var p = gl.PreviewBatch(batch);
            return new
            {
                errors = gl.JournalErrors(gl.Batch(batch)) is { Count: > 0 } errs ? errs : p.Error == null ? [] : [p.Error],
                entries = p.Entries.Select(e => new
                {
                    date = e.Date.ToString("yyyy-MM-dd"), doc = e.DocNo, account = gl.M.AccLabel(e.AccountId), debit = e.Debit, credit = e.Credit,
                    memo = e.Memo, source = e.Source, dept = e.Dept, project = e.Project, reasonCode = e.ReasonCode,
                    additionalCurrencyAmount = e.AddCurrAmount
                }),
                detailedEntries = p.Dtl.Where(x => x.Type != DtlType.InitialEntry).Select(x => new
                {
                    side = x.Side.Text(), entryNo = x.EntryNo, type = x.Type.Text(), doc = x.DocNo, currency = x.Currency == "" ? null : x.Currency,
                    amount = x.Amount, amountLcy = x.AmountLcy, appliedEntryNo = x.AppliedEntryNo == 0 ? (int?)null : x.AppliedEntryNo
                })
            };
        }));
        api.MapPost("/journals/{batch}/post", (GlBook gl, string batch) => W(gl, () => RegOut(gl, gl.PostJournal(batch))));
        api.MapGet("/posted-journals", (GlBook gl) => Do(gl, () => gl.PostedJournals.Select(l => new { batch = l.Batch, register = l.RegisterNo, line = JnlOut(l) }).ToList()));

        // ---------- Business Central G/L features ----------
        api.MapPut("/dimensions/defaults", (GlBook gl, DimDefaultReq r) => W(gl, () => GlOps.SetDefaultDims(gl, r)));
        api.MapPost("/gl-entries/{no:int}/reverse-transaction", (GlBook gl, int no, ReverseReq? r) => W(gl, () => RegOut(gl, gl.ReverseTransaction(no, r?.Correction, r?.ReasonCode))));
        api.MapPost("/registers/{no:int}/reverse", (GlBook gl, int no, ReverseReq? r) => W(gl, () => RegOut(gl, gl.ReverseRegister(no, r?.Correction, r?.ReasonCode))));
        api.MapPost("/recurring", (GlBook gl, RecurringReq r) => W(gl, () => GlOps.AddRecurring(gl, r).Name));
        api.MapPost("/recurring/run", (GlBook gl, RunRecurringReq r) => W(gl, () => gl.RunRecurring(r.Date).Select(d => DocOut(gl, d)).ToList()));
        api.MapPost("/close-year", (GlBook gl, CloseYearReq r) => W(gl, () =>
            RegOut(gl, gl.CloseYear(r.Year, r.Account == null ? gl.RetainedEarningsId : gl.M.AccByCode(r.Account)))));
        api.MapPut("/budget", (GlBook gl, List<BudgetReq> rows) => W(gl, () => { foreach (var b in rows) GlOps.SetBudget(gl, b); return new { rows = rows.Count }; }));
        api.MapGet("/chart", (GlBook gl, DateTime? from, DateTime? to) => Do(gl, () =>
        {
            DateTime f = from ?? DateTime.MinValue, t = to ?? DateTime.MaxValue;
            var (net, bal) = gl.Sums(f, t, false);
            return gl.Chart().Select(x => { var (n, b) = gl.Amounts(x.Acc, f, t, false, net, bal); return new { code = x.Acc.Code, name = x.Acc.Name, type = x.Info.Type.Text(), totaling = x.Info.Totaling, indent = x.Indent, netChange = n, balance = b }; }).ToList();
        }));
        api.MapGet("/navigate", (GlBook gl, string doc, DateTime? date) => Do(gl, () => new
        {
            doc, date = date?.ToString("yyyy-MM-dd"),
            glEntries = gl.Entries.Count(e => e.DocNo == doc && (date == null || e.Date == date)),
            itemLedgerEntries = gl.Iles.Count(e => e.DocNo == doc && (date == null || e.Date == date)),
            valueEntries = gl.Values.Count(v => v.DocNo == doc || gl.Iles[v.IleNo - 1].DocNo == doc),
            contactEntries = gl.Entries.Count(e => e.DocNo == doc && gl.M.PartyAccounts().Contains(e.AccountId)),
            vatEntries = gl.VatEntries.Count(v => v.DocNo == doc && (date == null || v.PostingDate == date))
        }));

        // ---------- 增值税 (VAT) ----------
        api.MapGet("/vat/setup", (GlBook gl) => Do(gl, () => new
        {
            settings = VatSettingsOut(gl), vatBusPostingGroups = gl.M.VatBusGroups, vatProdPostingGroups = gl.M.VatProdGroups,
            vatPostingSetup = gl.M.VatSetups.Select(v => VatSetupOut(gl, v))
        }));
        api.MapPut("/vat/settings", (GlBook gl, VatSettingsReq r) => W(gl, () => { GlOps.SetVatSettings(gl.M, r); return VatSettingsOut(gl); }));
        api.MapPost("/vat/compute", (GlBook gl, TaxCalcReq r) => Do(gl, () =>
        {
            var v = gl.M.VatRow(r.VatBusPostingGroup ?? "", r.VatProdPostingGroup ?? "");
            return CalcOut(gl, v, TaxEngine.Compute(v, TaxText.ParseUse(r.Use), TaxText.ParseDoc(r.Doc), r.Amount, r.AmountIncludesTax));
        }));
        api.MapPost("/vat/tax-payments", (GlBook gl, TaxPaymentReq r) => W(gl, () => DocOut(gl, gl.PostTaxPayment(r))));
        api.MapGet("/vat/return-currency", (GlBook gl) => Do(gl, () => new
        {
            company = CompanyOut(gl.Company),
            rates = gl.M.ReturnRates.Select(x => new { currency = x.Currency, date = x.Date.ToString("yyyy-MM-dd"), rate = x.Rate, source = x.Source })
        }));
        api.MapPut("/vat/return-currency", (GlBook gl, ReturnCurrencyReq r) => W(gl, () => CompanyOut(GlOps.SetReturnCurrency(gl.M, r))));
        api.MapGet("/vat/entries", (GlBook gl, DateTime? from, DateTime? to, string? type, string? vatBus, string? vatProd, bool? closed, string? doc, string? tag) => Do(gl, () =>
            gl.VatEntries.Where(v => (from == null || v.VatDate >= from) && (to == null || v.VatDate <= to))
                .Where(v => (type == null || v.Type.Text() == type || v.Type.ToString().Equals(type, StringComparison.OrdinalIgnoreCase))
                    && (vatBus == null || v.VatBus == vatBus) && (vatProd == null || v.VatProd == vatProd)
                    && (closed == null || v.Closed == closed) && (doc == null || v.DocNo == doc) && (tag == null || v.Tags.Contains(tag)))
                .Select(v => VatOut(gl, v)).ToList()));
        api.MapGet("/vat/statements", (GlBook gl) => Do(gl, () => gl.M.VatStatementNames.Select(n => new
        {
            template = n.Template, name = n.Name, description = n.Description, lines = gl.StatementLines(n.Template, n.Name).Select(l => StmtLineOut(l))
        }).ToList()));
        api.MapPut("/vat/statements/{template}/{name}", (GlBook gl, string template, string name, VatStatementReq r) => W(gl, () =>
            GlOps.PutVatStatement(gl.M, template, name, r).Select(l => StmtLineOut(l)).ToList()));
        api.MapGet("/vat/statements/{template}/{name}/preview", (GlBook gl, string template, string name, DateTime from, DateTime to, string? selection, bool? returnCurrency) => Do(gl, () =>
        {
            var conv = returnCurrency == true ? gl.ReturnConversion(to) : null;
            return new
            {
                template, name, from = from.ToString("yyyy-MM-dd"), to = to.ToString("yyyy-MM-dd"), selection = selection ?? "all",
                currency = conv?.Currency ?? gl.Company.Currency, rate = conv?.Rate,
                lines = gl.CalcStatement(template, name, from, to, selection ?? "all", conv).Select(x => StmtLineOut(x.Line, x.Amount, true))
            };
        }));
        api.MapGet("/vat/statements/{template}/{name}/lines/{lineNo:int}/entries", (GlBook gl, string template, string name, int lineNo, DateTime from, DateTime to, string? selection) =>
            Do(gl, () => gl.DrillStatement(template, name, lineNo, from, to, selection ?? "all").Select(v => VatOut(gl, v)).ToList()));
        api.MapGet("/vat/periods", (GlBook gl) => Do(gl, () => gl.VatPeriods.Select(PeriodOut).ToList()));
        api.MapPost("/vat/periods", (GlBook gl, VatPeriodsReq r) => W(gl, () => gl.CreateVatPeriods(r.Year).Select(PeriodOut).ToList()));
        api.MapGet("/vat/returns", (GlBook gl) => Do(gl, () => gl.VatReturns.Select(r => ReturnOut(gl, r)).ToList()));
        api.MapGet("/vat/returns/{no}", (GlBook gl, string no) => Do(gl, () => ReturnOut(gl, gl.Return(no))));
        api.MapPost("/vat/returns", (GlBook gl, VatReturnReq r) => W(gl, () => ReturnOut(gl, gl.CreateVatReturn(r.Period, r.Template, r.Statement))));
        api.MapPost("/vat/returns/{no}/{action}", (GlBook gl, string no, string action) => W(gl, () => ReturnOut(gl, action switch
        {
            "suggest" => gl.SuggestReturnLines(no), "release" => gl.ReleaseReturn(no), "reopen" => gl.ReopenReturn(no), "submit" => gl.SubmitReturn(no),
            _ => throw new ArgumentException($"动作看不懂：{action}（suggest / release / reopen / submit）")
        })));
        api.MapGet("/vat/returns/{no}/boxes/{box}/entries", (GlBook gl, string no, string box) => Do(gl, () =>
        {
            var r = gl.Return(no);
            var line = gl.StatementLines(r.Template, r.Statement).FirstOrDefault(l => l.BoxNo == box) ?? throw new ArgumentException($"没有栏号 {box}");
            return gl.DrillStatement(r.Template, r.Statement, line.LineNo, r.Start, r.End, r.Selection).Select(v => VatOut(gl, v)).ToList();
        }));
        api.MapPost("/vat/settlement", (GlBook gl, VatSettleReq r) =>
            r.Post ? W(gl, () => SettleOut(gl, gl.SettleVat(r.From, r.To, r.PostingDate ?? r.To, r.DocNo, true)))
                   : Do(gl, () => SettleOut(gl, gl.SettleVat(r.From, r.To, r.PostingDate ?? r.To, r.DocNo, false))));
        api.MapGet("/vat/settlements", (GlBook gl) => Do(gl, () => gl.Registers.Where(x => x.SourceCode == "VATSTMT").Select(x => RegOut(gl, x)).ToList()));

        // ---------- many items, list views, analysis mode ----------
        api.MapPost("/bulk-items", (GlBook gl, BulkItemsReq? r) =>
        {
            lock (gl)
            {
                var res = Do(gl, () => BulkItems.Run(gl, r ?? new BulkItemsReq()));
                var sw = System.Diagnostics.Stopwatch.StartNew();
                GlStore.Save(gl);
                Console.WriteLine($"bulk-items: saved in {sw.ElapsedMilliseconds} ms");
                return res;
            }
        });
        api.MapGet("/items", (GlBook gl, string? search, string? category, string? type, string? blocked, bool? hasStock, string? costing,
            string? genProd, string? invGroup, string? vatProd, string? view, string? sort, bool? desc, int? page, int? pageSize) => Do(gl, () =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var f = view != null ? ItemFilter.From(ViewFilters(gl, "items", view)) : new ItemFilter
            {
                Search = search, Category = category, Type = type, Blocked = blocked, HasStock = hasStock, Costing = costing,
                GenProd = genProd, InvGroup = invGroup, VatProd = vatProd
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
                    genProdPostingGroup = i.GenProd, inventoryPostingGroup = i.InvGroup, vatProdPostingGroup = i.VatProd,
                    unitPrice = i.UnitPrice, blocked = ItemFilter.BlockText(i), trackingCode = i.Tracking.Text(),
                    inventory = gl.ItemQty(i.Id), value = values.GetValueOrDefault(i.Id)
                }).ToList()
            };
        }));
        api.MapGet("/views", (GlBook gl, string? page) => Do(gl, () => ViewsOf(gl, page ?? "items")));
        api.MapPost("/views", (GlBook gl, ViewReq r) => W(gl, () => gl.SaveView(r.Page ?? "items", r.Name, r.Filters ?? new())));
        api.MapDelete("/views/{page}/{name}", (GlBook gl, string page, string name) => W(gl, () => new { deleted = gl.Views.RemoveAll(v => v.Page == page && v.Name == name) }));
        api.MapGet("/analysis/fields", (GlBook gl, string page) => Do(gl, () =>
            Analysis.For(gl, page).Fields.Select(f => new { name = f.Name, numeric = f.Numeric }).ToList()));
        api.MapPost("/analysis", (GlBook gl, AnalysisReq r) => Do(gl, () =>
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
        api.MapGet("/analyses", (GlBook gl, string? page) => Do(gl, () => gl.Analyses.Where(a => page == null || a.Page == page).ToList()));
        api.MapPost("/analyses", (GlBook gl, SaveAnalysisReq r) => W(gl, () => gl.SaveAnalysis(r.Page, r.Name, r.Layout)));
        api.MapDelete("/analyses/{page}/{name}", (GlBook gl, string page, string name) => W(gl, () => new { deleted = gl.Analyses.RemoveAll(a => a.Page == page && a.Name == name) }));

        // ---------- bulk ----------
        api.MapPost("/bulk", (GlBook gl, BulkReq? r) => W(gl, () =>
        {
            r ??= new BulkReq();
            return Bulk.Load(gl, r, Bulk.Generate(r));
        }));
        api.MapPut("/periods", (GlBook gl, PeriodReq r) => W(gl, () =>
        {
            GlOps.SetPeriod(gl, r);
            return new { from = gl.AllowFrom.ToString("yyyy-MM-dd"), to = gl.AllowTo.ToString("yyyy-MM-dd") };
        }));

        // ---------- read ----------
        api.MapGet("/gl-entries", (GlBook gl, string? account, string? doc, DateTime? from, DateTime? to, string? dept, string? project) => Do(gl, () => gl.Entries
            .Where(e => account == null || gl.AccountMatches(e, account))
            .Where(e => doc == null || e.DocNo == doc)
            .Where(e => (from == null || e.Date >= from) && (to == null || e.Date <= to))
            .Where(e => (dept == null || e.Dept == dept) && (project == null || e.Project == project))
            .Select(e => EntryOut(gl, e)).ToList()));
        // acy=true: 以附加报告币种显示金额 (BC Trial Balance: Show Amounts in Add. Reporting Currency): the ACY balances.
        api.MapGet("/trial-balance", (GlBook gl, DateTime? asOf, bool? acy) => Do(gl, () =>
        {
            if (acy == true && gl.Arc == null) throw new ArgumentException("总账设置没有附加报告币种（先运行「调整附加报告币种」）");
            var bal = (acy == true ? gl.AcyBalances(asOf ?? DateTime.MaxValue) : gl.Balances(asOf ?? DateTime.MaxValue))
                .Where(kv => kv.Value != 0).OrderBy(kv => gl.M.Acc(kv.Key)?.Code).ToList();
            if (acy == true)
                return (object)new
                {
                    asOf = asOf?.ToString("yyyy-MM-dd"), currency = gl.Arc,
                    accounts = bal.Select(kv => new { account = gl.M.AccLabel(kv.Key), debit = Math.Max(kv.Value, 0), credit = Math.Max(-kv.Value, 0) }),
                    totalDebit = bal.Where(x => x.Value > 0).Sum(x => x.Value),
                    totalCredit = bal.Where(x => x.Value < 0).Sum(x => -x.Value)
                };
            return new
            {
                asOf = asOf?.ToString("yyyy-MM-dd"),
                accounts = bal.Select(kv => new { account = gl.M.AccLabel(kv.Key), debit = Math.Max(kv.Value, 0), credit = Math.Max(-kv.Value, 0) }),
                totalDebit = bal.Where(x => x.Value > 0).Sum(x => x.Value),
                totalCredit = bal.Where(x => x.Value < 0).Sum(x => -x.Value)
            };
        }));
        api.MapGet("/item-ledger", (GlBook gl, string item) => Do(gl, () =>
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
                    invoicedQuantity = e.FromReceipt ? gl.Values.Where(v => v.IleNo == e.No).Sum(v => v.InvoicedQty) : e.Qty,
                    costAmountExpected = gl.Values.Where(v => v.IleNo == e.No).Sum(v => v.ExpectedAmount),
                    costAmountActual = gl.Values.Where(v => v.IleNo == e.No).Sum(v => v.ActualAmount),
                    values = gl.Values.Where(v => v.IleNo == e.No).Select(v => InventoryCostApi.ValueOut(gl, v))
                })
            };
        }));
        api.MapGet("/documents", (GlBook gl) => Do(gl, () => gl.Docs.Where(d => d.Posted)
            .Select(d => new { no = d.No, type = d.Kind.Text(), date = d.Date.ToString("yyyy-MM-dd"), correctedBy = gl.CorrectedBy(d)?.No }).ToList()));
        api.MapGet("/documents/{no}", (GlBook gl, string no) => Do(gl, () =>
            DocOut(gl, gl.Doc(no) ?? throw new ArgumentException($"找不到单据：{no}"))));
        api.MapGet("/registers", (GlBook gl) => Do(gl, () => gl.Registers.Select(r => new { no = r.No, what = r.What, sourceCode = r.SourceCode, from = r.From, to = r.To }).ToList()));
    }
}
