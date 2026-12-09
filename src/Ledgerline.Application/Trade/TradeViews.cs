using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Application.Trade;

// 购销应用层交给界面和 API 的只读数据：在加锁时从账本抄出来，不带账本里的原对象。
// 字段名就是 API 的 JSON 字段名（驼峰），改名会改 API。

public sealed record OrderView(int Id, string No, string Type, string Contact, string Date, string Location, string? Currency, string? ExternalDocumentNo,
    decimal PrepaymentPercent, string Status, IReadOnlyList<OrderLineView> Lines, IReadOnlyList<string> PostedDocuments, string? Comment = null);
public sealed record OrderLineView(int LineNo, string Item, decimal Qty, decimal Price, IReadOnlyList<string>? Taxes, decimal QtyDelivered, decimal QtyInvoiced,
    decimal PrepaidGross, decimal PrepaidDeducted);

public sealed record PriceView(int Id, string Type, string Item, string? Contact, string? Currency, decimal MinQty, decimal UnitPrice, string? StartDate, string? EndDate);
/// 价格表页（界面只读）：价格行、往来方（按名称排）、币种、按系统号的商品。
public sealed record PriceListPageData(List<PriceLine> Lines, List<Contact> Contacts, List<Currency> Currencies, IReadOnlyDictionary<int, Item> Items);
/// 过账后得到的单据：单号、类型、日期。
public sealed record DocRefView(string No, string Type, string Date);
public sealed record CorrectView(DocRefView CreditMemo, DocReq NewInvoice);
public sealed record PrepaymentSetupView(string? SalesAccount, string? PurchaseAccount);

public static class TradeViews
{
    public static OrderView Order(GlBook gl, TradeOrder o) => new(o.Id, o.No, o.Side.Text(), gl.M.ContactById(o.ContactId)!.Name, o.Date.ToString("yyyy-MM-dd"),
        gl.M.LocName(o.LocationId), o.Currency == "" ? null : o.Currency, o.ExtDocNo == "" ? null : o.ExtDocNo, o.PrepaymentPct, o.Status.Text(),
        o.Lines.Select(l => new OrderLineView(l.LineNo, gl.M.ItemById(l.ItemId)!.Name, l.Qty, l.Price,
            l.TaxIds?.Select(id => gl.M.Tax(id)!.Code).ToList(), l.QtyDelivered, l.QtyInvoiced, l.PrepaidGross, l.PrepaidDeducted)).ToList(),
        o.PostedDocs.ToList(), o.Comment == "" ? null : o.Comment);
}
