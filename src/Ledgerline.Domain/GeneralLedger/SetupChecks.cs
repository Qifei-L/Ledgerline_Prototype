using Ledgerline.Domain.BcConfig;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

/// 设置开关的过账检查 (总账 / 销售与应收 / 采购与应付 / 存货设置, kept in the book's BcMaster).
/// Post runs them for every document, so the API and the Mud pages get the same checks.
public partial class GlBook
{
    static bool IsSales(GlKind k) => k is GlKind.SalesInvoice or GlKind.SalesCreditMemo or GlKind.SalesDebitNote;
    static bool IsPurchase(GlKind k) => k is GlKind.PurchaseInvoice or GlKind.PurchaseCreditMemo or GlKind.PurchaseDebitNote;

    /// A stock item line: an inventory item, not an item charge.
    Item? StockItem(GlLine l) =>
        l.ItemId == 0 || l.ChargeNo != null ? null : M.ItemById(l.ItemId) is { Type: ItemType.Inventory } i ? i : null;

    /// Before any entry is written.
    void CheckSetupBeforePost(GlDoc d)
    {
        var s = M.SalesSetup;
        var p = M.PurchaseSetup;

        // 模块开关: 生产 / 存货 / 购销 documents, stock lines, and item lines on sales and purchase documents.
        if (d.Kind is GlKind.ProductionConsumption or GlKind.ProductionOutput) M.RequireModule(BookModule.Manufacturing);
        if (d.Kind is GlKind.Adjustment or GlKind.Transfer or GlKind.Revaluation) M.RequireModule(BookModule.Inventory);
        if (d.Kind is GlKind.SalesShipment or GlKind.PurchaseReceipt or GlKind.SalesReturnReceipt or GlKind.PurchaseReturnShipment
            || (IsSales(d.Kind) || IsPurchase(d.Kind)) && d.Lines.Any(l => l.ItemId != 0))
            M.RequireModule(BookModule.Trade);
        if (d.Lines.Any(l => StockItem(l) != null)) M.RequireModule(BookModule.Inventory);

        // 往来与购销功能开关: 外币单据; 收发货 (订单与收发货) and 退货收发货 (退货订单), except undoing one already posted.
        M.CheckCurrency(d.Currency, $"{d.Kind.Text()}");
        if (d.AppliesToDocId == 0)
        {
            if (d.Kind is GlKind.PurchaseReceipt or GlKind.SalesShipment) M.RequireTradeFeature(TradeFeature.Orders, $"不能单独过账{d.Kind.Text()}，直接开发票");
            if (d.Kind is GlKind.SalesReturnReceipt or GlKind.PurchaseReturnShipment) M.RequireTradeFeature(TradeFeature.ReturnOrders, $"不能单独过账{d.Kind.Text()}，直接开贷项通知单");
        }

        // 存货功能开关: 调拨, 重估, 附加费, 变体, and items whose tracking / costing method the book has left off.
        if (d.Kind == GlKind.Transfer) M.RequireInvFeature(InvFeature.MultiLocation);
        if (d.Kind == GlKind.Revaluation) M.RequireInvFeature(InvFeature.Revaluation);
        foreach (var l in d.Lines)
        {
            if (l.ChargeNo != null) M.RequireInvFeature(InvFeature.ItemCharges);
            if (!string.IsNullOrEmpty(l.VariantCode)) M.RequireInvFeature(InvFeature.Variants);
            if (StockItem(l) is { } it)
            {
                M.CheckTracking(it.Tracking, $"商品 {it.Name} ");
                M.CheckCosting(it.Costing, $"商品 {it.Name} ");
            }
        }

        // 外部单据号必填.
        if (string.IsNullOrWhiteSpace(d.ExtDocNo))
        {
            if (p.ExtDocNoMandatory && d.Kind is GlKind.PurchaseInvoice or GlKind.PurchaseDebitNote)
                throw new ValidationDomainException("采购设置已启用「外部单据号必填」，请填写供应商发票/单据号后再过账");
            if (s.ExtDocNoMandatory && IsSales(d.Kind))
                throw new ValidationDomainException("销售设置已启用「外部单据号必填」，请填写外部单据号（客户订单号等）后再过账");
        }

        // 允许独立贷项 / 借项通知单 off: the note must name the posted invoice it corrects.
        if (d.AppliesToDocId == 0 && string.IsNullOrWhiteSpace(d.OriginalDocNo))
        {
            var refused = d.Kind switch
            {
                GlKind.SalesCreditMemo => !s.AllowDirectCreditMemo ? "销售设置没有开「允许独立销售贷项通知单」" : null,
                GlKind.SalesDebitNote => !s.AllowDirectDebitNote ? "销售设置没有开「允许独立销售借项通知单」" : null,
                GlKind.PurchaseCreditMemo => !p.AllowDirectCreditMemo ? "采购设置没有开「允许独立采购贷项通知单」" : null,
                GlKind.PurchaseDebitNote => !p.AllowDirectDebitNote ? "采购设置没有开「允许独立采购借项通知单」" : null,
                _ => null
            };
            if (refused != null) throw new ValidationDomainException($"{refused}：{d.Kind.Text()}要指定原发票后再过账");
        }

        // 强制精确成本回冲: every stock item coming back (sales return / credit memo) or going back (purchase return / credit memo)
        // takes its cost from the original item entry: an apply-from entry, a line of the original invoice, or a return line.
        var exact = d.Kind switch
        {
            GlKind.SalesCreditMemo or GlKind.SalesReturnReceipt => s.ExactCostReversingMandatory,
            GlKind.PurchaseCreditMemo or GlKind.PurchaseReturnShipment => p.ExactCostReversingMandatory,
            _ => false
        };
        var undo = d.Kind is GlKind.SalesReturnReceipt or GlKind.PurchaseReturnShipment && d.AppliesToDocId != 0;
        if (exact && !undo)
            foreach (var l in d.Lines)
            {
                if (StockItem(l) is not { } item) continue;
                var linked = l.ApplyFromIleNo != 0 || l.ReturnReceiptIleNo != 0 || l.ReturnShipmentIleNo != 0
                    || l.OrigLine >= 0 && d.AppliesToDocId != 0;
                if (!linked)
                    throw new ValidationDomainException(
                        $"{(d.Kind is GlKind.SalesCreditMemo or GlKind.SalesReturnReceipt ? "销售" : "采购")}设置开了「强制精确成本回冲」：" +
                        $"{item.Name} 要指定原出入库分录（按原单退货）后再过账");
            }

        // 开票时默认自动收货 / 发货 off: an invoice can't move stock itself; its stock lines come from posted receipt / shipment lines.
        // 贷项通知单时自动退货收货 / 发货 off: a credit memo's stock lines come from posted return receipt / shipment lines.
        Func<GlLine, bool>? needs = null;
        var why = "";
        switch (d.Kind)
        {
            case GlKind.PurchaseInvoice when !p.ReceiptOnInvoice:
                needs = l => l.ReceiptIleNo != 0; why = "采购设置没有开「开票时默认自动收货」：{0} 要先过账收货，再从收货行开票"; break;
            case GlKind.SalesInvoice when !s.DefaultShipmentOnInvoice:
                needs = l => l.ShipmentIleNo != 0; why = "销售设置没有开「开票时默认自动发货」：{0} 要先过账发货，再从发货行开票"; break;
            case GlKind.SalesCreditMemo when !s.ReturnReceiptOnCreditMemo:
                needs = l => l.ReturnReceiptIleNo != 0; why = "销售设置没有开「贷项通知单时自动退货收货」：{0} 要先过账退货收货，再从退货收货行开贷项"; break;
            case GlKind.PurchaseCreditMemo when !p.ReturnShipmentOnCreditMemo:
                needs = l => l.ReturnShipmentIleNo != 0; why = "采购设置没有开「贷项通知单时自动退货发货」：{0} 要先过账退货发货，再从退货发货行开贷项"; break;
        }
        if (needs != null)
            foreach (var l in d.Lines)
                // A credit memo line taking an invoice off a receipt / shipment (撤销开票) moves no stock.
                if (StockItem(l) is { } item && !needs(l) && !(d.Kind is GlKind.SalesCreditMemo or GlKind.PurchaseCreditMemo && (l.ReceiptIleNo != 0 || l.ShipmentIleNo != 0)))
                    throw new ValidationDomainException(string.Format(why, item.Name));

        // 严格采购定价校验: a purchase line's unit price must be the price list's price for the vendor, item, currency, quantity
        // and date (PriceFor); an item with no applicable price-list line is not checked.
        if (p.StrictPurchasePricing && d.Kind is GlKind.PurchaseInvoice or GlKind.PurchaseReceipt && d.AppliesToDocId == 0)
            foreach (var l in d.Lines)
            {
                if (l.ItemId == 0 || l.ChargeNo != null || M.ItemById(l.ItemId) is not { } item) continue;
                if (PriceFor(OrderSide.Purchase, item, d.ContactId.Value, d.Currency, Math.Abs(l.Qty), d.Date) is not { } listed) continue;
                if (l.Price != listed)
                    throw new ValidationDomainException(
                        $"采购设置开了「严格采购定价校验」：{item.Name} 单价 {l.Price:0.####} 和价格表的 {listed:0.####}{(d.Currency == "" ? "" : " " + d.Currency)} 不同");
            }

        // 允许未实现增值税 off: a VAT code recognised later than the invoice (on payment / tax payment) can't post.
        if (!M.GlSetup.UnrealizedVatEnabled)
            foreach (var l in d.Lines)
                foreach (var id in l.TaxIds)
                    if (M.Tax(id) is { Category: TaxCategory.Vat } t && t.Trigger != TaxTrigger.Invoice)
                        throw new ValidationDomainException($"总账设置没有开「允许未实现增值税」：税码 {t.Code} 是「{t.Trigger.Text()}」，不能过账");
    }

