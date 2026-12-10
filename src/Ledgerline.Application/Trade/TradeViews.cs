using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Application.Trade;

// 购销应用层交给界面和 API 的只读数据：在加锁时从账本抄出来，不带账本里的原对象。
// 字段名就是 API 的 JSON 字段名（驼峰），改名会改 API。

public sealed record OrderView(int Id, string No, string Type, string Contact, string Date, string Location, string? Currency, string? ExternalDocumentNo,
    decimal PrepaymentPercent, string Status, IReadOnlyList<OrderLineView> Lines, IReadOnlyList<string> PostedDocuments, string? Comment = null,
    string? ReasonCode = null, string? PaymentTerms = null, string? DueDate = null, string? VatDate = null, string? Dept = null, string? Project = null,
    string? DocumentDate = null, decimal? CurrencyRate = null, bool PricesIncludeTax = false, string? Salesperson = null,
    DocAddress? ShipTo = null, DocAddress? BillTo = null)
{
    /// 版本：每保存一次加 1；保存时带回来，别人先改过就拒绝。
    public int Version { get; init; } = 1;
}
/// Item 是商品名（还没选商品的草稿行为空）；ItemId 是商品系统号（没选为 0）。DefaultTaxes = 行上没选税时开票会用的税（商品默认税经往来方税务映射）。
public sealed record OrderLineView(int LineNo, string Item, decimal Qty, decimal Price, IReadOnlyList<string>? Taxes, decimal QtyDelivered, decimal QtyInvoiced,
    decimal PrepaidGross, decimal PrepaidDeducted, int ItemId = 0, string? Dept = null, string? Project = null, IReadOnlyList<string>? DefaultTaxes = null,
    decimal LineDiscountPct = 0);
/// 订单过账出的一张单据：单号、类型、日期；CanUndo = 收货单 / 发货单上还有没开票、可以撤销的数量。
public sealed record OrderDocView(string No, string Type, string Date, bool IsReceiptOrShipment, bool CanUndo);
/// 订单页、发票页（界面只读）：往来方（按名称）、仓库、币种代码、税种（未冻结）、默认仓库、默认过账日期、
/// 「默认发货 / 收货数量」是不是空白（是的话收发货对话框默认填 0）。
public sealed record TradeDocPageData(IReadOnlyList<PartyPick> Parties, IReadOnlyList<string> Locations, IReadOnlyList<string> Currencies,
    IReadOnlyList<TaxPick> Taxes, string? DefaultLocation, DateTime PostDate, bool BlankQtyToShip, bool BlankQtyToReceive,
    IReadOnlyList<CodePick>? ReasonCodes = null, IReadOnlyList<CodePick>? PaymentTerms = null,
    IReadOnlyList<CodePick>? PaymentMethods = null, IReadOnlyList<CodePick>? ShipmentMethods = null, IReadOnlyList<CodePick>? ShippingAgents = null,
    IReadOnlyList<CodePick>? GenBusGroups = null, IReadOnlyList<PartyGroupPick>? CustomerGroups = null, IReadOnlyList<PartyGroupPick>? VendorGroups = null,
    IReadOnlyList<GenSetupPick>? GenSetups = null);
/// 一般过账设置的一行（只要发票表头用的）：业务组 × 产品组 → 销售科目、采购科目（代码 名称；空 = 没填）。
public sealed record GenSetupPick(string Bus, string Prod, string Sales, string Purchase);
/// 选客户 / 供应商过账组用：代码、说明、应收 / 应付科目（代码 名称）、备选组。
public sealed record PartyGroupPick(string Code, string Description, string Account, IReadOnlyList<string> Alternatives);
/// 选往来方用：名称、是不是客户 / 供应商、卡片上的币种（空 = 本位币）、付款条件、默认部门 / 项目（默认维度）；
/// 卡片上客户一边 / 供应商一边的付款方式、运输方式，客户一边的承运商（空 = 没有）。
public sealed record PartyPick(int Id, string Name, bool IsCustomer, bool IsVendor, string Currency, string PaymentTerms = "",
    string? Dept = null, string? Project = null,
    string CustPaymentMethod = "", string CustShipmentMethod = "", string CustShippingAgent = "",
    string VendPaymentMethod = "", string VendShipmentMethod = "",
    string GenBus = "", string? CustomerGroup = null, string? VendorGroup = null);
/// FullTax = 全额税（整笔都是税，要填税基）。
public sealed record TaxPick(string Code, string Name, decimal Rate, bool FullTax = false);
/// 选代码用（原因代码、付款条件）：代码和说明。
public sealed record CodePick(string Code, string Description);
/// 采购发票附加费行要选的：商品附加费、可以分摊附加费的已过账采购收货单 / 采购发票、逐条分摊用的入库分录。
public sealed record InvoiceChargePageData(IReadOnlyList<ItemChargePick> Charges, IReadOnlyList<InboundDocPick> InboundDocs,
    IReadOnlyList<InboundEntryPick>? InboundEntries = null);
