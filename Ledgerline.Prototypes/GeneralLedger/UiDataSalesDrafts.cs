namespace Ledgerline.Prototypes.GeneralLedger;

// 销售和应收: read sources for the unposted sales documents (SalesDocs.cs), their item tracking (SalesTracking.cs) and the posted
// sales shipments / invoices / credit memos (mirrors UiDataPurchDrafts.cs and the posted purchase document sources):
//   sales-drafts?type=quote|order|invoice|creditMemo|returnOrder&status=&customer=     list
//   sales-draft?no=                                                 one draft: { record, lines, rows }
//   sales-line-nos                                                  items a line can take
//   sales-tracking-lines?no=&lineNo= / sales-tracking-available?no=&lineNo=
//   posted-sales-docs?kind=shipment|invoice|creditMemo|returnReceipt&customer=&from=&to=
//   posted-sales-doc?no=&kind=                                      with per line: lot / serial, item ledger entry and cost of sales
public static partial class UiData
{
    public static void RegisterSales()
    {
        Sources["sales-drafts"] = SalesDrafts;
        Sources["sales-draft"] = (gl, q) => SalesDraftOut(gl, gl.SalesDraft(Str(q, "no")));
        Sources["sales-line-nos"] = (gl, q) => List(gl.M.Items.Where(i => !i.Blocked && !i.SalesBlocked).OrderBy(i => i.No, StringComparer.Ordinal)
            .Select(i => R(("no", i.No), ("name", i.Name), ("label", $"{i.No} {i.Name}"))), q, ["no", "name"]);
        Sources["sales-tracking-lines"] = (gl, q) => { var d = gl.SalesDraft(Str(q, "no")); return SalesTrackingOut(gl, d, gl.SalesLine(d, int.TryParse(Str(q, "lineNo"), out var n) ? n : 0)); };
        Sources["sales-tracking-available"] = SalesTrackingAvailable;
        Sources["posted-sales-docs"] = PostedSalesDocs;
        Sources["posted-sales-doc"] = PostedSalesDoc;
    }

    // ---------- 未过账销售单据 ----------

    /// The draft's totals in its currency (VAT by the bill-to customer's VAT business group; a price incl. VAT has its VAT peeled off).
    static (decimal Net, decimal Vat, List<(decimal Amount, decimal Net, decimal Vat)> Lines) SalesTotals(GlBook gl, SalesDraft d)
    {
        var m = gl.M;
        var bill = m.ContactById(d.BillTo);
        var keep = Money.Decimals;
        var list = new List<(decimal, decimal, decimal)>();
        decimal net = 0, vat = 0;
        try
        {
            Money.Decimals = gl.DecimalsOf(d.Currency);
            foreach (var l in d.Lines)
            {
                var amount = l.Type == SalesLineType.Item ? gl.SalesLineAmount(d, l) : 0;
                VatSetup? tax = null;
                if (bill != null && l.No != "") { try { tax = m.VatRow(bill.VatBus, l.VatProd); } catch (ArgumentException) { } }
                var calc = tax == null ? null : TaxEngine.Compute(tax, TaxUse.Sale, d.Type.Inbound() ? TaxDoc.CreditMemo : TaxDoc.Invoice, amount, d.PricesInclVat, qty: l.Quantity * l.QtyPerUom);
                var n = GlBook.NetOf(calc, amount);
                list.Add((amount, n, calc?.Charged ?? 0));
                net += n; vat += calc?.Charged ?? 0;
            }
        }
        finally { Money.Decimals = keep; }
        return (net, vat, list);
    }

