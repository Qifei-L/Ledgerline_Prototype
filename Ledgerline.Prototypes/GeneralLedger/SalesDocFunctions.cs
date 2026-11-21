namespace Ledgerline.Prototypes.GeneralLedger;

// The document functions of a sales draft (SalesDocs.cs): 复制单据 (Copy Document) and 获取要冲销的已过账单据行 (Get Posted Document
// Lines to Reverse).

public partial class GlBook
{
    // ---------- 复制单据 (Copy Document) ----------

    /// Copy another sales draft or a posted sales shipment / invoice / credit memo into this one. With the header the lines are
    /// replaced; quantities posted on the source are not copied.
    public PurchResult CopySalesDocument(SalesDraft d, string fromNo, bool includeHeader)
    {
        CheckSalesOpen(d);
        var src = SalesDrafts.FirstOrDefault(x => x.No.Equals(fromNo, StringComparison.OrdinalIgnoreCase));
        var posted = src == null ? Doc(fromNo) : null;
        if (src == null && posted is not { Posted: true, Kind: GlKind.SalesShipment or GlKind.SalesInvoice or GlKind.SalesCreditMemo or GlKind.SalesReturnReceipt })
            throw new UiFieldException("fromNo", $"找不到销售单据（草稿或已过账销售发货 / 发票 / 贷项 / 退货收货）：{fromNo}");
        if (src == d) throw new UiFieldException("fromNo", "不能把单据复制到它自己");
        var cust = src?.CustomerId ?? posted!.BuyFrom;
        var bill = src?.BillToId ?? (posted!.BuyFromId != null ? posted.ContactId : 0);
        if (includeHeader)
        {
            if (d.Lines.Any(Posted)) throw new ArgumentException($"{d.No} 已有过账过的行，不能连单据头一起复制");
            d.Lines.Clear();
            d.CustomerId = cust; d.BillToId = bill;
            var b = BillToOf(d);
            d.PricesInclVat = src?.PricesInclVat ?? b.Cust.PricesIncludingVat;
            d.LocationId = src?.LocationId ?? posted!.LocationId; d.Currency = src?.Currency ?? posted!.Currency;
            d.PaymentTerms = src?.PaymentTerms ?? posted!.PaymentTerms; d.Dept = src?.Dept ?? posted!.Dept; d.Project = src?.Project ?? posted!.Project;
            CalcSalesDueDate(d);
        }
        else if (d.CustomerId == 0) { d.CustomerId = cust; d.BillToId = bill; ApplyBillTo(d, BillToOf(d)); }
        else if (d.CustomerId != cust) throw new UiFieldException("fromNo", $"{fromNo} 是别的客户的单据（{M.ContactById(cust)?.Name}）");
        var added = 0;
        if (src != null)
            foreach (var l in src.Lines)
            {
                var n = NewSalesLine(d);
                n.Type = l.Type; n.No = l.No; n.Description = l.Description; n.UnitPrice = l.UnitPrice; n.LineDiscountPct = l.LineDiscountPct;
                n.VatProd = l.VatProd; n.Dept = l.Dept; n.Project = l.Project; n.Uom = l.Uom; n.QtyPerUom = l.QtyPerUom; n.VariantCode = l.VariantCode;
                n.UnitCostLcy = l.UnitCostLcy; n.BinCode = l.BinCode; n.Quantity = l.Quantity;
                InitSalesQtys(d, n);
                added++;
            }
        else
            foreach (var g in PostedSalesLines(posted!))
            {
                var n = NewSalesLine(d);
                n.Type = SalesLineType.Item; n.No = g.Item.No; n.Description = g.Item.Name; n.VatProd = g.VatProd;
                n.UnitPrice = d.PricesInclVat ? Math.Round(g.Price * (1 + g.Rate), 5, MidpointRounding.AwayFromZero) : g.Price;
                n.Dept = g.Line.Dept; n.Project = g.Line.Project; n.Uom = g.Line.Uom ?? ""; n.QtyPerUom = g.Line.QtyPerUom ?? 1; n.VariantCode = g.Line.VariantCode;
                n.Quantity = g.Line.PriceQty; n.UnitCostLcy = g.UnitCost;
                InitSalesQtys(d, n);
                added++;
            }
        return new($"已从 {fromNo} 复制 {added} 行到 {d.No}", OpenSales(d.Type, d.No));
    }

