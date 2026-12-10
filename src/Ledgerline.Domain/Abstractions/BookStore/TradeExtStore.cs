using Ledgerline.Domain.TradeExt;

namespace Ledgerline.Domain.Abstractions.BookStore;

// Book database: advanced trade (blanket orders, requisitions, drop shipments, tiered prices, undo records).

/// Book-scoped repository port for Advanced Trade & Procurement extensions.
public interface ITradeExtStore
{
    // Blanket orders
    IReadOnlyList<BlanketOrder> ListBlanketOrders(int bookId);
    BlanketOrder? FindBlanketOrder(int bookId, int id);
    BlanketOrder? FindBlanketOrderByNo(int bookId, string no);
    BlanketOrder AddBlanketOrder(BlanketOrder order);
    BlanketOrder UpdateBlanketOrder(BlanketOrder order);

    // Purchase requisitions
    IReadOnlyList<PurchaseRequisition> ListRequisitions(int bookId);
    PurchaseRequisition? FindRequisition(int bookId, int id);
    PurchaseRequisition? FindRequisitionByNo(int bookId, string no);
    PurchaseRequisition AddRequisition(PurchaseRequisition requisition);
    PurchaseRequisition UpdateRequisition(PurchaseRequisition requisition);

    // Drop shipment links
    IReadOnlyList<DropShipmentLink> ListDropShipments(int bookId);
    DropShipmentLink? FindDropShipment(int bookId, int id);
    DropShipmentLink AddDropShipment(DropShipmentLink link);
    DropShipmentLink UpdateDropShipment(DropShipmentLink link);

    // Tiered price rules
    IReadOnlyList<TieredPriceRule> ListPriceRules(int bookId);
    TieredPriceRule? FindPriceRule(int bookId, int id);
    TieredPriceRule AddPriceRule(TieredPriceRule rule);
    TieredPriceRule UpdatePriceRule(TieredPriceRule rule);
    bool DeletePriceRule(int bookId, int id);

    // Tiered price rule -> the GL price line it was synced into (PriceLine.Id)
    int? FindPriceRuleLine(int bookId, int ruleId);
    void SetPriceRuleLine(int bookId, int ruleId, int priceLineId);
    void RemovePriceRuleLine(int bookId, int ruleId);

    // Fulfillment undo records
    IReadOnlyList<FulfillmentUndoRecord> ListFulfillmentUndos(int bookId, string? orderNo = null);
    FulfillmentUndoRecord AddFulfillmentUndo(FulfillmentUndoRecord record);
}