public sealed record ItemChargePick(string No, string Description);
/// 已过账、有入库数量的采购收货单 / 采购发票：单号、类型、供应商、日期。
public sealed record InboundDocPick(string No, string Type, string Contact, string Date);
/// 一条采购入库商品分类账分录（附加费逐条分摊用）：分录号、单号、商品、数量、日期。
public sealed record InboundEntryPick(int Entry, string DocNo, string Item, decimal Qty, string Date);
/// 还没开票的已过账收货行 / 发货行（从收货单 / 发货单带入用）：单号、第几行、日期、商品、批号 / 序列号、剩多少没开票、单价。
public sealed record SourceLinePick(string DocNo, int LineNo, string Date, string Item, string? Track, decimal Open, decimal Price);
/// 单据合计：按过账同一算法（试过账）算出。Currency 空 = 本位币；Net / Tax / Gross 是单据币种，*Lcy 是本位币；
/// Error 不空 = 现在过不了账（原因），税额和含税合计算不出来，只给不含税的行金额合计 LineNet。
/// Parallel：每个平行币种的含税合计、税额（按单据上的平行币种汇率，没填按汇率表；账套没有平行币种时为空）。
/// TaxByCategory：税额按税的类别（增值税 / 预扣税 / 其他税）分开，本位币，类别按枚举顺序。
public sealed record DocTotalsView(string? Currency, decimal LineNet, decimal? Gross, decimal? GrossLcy, decimal? TaxLcy, decimal? NetLcy, string? Error,
    IReadOnlyList<Ledgerline.Application.Ledger.DocParallelTotalView>? Parallel = null, IReadOnlyList<DocTaxPartView>? TaxByCategory = null);
/// 单据合计里一类税的税额（本位币）：Category 是类别名称。
public sealed record DocTaxPartView(string Category, decimal AmountLcy);

/// 发票打印页（界面只读）：已过账的销售 / 采购发票、贷项、借项。金额都是正数。
/// Lines / Net / Taxes / Gross 是单据币种（Currency）；Others 是同一张发票折成本位币和各平行币种的合计
/// （本位币取总账，平行币种取过账时记在往来分录和税务分录上的平行币种金额）。
public sealed record InvoicePrintView(string No, string Title, string Company, DateTime Date, DateTime? DocumentDate, DateTime? DueDate,
    string ContactLabel, string ContactName, string ContactVatRegNo, string? BillTo, string ExtDocNo, string PaymentTerms,
    string Currency, int Decimals, bool PriceIncluded, IReadOnlyList<InvoicePrintLine> Lines,
    decimal Net, IReadOnlyList<InvoicePrintTax> Taxes, decimal Gross, IReadOnlyList<InvoicePrintTotal> Others);
public sealed record InvoicePrintLine(int LineNo, string No, string Desc, decimal Qty, string Unit, decimal Price, decimal DiscPct, decimal Amount);
/// 一种税（按税种名称）在单据币种下的税额。
public sealed record InvoicePrintTax(string Name, decimal Amount);
/// 一个币种下的合计：本位币（Parallel = false）或平行币种。Rate = 1 单据币种合多少这个币种（含税合计相除得出，只作参考）。
public sealed record InvoicePrintTotal(string Currency, int Decimals, bool Parallel, decimal Net, decimal Tax, decimal Gross, decimal Rate);