    /// The item lines of a posted sales document with what a draft needs: item, VAT group and rate, unit price excl. VAT (per the
    /// line's unit), the outbound entry (shipped or invoiced; for reversing) and the unit cost per the line's unit.
    record PostedSalesLine(GlLine Line, Item Item, string VatProd, decimal Rate, decimal Price, int OutIle, decimal UnitCost);

    // Lines undone by 撤销发货 / 撤销退货收货 and their correction lines are left out (SalesReturns.cs).
    List<PostedSalesLine> PostedSalesLines(GlDoc p) => p.Lines.Where((l, i) => l.ItemId != 0 && l.CorrectsLine == null && !p.Lines.Any(x => x.CorrectsLine == i + 1)).Select(l =>
    {
        var item = M.ItemById(l.ItemId)!;
        var tax = M.Tax(l.TaxCodeId);
        var outIle = l.SalesShipmentIleNo != 0 ? l.SalesShipmentIleNo : l.IleNo;
        var cost = outIle != 0 && Iles[outIle - 1].Qty != 0 ? Money.Round(Values.Where(v => v.IleNo == outIle).Sum(v => v.Amount) / Iles[outIle - 1].Qty * (l.QtyPerUom ?? 1)) : 0;
        return new PostedSalesLine(l, item, tax?.VatProd ?? item.VatProd, tax is { CalcType: VatCalcType.Normal, PriceIncluded: false } ? tax.Rate : 0, l.Price,
            p.Kind is GlKind.SalesCreditMemo or GlKind.SalesReturnReceipt ? 0 : outIle, cost);
    }).ToList();

    // ---------- 获取要冲销的已过账单据行 (Get Posted Document Lines to Reverse) ----------

    /// What of an outbound sale entry has not come back yet: its quantity less the return entries applied to it (a return receipt
    /// undone by 撤销退货收货 counts as not returned: its correction entry is applied to it on the same document).
    public decimal SalesReturnableQty(int ileNo) => -Iles[ileNo - 1].Qty - Iles.Where(x => x.ApplyFromIle == ileNo && x.Qty > 0)
        .Sum(x => x.Qty + Iles.Where(y => y.ApplyFromIle == x.No && y.Qty < 0 && y.DocId == x.DocId).Sum(y => y.Qty));