    static object SalesDrafts(GlBook gl, IQueryCollection q)
    {
        var type = SalesText.ParseSalesType(Str(q, "type"));
        var status = Str(q, "status");
        var who = Str(q, "customer") is { } cno ? CustomerByNo(gl, cno).Id : (int?)null;
        var m = gl.M;
        var rows = gl.SalesDrafts.Where(d => d.Type == type && (status == null || d.Status.Key() == status) && (who == null || d.CustomerId == who || d.BillTo == who)).Select(d =>
        {
            var c = m.ContactById(d.CustomerId);
            var b = m.ContactById(d.BillTo);
            var (net, vat, _) = SalesTotals(gl, d);
            return R(("no", d.No), ("sellToCustomerNo", c?.Cust.No), ("sellToCustomerName", c?.Name ?? d.ContactName), ("billToCustomerNo", b?.Cust.No), ("billToName", b?.Name),
                ("sellToContact", d.ContactName), ("quoteNo", d.QuoteNo), ("quoteValidUntilDate", D(d.QuoteValidUntil)),
                ("externalDocumentNo", d.ExternalDocNo), ("yourReference", d.YourReference), ("orderDate", D(d.OrderDate)), ("postingDate", D(d.PostingDate)),
                ("documentDate", D(d.DocumentDate)), ("dueDate", D(d.DueDate)), ("shipmentDate", D(d.ShipmentDate)),
                ("locationCode", d.LocationId == 0 ? null : m.LocName(d.LocationId)), ("assignedUserId", d.AssignedUser), ("currencyCode", d.Currency),
                ("status", d.Status.Text()), ("statusKey", d.Status.Key()), ("appliesToDocNo", d.AppliesToDocNo == "" ? null : d.AppliesToDocNo),
                ("amount", d.PricesInclVat ? net : net), ("amountIncludingVat", net + vat),
                ("isOpen", d.Status == SalesStatus.Open), ("isReleased", d.Status == SalesStatus.Released), ("canPost", true),
                ("completelyShipped", YesNoText(d.Lines.Count > 0 && d.Lines.All(l => l.QtyShipped == l.Quantity))),
                ("completelyReceived", YesNoText(d.Lines.Count > 0 && d.Lines.All(l => l.ReturnQtyReceived == l.Quantity))));
        });
        return List(rows, q, ["no", "sellToCustomerNo", "sellToCustomerName", "billToCustomerNo", "billToName", "externalDocumentNo", "yourReference", "quoteNo", "sellToContact"], "amount", "amountIncludingVat");
    }

