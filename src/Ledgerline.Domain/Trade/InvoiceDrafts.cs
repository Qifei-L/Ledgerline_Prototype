using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

// 发票草稿 (BC: Sales Invoice / Purchase Invoice before posting): the accountant enters an invoice, it is saved as a draft
// while typing (lines may still lack an item, account, quantity or price), edited, then posted. Posting goes through the
// existing invoice postings unchanged, so there stays one way to post an invoice:
//   商品行、附加费行 → GlOps.Post with a "sale" / "purchase" DocReq (the 销售发票 / 采购发票 the API and MCP post);
//   科目行 → GlBook.PostBill with a BillReq (费用发票 / 费用账单).
// A purchase invoice may mix 商品行、附加费行 and 科目行: it then posts through GlOps.Post, its 科目行 posted as a purchase debit
// note's G/L account lines are; so does a purchase invoice whose 科目行 include a negative amount. A sales invoice keeps 科目行 on their own.
// 附加费行 (BC: Charge (Item)) only on a purchase invoice: the existing charge posting (InventoryCostOps.ChargeLine) takes
// purchase invoices / purchase debit notes only, and assigns to posted purchase receipts / invoices, not to this invoice's own lines.
// The draft keeps its own number (SID- / PID-); the posted invoice gets its own number from the posting.

public enum InvoiceDraftStatus { Open, Posted }

/// 发票草稿：往来方、日期、到期日（空 = 按往来方的付款条件）、仓库、币种、外部单据号、备注和行。
public class InvoiceDraft
{
    /// 版本：新建 = 1，每保存一次加 1（并发修改检查用）。
    public int Version { get; set; } = 1;
    public int Id { get; set; }
    public string No { get; set; } = "";
    public OrderSide Side { get; set; }
    /// 0 = 还没选往来方。
    public int ContactId { get; set; }
    public DateTime Date { get; set; }
    /// 单据日期（空 = 过账日期）：到期日、付款折扣日期从它算。
    public DateTime? DocumentDate { get; set; }
    public DateTime? DueDate { get; set; }
    /// 汇率 typed on the draft (foreign currency only; null = the rate table's on the posting date).
    public decimal? CurrencyRate { get; set; }
    /// 平行币种汇率 typed on the draft: 币种 → 1 本位币 = ? 该币种（null / 没有的币种 = 汇率表里换算日期那天的）。
    public Dictionary<string, decimal>? ParallelRates { get; set; }
    /// 价格含税：行上的单价 / 金额含税，过账时倒算出税（false = 不含税）。
    public bool PricesIncludeTax { get; set; }
    /// 销售员 / 采购员代码（空 = 没有）。
    public string? Salesperson { get; set; }
    /// 地址快照：收货地址 / 开票地址（采购：收货地址 / 供应商地址）。
    public DocAddress? ShipTo { get; set; }
    public DocAddress? BillTo { get; set; }
    public int LocationId { get; set; }
    /// 币种: blank = LCY.
    public string Currency { get; set; } = "";
    public string ExtDocNo { get; set; } = "";
    public string Comment { get; set; } = "";
    /// 原因代码、增值税日期（空 = 过账日期）、付款条件（空 = 往来方卡片上的）、部门、项目（行上没填的过账时用它们）。
    public string? ReasonCode { get; set; }
    public DateTime? VatDate { get; set; }
    public string? PaymentTerms { get; set; }
    public string? Dept { get; set; }
    public string? Project { get; set; }
    /// BC 发票上有的四项，只记在单据上、不影响过账：付款方式、运输方式、承运商（代码，空 = 没有）、运单号。
    public string? PaymentMethod { get; set; }
    public string? ShipmentMethod { get; set; }
    public string? ShippingAgent { get; set; }
    public string? PackageTrackingNo { get; set; }
    /// 整单折扣 %（BC: Invoice Discount %；0 = 没有）：在行折扣之后再打一次，只对商品行、附加费行算，科目行不算（BC 的默认）。
    /// 过账时并进每行的折扣 % 里（见 PostRequest），过账本身不改。
    public decimal InvoiceDiscountPct { get; set; }
    /// 只对这张发票改的一般业务过账组、客户 / 供应商过账组（null = 往来方卡片上的）。
    public string? GenBus { get; set; }
    public string? PartyGroup { get; set; }
    public InvoiceDraftStatus Status { get; set; }
    /// 过账出的发票单号（未过账时为空）。
    public string PostedDocNo { get; set; } = "";
    /// 更正自: the posted invoice / bill this draft corrects (its posting first 冲销es it); null = an ordinary draft.
    public string? CorrectsDocNo { get; set; }
    public List<InvoiceDraftLine> Lines { get; set; } = new();
}