    /// Lines of posted sales invoices / shipments into a credit memo: each item line applied from the entry it left on (应用自商品分录,
    /// so the goods come back at that cost) with its lot / serial, for what has not come back yet; an invoice also becomes the credit
    /// memo's 核销到单据编号 when none is set.
    public PurchResult GetSalesLinesToReverse(SalesDraft d, IEnumerable<string> fromNos)
    {
        if (!d.Type.Inbound()) throw new ArgumentException("只有销售贷项通知单和销售退货订单能获取要冲销的已过账单据行");
        CheckSalesOpen(d);
        // What open credit memos / return orders already took from each entry and did not bring back yet.
        var onDrafts = SalesDrafts.Where(x => x.Type.Inbound()).SelectMany(x => x.Lines.Select(l => (x.Type, l)))
            .SelectMany(xl => xl.l.Tracking.Count > 0 ? xl.l.Tracking.Where(t => t.ApplToItemEntry != 0).Select(t => (Ile: t.ApplToItemEntry, Q: t.Qty - t.QtyHandled))
                : xl.l.ApplFromItemEntry != 0 ? [(Ile: xl.l.ApplFromItemEntry, Q: Uom.Base(xl.l.Quantity - (xl.Type == SalesDocType.ReturnOrder ? xl.l.ReturnQtyReceived : xl.l.QtyInvoiced), xl.l.QtyPerUom))] : [])
            .GroupBy(x => x.Ile).ToDictionary(g => g.Key, g => g.Sum(x => x.Q));
        var added = 0;
        foreach (var no in fromNos.Where(s => s.Trim() != "").Select(s => s.Trim()))
        {
            var p = Doc(no) is { Posted: true, Kind: GlKind.SalesInvoice or GlKind.SalesShipment } x ? x
                : throw new UiFieldException("from", $"找不到已过账的销售发票或销售发货：{no}");
            if (d.CustomerId == 0) { d.CustomerId = p.BuyFrom; d.BillToId = p.BuyFromId != null ? p.ContactId : 0; ApplyBillTo(d, BillToOf(d)); d.Currency = p.Currency; d.LocationId = p.LocationId; }
            else if (d.CustomerId != p.BuyFrom) throw new UiFieldException("from", $"{no} 是 {M.ContactById(p.BuyFrom)?.Name} 的单据，和本单据的客户不同");
            if (p.Currency != d.Currency) throw new UiFieldException("from", $"{no} 的币种和本单据不同");
            // No lines yet: the goods come back to where they left from (BC copies the location onto the lines).
            if (d.Lines.Count == 0 && p.LocationId != d.LocationId) d.LocationId = p.LocationId;
            if (p.LocationId != d.LocationId) throw new UiFieldException("from", $"{no} 的位置是 {M.LocName(p.LocationId)}，本单据是 {M.LocName(d.LocationId)}：本原型一张单据只用一个位置");
            if (p.Kind == GlKind.SalesInvoice && d.AppliesToDocNo == "") d.AppliesToDocNo = p.No;
            foreach (var g in PostedSalesLines(p))
            {
                var per = g.Line.QtyPerUom ?? 1;
                var full = g.Line.Qty;
                if (g.OutIle != 0 && g.Item.Type == ItemType.Inventory)
                {
                    var left = Math.Min(full, SalesReturnableQty(g.OutIle) - onDrafts.GetValueOrDefault(g.OutIle));
                    if (left <= 0) continue;
                    full = left;
                    onDrafts[g.OutIle] = onDrafts.GetValueOrDefault(g.OutIle) + left;
                }
                var n = NewSalesLine(d);
                n.Type = SalesLineType.Item; n.No = g.Item.No; n.Description = $"{g.Item.Name}（{p.No}）"; n.VatProd = g.VatProd;
                n.UnitPrice = d.PricesInclVat ? Math.Round(g.Price * (1 + g.Rate), 5, MidpointRounding.AwayFromZero) : g.Price;
                n.Dept = g.Line.Dept; n.Project = g.Line.Project; n.Uom = g.Line.Uom ?? ""; n.QtyPerUom = per; n.VariantCode = g.Line.VariantCode;
                n.Quantity = Uom.FromBase(full, per); n.UnitCostLcy = g.UnitCost;
                InitSalesQtys(d, n);
                if (g.OutIle == 0) { added++; continue; }
                var e = Iles[g.OutIle - 1];
                if (e.SerialNo != null || e.LotNo != null)
                    n.Tracking.Add(new PurchTrackLine { EntryNo = 1, SerialNo = e.SerialNo, LotNo = e.LotNo, ExpirationDate = e.Expiry, Qty = full, QtyToHandle = full, QtyToInvoice = full, ApplToItemEntry = e.No });
                else n.ApplFromItemEntry = e.No;
                added++;
            }
        }
        if (added == 0) throw new ArgumentException("没有可以冲销的行（这些单据的商品行都已经退完了）");
        return new($"已获取 {added} 行到 {d.No}", OpenSales(d.Type, d.No));
    }
}