    /// One draft: header fields keyed like the document pages, the lines, totals and the flags the actions use.
    public static Row SalesDraftOut(GlBook gl, SalesDraft d)
    {
        var m = gl.M;
        var c = m.ContactById(d.CustomerId);
        var contact = d.ContactName ?? c?.People.FirstOrDefault(p => p.No == c.PrimaryContactNo)?.Name;
        var b = m.ContactById(d.BillTo);
        var bContact = b?.People.FirstOrDefault(p => p.No == b.PrimaryContactNo)?.Name;
        var (net, vat, amounts) = SalesTotals(gl, d);
        var open = d.Status == SalesStatus.Open;
        var inbound = d.Type.Inbound();
        var st = c == null ? null : gl.Stats(CvSide.Customer, b!.Id, gl.WorkDate);
        var rec = R(("no", d.No), ("type", d.Type.Text()), ("typeKey", d.Type.Key()),
            ("sellToCustomerNo", c?.Cust.No), ("sellToCustomerName", c?.Name), ("sellToContact", contact), ("sellToAddress", c?.Address), ("sellToCity", c?.City),
            ("orderDate", D(d.OrderDate)), ("documentDate", D(d.DocumentDate)), ("postingDate", D(d.PostingDate)), ("vatDate", D(d.PostingDate)),
            ("dueDate", D(d.DueDate)), ("shipmentDate", D(d.ShipmentDate)), ("externalDocumentNo", d.ExternalDocNo), ("yourReference", d.YourReference),
            ("postingDescription", d.PostingDescription), ("assignedUserId", d.AssignedUser), ("status", d.Status.Text()), ("statusKey", d.Status.Key()),
            ("sourceDocNo", d.SourceDocNo), ("currencyCode", d.Currency), ("pricesIncludingVat", YesNoText(d.PricesInclVat)),
            ("vatBusPostingGroup", b?.VatBus), ("genBusPostingGroup", b?.GenBus), ("customerPostingGroup", b?.CustomerGroup),
            ("paymentTermsCode", d.PaymentTerms), ("shortcutDimension1Code", d.Dept), ("shortcutDimension2Code", d.Project),
            ("locationCode", d.LocationId == 0 ? null : m.LocName(d.LocationId)),
            ("billToOption", d.BillTo == d.CustomerId ? "默认（客户）" : "另一个客户"), ("billToCustomerNo", b?.Cust.No), ("billToName", b?.Name),
            ("billToAddress", b?.Address), ("billToCity", b?.City), ("billToContact", bContact),
            ("appliesToDocType", d.AppliesToDocNo == "" ? null : "发票"), ("appliesToDocNo", d.AppliesToDocNo == "" ? null : d.AppliesToDocNo),
            ("totalExclVat", net), ("totalVat", vat), ("totalInclVat", net + vat),
            ("isOpen", open), ("isReleased", d.Status == SalesStatus.Released), ("canPost", true), ("hasLines", d.Lines.Count > 0),
            ("isCreditMemo", d.Type == SalesDocType.CreditMemo), ("canGetPostedLines", inbound && open),
            ("isQuote", d.Type == SalesDocType.Quote), ("isReturnOrder", d.Type == SalesDocType.ReturnOrder), ("canMakeOrder", d.Type == SalesDocType.Quote),
            ("quoteNo", d.QuoteNo), ("quoteValidUntilDate", D(d.QuoteValidUntil)), ("isProspect", d.CustomerId == 0 && d.ContactName != null),
            // 客户详细信息 / 客户统计 FactBoxes
            ("customerNo", c?.Cust.No), ("name", c?.Name), ("phoneNo", c?.Phone), ("email", c?.Email), ("contact", contact),
            ("balanceLcy", st?.Balance), ("balanceDueLcy", st?.BalanceDue), ("creditLimitLcy", b?.CreditLimit));
        if (gl.Terms(d.PaymentTerms) is { DiscountPct: not 0 } t)
        {
            rec["paymentDiscountPercent"] = t.DiscountPct;
            rec["pmtDiscountDate"] = D(DateFormula.Calc(t.DiscountDateCalc, d.DocumentDate));
        }
        var lines = d.Lines.Select((l, i) =>
        {
            var item = l.Type == SalesLineType.Item && l.No != "" ? m.Items.FirstOrDefault(x => x.No == l.No) : null;
            var tracked = item is { Tracking: not TrackingCode.None, Type: ItemType.Inventory };
            var defined = l.Tracking.Sum(t => t.Qty);
            var lineQty = Uom.Base(l.Quantity, l.QtyPerUom);
            var lineCost = Money.Round(l.Quantity * l.UnitCostLcy);
            var lineLcy = d.Currency == "" ? amounts[i].Net : Money.Round(amounts[i].Net * (d.Currency == "" ? 1 : SafeRate(gl, d)));
            var r = R(("lineNo", l.LineNo), ("docNo", d.No), ("type", l.Type.Text()), ("typeKey", l.Type.Key()), ("no", l.No), ("description", l.Description),
                ("locationCode", item != null && d.LocationId != 0 ? m.LocName(d.LocationId) : null), ("binCode", l.BinCode), ("variantCode", l.VariantCode),
                ("quantity", l.Type == SalesLineType.Comment ? null : l.Quantity), ("unitOfMeasureCode", item == null ? null : l.Uom != "" ? l.Uom : item.Unit),
                ("qtyPerUnitOfMeasure", item == null ? null : l.QtyPerUom), ("quantityBase", item == null ? null : lineQty),
                ("unitPrice", l.Type == SalesLineType.Comment ? null : l.UnitPrice), ("lineDiscountPercent", l.Type == SalesLineType.Comment ? null : l.LineDiscountPct),
                ("lineAmount", l.Type == SalesLineType.Comment ? null : amounts[i].Amount), ("vatAmount", amounts[i].Vat), ("vatProdPostingGroup", l.VatProd),
                ("unitCostLcy", item == null ? null : l.UnitCostLcy), ("profitPercent", item == null || lineLcy == 0 ? null : Math.Round((lineLcy - lineCost) / lineLcy * 100, 1, MidpointRounding.AwayFromZero)),
                ("shipmentDate", D(l.ShipmentDate)), ("shortcutDimension1Code", l.Dept), ("shortcutDimension2Code", l.Project),
                ("applToItemEntry", l.ApplToItemEntry == 0 ? null : l.ApplToItemEntry), ("applFromItemEntry", l.ApplFromItemEntry == 0 ? null : l.ApplFromItemEntry),
                ("isOpen", open), ("isTracked", tracked),
                ("itemTracking", !tracked ? null : l.Tracking is { Count: 1 } one ? $"{one[0].SerialNo ?? one[0].LotNo}（{one[0].Qty:0.#####}）"
                    : $"{defined:0.#####} / {lineQty:0.#####}（{l.Tracking.Count} 个{(item!.Tracking == TrackingCode.Serial ? "序列号" : "批号")}）"),
                ("trackingUndefined", tracked ? lineQty - defined : null));
            if (d.Type == SalesDocType.Order)
            {
                r["qtyToShip"] = l.QtyToShip; r["quantityShipped"] = l.QtyShipped; r["qtyToInvoice"] = l.QtyToInvoice; r["quantityInvoiced"] = l.QtyInvoiced;
                r["qtyShippedNotInvoiced"] = l.QtyShipped - l.QtyInvoiced;
            }
            else if (d.Type == SalesDocType.ReturnOrder)
            {
                r["returnQtyToReceive"] = l.ReturnQtyToReceive; r["returnQtyReceived"] = l.ReturnQtyReceived; r["qtyToInvoice"] = l.QtyToInvoice;
                r["quantityInvoiced"] = l.QtyInvoiced; r["returnQtyRcdNotInvd"] = l.ReturnQtyReceived - l.QtyInvoiced;
            }
            if (d.Type == SalesDocType.Quote) r["isTracked"] = false;
            return r;
        }).ToList();
        return R(("record", rec), ("lines", lines), ("rows", lines));
    }

