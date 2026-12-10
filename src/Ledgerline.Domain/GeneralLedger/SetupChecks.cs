using Ledgerline.Domain.BcConfig;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

/// Post checks of the setup switches (G/L / Sales and receivables / Purchases and payables / Inventory setup, kept in the book's BcMaster).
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

        // Module switches: manufacturing / inventory / trade documents, stock lines, and item lines on sales and purchase documents.
        if (d.Kind is GlKind.ProductionConsumption or GlKind.ProductionOutput) M.RequireModule(BookModule.Manufacturing);
        if (d.Kind is GlKind.Adjustment or GlKind.Transfer or GlKind.Revaluation) M.RequireModule(BookModule.Inventory);
        if (d.Kind is GlKind.SalesShipment or GlKind.PurchaseReceipt or GlKind.SalesReturnReceipt or GlKind.PurchaseReturnShipment
            || (IsSales(d.Kind) || IsPurchase(d.Kind)) && d.Lines.Any(l => l.ItemId != 0))
            M.RequireModule(BookModule.Trade);
        if (d.Lines.Any(l => StockItem(l) != null)) M.RequireModule(BookModule.Inventory);

        // Party and trade feature switches: foreign-currency documents; receipts / shipments (orders and receipts / shipments) and return receipts / shipments (return orders), except undoing one already posted.
        M.CheckCurrency(d.Currency, $"{d.Kind.Text()}");
        if (d.AppliesToDocId == 0)
        {
            if (d.Kind is GlKind.PurchaseReceipt or GlKind.SalesShipment) M.RequireTradeFeature(TradeFeature.Orders, L.T("{0} cannot be posted on its own; issue the invoice directly", d.Kind.Text()));
            if (d.Kind is GlKind.SalesReturnReceipt or GlKind.PurchaseReturnShipment) M.RequireTradeFeature(TradeFeature.ReturnOrders, L.T("{0} cannot be posted on its own; issue the credit memo directly", d.Kind.Text()));
        }

        // Inventory feature switches: transfers, revaluation, additional fees, variants, and items whose tracking / costing method the book has left off.
        if (d.Kind == GlKind.Transfer) M.RequireInvFeature(InvFeature.MultiLocation);
        if (d.Kind == GlKind.Revaluation) M.RequireInvFeature(InvFeature.Revaluation);
        foreach (var l in d.Lines)
        {
            if (l.ChargeNo != null) M.RequireInvFeature(InvFeature.ItemCharges);
            if (!string.IsNullOrEmpty(l.VariantCode)) M.RequireInvFeature(InvFeature.Variants);
            if (StockItem(l) is { } it)
            {
                M.CheckTracking(it.Tracking, L.T("Item {0} ", it.Name));
                M.CheckCosting(it.Costing, L.T("Item {0} ", it.Name));
            }
        }

        // External document no. mandatory.
        if (string.IsNullOrWhiteSpace(d.ExtDocNo))
        {
            if (p.ExtDocNoMandatory && d.Kind is GlKind.PurchaseInvoice or GlKind.PurchaseDebitNote)
                throw new ValidationDomainException(L.T("Purchase setup has \"External document no. required\" on: enter the vendor invoice/document no. before posting"));
            if (s.ExtDocNoMandatory && IsSales(d.Kind))
                throw new ValidationDomainException(L.T("Sales setup has \"External document no. required\" on: enter the external document no. (customer order no. etc.) before posting"));
        }

        // Allow standalone credit / debit memos off: the note must name the posted invoice it corrects.
        if (d.AppliesToDocId == 0 && string.IsNullOrWhiteSpace(d.OriginalDocNo))
        {
            var refused = d.Kind switch
            {
                GlKind.SalesCreditMemo => !s.AllowDirectCreditMemo ? L.T("Sales setup does not have \"Allow standalone sales credit memos\" on") : null,
                GlKind.SalesDebitNote => !s.AllowDirectDebitNote ? L.T("Sales setup does not have \"Allow standalone sales debit memos\" on") : null,
                GlKind.PurchaseCreditMemo => !p.AllowDirectCreditMemo ? L.T("Purchase setup does not have \"Allow standalone purchase credit memos\" on") : null,
                GlKind.PurchaseDebitNote => !p.AllowDirectDebitNote ? L.T("Purchase setup does not have \"Allow standalone purchase debit memos\" on") : null,
                _ => null
            };
            if (refused != null) throw new ValidationDomainException(L.T("{0}: {1} must specify the original invoice before posting", refused, d.Kind.Text()));
        }

        // Enforce exact cost reversal: every stock item coming back (sales return / credit memo) or going back (purchase return / credit memo)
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
                        L.T("{0} setup has \"Force exact cost reversal\" on: {1} must specify the original item ledger entry (return against the original document) before posting", (d.Kind is GlKind.SalesCreditMemo or GlKind.SalesReturnReceipt ? L.T("Sales") : L.T("Purchases")), item.Name));
            }

        // Default auto receipt / shipment when invoicing off: an invoice can't move stock itself; its stock lines come from posted receipt / shipment lines.
        // Automatic return receipt / shipment on credit memo off: a credit memo's stock lines come from posted return receipt / shipment lines.
        Func<GlLine, bool>? needs = null;
        var why = "";
        switch (d.Kind)
        {
            case GlKind.PurchaseInvoice when !p.ReceiptOnInvoice:
                needs = l => l.ReceiptIleNo != 0; why = L.T("Purchase setup does not have \"Receive automatically when invoicing\" on: {0} must post the receipt first, then invoice from the receipt lines"); break;
            case GlKind.SalesInvoice when !s.DefaultShipmentOnInvoice:
                needs = l => l.ShipmentIleNo != 0; why = L.T("Sales setup does not have \"Ship automatically when invoicing\" on: {0} must post the shipment first, then invoice from the shipment lines"); break;
            case GlKind.SalesCreditMemo when !s.ReturnReceiptOnCreditMemo:
                needs = l => l.ReturnReceiptIleNo != 0; why = L.T("Sales setup does not have \"Receive returns automatically on credit memos\" on: {0} must post the return receipt first, then credit from the return receipt lines"); break;
            case GlKind.PurchaseCreditMemo when !p.ReturnShipmentOnCreditMemo:
                needs = l => l.ReturnShipmentIleNo != 0; why = L.T("Purchase setup does not have \"Ship returns automatically on credit memos\" on: {0} must post the return shipment first, then credit from the return shipment lines"); break;
        }
        if (needs != null)
            foreach (var l in d.Lines)
                // A credit memo line taking an invoice off a receipt / shipment (undo invoicing) moves no stock.
                if (StockItem(l) is { } item && !needs(l) && !(d.Kind is GlKind.SalesCreditMemo or GlKind.PurchaseCreditMemo && (l.ReceiptIleNo != 0 || l.ShipmentIleNo != 0)))
                    throw new ValidationDomainException(string.Format(why, item.Name));

        // Strict purchase price check: a purchase line's unit price must be the price list's price for the vendor, item, currency, quantity
        // and date (PriceFor); an item with no applicable price-list line is not checked.
        if (p.StrictPurchasePricing && d.Kind is GlKind.PurchaseInvoice or GlKind.PurchaseReceipt && d.AppliesToDocId == 0)
            foreach (var l in d.Lines)
            {
                if (l.ItemId == 0 || l.ChargeNo != null || M.ItemById(l.ItemId) is not { } item) continue;
                if (PriceFor(OrderSide.Purchase, item, d.ContactId.Value, d.Currency, Math.Abs(l.Qty), d.Date) is not { } listed) continue;
                if (l.Price != listed)
                    throw new ValidationDomainException(
                        L.T("Purchase setup has \"Strict purchase price check\" on: the unit price {1:0.####} of {0} differs from {2:0.####}{3} in the price list", item.Name, l.Price, listed, (d.Currency == "" ? "" : " " + d.Currency)));
            }

        // Allow unrealized VAT off: a VAT code recognised later than the invoice (on payment / tax payment) can't post.
        if (!M.GlSetup.UnrealizedVatEnabled)
            foreach (var l in d.Lines)
                foreach (var id in l.TaxIds)
                    if (M.Tax(id) is { Category: TaxCategory.Vat } t && t.Trigger != TaxTrigger.Invoice)
                        throw new ValidationDomainException(L.T("General ledger setup does not have \"Allow unrealized VAT\" on: tax code {0} is \"{1}\" and cannot be posted", t.Code, t.Trigger.Text()));
    }

    /// After the document's entries are written, before it counts as posted.
    void CheckSetupAfterEntries(GlDoc d, List<Ile> newIles)
    {
        // Prevent negative inventory: no warehouse's stock of an item this document takes out may go below 0.
        if (M.InvSetup.PreventNegativeInventory && !StockChecksOff)
            foreach (var (itemId, loc) in newIles.Where(e => e.Qty < 0).Select(e => (e.ItemId, e.LocationId)).Distinct())
            {
                var onHand = OnHand(itemId.Value, loc.Value);
                if (onHand < 0)
                    throw new ValidationDomainException(
                        L.T("Inventory setup has \"Prohibit negative stock\" on: stock of {0} would be {2:0.####} in {1} after posting", M.ItemById(itemId.Value)?.Name, M.LocName(loc.Value), onHand));
            }

        // Block posting over credit limit: a customer whose balance (LCY) now exceeds a credit limit above 0 refuses the posting,
        // when this document raised that balance (invoices, debit notes). Payments, refunds and credit memos are never stopped.
        if (M.SalesSetup.BlockOverCreditLimit)
            foreach (var g in CvEntries.OfDocId(d.Id, CvSide.Customer).Where(e => e.DocType is CvDocType.Invoice or CvDocType.DebitNote)
                         .GroupBy(e => e.ContactId))
            {
                var amount = g.Sum(e => e.AmountLcy);
                if (amount <= 0 || M.ContactById(g.Key) is not { } c || c.CreditLimit <= 0) continue;
                var balance = BalanceLcy(CvSide.Customer, c.Id);
                if (balance > c.CreditLimit)
                    throw new ValidationDomainException(
                        L.T("Customer {0} exceeds the credit limit: limit {1:N2}, balance after posting {2:N2} (this document {3:N2}). Sales setup has \"Block posting over credit limit\" on", c.Name, c.CreditLimit, balance, amount));
            }
    }

    /// An item's stock at a warehouse, all posted item ledger entries counted.
    public decimal OnHand(int itemId, int locationId) =>
        Iles.Qty(itemId, locationId);

    /// A customer's overdue balance (LCY) on a date, as BC's Balance Due: the remaining amount of every open entry due before it
    /// (invoices and debit notes, less open payments and credit memos).
    public decimal OverdueLcy(int contactId, DateTime asOf) =>
        CvEntries.OfParty(CvSide.Customer, contactId).Where(e => e.Open && e.DueDate < asOf.Date).Sum(e => e.RemainingLcy);
}