    /// After the document's entries are written, before it counts as posted.
    void CheckSetupAfterEntries(GlDoc d, List<Ile> newIles)
    {
        // 禁止负库存: no warehouse's stock of an item this document takes out may go below 0.
        if (M.InvSetup.PreventNegativeInventory && !StockChecksOff)
            foreach (var (itemId, loc) in newIles.Where(e => e.Qty < 0).Select(e => (e.ItemId, e.LocationId)).Distinct())
            {
                var onHand = OnHand(itemId.Value, loc.Value);
                if (onHand < 0)
                    throw new ValidationDomainException(
                        $"存货设置开了「禁止负库存」：{M.ItemById(itemId.Value)?.Name} 在 {M.LocName(loc.Value)} 过账后库存为 {onHand:0.####}");
            }

        // 超信用额度禁止过账: a customer whose balance (LCY) now exceeds a credit limit above 0 refuses the posting,
        // when this document raised that balance (invoices, debit notes). Payments, refunds and credit memos are never stopped.
        if (M.SalesSetup.BlockOverCreditLimit)
            foreach (var g in CvEntries.Where(e => e.DocId == d.Id && e.Side == CvSide.Customer && e.DocType is CvDocType.Invoice or CvDocType.DebitNote)
                         .GroupBy(e => e.ContactId))
            {
                var amount = g.Sum(e => e.AmountLcy);
                if (amount <= 0 || M.ContactById(g.Key) is not { } c || c.CreditLimit <= 0) continue;
                var balance = BalanceLcy(CvSide.Customer, c.Id);
                if (balance > c.CreditLimit)
                    throw new ValidationDomainException(
                        $"客户 {c.Name} 超出信用额度：额度 {c.CreditLimit:N2}，过账后余额 {balance:N2}（本单 {amount:N2}）。销售设置开了「超信用额度禁止过账」");
            }
    }

    /// An item's stock at a warehouse, all posted item ledger entries counted.
    public decimal OnHand(int itemId, int locationId) =>
        Iles.Where(e => e.ItemId.Value == itemId && e.LocationId.Value == locationId).Sum(e => e.Qty);

    /// A customer's overdue balance (LCY) on a date, as BC's Balance Due: the remaining amount of every open entry due before it
    /// (invoices and debit notes, less open payments and credit memos).
    public decimal OverdueLcy(int contactId, DateTime asOf) =>
        CvEntries.Where(e => e.Side == CvSide.Customer && e.ContactId == contactId && e.Open && e.DueDate < asOf.Date).Sum(e => e.RemainingLcy);
}
