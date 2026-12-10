using Ledgerline.Domain.Abstractions.BookStore;
using Ledgerline.Domain.Manufacturing;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Service;
using Ledgerline.Infrastructure.Postgres;

namespace Ledgerline.Infrastructure.BookStore;

// The PostgreSQL implementation of manufacturing and after-sales service: the tables are in the book schema (Sql/0001_book.sql), and the behavior corresponds one to one to InMemoryManufacturingStore /
// InMemoryServiceManagementStore (ordering, id assignment, reaction when not found, case of numbers); each method queries the table directly and keeps no working set in memory.

public sealed class PostgresManufacturingStore : IManufacturingStore
{
    readonly object _lock = new();
    readonly PgBooks _books;
    readonly PgColl<ProductionBom> _boms;
    readonly PgColl<WorkCenter> _workCenters;
    readonly PgColl<Routing> _routings;
    readonly PgColl<ProductionOrder> _orders;
    readonly PgColl<SubcontractOrder> _subcontracts;

    public PostgresManufacturingStore(PgDatabase db)
    {
        _books = new PgBooks(db);
        _boms = new PgColl<ProductionBom>(db, "production_bom", b => b.BookId)
            .Kid("production_bom_line", b => b.Lines, "bom_id");
        _workCenters = new PgColl<WorkCenter>(db, "work_center", w => w.BookId);
        _routings = new PgColl<Routing>(db, "routing", r => r.BookId)
            .Kid("routing_operation", r => r.Operations, "routing_id");
        _orders = new PgColl<ProductionOrder>(db, "production_order", o => o.BookId);
        _subcontracts = new PgColl<SubcontractOrder>(db, "subcontract_order", x => x.BookId);
    }

    static string Key(string raw) => raw.Trim().ToUpperInvariant();

    // ---------- Production BOMs ----------

    public IReadOnlyList<ProductionBom> ListBoms(int bookId, string? code = null, string? parentItemCode = null)
    {
        var normCode = string.IsNullOrWhiteSpace(code) ? null : Key(code);
        var normParent = string.IsNullOrWhiteSpace(parentItemCode) ? null : Key(parentItemCode);

        lock (_lock)
        {
            IEnumerable<ProductionBom> q = _boms.ForBook(_books, bookId).Where(b => b.BookId == bookId);
            if (normCode != null)
                q = q.Where(b => b.Code.Equals(normCode, StringComparison.OrdinalIgnoreCase));
            if (normParent != null)
                q = q.Where(b => b.ParentItemCode.Equals(normParent, StringComparison.OrdinalIgnoreCase));

            return q.OrderBy(b => b.Code, StringComparer.OrdinalIgnoreCase)
                .ThenBy(b => b.EffectiveFrom)
                .ThenBy(b => b.Id)
                .ToList();
        }
    }

    public ProductionBom? FindBomById(int bookId, int id)
    {
        lock (_lock)
            return _boms.Get(_books, bookId, id);
    }

    public ProductionBom? FindBomByCodeVersion(int bookId, string code, string version)
    {
        var normCode = Key(code);
        var normVer = Key(version);
        lock (_lock)
        {
            return _boms.ForBook(_books, bookId)
                .FirstOrDefault(b =>
                    b.BookId == bookId &&
                    b.Code.Equals(normCode, StringComparison.OrdinalIgnoreCase) &&
                    b.Version.Equals(normVer, StringComparison.OrdinalIgnoreCase));
        }
    }

    public ProductionBom? FindLatestCertifiedBom(int bookId, string code, DateTime? asOfDate = null)
    {
        var normCode = Key(code);
        lock (_lock)
        {
            IEnumerable<ProductionBom> q = _boms.ForBook(_books, bookId).Where(b =>
                b.BookId == bookId &&
                b.Status == BomStatus.Certified &&
                b.Code.Equals(normCode, StringComparison.OrdinalIgnoreCase));

            if (asOfDate is DateTime d)
                q = q.Where(b => b.EffectiveFrom.Date <= d.Date);

            return q.OrderByDescending(b => b.EffectiveFrom)
                .ThenByDescending(b => b.Version, StringComparer.OrdinalIgnoreCase)
                .ThenByDescending(b => b.Id)
                .FirstOrDefault();
        }
    }