    static decimal SafeRate(GlBook gl, SalesDraft d) { try { return gl.RateAt(d.Currency, d.PostingDate); } catch (ArgumentException) { return 1; } }

    // ---------- 商品追踪行 ----------

    public static Row SalesTrackingOut(GlBook gl, SalesDraft d, SalesDraftLine l)
    {
        var item = gl.SalesTrackedItem(d, l);
        var inbound = d.Type.Inbound();
        var lineQty = Uom.Base(l.Quantity, l.QtyPerUom);
        var lineHandle = d.Type switch
        {
            SalesDocType.Order => Uom.Base(l.QtyToShip, l.QtyPerUom), SalesDocType.ReturnOrder => Uom.Base(l.ReturnQtyToReceive, l.QtyPerUom), _ => lineQty
        };
        var lineInvoice = d.Type is SalesDocType.Order or SalesDocType.ReturnOrder ? Uom.Base(l.QtyToInvoice, l.QtyPerUom) : lineQty;
        var rows = l.Tracking.Select(t =>
        {
            var e = t.ApplToItemEntry == 0 ? null : gl.Iles[t.ApplToItemEntry - 1];
            return R(("entryNo", t.EntryNo), ("serialNo", t.SerialNo), ("lotNo", t.LotNo), ("expirationDate", D(t.ExpirationDate)),
                ("quantityBase", t.Qty), ("qtyToHandleBase", t.QtyToHandle), ("qtyToInvoiceBase", t.QtyToInvoice),
                ("quantityHandledBase", t.QtyHandled), ("quantityInvoicedBase", t.QtyInvoiced),
                ("applToItemEntry", t.ApplToItemEntry == 0 ? null : t.ApplToItemEntry), ("note", e == null ? null : $"{e.DocNo}（{(e.Qty > 0 ? "入库" : "售出")} {Math.Abs(e.Qty):0.#####}）"));
        }).ToList();
        decimal Sum(string k) => rows.Sum(r => r[k] is decimal x ? x : 0);
        var (tq, th, ti) = (Sum("quantityBase"), Sum("qtyToHandleBase"), Sum("qtyToInvoiceBase"));
        var editable = d.Status == SalesStatus.Open;
        var r = List(rows, new QueryCollection(), ["serialNo", "lotNo"], "quantityBase", "qtyToHandleBase", "qtyToInvoiceBase");
        r["record"] = R(("no", d.No), ("lineNo", l.LineNo), ("docPage", d.Type.Page()),
            ("source", $"{d.Type.Text()} {d.No} 第 {l.LineNo} 行"), ("itemNo", item.No), ("itemName", item.Name), ("trackingCode", item.Tracking.Text()),
            ("costingMethod", item.Costing.Text()),
            ("direction", inbound ? "入库（退回的序列号 / 批号）" : "出库（从库存选择）"), ("locationCode", gl.M.LocName(d.LocationId)),
            ("lineQuantityBase", lineQty), ("lineQtyToHandleBase", lineHandle), ("lineQtyToInvoiceBase", lineInvoice),
            ("trackedQuantityBase", tq), ("trackedQtyToHandleBase", th), ("trackedQtyToInvoiceBase", ti),
            ("undefinedQuantityBase", lineQty - tq), ("undefinedQtyToHandleBase", lineHandle - th), ("undefinedQtyToInvoiceBase", lineInvoice - ti),
            ("isOpen", editable), ("isEditable", d.Status == SalesStatus.Open || d.Type is SalesDocType.Order or SalesDocType.ReturnOrder), ("canSelect", editable && lineQty > tq));
        return r;
    }

