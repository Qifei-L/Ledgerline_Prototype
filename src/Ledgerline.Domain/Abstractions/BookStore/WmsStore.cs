using Ledgerline.Domain.Wms;

namespace Ledgerline.Domain.Abstractions.BookStore;

// Book database: warehouse (bins, activities, transfer orders, inventory revaluation).

/// Repository port for Advanced Warehouse WMS bins, bin contents, activities, two-step transfer orders, and inventory revaluations.
public interface IWmsStore
{
    // Warehouse bins
    IReadOnlyList<WarehouseBin> ListBins(int bookId, string? locationCode = null);
    WarehouseBin? FindBinById(int bookId, int id);
    WarehouseBin? FindBin(int bookId, string locationCode, string binCode);
    WarehouseBin AddBin(WarehouseBin bin);
    WarehouseBin UpdateBin(WarehouseBin bin);

    // Bin contents
    IReadOnlyList<BinContent> ListBinContents(int bookId, string? locationCode = null, string? itemCode = null, string? binCode = null);
    BinContent? FindBinContent(int bookId, string locationCode, string binCode, string itemCode, string? lotNo = null);
    BinContent UpsertBinContent(BinContent content);
    decimal GetBinTotalQty(int bookId, string locationCode, string binCode);

    // Warehouse activities
    IReadOnlyList<WarehouseActivity> ListActivities(int bookId, WmsActivityType? type = null, WmsActivityStatus? status = null, string? locationCode = null);
    WarehouseActivity? FindActivityById(int bookId, int id);
    WarehouseActivity? FindActivityByNo(int bookId, string no);
    WarehouseActivity AddActivity(WarehouseActivity activity);
    WarehouseActivity UpdateActivity(WarehouseActivity activity);

    // Transfer orders
    IReadOnlyList<TransferOrder> ListTransferOrders(int bookId, TransferOrderStatus? status = null);
    TransferOrder? FindTransferOrderById(int bookId, int id);
    TransferOrder? FindTransferOrderByNo(int bookId, string no);
    TransferOrder AddTransferOrder(TransferOrder order);
    TransferOrder UpdateTransferOrder(TransferOrder order);

    // Inventory revaluations
    IReadOnlyList<InventoryRevaluation> ListRevaluations(int bookId, string? itemCode = null);
    InventoryRevaluation? FindRevaluationById(int bookId, int id);
    InventoryRevaluation AddRevaluation(InventoryRevaluation revaluation);
}