/// 发票草稿：Side = sales / purchase，Type = 销售发票 / 采购发票，Status = 未过账 / 已过账；PostedDocument 是过账出的发票单号。
/// PostsAsBill = 只有科目行（过账成费用发票 / 账单：按往来方的付款条件，不另带增值税日期）。
public sealed record InvoiceDraftView(int Id, string No, string Side, string Type, string Status, int ContactId, string? Contact, string Date,
    string? DueDate, string? Location, string? Currency, string? ExternalDocumentNo, string? Comment, string? PostedDocument, decimal TotalAmount,
    IReadOnlyList<InvoiceDraftLineView> Lines, string? ReasonCode = null, string? VatDate = null, string? PaymentTerms = null,
    string? Dept = null, string? Project = null, bool PostsAsBill = false, string? DocumentDate = null, decimal? CurrencyRate = null, bool PricesIncludeTax = false,
    string? Salesperson = null, DocAddress? ShipTo = null, DocAddress? BillTo = null, IReadOnlyDictionary<string, decimal>? ParallelRates = null,
    string? PaymentMethod = null, string? ShipmentMethod = null, string? ShippingAgent = null, string? PackageTrackingNo = null,
    decimal InvoiceDiscountPct = 0, decimal InvoiceDiscountAmount = 0, string? GenBus = null, string? PartyGroup = null)
{
    /// 版本：每保存一次加 1；保存时带回来，别人先改过就拒绝。
    public int Version { get; init; } = 1;
}
/// 发票草稿的一行：LineType = Item / Account / Charge；商品（系统号、名称）、科目（代码、「代码 名称」）或商品附加费编号；税种代码；
/// 附加费行的分摊到的单据和分摊方式（没选为空）、逐条分摊；全额税的税基；从收货单 / 发货单带入的来源单号和行。
/// Deferral = 行上选的递延模板代码（空 = 不递延），DeferralStart / DeferralPeriods = 行上改的开始日期、期数（空 = 按模板）。
public sealed record InvoiceDraftLineView(int LineNo, string LineType, int ItemId, string? Item, string? Account, string? AccountLabel,
    string Description, decimal Qty, decimal UnitPrice, decimal Amount, IReadOnlyList<string> Taxes, string? Lot, string? Serial, string? Expiry,
    string? Dept, string? Project, string? Charge = null, IReadOnlyList<string>? AssignTo = null, ChargeAssignMethod? AssignMethod = null,
    decimal? VatBaseAmount = null, string? SourceDoc = null, int? SourceLine = null, IReadOnlyList<AssignReq>? Assignments = null,
    decimal LineDiscountPct = 0, string? Deferral = null, string? DeferralStart = null, int? DeferralPeriods = null);

public sealed record PriceView(int Id, string Type, string Item, string? Contact, string? Currency, decimal MinQty, decimal UnitPrice, string? StartDate, string? EndDate);
/// 价格表页（界面只读）：价格行、往来方（按名称排）、币种、按系统号的商品。
public sealed record PriceListPageData(List<PriceLine> Lines, List<Contact> Contacts, List<Currency> Currencies, IReadOnlyDictionary<int, Item> Items);
/// 过账后得到的单据：单号、类型、日期。
public sealed record DocRefView(string No, string Type, string Date);
public sealed record CorrectView(DocRefView CreditMemo, DocReq NewInvoice);
public sealed record PrepaymentSetupView(string? SalesAccount, string? PurchaseAccount);

public static class TradeViews
{
    // 草稿订单可以先没选往来方、商品（系统号 0）：名称为空。
    public static OrderView Order(GlBook gl, TradeOrder o) => new OrderView(o.Id, o.No, o.Side.Text(), gl.M.ContactById(o.ContactId)?.Name ?? "", o.Date.ToString("yyyy-MM-dd"),
        gl.M.LocName(o.LocationId), o.Currency == "" ? null : o.Currency, o.ExtDocNo == "" ? null : o.ExtDocNo, o.PrepaymentPct, o.Status.Text(),
        o.Lines.Select(l => new OrderLineView(l.LineNo, gl.M.ItemById(l.ItemId)?.Name ?? "", l.Qty, l.Price,
            l.TaxIds?.Select(id => gl.M.Tax(id)!.Code).ToList(), l.QtyDelivered, l.QtyInvoiced, l.PrepaidGross, l.PrepaidDeducted, l.ItemId,
            l.Dept, l.Project, l.TaxIds == null ? OrderOps.DefaultTaxCodes(gl.M, o, l) : null, l.LineDiscountPct)).ToList(),
        o.PostedDocs.ToList(), o.Comment == "" ? null : o.Comment,
        o.ReasonCode, o.PaymentTerms, o.DueDate?.ToString("yyyy-MM-dd"), o.VatDate?.ToString("yyyy-MM-dd"), o.Dept, o.Project,
        o.DocumentDate?.ToString("yyyy-MM-dd"), o.CurrencyRate, o.PricesIncludeTax, o.Salesperson, o.ShipTo, o.BillTo) with { Version = o.Version };