    /// 选择分录 (Select Entries): outbound, the lots / serials of the item at the document's location with stock (and what each cost on
    /// its inbound entry); a credit memo, what this customer was sold and did not return.
    static object SalesTrackingAvailable(GlBook gl, IQueryCollection q)
    {
        var d = gl.SalesDraft(Str(q, "no"));
        var l = gl.SalesLine(d, int.TryParse(Str(q, "lineNo"), out var n) ? n : 0);
        var item = gl.SalesTrackedItem(d, l);
        List<Row> rows;
        if (d.Type.Inbound())
        {
            var returnable = gl.ItemIles(item.Id).Where(e => e.Qty < 0 && (e.LotNo != null || e.SerialNo != null) && gl.Doc(e.DocId) is { Kind: GlKind.SalesShipment or GlKind.SalesInvoice } s
                && s.BuyFrom == d.CustomerId && gl.SalesReturnableQty(e.No) > 0);
            rows = returnable.Select(e =>
            {
                var here = l.Tracking.Where(t => t.LotNo == e.LotNo && t.SerialNo == e.SerialNo).Sum(t => t.Qty);
                var cost = -gl.Values.Where(v => v.IleNo == e.No).Sum(v => v.Amount);
                return R(("serialNo", e.SerialNo), ("lotNo", e.LotNo), ("expirationDate", D(e.Expiry)), ("totalQuantity", gl.SalesReturnableQty(e.No)),
                    ("selectedHere", here), ("selectedElsewhere", 0m), ("available", gl.SalesReturnableQty(e.No) - here),
                    ("entries", $"{e.No} {e.DocNo}"), ("unitCost", Math.Round(cost / -e.Qty, 2, MidpointRounding.AwayFromZero)), ("canSelect", here == 0));
            }).ToList();
        }
        else
        {
            var others = gl.SalesDrafts.Where(x => x.Type is SalesDocType.Order or SalesDocType.Invoice && x.LocationId == d.LocationId)
                .SelectMany(x => x.Lines.Where(y => y.No == item.No && y != l)).SelectMany(y => y.Tracking).ToList();
            rows = gl.OnHand(item.Id).Where(x => x.Location == d.LocationId && x.Qty > 0).Select(x =>
            {
                var other = others.Where(t => t.LotNo == x.Lot && t.SerialNo == x.Serial).Sum(t => t.Qty - t.QtyHandled);
                var here = l.Tracking.Where(t => t.LotNo == x.Lot && t.SerialNo == x.Serial).Sum(t => t.Qty - t.QtyHandled);
                var inbound = gl.ItemIles(item.Id).Where(e => e.Qty > 0 && e.LotNo == x.Lot && e.SerialNo == x.Serial && e.LocationId == d.LocationId).ToList();
                var cost = inbound.Count == 0 ? 0 : gl.Values.Where(v => inbound.Any(e => e.No == v.IleNo)).Sum(v => v.Amount) / inbound.Sum(e => e.Qty);
                return R(("serialNo", x.Serial), ("lotNo", x.Lot), ("expirationDate", D(x.Expiry)), ("totalQuantity", x.Qty),
                    ("selectedHere", here), ("selectedElsewhere", other), ("available", x.Qty - other - here),
                    ("entries", string.Join("、", inbound.Select(e => $"{e.No} {e.DocNo}"))), ("unitCost", Math.Round(cost, 2, MidpointRounding.AwayFromZero)),
                    ("canSelect", x.Qty - other - here > 0 && here == 0));
            }).ToList();
        }
        var r = List(rows, q, ["serialNo", "lotNo", "entries"], "totalQuantity", "available");
        r["record"] = R(("no", d.No), ("lineNo", l.LineNo), ("source", $"{d.Type.Text()} {d.No} 第 {l.LineNo} 行"), ("itemNo", item.No), ("itemName", item.Name),
            ("locationCode", gl.M.LocName(d.LocationId)), ("undefinedQuantityBase", Uom.Base(l.Quantity, l.QtyPerUom) - l.Tracking.Sum(t => t.Qty)));
        return r;
    }

    // ---------- 已过账销售发货 / 发票 / 贷项通知单 ----------

    static GlKind SalesKind(IQueryCollection q) => Str(q, "kind") switch
    {
        "shipment" => GlKind.SalesShipment, "invoice" => GlKind.SalesInvoice, "creditMemo" => GlKind.SalesCreditMemo, "returnReceipt" => GlKind.SalesReturnReceipt,
        var x => throw new ArgumentException($"单据种类看不懂：{x}（shipment / invoice / creditMemo / returnReceipt）")
    };