    public ProductionBom? FindCertifiedBomForItem(int bookId, string parentItemCode, DateTime? asOfDate = null)
    {
        var normParent = Key(parentItemCode);
        lock (_lock)
        {
            IEnumerable<ProductionBom> q = _boms.ForBook(_books, bookId).Where(b =>
                b.BookId == bookId &&
                b.Status == BomStatus.Certified &&
                b.ParentItemCode.Equals(normParent, StringComparison.OrdinalIgnoreCase));

            if (asOfDate is DateTime d)
                q = q.Where(b => b.EffectiveFrom.Date <= d.Date);

            return q.OrderByDescending(b => b.EffectiveFrom)
                .ThenByDescending(b => b.Version, StringComparer.OrdinalIgnoreCase)
                .ThenByDescending(b => b.Id)
                .FirstOrDefault();
        }
    }

    public ProductionBom AddBom(ProductionBom bom)
    {
        lock (_lock)
        {
            var copy = bom.Clone();
            copy.Code = Key(copy.Code);
            copy.Version = Key(copy.Version);
            copy.ParentItemCode = Key(copy.ParentItemCode);

            using var s = _books.Write(copy.BookId);
            if (_boms.Select(s, "book_id = $1", copy.BookId).Any(b =>
                b.BookId == copy.BookId &&
                b.Code.Equals(copy.Code, StringComparison.OrdinalIgnoreCase) &&
                b.Version.Equals(copy.Version, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("Production BOM already exists: {0} ({1})", copy.Code, copy.Version));

            copy.Id = _books.AllocateId(s, "production_bom", copy.Id);
            _boms.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public ProductionBom UpdateBom(ProductionBom bom)
    {
        lock (_lock)
        {
            using var s = _books.Write(bom.BookId);
            if (_boms.One(s, bom.Id) is not { } existing || existing.BookId != bom.BookId)
                throw new NotFoundDomainException(L.T("Production BOM does not exist: #{0}", bom.Id));

            var copy = bom.Clone();
            copy.Code = existing.Code;
            copy.Version = existing.Version;
            copy.ParentItemCode = Key(copy.ParentItemCode);
            _boms.Put(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    // ---------- Work Centers ----------

    public IReadOnlyList<WorkCenter> ListWorkCenters(int bookId)
    {
        lock (_lock)
        {
            return _workCenters.ForBook(_books, bookId)
                .Where(w => w.BookId == bookId)
                .OrderBy(w => w.Code, StringComparer.OrdinalIgnoreCase)
                .ThenBy(w => w.Id)
                .ToList();
        }
    }

    public WorkCenter? FindWorkCenterById(int bookId, int id)
    {
        lock (_lock)
            return _workCenters.Get(_books, bookId, id);
    }

    public WorkCenter? FindWorkCenterByCode(int bookId, string code)
    {
        var norm = Key(code);
        lock (_lock)
        {
            return _workCenters.ForBook(_books, bookId)
                .FirstOrDefault(w => w.BookId == bookId && w.Code.Equals(norm, StringComparison.OrdinalIgnoreCase));
        }
    }

    public bool WorkCenterCodeExists(int bookId, string code, int excludeId = 0)
    {
        var norm = Key(code);
        lock (_lock)
        {
            return _workCenters.ForBook(_books, bookId).Any(w =>
                w.BookId == bookId &&
                w.Id != excludeId &&
                w.Code.Equals(norm, StringComparison.OrdinalIgnoreCase));
        }
    }

    public WorkCenter AddWorkCenter(WorkCenter workCenter)
    {
        lock (_lock)
        {
            var copy = workCenter.Clone();
            copy.Code = Key(copy.Code);
            using var s = _books.Write(copy.BookId);
            if (_workCenters.Select(s, "book_id = $1", copy.BookId).Any(w => w.BookId == copy.BookId && w.Code.Equals(copy.Code, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("Work center no. already exists: {0}", copy.Code));

            copy.Id = _books.AllocateId(s, "work_center", copy.Id);
            _workCenters.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public WorkCenter UpdateWorkCenter(WorkCenter workCenter)
    {
        lock (_lock)
        {
            using var s = _books.Write(workCenter.BookId);
            if (_workCenters.One(s, workCenter.Id) is not { } existing || existing.BookId != workCenter.BookId)
                throw new NotFoundDomainException(L.T("Work center does not exist: #{0}", workCenter.Id));

            var copy = workCenter.Clone();
            copy.Code = existing.Code;
            _workCenters.Put(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    // ---------- Routings ----------

    public IReadOnlyList<Routing> ListRoutings(int bookId, string? code = null)
    {
        var normCode = string.IsNullOrWhiteSpace(code) ? null : Key(code);
        lock (_lock)
        {
            IEnumerable<Routing> q = _routings.ForBook(_books, bookId).Where(r => r.BookId == bookId);
            if (normCode != null)
                q = q.Where(r => r.Code.Equals(normCode, StringComparison.OrdinalIgnoreCase));

            return q.OrderBy(r => r.Code, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.Version, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.Id)
                .ToList();
        }
    }

    public Routing? FindRoutingById(int bookId, int id)
    {
        lock (_lock)
            return _routings.Get(_books, bookId, id);
    }

    public Routing? FindRoutingByCodeVersion(int bookId, string code, string version)
    {
        var normCode = Key(code);
        var normVer = Key(version);
        lock (_lock)
        {
            return _routings.ForBook(_books, bookId)
                .FirstOrDefault(r =>
                    r.BookId == bookId &&
                    r.Code.Equals(normCode, StringComparison.OrdinalIgnoreCase) &&
                    r.Version.Equals(normVer, StringComparison.OrdinalIgnoreCase));
        }
    }

    public Routing? FindLatestCertifiedRouting(int bookId, string code)
    {
        var normCode = Key(code);
        lock (_lock)
        {
            return _routings.ForBook(_books, bookId)
                .Where(r =>
                    r.BookId == bookId &&
                    r.Status == BomStatus.Certified &&
                    r.Code.Equals(normCode, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(r => r.Version, StringComparer.OrdinalIgnoreCase)
                .ThenByDescending(r => r.Id)
                .FirstOrDefault();
        }
    }

    public Routing AddRouting(Routing routing)
    {
        lock (_lock)
        {
            var copy = routing.Clone();
            copy.Code = Key(copy.Code);
            copy.Version = Key(copy.Version);

            using var s = _books.Write(copy.BookId);
            if (_routings.Select(s, "book_id = $1", copy.BookId).Any(r =>
                r.BookId == copy.BookId &&
                r.Code.Equals(copy.Code, StringComparison.OrdinalIgnoreCase) &&
                r.Version.Equals(copy.Version, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("Routing already exists: {0} ({1})", copy.Code, copy.Version));

            copy.Id = _books.AllocateId(s, "routing", copy.Id);
            _routings.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public Routing UpdateRouting(Routing routing)
    {
        lock (_lock)
        {
            using var s = _books.Write(routing.BookId);
            if (_routings.One(s, routing.Id) is not { } existing || existing.BookId != routing.BookId)
                throw new NotFoundDomainException(L.T("Routing does not exist: #{0}", routing.Id));

            var copy = routing.Clone();
            copy.Code = existing.Code;
            copy.Version = existing.Version;
            _routings.Put(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    // ---------- Production Orders ----------

    public IReadOnlyList<ProductionOrder> ListProductionOrders(int bookId, ProductionOrderStatus? status = null)
    {
        lock (_lock)
        {
            IEnumerable<ProductionOrder> q = _orders.ForBook(_books, bookId).Where(o => o.BookId == bookId);
            if (status is ProductionOrderStatus st)
                q = q.Where(o => o.Status == st);

            return q.OrderBy(o => o.Id)
                .ToList();
        }
    }

    public ProductionOrder? FindProductionOrderById(int bookId, int id)
    {
        lock (_lock)
            return _orders.Get(_books, bookId, id);
    }

    public ProductionOrder? FindProductionOrderByNo(int bookId, string no)
    {
        var norm = Key(no);
        lock (_lock)
        {
            return _orders.ForBook(_books, bookId)
                .FirstOrDefault(o => o.BookId == bookId && o.No.Equals(norm, StringComparison.OrdinalIgnoreCase));
        }
    }

    public ProductionOrder AddProductionOrder(ProductionOrder order)
    {
        lock (_lock)
        {
            var copy = order.Clone();
            copy.No = Key(copy.No);
            using var s = _books.Write(copy.BookId);
            if (_orders.Select(s, "book_id = $1", copy.BookId).Any(o => o.BookId == copy.BookId && o.No.Equals(copy.No, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("Production order no. already exists: {0}", copy.No));

            copy.Id = _books.AllocateId(s, "production_order", copy.Id);
            _orders.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public ProductionOrder UpdateProductionOrder(ProductionOrder order)
    {
        lock (_lock)
        {
            using var s = _books.Write(order.BookId);
            if (_orders.One(s, order.Id) is not { } existing || existing.BookId != order.BookId)
                throw new NotFoundDomainException(L.T("Production order does not exist: #{0}", order.Id));

            var copy = order.Clone();
            copy.No = existing.No;
            _orders.Put(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    // ---------- Subcontract Orders ----------

    public IReadOnlyList<SubcontractOrder> ListSubcontractOrders(int bookId, int? productionOrderId = null)
    {
        lock (_lock)
        {
            IEnumerable<SubcontractOrder> q = _subcontracts.ForBook(_books, bookId).Where(s => s.BookId == bookId);
            if (productionOrderId is int pid)
                q = q.Where(s => s.ProductionOrderId == pid);

            return q.OrderBy(s => s.Id)
                .ToList();
        }
    }

    public SubcontractOrder? FindSubcontractOrderById(int bookId, int id)
    {
        lock (_lock)
            return _subcontracts.Get(_books, bookId, id);
    }

    public SubcontractOrder? FindSubcontractOrderByNo(int bookId, string no)
    {
        var norm = Key(no);
        lock (_lock)
        {
            return _subcontracts.ForBook(_books, bookId)
                .FirstOrDefault(s => s.BookId == bookId && s.No.Equals(norm, StringComparison.OrdinalIgnoreCase));
        }
    }

    public SubcontractOrder AddSubcontractOrder(SubcontractOrder order)
    {
        lock (_lock)
        {
            var copy = order.Clone();
            copy.No = Key(copy.No);
            using var s = _books.Write(copy.BookId);
            if (_subcontracts.Select(s, "book_id = $1", copy.BookId).Any(x => x.BookId == copy.BookId && x.No.Equals(copy.No, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("Subcontracting order no. already exists: {0}", copy.No));

            copy.Id = _books.AllocateId(s, "subcontract_order", copy.Id);
            _subcontracts.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public SubcontractOrder UpdateSubcontractOrder(SubcontractOrder order)
    {
        lock (_lock)
        {
            using var s = _books.Write(order.BookId);
            if (_subcontracts.One(s, order.Id) is not { } existing || existing.BookId != order.BookId)
                throw new NotFoundDomainException(L.T("Subcontracting order does not exist: #{0}", order.Id));

            var copy = order.Clone();
            copy.No = existing.No;
            _subcontracts.Put(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }
}

public sealed class PostgresServiceManagementStore : IServiceManagementStore
{
    readonly object _lock = new();
    readonly PgBooks _books;
    readonly PgColl<ServiceItem> _items;
    readonly PgColl<LoanerItem> _loaners;
    readonly PgColl<ServiceContract> _contracts;
    readonly PgColl<ServiceOrder> _orders;

    public PostgresServiceManagementStore(PgDatabase db)
    {
        _books = new PgBooks(db);
        _items = new PgColl<ServiceItem>(db, "service_item", i => i.BookId);
        _loaners = new PgColl<LoanerItem>(db, "loaner_item", l => l.BookId);
        _contracts = new PgColl<ServiceContract>(db, "service_contract", c => c.BookId)
            .Kid("service_deferral", c => c.Deferrals, "contract_id");
        _orders = new PgColl<ServiceOrder>(db, "service_order", o => o.BookId)
            .Kid("service_order_line", o => o.Lines, "order_id");
    }

    static string Key(string raw) => raw.Trim().ToUpperInvariant();

    // ---------- Service Items ----------

    public IReadOnlyList<ServiceItem> ListServiceItems(int bookId, string? customerCode = null)
    {
        var normCust = string.IsNullOrWhiteSpace(customerCode) ? null : customerCode.Trim();
        lock (_lock)
        {
            IEnumerable<ServiceItem> q = _items.ForBook(_books, bookId).Where(i => i.BookId == bookId);
            if (normCust != null)
                q = q.Where(i => i.CustomerCode.Equals(normCust, StringComparison.OrdinalIgnoreCase));

            return q.OrderBy(i => i.Id)
                .ToList();
        }
    }

    public ServiceItem? FindServiceItemById(int bookId, int id)
    {
        lock (_lock)
            return _items.Get(_books, bookId, id);
    }

    public ServiceItem? FindServiceItemByCode(int bookId, string code)
    {
        var norm = Key(code);
        lock (_lock)
        {
            return _items.ForBook(_books, bookId)
                .FirstOrDefault(i => i.BookId == bookId && i.Code.Equals(norm, StringComparison.OrdinalIgnoreCase));
        }
    }

    public bool ServiceItemCodeExists(int bookId, string code, int excludeId = 0)
    {
        var norm = Key(code);
        lock (_lock)
        {
            return _items.ForBook(_books, bookId).Any(i =>
                i.BookId == bookId &&
                i.Id != excludeId &&
                i.Code.Equals(norm, StringComparison.OrdinalIgnoreCase));
        }
    }

    public ServiceItem AddServiceItem(ServiceItem item)
    {
        lock (_lock)
        {
            var copy = item.Clone();
            copy.Code = Key(copy.Code);
            using var s = _books.Write(copy.BookId);
            if (_items.Select(s, "book_id = $1", copy.BookId).Any(i => i.BookId == copy.BookId && i.Code.Equals(copy.Code, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("The service item no. already exists: {0}", copy.Code));

            copy.Id = _books.AllocateId(s, "service_item", copy.Id);
            _items.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public ServiceItem UpdateServiceItem(ServiceItem item)
    {
        lock (_lock)
        {
            using var s = _books.Write(item.BookId);
            if (_items.One(s, item.Id) is not { } existing || existing.BookId != item.BookId)
                throw new NotFoundDomainException(L.T("Service item does not exist: #{0}", item.Id));

            var copy = item.Clone();
            copy.Code = existing.Code;
            _items.Put(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    // ---------- Loaners ----------

    public IReadOnlyList<LoanerItem> ListLoaners(int bookId)
    {
        lock (_lock)
        {
            return _loaners.ForBook(_books, bookId)
                .Where(l => l.BookId == bookId)
                .OrderBy(l => l.Id)
                .ToList();
        }
    }

    public LoanerItem? FindLoanerById(int bookId, int id)
    {
        lock (_lock)
            return _loaners.Get(_books, bookId, id);
    }

    public LoanerItem? FindLoanerByCode(int bookId, string code)
    {
        var norm = Key(code);
        lock (_lock)
        {
            return _loaners.ForBook(_books, bookId)
                .FirstOrDefault(l => l.BookId == bookId && l.Code.Equals(norm, StringComparison.OrdinalIgnoreCase));
        }
    }

    public bool LoanerCodeExists(int bookId, string code, int excludeId = 0)
    {
        var norm = Key(code);
        lock (_lock)
        {
            return _loaners.ForBook(_books, bookId).Any(l =>
                l.BookId == bookId &&
                l.Id != excludeId &&
                l.Code.Equals(norm, StringComparison.OrdinalIgnoreCase));
        }
    }

    public LoanerItem AddLoaner(LoanerItem loaner)
    {
        lock (_lock)
        {
            var copy = loaner.Clone();
            copy.Code = Key(copy.Code);
            using var s = _books.Write(copy.BookId);
            if (_loaners.Select(s, "book_id = $1", copy.BookId).Any(l => l.BookId == copy.BookId && l.Code.Equals(copy.Code, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("The loaner no. already exists: {0}", copy.Code));

            copy.Id = _books.AllocateId(s, "loaner_item", copy.Id);
            _loaners.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public LoanerItem UpdateLoaner(LoanerItem loaner)
    {
        lock (_lock)
        {
            using var s = _books.Write(loaner.BookId);
            if (_loaners.One(s, loaner.Id) is not { } existing || existing.BookId != loaner.BookId)
                throw new NotFoundDomainException(L.T("Loaner does not exist: #{0}", loaner.Id));

            var copy = loaner.Clone();
            copy.Code = existing.Code;
            _loaners.Put(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    // ---------- Service Contracts ----------

    public IReadOnlyList<ServiceContract> ListContracts(int bookId, string? customerCode = null, ServiceContractStatus? status = null)
    {
        var normCust = string.IsNullOrWhiteSpace(customerCode) ? null : customerCode.Trim();
        lock (_lock)
        {
            IEnumerable<ServiceContract> q = _contracts.ForBook(_books, bookId).Where(c => c.BookId == bookId);
            if (normCust != null)
                q = q.Where(c => c.CustomerCode.Equals(normCust, StringComparison.OrdinalIgnoreCase));
            if (status is ServiceContractStatus st)
                q = q.Where(c => c.Status == st);

            return q.OrderBy(c => c.Id)
                .ToList();
        }
    }

    public ServiceContract? FindContractById(int bookId, int id)
    {
        lock (_lock)
            return _contracts.Get(_books, bookId, id);
    }

    public ServiceContract? FindContractByNo(int bookId, string no)
    {
        var norm = Key(no);
        lock (_lock)
        {
            return _contracts.ForBook(_books, bookId)
                .FirstOrDefault(c => c.BookId == bookId && c.No.Equals(norm, StringComparison.OrdinalIgnoreCase));
        }
    }

    public ServiceContract AddContract(ServiceContract contract)
    {
        lock (_lock)
        {
            var copy = contract.Clone();
            copy.No = Key(copy.No);
            using var s = _books.Write(copy.BookId);
            if (_contracts.Select(s, "book_id = $1", copy.BookId).Any(c => c.BookId == copy.BookId && c.No.Equals(copy.No, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("The service contract no. already exists: {0}", copy.No));

            copy.Id = _books.AllocateId(s, "service_contract", copy.Id);
            _contracts.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public ServiceContract UpdateContract(ServiceContract contract)
    {
        lock (_lock)
        {
            using var s = _books.Write(contract.BookId);
            if (_contracts.One(s, contract.Id) is not { } existing || existing.BookId != contract.BookId)
                throw new NotFoundDomainException(L.T("Service contract does not exist: #{0}", contract.Id));

            var copy = contract.Clone();
            copy.No = existing.No;
            _contracts.Put(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    // ---------- Service Orders ----------

    public IReadOnlyList<ServiceOrder> ListOrders(int bookId, string? customerCode = null, ServiceOrderStatus? status = null)
    {
        var normCust = string.IsNullOrWhiteSpace(customerCode) ? null : customerCode.Trim();
        lock (_lock)
        {
            IEnumerable<ServiceOrder> q = _orders.ForBook(_books, bookId).Where(o => o.BookId == bookId);
            if (normCust != null)
                q = q.Where(o => o.CustomerCode.Equals(normCust, StringComparison.OrdinalIgnoreCase));
            if (status is ServiceOrderStatus st)
                q = q.Where(o => o.Status == st);

            return q.OrderBy(o => o.Id)
                .ToList();
        }
    }

    public ServiceOrder? FindOrderById(int bookId, int id)
    {
        lock (_lock)
            return _orders.Get(_books, bookId, id);
    }

    public ServiceOrder? FindOrderByNo(int bookId, string no)
    {
        var norm = Key(no);
        lock (_lock)
        {
            return _orders.ForBook(_books, bookId)
                .FirstOrDefault(o => o.BookId == bookId && o.No.Equals(norm, StringComparison.OrdinalIgnoreCase));
        }
    }

    public ServiceOrder AddOrder(ServiceOrder order)
    {
        lock (_lock)
        {
            var copy = order.Clone();
            copy.No = Key(copy.No);
            using var s = _books.Write(copy.BookId);
            if (_orders.Select(s, "book_id = $1", copy.BookId).Any(o => o.BookId == copy.BookId && o.No.Equals(copy.No, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("The service order no. already exists: {0}", copy.No));

            copy.Id = _books.AllocateId(s, "service_order", copy.Id);
            _orders.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public ServiceOrder UpdateOrder(ServiceOrder order)
    {
        lock (_lock)
        {
            using var s = _books.Write(order.BookId);
            if (_orders.One(s, order.Id) is not { } existing || existing.BookId != order.BookId)
                throw new NotFoundDomainException(L.T("Service order does not exist: #{0}", order.Id));

            var copy = order.Clone();
            copy.No = existing.No;
            _orders.Put(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }
}
