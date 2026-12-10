using Ledgerline.Domain.Manufacturing;

namespace Ledgerline.Domain.Abstractions.BookStore;

// Book database: manufacturing (BOM, work centers, routings, production orders, subcontracting).

/// Repository port for Manufacturing BOMs, Work Centers, Routings, Production Orders, and Subcontract Orders.
public interface IManufacturingStore
{
    // Production BOMs
    IReadOnlyList<ProductionBom> ListBoms(int bookId, string? code = null, string? parentItemCode = null);
    ProductionBom? FindBomById(int bookId, int id);
    ProductionBom? FindBomByCodeVersion(int bookId, string code, string version);
    ProductionBom? FindLatestCertifiedBom(int bookId, string code, DateTime? asOfDate = null);
    ProductionBom? FindCertifiedBomForItem(int bookId, string parentItemCode, DateTime? asOfDate = null);
    ProductionBom AddBom(ProductionBom bom);
    ProductionBom UpdateBom(ProductionBom bom);

    // Work Centers
    IReadOnlyList<WorkCenter> ListWorkCenters(int bookId);
    WorkCenter? FindWorkCenterById(int bookId, int id);
    WorkCenter? FindWorkCenterByCode(int bookId, string code);
    bool WorkCenterCodeExists(int bookId, string code, int excludeId = 0);
    WorkCenter AddWorkCenter(WorkCenter workCenter);
    WorkCenter UpdateWorkCenter(WorkCenter workCenter);

    // Routings
    IReadOnlyList<Routing> ListRoutings(int bookId, string? code = null);
    Routing? FindRoutingById(int bookId, int id);
    Routing? FindRoutingByCodeVersion(int bookId, string code, string version);
    Routing? FindLatestCertifiedRouting(int bookId, string code);
    Routing AddRouting(Routing routing);
    Routing UpdateRouting(Routing routing);

    // Production Orders
    IReadOnlyList<ProductionOrder> ListProductionOrders(int bookId, ProductionOrderStatus? status = null);
    ProductionOrder? FindProductionOrderById(int bookId, int id);
    ProductionOrder? FindProductionOrderByNo(int bookId, string no);
    ProductionOrder AddProductionOrder(ProductionOrder order);
    ProductionOrder UpdateProductionOrder(ProductionOrder order);

    // Subcontract Orders
    IReadOnlyList<SubcontractOrder> ListSubcontractOrders(int bookId, int? productionOrderId = null);
    SubcontractOrder? FindSubcontractOrderById(int bookId, int id);
    SubcontractOrder? FindSubcontractOrderByNo(int bookId, string no);
    SubcontractOrder AddSubcontractOrder(SubcontractOrder order);
    SubcontractOrder UpdateSubcontractOrder(SubcontractOrder order);
}