    static Dictionary<int, CvEntry> CustomerEntryByDoc(GlBook gl) =>
        gl.CvOf(CvSide.Customer).Where(e => e.DocId != 0 && e.ReversalOfNo == 0).GroupBy(e => e.DocId).ToDictionary(g => g.Key, g => g.First());

    /// The cost of sales of one posted line (LCY, positive = cost of goods sold, negative on a credit memo = cost back into stock):
    /// a shipment line the expected cost still open and what invoicing made actual (with later adjustments); an invoice line what it made actual (or, invoicing its own
    /// entry, the entry's actual cost incl. later adjustments); a credit memo line the cost the entry came back at.
    static (decimal Expected, decimal Actual, int Ile, decimal InvoicedQty) SalesLineCost(GlBook gl, GlDoc d, GlLine l)
    {
        var ile = l.SalesShipmentIleNo != 0 ? l.SalesShipmentIleNo : l.ReturnReceiptIleNo != 0 ? l.ReturnReceiptIleNo : l.IleNo;
        if (ile == 0) return (0, 0, 0, 0);
        var vs = gl.Values.Where(v => v.IleNo == ile).ToList();
        var inv = Math.Abs(vs.Sum(v => v.InvoicedQty));
        return d.Kind switch
        {
            GlKind.SalesShipment or GlKind.SalesReturnReceipt => (-vs.Sum(v => v.ExpectedAmount), -vs.Sum(v => v.ActualAmount), ile, inv),
            GlKind.SalesInvoice when l.SalesShipmentIleNo != 0 => (0, -vs.Where(v => v.DocNo == d.No).Sum(v => v.ActualAmount), ile, inv),
            GlKind.SalesCreditMemo when l.ReturnReceiptIleNo != 0 => (0, -vs.Where(v => v.DocNo == d.No).Sum(v => v.ActualAmount), ile, inv),
            GlKind.SalesInvoice => (0, -vs.Sum(v => v.ActualAmount), ile, -gl.Iles[ile - 1].Qty),
            _ => (0, -vs.Sum(v => v.Amount), ile, 0)
        };
    }

    static object PostedSalesDocs(GlBook gl, IQueryCollection q)
    {
        var kind = SalesKind(q);
        var who = Str(q, "customer") is { } no ? CustomerByNo(gl, no).Id : (int?)null;
        DateTime? from = Date(q, "from"), to = Date(q, "to");
        var cv = CustomerEntryByDoc(gl);
        var m = gl.M;
        var rows = gl.Docs.Where(d => d.Posted && d.Kind == kind && (who == null || d.ContactId == who || d.BuyFrom == who) && (from == null || d.Date >= from) && (to == null || d.Date <= to))
            .OrderBy(d => d.Id).Select(d =>
            {
                var c = m.ContactById(d.BuyFrom);
                var b = m.ContactById(d.ContactId);
                var cost = d.Lines.Sum(l => SalesLineCost(gl, d, l) is var x ? x.Expected + x.Actual : 0);
                var r = R(("no", d.No), ("sellToCustomerNo", c?.Cust.No), ("sellToCustomerName", c?.Name), ("billToCustomerNo", b?.Cust.No), ("billToName", b?.Name),
                    ("postingDate", D(d.Date)), ("documentDate", D(d.Date)), ("orderNo", d.OrderNo == "" ? null : d.OrderNo), ("externalDocumentNo", d.ExtDocNo),
                    ("yourReference", d.YourReference), ("currencyCode", d.Currency), ("locationCode", d.LocationId == 0 ? null : m.LocName(d.LocationId)),
                    ("quantity", d.Lines.Where(l => l.ItemId != 0).Sum(l => l.PriceQty)), ("costAmount", cost),
                    ("serialNos", string.Join("、", d.Lines.Select(l => l.SerialNo ?? l.LotNo).Where(x => x != null).Distinct())));
                if (kind is GlKind.SalesShipment or GlKind.SalesReturnReceipt) return r;
                var (net, vat) = DocTotals(gl, d);
                var e = cv.GetValueOrDefault(d.Id);
                var sign = kind == GlKind.SalesInvoice ? 1 : -1;
                r["dueDate"] = D(d.DueDate); r["amount"] = net; r["amountIncludingVat"] = net + vat;
                r["amountLcy"] = Money.Round(net * d.Rate); r["amountIncludingVatLcy"] = Money.Round((net + vat) * d.Rate);
                r["remainingAmount"] = e == null ? null : sign * e.Remaining; r["remainingLcy"] = e == null ? null : sign * e.RemainingLcy;
                r["closed"] = e == null ? null : YesNoText(!e.Open); r["paid"] = e == null ? null : YesNoText(e.Remaining == 0);
                r["corrective"] = YesNoText(d.AppliesToDocId != 0); r["cancelled"] = YesNoText(gl.CorrectedBy(d) != null);
                return r;
            });
        return List(rows, q, ["no", "sellToCustomerNo", "sellToCustomerName", "billToCustomerNo", "billToName", "externalDocumentNo", "orderNo", "yourReference", "serialNos"],
            "amountLcy", "amountIncludingVatLcy", "remainingLcy", "costAmount");
    }