    public static InvoiceDraftView InvoiceDraft(GlBook gl, InvoiceDraft d) => new InvoiceDraftView(d.Id, d.No, d.Side == OrderSide.Sales ? "sales" : "purchase",
        InvoiceDraftOps.InvoiceText(d.Side), d.Status.StatusText(), d.ContactId, gl.M.ContactById(d.ContactId)?.Name, d.Date.ToString("yyyy-MM-dd"),
        d.DueDate?.ToString("yyyy-MM-dd"), d.LocationId == 0 ? null : gl.M.LocName(d.LocationId), d.Currency == "" ? null : d.Currency,
        d.ExtDocNo == "" ? null : d.ExtDocNo, d.Comment == "" ? null : d.Comment, d.PostedDocNo == "" ? null : d.PostedDocNo, d.Lines.Sum(l => l.Amount),
        d.Lines.Select(l => new InvoiceDraftLineView(l.LineNo, l.LineType, l.ItemId, l.ItemId == 0 ? null : gl.M.ItemById(l.ItemId)?.Name,
            l.AccountId == 0 ? null : gl.M.Code(l.AccountId), l.AccountId == 0 ? null : gl.M.AccLabel(l.AccountId), l.Description, l.Qty, l.UnitPrice,
            l.Amount, l.TaxIds.Select(id => gl.M.Tax(id)?.Code).Where(x => x != null).Select(x => x!).ToList(), l.LotNo, l.SerialNo,
            l.Expiry?.ToString("yyyy-MM-dd"), l.Dept, l.Project, l.ChargeNo, l.AssignToDocs.ToList(),
            l.AssignMethod == ChargeAssignMethod.None ? null : l.AssignMethod, l.VatBaseAmount, l.SourceDocNo, l.SourceLineNo, l.Assignments.ToList(), l.LineDiscountPct,
            l.DeferralCode, l.DeferralStart?.ToString("yyyy-MM-dd"), l.DeferralPeriods)).ToList(),
        d.ReasonCode, d.VatDate?.ToString("yyyy-MM-dd"), d.PaymentTerms, d.Dept, d.Project, InvoiceDraftOps.PostsAsBill(d),
        d.DocumentDate?.ToString("yyyy-MM-dd"), d.CurrencyRate, d.PricesIncludeTax, d.Salesperson, d.ShipTo, d.BillTo,
        d.ParallelRates?.ToDictionary(kv => kv.Key, kv => kv.Value),
        d.PaymentMethod, d.ShipmentMethod, d.ShippingAgent, d.PackageTrackingNo,
        d.InvoiceDiscountPct, InvoiceDraftOps.InvoiceDiscountAmount(gl, d),
        // 过账组：单据上改的，没改 = 往来方卡片上的（页面下拉显示的就是过账会用的）。
        d.GenBus ?? gl.M.ContactById(d.ContactId)?.GenBus,
        d.PartyGroup ?? (gl.M.ContactById(d.ContactId) is { } pc ? d.Side == OrderSide.Sales ? pc.CustomerGroup : pc.VendorGroup : null)) with { Version = d.Version };

    /// 一张单据过账会得出的合计：试过账（GlBook.DryRun，和过账同一算法），从往来分录取含税合计（单据币种、本位币），
    /// 从税务分录取税额（本位币）。过不了账时只给行金额合计和原因。
    public static DocTotalsView Totals(GlBook gl, string? currency, decimal lineNet, Func<object?> post)
    {
        var p = gl.DryRunForTotals(L.T("Total"), post);
        var cur = string.IsNullOrEmpty(currency) ? null : currency;
        if (p.Error != null) return new DocTotalsView(cur, lineNet, null, null, null, null, p.Error);
        var cv = p.Cv.FirstOrDefault();
        decimal? gross = cv == null ? null : Math.Abs(cv.Amount), grossLcy = cv == null ? null : Math.Abs(cv.AmountLcy);
        var taxLcy = Math.Abs(p.Vat.Sum(v => v.Amount));
        var byCategory = p.Vat.GroupBy(v => gl.M.Tax(v.TaxId)?.Category ?? TaxCategory.Vat).OrderBy(g => g.Key)
            .Select(g => new DocTaxPartView(g.Key.Text(), Math.Abs(g.Sum(v => v.Amount)))).ToList();
        return new DocTotalsView(cur, lineNet, gross, grossLcy, taxLcy, grossLcy - taxLcy, null, ParallelTotals(gl, p), byCategory);
    }

    /// 试过账出的平行币种合计：往来分录（初始明细）上的平行币种金额是含税合计，税务分录上的是税额；都取正数。
    public static IReadOnlyList<Ledgerline.Application.Ledger.DocParallelTotalView>? ParallelTotals(GlBook gl, PostingPreview p) =>
        gl.M.ParallelCurrencies.Count == 0 ? null : gl.M.ParallelCurrencies.Select(pc => new Ledgerline.Application.Ledger.DocParallelTotalView(pc.Currency, pc.Decimals,
            Math.Abs(p.Dtl.Where(x => x.Type == DtlType.InitialEntry).Sum(x => x.Parallel?.GetValueOrDefault(pc.Slot) ?? 0)),
            Math.Abs(p.Vat.Sum(v => v.Par(VatAmountType.Amount, pc.Slot))))).ToList();
}