/// 发票草稿的一行：商品行（商品、数量、单价）、附加费行（商品附加费、数量、单价、分摊方式、分摊到的收货单 / 发票）
/// 或科目行（会计选的科目、金额，可以是负数）；税由会计在行上选（不选 = 不带税）。
public class InvoiceDraftLine
{
    public int LineNo { get; set; }
    /// "Item" / "Account" / "Charge"
    public string LineType { get; set; } = "Item";
    public int ItemId { get; set; }
    public int AccountId { get; set; }
    /// 附加费行的商品附加费编号（没选为空）。
    public string? ChargeNo { get; set; }
    /// 附加费行分摊到的已过账采购收货单 / 采购发票单号（会计选的）。
    public List<string> AssignToDocs { get; set; } = new();
    /// 附加费行的分摊方式（None = 没选）。
    public ChargeAssignMethod AssignMethod { get; set; }
    public string Description { get; set; } = "";
    public decimal Qty { get; set; }
    public decimal UnitPrice { get; set; }
    /// 行折扣 %（商品行、附加费行；0 = 没有）：Amount = 数量 × 单价 × (1 − 折扣 %)。
    public decimal LineDiscountPct { get; set; }
    public decimal Amount { get; set; }
    public List<int> TaxIds { get; set; } = new();
    public string? LotNo { get; set; }
    public string? SerialNo { get; set; }
    public DateTime? Expiry { get; set; }
    public string? Dept { get; set; }
    public string? Project { get; set; }
    /// 全额税行的税基（空 = 不另给）。
    public decimal? VatBaseAmount { get; set; }
    /// 从已过账的采购收货单（采购发票）/ 销售发货单（销售发票）带入的商品行：来源单号和它的第几行（空 = 不是带入的）。
    public string? SourceDocNo { get; set; }
    public int? SourceLineNo { get; set; }
    /// 附加费行「逐条分摊」：每条入库商品分类账分录分多少数量。
    public List<AssignReq> Assignments { get; set; } = new();
    /// 递延：会计在行上选的递延模板代码（空 = 不递延），和行上改的开始日期、期数（空 = 按模板）。过账时整张递延计划一次过完。
    public string? DeferralCode { get; set; }
    public DateTime? DeferralStart { get; set; }
    public int? DeferralPeriods { get; set; }
}

public partial class BcMaster
{
    [System.Text.Json.Serialization.JsonConverter(typeof(Ledgerline.Domain.Tables.RowTableJson))]
    public Ledgerline.Domain.Tables.IInvoiceDraftTable InvoiceDrafts { get; set; } = new Ledgerline.Domain.Tables.MemInvoiceDraftTable();
}

/// SourceDoc / SourceLine：从已过账收货单 / 发货单的第几行带入；VatBaseAmount：全额税行的税基；Assignments：附加费逐条分摊。
/// Deferral：递延模板代码（空 = 不递延）；DeferralStart / DeferralPeriods：行上改的开始日期、期数（空 = 按模板）。
public record InvoiceDraftLineReq(string? LineType = null, string? Item = null, string? Account = null, string? Description = null,
    decimal? Qty = null, decimal? UnitPrice = null, decimal? Amount = null, List<string>? Taxes = null,
    string? Lot = null, string? Serial = null, DateTime? Expiry = null, string? Dept = null, string? Project = null,
    string? Charge = null, List<string>? AssignTo = null, ChargeAssignMethod AssignMethod = ChargeAssignMethod.None,
    decimal? VatBaseAmount = null, string? SourceDoc = null, int? SourceLine = null, List<AssignReq>? Assignments = null,
    decimal? LineDiscountPct = null, string? Deferral = null, DateTime? DeferralStart = null, int? DeferralPeriods = null);

/// 发票草稿保存：Side = sales / purchase；往来方、行可以先空着，过账时才查。PaymentTermsCode 空 = 往来方卡片上的付款条件。
public record InvoiceDraftReq(string Side, string? Contact = null, DateTime? Date = null, DateTime? DueDate = null, string? Location = null,
    string? CurrencyCode = null, string? ExternalDocNo = null, string? Comment = null, List<InvoiceDraftLineReq>? Lines = null,
    string? ReasonCode = null, DateTime? VatDate = null, string? PaymentTermsCode = null, string? Dept = null, string? Project = null,
    DateTime? DocumentDate = null, decimal? CurrencyRate = null, bool? PricesIncludeTax = null, string? Salesperson = null,
    DocAddress? ShipTo = null, DocAddress? BillTo = null, Dictionary<string, decimal>? ParallelRates = null,
    string? PaymentMethodCode = null, string? ShipmentMethodCode = null, string? ShippingAgentCode = null, string? PackageTrackingNo = null,
    decimal? InvoiceDiscountPct = null, string? GenBus = null, string? PartyGroup = null, int? Version = null);

public static class InvoiceDraftOps
{
    /// 一行过账用的折扣 %：行折扣之后再打整单折扣（商品行、附加费行）。没有整单折扣时就是行折扣本身。
    public static decimal EffectiveDiscPct(InvoiceDraft d, InvoiceDraftLine l) =>
        d.InvoiceDiscountPct == 0 || l.LineType == "Account" ? l.LineDiscountPct
        : 100 - (100 - l.LineDiscountPct) * (100 - d.InvoiceDiscountPct) / 100;

    /// 整单折扣折掉的金额（单据币种）：各商品行、附加费行打整单折扣前后的差。
    public static decimal InvoiceDiscountAmount(GlBook gl, InvoiceDraft d) =>
        d.InvoiceDiscountPct == 0 ? 0 : d.Lines.Where(l => l.LineType != "Account")
            .Sum(l => l.Amount - GlBook.LineAmount(l.Qty, l.UnitPrice, EffectiveDiscPct(d, l), gl.DecimalsOf(d.Currency)));