    /// One posted sales shipment / invoice / credit memo: the generic posted document (Document) with BC's field names, and per line
    /// its lot / serial, item ledger entry, shipment it invoiced and cost of sales; an invoice's 毛利 (profit) in the totals.
    static object PostedSalesDoc(GlBook gl, IQueryCollection q)
    {
        var kind = SalesKind(q);
        var d = gl.Doc(Str(q, "no") ?? "") is { Posted: true } x && x.Kind == kind ? x : throw new ArgumentException($"找不到已过账的{(kind == GlKind.SalesShipment ? "销售发货" : kind.Text())}：{Str(q, "no")}");
        var doc = (Row)Document(gl, q);
        var rec = (Row)doc["record"]!;
        var lines = (List<Row>)doc["lines"]!;
        var m = gl.M;
        var c = m.ContactById(d.BuyFrom);
        var contact = c?.People.FirstOrDefault(p => p.No == c.PrimaryContactNo)?.Name;
        var b = m.ContactById(d.ContactId);
        var bContact = b?.People.FirstOrDefault(p => p.No == b.PrimaryContactNo)?.Name;
        var e = CustomerEntryByDoc(gl).GetValueOrDefault(d.Id);
        // The invoice a credit memo is applied to: the other entry of its applications.
        var apps = e == null ? [] : gl.DtlEntries.Where(x => x.Side == CvSide.Customer && x.EntryNo == e.No && x.Type == DtlType.Application && !x.Unapplied).Select(x => x.ApplicationNo).ToHashSet();
        var applied = apps.Count == 0 ? null : gl.DtlEntries.Where(x => x.Side == CvSide.Customer && apps.Contains(x.ApplicationNo) && x.EntryNo != e!.No)
            .Select(x => gl.CvOf(CvSide.Customer).FirstOrDefault(c => c.No == x.EntryNo)?.DocNo).FirstOrDefault(n => n != null);
        void Set(params (string Key, object? Value)[] kv) { foreach (var (k, v) in kv) rec[k] = v; }
        Set(("sellToCustomerNo", c?.Cust.No), ("sellToCustomerName", c?.Name), ("sellToAddress", c?.Address), ("sellToCity", c?.City), ("sellToContact", contact),
            ("postingDate", D(d.Date)), ("documentDate", D(d.Date)), ("vatReportingDate", D(d.VatDate ?? d.Date)), ("externalDocumentNo", d.ExtDocNo),
            ("billToCustomerNo", b?.Cust.No), ("billToName", b?.Name), ("billToAddress", b?.Address), ("billToCity", b?.City), ("billToContact", bContact),
            ("customerNo", c?.Cust.No), ("customerName", c?.Name), ("phone", c?.Phone), ("email", c?.Email), ("contact", contact),
            ("yourReference", d.YourReference), ("postingDescription", e?.Description ?? d.PostingDescription), ("orderNo", d.OrderNo == "" ? null : d.OrderNo),
            ("currencyCode", d.Currency), ("locationCode", d.LocationId == 0 ? null : m.LocName(d.LocationId)), ("shortcutDim1", d.Dept), ("shortcutDim2", d.Project),
            ("bcName", kind switch
            {
                GlKind.SalesShipment => "Posted Sales Shipment", GlKind.SalesInvoice => "Posted Sales Invoice", GlKind.SalesReturnReceipt => "Posted Return Receipt",
                _ => "Posted Sales Credit Memo"
            }),
            ("caption", kind switch { GlKind.SalesShipment => "已过账销售发货", GlKind.SalesReturnReceipt => "已过账退货收货", _ => rec["caption"] }),
            ("returnOrderNo", kind == GlKind.SalesReturnReceipt && d.OrderNo != "" ? d.OrderNo : null));
        var moved = kind is GlKind.SalesShipment or GlKind.SalesReturnReceipt;
        if (!moved)
            Set(("paymentTermsCode", CodeName(d.PaymentTerms, m.PaymentTermsList.FirstOrDefault(t => t.Code == d.PaymentTerms)?.Description)),
                ("dueDate", D(d.DueDate)), ("paymentDiscountPct", d.PmtDiscPct == 0 ? null : d.PmtDiscPct), ("pmtDiscountDate", D(d.PmtDiscDate)),
                ("remainingAmount", e == null ? null : kind == GlKind.SalesInvoice ? e.Remaining : -e.Remaining), ("closed", e == null ? null : YesNoText(!e.Open)),
                ("appliesToDocNo", kind == GlKind.SalesCreditMemo ? applied : null), ("appliesToDocPage", kind == GlKind.SalesCreditMemo && applied != null ? DocPage(gl.Doc(applied)) : null));
        decimal totalCost = 0, totalExpected = 0;
        for (var i = 0; i < lines.Count && i < d.Lines.Count; i++)
        {
            var l = lines[i]; var dl = d.Lines[i];
            var (expected, actual, ile, invQty) = SalesLineCost(gl, d, dl);
            totalCost += actual; totalExpected += expected;
            var per = dl.QtyPerUom ?? 1;
            l["lineNo"] = i + 1; l["docNo"] = d.No;
            l["quantity"] = l["qty"]; l["unitOfMeasureCode"] = l["unit"]; l["unitPrice"] = Math.Round(dl.Price, 5, MidpointRounding.AwayFromZero); l["locationCode"] = l["location"];
            l["shortcutDim1"] = l["dept"]; l["shortcutDim2"] = l["project"];
            l["serialNo"] = dl.SerialNo; l["lotNo"] = dl.LotNo; l["expirationDate"] = D(dl.Expiry);
            l["itemLedgerEntryNo"] = ile == 0 ? null : ile;
            l["shipmentNo"] = dl.SalesShipmentIleNo == 0 ? null : gl.Iles[dl.SalesShipmentIleNo - 1].DocNo;
            l["returnReceiptNo"] = dl.ReturnReceiptIleNo == 0 ? null : gl.Iles[dl.ReturnReceiptIleNo - 1].DocNo;
            l["applToItemEntry"] = dl.ApplToIleNo == 0 ? null : dl.ApplToIleNo;
            l["costAmountExpected"] = moved ? expected : null;
            l["costAmount"] = actual;
            l["unitCost"] = dl.Qty == 0 ? null : Math.Round(Math.Abs(expected + actual) / Uom.FromBase(dl.Qty, per), 2, MidpointRounding.AwayFromZero);
            if (moved)
            {
                // 撤销发货 / 撤销退货收货 (SalesReturns.cs): the undone line and its correction line are both marked 更正 and done.
                var invU = Math.Sign(dl.PriceQty) * Uom.FromBase(invQty, per);
                var undone = d.Lines.Any(x => x.CorrectsLine == i + 1);
                l["quantityInvoiced"] = invU;
                l[kind == GlKind.SalesShipment ? "qtyShippedNotInvoiced" : "returnQtyRcdNotInvd"] = dl.PriceQty - invU;
                l["correction"] = YesNoText(dl.CorrectsLine != null || undone);
                l["muted"] = dl.CorrectsLine != null || undone;
                l["canUndo"] = gl.SalesUndoRefusal(d, i + 1) == null;
            }
            else
            {
                l["profit"] = dl.NetAmount is var na && ile != 0 ? (kind == GlKind.SalesInvoice ? ToLcy(gl, d, na) - actual : -(ToLcy(gl, d, na) + actual)) : null;
            }
        }
        rec["costOfSales"] = totalCost;
        if (moved) rec["costExpected"] = totalExpected;
        else
        {
            var net = (decimal)(rec["totalExclVat"] ?? 0m);
            var lcy = Money.Round(net * d.Rate);
            rec["totalExclVatLcy"] = lcy;
            rec["profitLcy"] = kind == GlKind.SalesInvoice ? lcy - totalCost : -(lcy + totalCost);
            rec["profitPercent"] = lcy == 0 ? null : Math.Round((decimal)rec["profitLcy"]! / lcy * 100, 1, MidpointRounding.AwayFromZero);
        }
        rec["hasCustomerEntry"] = e != null;
        return doc;
    }

    static decimal ToLcy(GlBook gl, GlDoc d, decimal amount) => d.Currency == "" ? amount : Money.Round(amount * d.Rate);
}