    public static string InvoiceText(OrderSide s) => s == OrderSide.Sales ? L.T("Sales invoice") : L.T("Purchase invoice");
    public static string DraftPrefix(OrderSide s) => s == OrderSide.Sales ? "SID" : "PID";
    public static string StatusText(this InvoiceDraftStatus s) => s == InvoiceDraftStatus.Open ? L.T("Unposted") : L.T("Posted");

    static string Table(OrderSide s) => InvoiceText(s);

    static int NextNo(BcMaster m, OrderSide side)
    {
        return m.InvoiceDrafts.NextSeq(DraftPrefix(side), true);
    }

    public static InvoiceDraft Draft(BcMaster m, string no) =>
        m.InvoiceDrafts.ByNo(no, true)
        ?? throw new Ledgerline.Domain.Platform.NotFoundDomainException(L.T("Invoice draft not found: {0}", no));

    static InvoiceDraft OpenDraft(BcMaster m, string no)
    {
        var d = Draft(m, no);
        if (d.Status != InvoiceDraftStatus.Open) throw new ArgumentException(L.T("{0} is already posted", d.No));
        return d;
    }

    /// 保存草稿：no 空 = 新建，否则改这张未过账的草稿。往来方、商品、科目、数量、单价、金额都可以先空着（页面边填边存）；
    /// 填了的要认得出来（往来方是这一边的、商品没冻结、附加费、科目和税种存在）。数量、单价不能是负数；科目行的金额可以是负数
    /// （比如把已记的费用转进商品成本），过账时由过账去查。商品行没填单价时按价格表取默认价（和贷项通知单一样）；
    /// 科目、税种、附加费的分摊方式和分摊到的单据从不默认。
    public static InvoiceDraft SaveDraft(GlBook gl, string? no, InvoiceDraftReq r)
    {
        var m = gl.M;
        var side = OrderText.ParseSide(r.Side);
        InvoiceDraft? d = null;
        if (!string.IsNullOrWhiteSpace(no))
        {
            d = OpenDraft(m, no);
            DraftVersion.Check(d.Version, r.Version);
            if (d.Side != side) throw new ArgumentException(L.T("{0} is {1}", d.No, Table(d.Side)));
        }
        m.CheckCurrency(r.CurrencyCode, Table(side));
        Contact? c = null;
        if (!string.IsNullOrWhiteSpace(r.Contact))
        {
            c = GlOps.NamedContact(m.Contacts, r.Contact.Trim(), side == OrderSide.Sales ? L.T("Customer") : L.T("Vendor"));
            if (side == OrderSide.Sales && !c.IsCustomer) throw new ArgumentException(L.T("{0} is not a customer", c.Name));
            if (side == OrderSide.Purchase && !c.IsVendor) throw new ArgumentException(L.T("{0} is not a vendor", c.Name));
        }
        var contactId = c?.Id ?? 0;
        var currency = r.CurrencyCode ?? c?.Currency ?? "";
        if (currency != "") gl.Cur(currency);
        var date = (r.Date ?? gl.Today()).Date;
        var locationId = string.IsNullOrWhiteSpace(r.Location) ? m.DefaultLocationForNew : m.RequireLocationId(r.Location, L.T("{0} saved", Table(side))).Value;
        var decimals = gl.DecimalsOf(currency);
        var reason = string.IsNullOrWhiteSpace(r.ReasonCode) ? null : r.ReasonCode.Trim();
        if (reason != null && m.ReasonCodes.All(x => x.Code != reason)) throw new ArgumentException(L.T("Reason code not found: {0}", reason));
        var terms = string.IsNullOrWhiteSpace(r.PaymentTermsCode) ? null : r.PaymentTermsCode.Trim();
        if (terms != null) gl.Terms(terms);
        // 付款方式、运输方式、承运商：填了的要是设置里有的代码。
        static string? Pick<T>(string? code, IEnumerable<T> list, Func<T, string> key, string what)
        {
            if (string.IsNullOrWhiteSpace(code)) return null;
            var v = code.Trim();
            return list.Any(x => key(x) == v) ? v : throw new ArgumentException(L.T("{0} not found: {1}", what, v));
        }
        var payMethod = Pick(r.PaymentMethodCode, m.PaymentMethods, x => x.Code, L.T("Payment method"));
        var shipMethod = Pick(r.ShipmentMethodCode, m.ShipmentMethods, x => x.Code, L.T("Shipment method"));
        var agent = Pick(r.ShippingAgentCode, m.ShippingAgents, x => x.Code, L.T("Carrier"));
        if (r.InvoiceDiscountPct is < 0 or > 100) throw new ArgumentException(L.T("Invoice discount % must be between 0 and 100"));

        var lines = new List<InvoiceDraftLine>();
        foreach (var (l, n) in (r.Lines ?? []).Select((l, i) => (l, i + 1)))
        {
            var type = LineType(l);
            if (type == "Charge" && side == OrderSide.Sales) throw new ArgumentException(L.T("Line {0}: sales invoices cannot have item charge lines", n));
            if (l.Qty is < 0) throw new ArgumentException(L.T("Line {0}: quantity cannot be less than 0", n));
            if (l.UnitPrice is < 0) throw new ArgumentException(L.T("Line {0}: unit price cannot be less than 0", n));
            var taxIds = new List<int>();
            foreach (var code in (l.Taxes ?? []).Where(x => !string.IsNullOrWhiteSpace(x)))
            {
                var t = m.TaxByCode(code.Trim());
                if (t.Blocked) throw new ArgumentException(L.T("Tax {0} is frozen", t.Code));
                if (!taxIds.Contains(t.Id)) taxIds.Add(t.Id);
            }
            var line = new InvoiceDraftLine
            {
                LineNo = n, LineType = type, TaxIds = taxIds, Description = l.Description?.Trim() ?? "",
                Dept = string.IsNullOrWhiteSpace(l.Dept) ? null : l.Dept.Trim(),
                Project = string.IsNullOrWhiteSpace(l.Project) ? null : l.Project.Trim(),
                VatBaseAmount = l.VatBaseAmount
            };
            // 递延：模板要存在；能不能递延（库存商品、附加费、全额税行不能）过账时才查。
            (line.DeferralCode, line.DeferralStart, line.DeferralPeriods) = DeferralOps.LineChoice(m, l.Deferral, l.DeferralStart, l.DeferralPeriods, n);
            if (type == "Account")
            {
                line.AccountId = string.IsNullOrWhiteSpace(l.Account) ? 0 : m.AccByCode(l.Account.Trim());
                line.Qty = 1;
                line.Amount = l.Amount is decimal a ? Money.Round(a, decimals) : 0;
                line.UnitPrice = line.Amount;
            }
            else if (type == "Charge")
            {
                line.ChargeNo = string.IsNullOrWhiteSpace(l.Charge) ? null : m.Charge(l.Charge.Trim()).No;
                line.Qty = l.Qty ?? 0;
                line.UnitPrice = l.UnitPrice ?? 0;
                line.LineDiscountPct = GlBook.DiscPct(l.LineDiscountPct);
                line.Amount = GlBook.LineAmount(line.Qty, line.UnitPrice, line.LineDiscountPct, decimals);
                line.AssignToDocs = (l.AssignTo ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct().ToList();
                line.AssignMethod = l.AssignMethod;
                if (l.AssignMethod == ChargeAssignMethod.Manual)
                {
                    foreach (var a in l.Assignments ?? [])
                    {
                        if (gl.Iles.Find(a.Entry) == null) throw new ArgumentException(L.T("Line {0}: no item ledger entry {1}", n, a.Entry));
                        if (a.Qty < 0) throw new ArgumentException(L.T("Line {0}: assigned quantity cannot be less than 0", n));
                    }
                    line.Assignments = (l.Assignments ?? []).Where(a => a.Qty != 0).ToList();
                    line.AssignToDocs = [];
                }
            }
            else if (!string.IsNullOrWhiteSpace(l.SourceDoc))
            {
                // 从收货单 / 发货单带入：商品、批号 / 序列号跟着来源行，数量、单价、税、说明、部门、项目可以改；还剩多少没开票过账时查。
                var (src, srcLine) = SourceLine(gl, side, l.SourceDoc.Trim(), l.SourceLine ?? 1);
                line.SourceDocNo = src.No;
                line.SourceLineNo = l.SourceLine ?? 1;
                line.ItemId = srcLine.ItemId.Value;
                line.Qty = l.Qty ?? 0;
                line.UnitPrice = l.UnitPrice ?? srcLine.Price;
                line.LineDiscountPct = l.LineDiscountPct != null || l.UnitPrice != null ? GlBook.DiscPct(l.LineDiscountPct) : srcLine.LineDiscountPct;
                line.Amount = GlBook.LineAmount(line.Qty, line.UnitPrice, line.LineDiscountPct, decimals);
                line.LotNo = srcLine.LotNo; line.SerialNo = srcLine.SerialNo; line.Expiry = srcLine.Expiry;
            }
            else
            {
                var item = string.IsNullOrWhiteSpace(l.Item) ? null : GlOps.FindItem(m, l.Item.Trim());
                var old = d?.Lines.FirstOrDefault(x => x.LineNo == n && x.LineType == "Item");
                if (item != null && item.Blocked && old?.ItemId != item.Id) throw new ArgumentException(L.T("Item {0} is blocked", item.Name));
                line.ItemId = item?.Id ?? 0;
                line.Qty = l.Qty ?? 0;
                line.UnitPrice = l.UnitPrice
                    ?? (old != null && old.ItemId == line.ItemId && old.UnitPrice != 0 ? old.UnitPrice : DefaultPrice(gl, side, item, contactId, currency, line.Qty, date, GlBook.EnteredRate(r.CurrencyRate, currency)));
                line.LineDiscountPct = GlBook.DiscPct(l.LineDiscountPct);
                line.Amount = GlBook.LineAmount(line.Qty, line.UnitPrice, line.LineDiscountPct, decimals);
                line.LotNo = string.IsNullOrWhiteSpace(l.Lot) ? null : l.Lot.Trim();
                line.SerialNo = string.IsNullOrWhiteSpace(l.Serial) ? null : l.Serial.Trim();
                line.Expiry = l.Expiry;
            }
            lines.Add(line);
        }

        // 过账组：和卡片上一样 = 不记（照卡片）；还没选往来方时原样记下，过账时再查。客户 / 供应商过账组改了才查备选组
        // （原来就记着的不再挡，免得这张草稿别的地方都存不了）。先查完再动草稿。
        string? gBus, gParty;
        if (m.ContactById(contactId) is { } pc)
        {
            (gBus, gParty) = GlOps.DocGroups(m, pc, side == OrderSide.Sales, r.GenBus, r.PartyGroup);
            if (gParty != d?.PartyGroup) GlOps.RequireAlternative(m, pc, side == OrderSide.Sales, gParty);
        }
        else { gBus = string.IsNullOrWhiteSpace(r.GenBus) ? null : r.GenBus.Trim(); gParty = string.IsNullOrWhiteSpace(r.PartyGroup) ? null : r.PartyGroup.Trim(); }

        Dictionary<string, string?>? before = null;
        if (d == null)
        {
            d = new InvoiceDraft { Id = m.NextId(), No = $"{DraftPrefix(side)}-{NextNo(m, side):000}", Side = side, Status = InvoiceDraftStatus.Open };
            m.InvoiceDrafts.Add(d);
        }
        else before = DraftLog.Snap(m, d);
        d.ContactId = contactId; d.Date = date; d.DueDate = r.DueDate?.Date; d.LocationId = locationId; d.Currency = currency;
        d.DocumentDate = GlBook.DocDate(r.DocumentDate, date);
        d.CurrencyRate = GlBook.EnteredRate(r.CurrencyRate, currency);
        d.ParallelRates = GlBook.ParallelRatesOf(m, r.ParallelRates);
        d.PricesIncludeTax = r.PricesIncludeTax == true;
        d.Salesperson = GlBook.PersonCode(m, r.Salesperson);
        d.ShipTo = GlBook.AddressText(r.ShipTo); d.BillTo = GlBook.AddressText(r.BillTo);
        d.ExtDocNo = r.ExternalDocNo?.Trim() ?? ""; d.Comment = r.Comment?.Trim() ?? "";
        d.ReasonCode = reason; d.VatDate = r.VatDate?.Date; d.PaymentTerms = terms;
        d.Dept = string.IsNullOrWhiteSpace(r.Dept) ? null : r.Dept.Trim();
        d.Project = string.IsNullOrWhiteSpace(r.Project) ? null : r.Project.Trim();
        d.PaymentMethod = payMethod; d.ShipmentMethod = shipMethod; d.ShippingAgent = agent;
        d.PackageTrackingNo = string.IsNullOrWhiteSpace(r.PackageTrackingNo) ? null : r.PackageTrackingNo.Trim();
        d.InvoiceDiscountPct = r.InvoiceDiscountPct ?? 0;
        (d.GenBus, d.PartyGroup) = (gBus, gParty);
        d.Lines = lines;
        if (before == null) DraftLog.Created(m, Table(side), d.No);
        else { d.Version++; DraftLog.Changed(m, Table(side), d.No, before, d); }
        return d;
    }

    /// The posted purchase receipt (purchase invoice) or sales shipment (sales invoice) a line is brought in from, and its line
    /// (1-based, as GlOps.Post's ReceiptLine / ShipmentLine count it).
    static (GlDoc Doc, GlLine Line) SourceLine(GlBook gl, OrderSide side, string no, int lineNo)
    {
        var kind = side == OrderSide.Purchase ? GlKind.PurchaseReceipt : GlKind.SalesShipment;
        var doc = gl.Doc(no);
        if (doc == null || !doc.Posted || doc.Kind != kind)
            throw new ArgumentException(L.T("{0} is not a posted {1}", no, (side == OrderSide.Purchase ? L.T("Purchase receipt note") : L.T("Sales shipment note"))));
        var line = doc.Lines.ElementAtOrDefault(lineNo - 1) ?? throw new ArgumentException(L.T("{0} has no line {1}", doc.No, lineNo));
        return (doc, line);
    }

    /// 还没开票的已过账收货行（采购）/ 发货行（销售）：这个往来方的，按单据、行号；每行剩多少没开票，扣掉别的未过账发票草稿已经带入的数量。
    public static List<(GlDoc Doc, int LineNo, GlLine Line, decimal Open)> OpenSourceLines(GlBook gl, OrderSide side, int contactId, string? exceptDraftNo)
    {
        var kind = side == OrderSide.Purchase ? GlKind.PurchaseReceipt : GlKind.SalesShipment;
        var invoiced = gl.InvoicedQtys();
        var taken = gl.M.InvoiceDrafts.OpenOfSide(side).Where(x => x.No != exceptDraftNo)
            .SelectMany(x => x.Lines).Where(x => x.SourceDocNo != null)
            .GroupBy(x => (x.SourceDocNo!, x.SourceLineNo ?? 1)).ToDictionary(g => g.Key, g => g.Sum(x => x.Qty));
        var list = new List<(GlDoc, int, GlLine, decimal)>();
        foreach (var doc in gl.Docs.Posted().Where(x => x.Kind == kind && x.ContactId.Value == contactId).OrderBy(x => x.Date).ThenBy(x => x.Id))
            for (var i = 0; i < doc.Lines.Count; i++)
            {
                var l = doc.Lines[i];
                if (l.IleNo == 0 || l.ItemId.Value == 0) continue;
                var open = Math.Abs(gl.Iles.Get(l.IleNo).Qty) - Math.Abs(invoiced.GetValueOrDefault(l.IleNo)) - taken.GetValueOrDefault((doc.No, i + 1));
                if (open > 0) list.Add((doc, i + 1, l, open));
            }
        return list;
    }

    /// 这张草稿过账时走哪条路：true = 费用发票 / 费用账单（只有科目行，PostBill），false = 商品发票（GlOps.Post）。
    public static bool PostsAsBill(InvoiceDraft d) =>
        !d.Lines.Any(l => l.LineType is "Item" or "Charge") && !(d.Side == OrderSide.Purchase && d.Lines.Any(l => l.LineType == "Account" && l.Amount < 0));

    static string LineType(InvoiceDraftLineReq l)
    {
        if (!string.IsNullOrWhiteSpace(l.LineType))
            return L.Norm(l.LineType.Trim().ToLowerInvariant()) switch
            {
                "item" or "Item" => "Item",
                "account" or "gl" or "g/l" or ("Account" or "Account (alias)") or "G/L account" => "Account",
                "charge" or "itemcharge" or "item-charge" or ("Additional fee" or "Item charge") or "Item charges" => "Charge",
                _ => throw new ArgumentException(L.T("Unknown line type: {0} (Item / Account / Charge)", l.LineType))
            };
        if (!string.IsNullOrWhiteSpace(l.Charge) && string.IsNullOrWhiteSpace(l.Item)) return "Charge";
        return !string.IsNullOrWhiteSpace(l.Account) && string.IsNullOrWhiteSpace(l.Item) ? "Account" : "Item";
    }

    /// The price an item line starts with when none is typed: the price list, else (sales) the item's price or
    /// (purchase) the last direct cost / standard cost, as the credit memo draft does; 0 when there is no item yet.
    /// Card prices and costs are in LCY: a foreign-currency draft gets them at its rate; with no rate yet the price is 0
    /// (the draft still saves; posting asks for the rate).
    static decimal DefaultPrice(GlBook gl, OrderSide side, Item? item, int contactId, string currency, decimal qty, DateTime date, decimal? rate)
    {
        if (item == null) return 0;
        var q = qty > 0 ? qty : 1;
        if (gl.PriceFor(side, item, contactId, currency, q, date) is decimal p) return p;
        try { return side == OrderSide.Sales ? gl.EffectivePriceIn(item, currency, date, rate) : gl.CardCostIn(item, currency, date, rate); }
        catch (ArgumentException) { return 0; }
    }

    public static InvoiceDraft DeleteDraft(BcMaster m, string no)
    {
        var d = OpenDraft(m, no);
        m.InvoiceDrafts.Remove(d);
        DraftLog.Deleted(m, Table(d.Side), d.No);
        return d;
    }

    /// 过账前要查的（保存草稿时不查），然后得出过账用的请求：
    ///   销售发票：商品行 → 销售发票（DocReq，交给 GlOps.Post）；全是科目行 → 费用发票（BillReq，交给 GlBook.PostBill）；
    ///     科目行和商品行混在一张上不能过账（销售发票在 GlBook.Post 上不收科目行）。
    ///   采购发票：有商品行 / 附加费行，或有负数科目行 → 采购发票（DocReq，交给 GlOps.Post，科目行按采购借项通知单的科目行过账）；
    ///     全是科目行且都是正数 → 费用账单（BillReq，交给 GlBook.PostBill，和以前一样）。
    /// 附加费行的分摊方式、分摊到的单据原样交给 GlOps.Post，由它去查。用于过账前的审批检查和过账本身。
    /// 科目行过账用的科目：会计选的那个。全额税行（行上的税是全额税）不另选科目——整行金额都是税，过账只记到税种自己的科目，
    /// 行上的科目不会被记账——这时用税种自己的科目（销售 / 采购各自的），只为过账请求上有一个科目。都没有 = 0。
    static int LineAccountId(BcMaster m, InvoiceDraft d, InvoiceDraftLine l)
    {
        if (l.AccountId != 0) return l.AccountId;
        var full = l.TaxIds.Select(id => m.Tax(id)).FirstOrDefault(t => t?.AmountType == TaxAmountType.FullTax);
        return full == null ? 0 : d.Side == OrderSide.Sales ? full.SalesAccountId : full.PurchaseAccountId;
    }

    public static (DocReq? Doc, BillReq? Bill) PostRequest(BcMaster m, string no)
    {
        var d = OpenDraft(m, no);
        var who = d.Side == OrderSide.Sales ? L.T("Customer") : L.T("Vendor");
        var c = m.ContactById(d.ContactId) ?? throw new ArgumentException(L.T("{0}: select {1}", d.No, who));
        if (d.Lines.Count == 0) throw new ArgumentException(L.T("{0} has no lines", d.No));
        var purchase = d.Side == OrderSide.Purchase;
        var items = d.Lines.Where(l => l.LineType is "Item" or "Charge").ToList();
        var accounts = d.Lines.Where(l => l.LineType == "Account").ToList();
        if (!purchase && items.Count > 0 && accounts.Count > 0)
            throw new ArgumentException(L.T("{0} has both account lines and item lines: account lines of a sales invoice need an invoice of their own", d.No));
        var ext = d.ExtDocNo == "" ? null : d.ExtDocNo;
        if (items.Count > 0 || purchase && accounts.Any(l => l.Amount < 0))
        {
            var lines = new List<LineReq>();
            foreach (var l in d.Lines)
            {
                List<string> Taxes() => l.TaxIds.Select(id => m.Tax(id)?.Code ?? throw new ArgumentException(L.T("Line {0}: the tax type no longer exists", l.LineNo))).ToList();
                if (l.LineType == "Account")
                {
                    // 采购发票上的科目行（只有采购走到这里）：会计选的科目、金额（可以是负数）、税、部门 / 项目、说明。
                    var accId = LineAccountId(m, d, l);
                    if (accId == 0) throw new ArgumentException(L.T("Line {0}: select an account", l.LineNo));
                    var code = m.Code(accId) ?? throw new ArgumentException(L.T("Line {0}: the account no longer exists", l.LineNo));
                    if (l.Amount == 0) throw new ArgumentException(L.T("Line {0}: amount cannot be 0", l.LineNo));
                    lines.Add(new LineReq(null, 1, l.Amount, null, code, 0, 0, l.Description == "" ? null : l.Description,
                        Dept: l.Dept, Project: l.Project, Taxes: Taxes(), VatBaseAmount: l.VatBaseAmount));
                    continue;
                }
                if (l.LineType == "Charge")
                {
                    if (d.Side == OrderSide.Sales) throw new ArgumentException(L.T("Line {0}: sales invoices cannot have item charge lines", l.LineNo));
                    if (string.IsNullOrEmpty(l.ChargeNo)) throw new ArgumentException(L.T("Line {0}: select an item charge", l.LineNo));
                    var manual = l.AssignMethod == ChargeAssignMethod.Manual;
                    if (manual && l.Assignments.Count == 0) throw new ArgumentException(L.T("Line {0} is assigned entry by entry: give an assigned quantity for every inbound entry", l.LineNo));
                    lines.Add(new LineReq(null, l.Qty, l.UnitPrice, null, null, 0, 0, l.Description == "" ? null : l.Description,
                        Dept: l.Dept, Project: l.Project, Taxes: Taxes(),
                        Charge: l.ChargeNo, AssignMethod: manual ? ChargeAssignMethod.None : l.AssignMethod,
                        AssignTo: manual || l.AssignToDocs.Count == 0 ? null : l.AssignToDocs.ToList(),
                        Assignments: manual ? l.Assignments.ToList() : null, LineDiscountPct: EffectiveDiscPct(d, l)));
                    continue;
                }
                var item = m.ItemById(l.ItemId) ?? throw new ArgumentException(L.T("Line {0}: select an item", l.LineNo));
                if (l.Qty <= 0) throw new ArgumentException(L.T("Line {0}: quantity of {1} must be greater than 0", l.LineNo, item.Name));
                if (l.UnitPrice <= 0) throw new ArgumentException(L.T("Line {0}: unit price of {1} must be greater than 0", l.LineNo, item.Name));
                if (l.SourceDocNo != null)
                {
                    // 从收货 / 发货行开票：GlOps.Post 引用来源行（不再出入库），还剩多少没开票由它查。
                    var purchase2 = d.Side == OrderSide.Purchase;
                    if (purchase2 && l.VatBaseAmount != null) throw new ArgumentException(L.T("Line {0} was brought in from a receipt: a tax base cannot be entered separately", l.LineNo));
                    lines.Add(new LineReq(item.Name, l.Qty, l.UnitPrice, null, null, 0, 0, l.Description == "" ? null : l.Description,
                        Dept: l.Dept, Project: l.Project, Taxes: Taxes(),
                        ReceiptNo: purchase2 ? l.SourceDocNo : null, ReceiptLine: purchase2 ? l.SourceLineNo ?? 1 : null,
                        ShipmentNo: purchase2 ? null : l.SourceDocNo, ShipmentLine: purchase2 ? null : l.SourceLineNo ?? 1,
                        VatBaseAmount: l.VatBaseAmount, LineDiscountPct: EffectiveDiscPct(d, l)));
                    continue;
                }
                lines.Add(new LineReq(item.Name, l.Qty, l.UnitPrice, null, null, 0, 0, l.Description == "" ? null : l.Description,
                    Dept: l.Dept, Project: l.Project, Lot: l.LotNo, Serial: l.SerialNo, Expiry: l.Expiry, Taxes: Taxes(), VatBaseAmount: l.VatBaseAmount,
                    LineDiscountPct: EffectiveDiscPct(d, l)));
            }
            return (new DocReq(d.Side == OrderSide.Sales ? "sale" : "purchase", d.Date, c.Name, d.LocationId == 0 ? null : m.LocName(d.LocationId), null, lines,
                Dept: d.Dept, Project: d.Project, ReasonCode: d.ReasonCode, VatDate: d.VatDate, PaymentTermsCode: d.PaymentTerms,
                CurrencyCode: d.Currency, DueDate: d.DueDate, ExternalDocNo: ext, Comment: d.Comment == "" ? null : d.Comment,
                DocumentDate: d.DocumentDate, CurrencyRate: d.CurrencyRate, PricesIncludeTax: d.PricesIncludeTax, Salesperson: d.Salesperson, ShipTo: d.ShipTo, BillTo: d.BillTo,
                ParallelRates: d.ParallelRates, GenBus: d.GenBus, PartyGroup: d.PartyGroup), null);
        }
        if (d.InvoiceDiscountPct != 0)
            throw new ArgumentException(L.T("{0} has only account lines: the invoice discount applies only to item lines and item charge lines; remove the invoice discount", d.No));
        // 只有科目行的发票过账成费用发票 / 费用账单：它按往来方卡片上的付款条件、不带增值税日期（PostBill 不收这两项）。
        if (d.PaymentTerms != null && d.PaymentTerms != c.PaymentTerms)
            throw new ArgumentException(L.T("{0} has only account lines: this kind of invoice is posted with the payment terms on the {1} card ({2}); other payment terms cannot be chosen; to change the term, enter a due date", d.No, who, (c.PaymentTerms == "" ? L.T("None") : c.PaymentTerms)));
        if (d.VatDate != null && d.VatDate != d.Date)
            throw new ArgumentException(L.T("{0} has only account lines: the VAT date of this kind of invoice is the posting date and cannot be entered separately", d.No));
        var bill = new List<BillLineReq>();
        foreach (var l in accounts)
        {
            var accId = LineAccountId(m, d, l);
            if (accId == 0) throw new ArgumentException(L.T("Line {0}: select an account", l.LineNo));
            var code = m.Code(accId) ?? throw new ArgumentException(L.T("Line {0}: the account no longer exists", l.LineNo));
            if (l.Amount <= 0) throw new ArgumentException(L.T("Line {0}: amount has to be greater than 0", l.LineNo));
            if (d.PricesIncludeTax) GlBook.CheckIncludedTaxes(l.TaxIds.Select(id => m.Tax(id) ?? throw new ArgumentException(L.T("Line {0}: the tax type no longer exists", l.LineNo))));
            bill.Add(new BillLineReq(code, l.Amount,
                l.TaxIds.Select(id => m.Tax(id)?.Code ?? throw new ArgumentException(L.T("Line {0}: the tax type no longer exists", l.LineNo))).ToList(),
                l.Description == "" ? null : l.Description, l.Dept, l.Project, l.VatBaseAmount));
        }
        return (null, new BillReq(d.Side == OrderSide.Sales ? "customer" : "vendor", c.Name, d.Date, bill, "invoice",
            CurrencyCode: d.Currency, DueDate: d.DueDate, ExternalDocNo: ext, Dept: d.Dept, Project: d.Project, ReasonCode: d.ReasonCode,
            DocumentDate: d.DocumentDate, CurrencyRate: d.CurrencyRate, AmountsIncludeTax: d.PricesIncludeTax, Salesperson: d.Salesperson, ShipTo: d.ShipTo, BillTo: d.BillTo,
            ParallelRates: d.ParallelRates, PartyGroup: d.PartyGroup));
    }

    /// 过账：商品发票经 GlOps.Post，费用发票 / 账单经 GlBook.PostBill（都不改）。asBill = 调用方按哪条路准备的（审批、审计）；
    /// 两次之间草稿被改成另一种时拒绝，请重新过账。
    public static InvoiceDraft PostDraft(GlBook gl, string no, bool asBill)
    {
        var m = gl.M;
        var d = OpenDraft(m, no);
        if (d.CorrectsDocNo is { } fix && !gl.InCorrection) return PostedDocOps.PostCorrection(gl, fix, () => PostDraft(gl, no, asBill));
        var (doc, bill) = PostRequest(m, no);
        if ((bill != null) != asBill) throw new ArgumentException(L.T("{0} was just changed; post again", d.No));
        var posted = PostWithDeferrals(gl, d, doc, bill);
        if (doc != null) posted.Origin = $"{Table(d.Side)} {d.No}";
        else if (d.Comment != "" && posted.Comment == "") posted.Comment = d.Comment;
        d.PostedDocNo = posted.No;
        d.Status = InvoiceDraftStatus.Posted;
        return d;
    }

    /// 按过账请求过账（GlOps.Post / GlBook.PostBill 都不改），再把这张草稿上选了递延的行的整张递延计划一次过完（GlBook.PostDeferrals）；
    /// 一起成功或一起不过账。过账和过账前的预览都走这里，预览里就能看到递延分录。
    public static GlDoc PostWithDeferrals(GlBook gl, InvoiceDraft d, DocReq? doc, BillReq? bill) => gl.Atomic(() =>
    {
        var posted = doc != null ? GlOps.Post(gl, doc) : gl.PostBill(bill!);
        gl.PostDeferrals(posted, Table(d.Side), d.No, DeferralOps.ForInvoice(gl, d, posted));
        return posted;
    });
}
