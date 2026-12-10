using Ledgerline.Domain.Manufacturing;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Service;
using Ledgerline.Domain.Abstractions.BookStore;

namespace Ledgerline.Infrastructure.BookStore;

/// Thread-safe in-memory implementation of <see cref="IManufacturingStore"/> returning defensive clones.
public sealed class InMemoryManufacturingStore : IManufacturingStore
{
    readonly object _lock = new();
    readonly Dictionary<int, ProductionBom> _boms = new();
    readonly Dictionary<int, WorkCenter> _workCenters = new();
    readonly Dictionary<int, Routing> _routings = new();
    readonly Dictionary<int, ProductionOrder> _orders = new();
    readonly Dictionary<int, SubcontractOrder> _subcontracts = new();

    int _nextBomId = 1;
    int _nextWorkCenterId = 1;
    int _nextRoutingId = 1;
    int _nextOrderId = 1;
    int _nextSubcontractId = 1;

    static string Key(string raw) => raw.Trim().ToUpperInvariant();

    // ---------- Production BOMs ----------

    public IReadOnlyList<ProductionBom> ListBoms(int bookId, string? code = null, string? parentItemCode = null)
    {
        var normCode = string.IsNullOrWhiteSpace(code) ? null : Key(code);
        var normParent = string.IsNullOrWhiteSpace(parentItemCode) ? null : Key(parentItemCode);

        lock (_lock)
        {
            IEnumerable<ProductionBom> q = _boms.Values.Where(b => b.BookId == bookId);
            if (normCode != null)
                q = q.Where(b => b.Code.Equals(normCode, StringComparison.OrdinalIgnoreCase));
            if (normParent != null)
                q = q.Where(b => b.ParentItemCode.Equals(normParent, StringComparison.OrdinalIgnoreCase));

            return q.OrderBy(b => b.Code, StringComparer.OrdinalIgnoreCase)
                .ThenBy(b => b.EffectiveFrom)
                .ThenBy(b => b.Id)
                .Select(b => b.Clone())
                .ToList();
        }
    }

    public ProductionBom? FindBomById(int bookId, int id)
    {
        lock (_lock)
        {
            return _boms.TryGetValue(id, out var bom) && bom.BookId == bookId ? bom.Clone() : null;
        }
    }

    public ProductionBom? FindBomByCodeVersion(int bookId, string code, string version)
    {
        var normCode = Key(code);
        var normVer = Key(version);
        lock (_lock)
        {
            return _boms.Values
                .FirstOrDefault(b =>
                    b.BookId == bookId &&
                    b.Code.Equals(normCode, StringComparison.OrdinalIgnoreCase) &&
                    b.Version.Equals(normVer, StringComparison.OrdinalIgnoreCase))
                ?.Clone();
        }
    }

    public ProductionBom? FindLatestCertifiedBom(int bookId, string code, DateTime? asOfDate = null)
    {
        var normCode = Key(code);
        lock (_lock)
        {
            IEnumerable<ProductionBom> q = _boms.Values.Where(b =>
                b.BookId == bookId &&
                b.Status == BomStatus.Certified &&
                b.Code.Equals(normCode, StringComparison.OrdinalIgnoreCase));

            if (asOfDate is DateTime d)
                q = q.Where(b => b.EffectiveFrom.Date <= d.Date);

            return q.OrderByDescending(b => b.EffectiveFrom)
                .ThenByDescending(b => b.Version, StringComparer.OrdinalIgnoreCase)
                .ThenByDescending(b => b.Id)
                .FirstOrDefault()
                ?.Clone();
        }
    }

    public ProductionBom? FindCertifiedBomForItem(int bookId, string parentItemCode, DateTime? asOfDate = null)
    {
        var normParent = Key(parentItemCode);
        lock (_lock)
        {
            IEnumerable<ProductionBom> q = _boms.Values.Where(b =>
                b.BookId == bookId &&
                b.Status == BomStatus.Certified &&
                b.ParentItemCode.Equals(normParent, StringComparison.OrdinalIgnoreCase));

            if (asOfDate is DateTime d)
                q = q.Where(b => b.EffectiveFrom.Date <= d.Date);

            return q.OrderByDescending(b => b.EffectiveFrom)
                .ThenByDescending(b => b.Version, StringComparer.OrdinalIgnoreCase)
                .ThenByDescending(b => b.Id)
                .FirstOrDefault()
                ?.Clone();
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

            if (_boms.Values.Any(b =>
                b.BookId == copy.BookId &&
                b.Code.Equals(copy.Code, StringComparison.OrdinalIgnoreCase) &&
                b.Version.Equals(copy.Version, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("Production BOM already exists: {0} ({1})", copy.Code, copy.Version));

            copy.Id = copy.Id > 0 && !_boms.ContainsKey(copy.Id) ? copy.Id : _nextBomId++;
            if (copy.Id >= _nextBomId) _nextBomId = copy.Id + 1;
            _boms[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public ProductionBom UpdateBom(ProductionBom bom)
    {
        lock (_lock)
        {
            if (!_boms.TryGetValue(bom.Id, out var existing) || existing.BookId != bom.BookId)
                throw new NotFoundDomainException(L.T("Production BOM does not exist: #{0}", bom.Id));

            var copy = bom.Clone();
            copy.Code = existing.Code;
            copy.Version = existing.Version;
            copy.ParentItemCode = Key(copy.ParentItemCode);
            _boms[copy.Id] = copy;
            return copy.Clone();
        }
    }

    // ---------- Work Centers ----------

    public IReadOnlyList<WorkCenter> ListWorkCenters(int bookId)
    {
        lock (_lock)
        {
            return _workCenters.Values
                .Where(w => w.BookId == bookId)
                .OrderBy(w => w.Code, StringComparer.OrdinalIgnoreCase)
                .ThenBy(w => w.Id)
                .Select(w => w.Clone())
                .ToList();
        }
    }

    public WorkCenter? FindWorkCenterById(int bookId, int id)
    {
        lock (_lock)
        {
            return _workCenters.TryGetValue(id, out var wc) && wc.BookId == bookId ? wc.Clone() : null;
        }
    }

    public WorkCenter? FindWorkCenterByCode(int bookId, string code)
    {
        var norm = Key(code);
        lock (_lock)
        {
            return _workCenters.Values
                .FirstOrDefault(w => w.BookId == bookId && w.Code.Equals(norm, StringComparison.OrdinalIgnoreCase))
                ?.Clone();
        }
    }

    public bool WorkCenterCodeExists(int bookId, string code, int excludeId = 0)
    {
        var norm = Key(code);
        lock (_lock)
        {
            return _workCenters.Values.Any(w =>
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
            if (_workCenters.Values.Any(w => w.BookId == copy.BookId && w.Code.Equals(copy.Code, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("Work center no. already exists: {0}", copy.Code));

            copy.Id = copy.Id > 0 && !_workCenters.ContainsKey(copy.Id) ? copy.Id : _nextWorkCenterId++;
            if (copy.Id >= _nextWorkCenterId) _nextWorkCenterId = copy.Id + 1;
            _workCenters[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public WorkCenter UpdateWorkCenter(WorkCenter workCenter)
    {
        lock (_lock)
        {
            if (!_workCenters.TryGetValue(workCenter.Id, out var existing) || existing.BookId != workCenter.BookId)
                throw new NotFoundDomainException(L.T("Work center does not exist: #{0}", workCenter.Id));

            var copy = workCenter.Clone();
            copy.Code = existing.Code;
            _workCenters[copy.Id] = copy;
            return copy.Clone();
        }
    }

    // ---------- Routings ----------

    public IReadOnlyList<Routing> ListRoutings(int bookId, string? code = null)
    {
        var normCode = string.IsNullOrWhiteSpace(code) ? null : Key(code);
        lock (_lock)
        {
            IEnumerable<Routing> q = _routings.Values.Where(r => r.BookId == bookId);
            if (normCode != null)
                q = q.Where(r => r.Code.Equals(normCode, StringComparison.OrdinalIgnoreCase));

            return q.OrderBy(r => r.Code, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.Version, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.Id)
                .Select(r => r.Clone())
                .ToList();
        }
    }

    public Routing? FindRoutingById(int bookId, int id)
    {
        lock (_lock)
        {
            return _routings.TryGetValue(id, out var rtg) && rtg.BookId == bookId ? rtg.Clone() : null;
        }
    }

    public Routing? FindRoutingByCodeVersion(int bookId, string code, string version)
    {
        var normCode = Key(code);
        var normVer = Key(version);
        lock (_lock)
        {
            return _routings.Values
                .FirstOrDefault(r =>
                    r.BookId == bookId &&
                    r.Code.Equals(normCode, StringComparison.OrdinalIgnoreCase) &&
                    r.Version.Equals(normVer, StringComparison.OrdinalIgnoreCase))
                ?.Clone();
        }
    }

    public Routing? FindLatestCertifiedRouting(int bookId, string code)
    {
        var normCode = Key(code);
        lock (_lock)
        {
            return _routings.Values
                .Where(r =>
                    r.BookId == bookId &&
                    r.Status == BomStatus.Certified &&
                    r.Code.Equals(normCode, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(r => r.Version, StringComparer.OrdinalIgnoreCase)
                .ThenByDescending(r => r.Id)
                .FirstOrDefault()
                ?.Clone();
        }
    }

    public Routing AddRouting(Routing routing)
    {
        lock (_lock)
        {
            var copy = routing.Clone();
            copy.Code = Key(copy.Code);
            copy.Version = Key(copy.Version);

            if (_routings.Values.Any(r =>
                r.BookId == copy.BookId &&
                r.Code.Equals(copy.Code, StringComparison.OrdinalIgnoreCase) &&
                r.Version.Equals(copy.Version, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("Routing already exists: {0} ({1})", copy.Code, copy.Version));

            copy.Id = copy.Id > 0 && !_routings.ContainsKey(copy.Id) ? copy.Id : _nextRoutingId++;
            if (copy.Id >= _nextRoutingId) _nextRoutingId = copy.Id + 1;
            _routings[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public Routing UpdateRouting(Routing routing)
    {
        lock (_lock)
        {
            if (!_routings.TryGetValue(routing.Id, out var existing) || existing.BookId != routing.BookId)
                throw new NotFoundDomainException(L.T("Routing does not exist: #{0}", routing.Id));

            var copy = routing.Clone();
            copy.Code = existing.Code;
            copy.Version = existing.Version;
            _routings[copy.Id] = copy;
            return copy.Clone();
        }
    }

    // ---------- Production Orders ----------

    public IReadOnlyList<ProductionOrder> ListProductionOrders(int bookId, ProductionOrderStatus? status = null)
    {
        lock (_lock)
        {
            IEnumerable<ProductionOrder> q = _orders.Values.Where(o => o.BookId == bookId);
            if (status is ProductionOrderStatus st)
                q = q.Where(o => o.Status == st);

            return q.OrderBy(o => o.Id)
                .Select(o => o.Clone())
                .ToList();
        }
    }

    public ProductionOrder? FindProductionOrderById(int bookId, int id)
    {
        lock (_lock)
        {
            return _orders.TryGetValue(id, out var order) && order.BookId == bookId ? order.Clone() : null;
        }
    }

    public ProductionOrder? FindProductionOrderByNo(int bookId, string no)
    {
        var norm = Key(no);
        lock (_lock)
        {
            return _orders.Values
                .FirstOrDefault(o => o.BookId == bookId && o.No.Equals(norm, StringComparison.OrdinalIgnoreCase))
                ?.Clone();
        }
    }

    public ProductionOrder AddProductionOrder(ProductionOrder order)
    {
        lock (_lock)
        {
            var copy = order.Clone();
            copy.No = Key(copy.No);
            if (_orders.Values.Any(o => o.BookId == copy.BookId && o.No.Equals(copy.No, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("Production order no. already exists: {0}", copy.No));

            copy.Id = copy.Id > 0 && !_orders.ContainsKey(copy.Id) ? copy.Id : _nextOrderId++;
            if (copy.Id >= _nextOrderId) _nextOrderId = copy.Id + 1;
            _orders[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public ProductionOrder UpdateProductionOrder(ProductionOrder order)
    {
        lock (_lock)
        {
            if (!_orders.TryGetValue(order.Id, out var existing) || existing.BookId != order.BookId)
                throw new NotFoundDomainException(L.T("Production order does not exist: #{0}", order.Id));

            var copy = order.Clone();
            copy.No = existing.No;
            _orders[copy.Id] = copy;
            return copy.Clone();
        }
    }

    // ---------- Subcontract Orders ----------

    public IReadOnlyList<SubcontractOrder> ListSubcontractOrders(int bookId, int? productionOrderId = null)
    {
        lock (_lock)
        {
            IEnumerable<SubcontractOrder> q = _subcontracts.Values.Where(s => s.BookId == bookId);
            if (productionOrderId is int pid)
                q = q.Where(s => s.ProductionOrderId == pid);

            return q.OrderBy(s => s.Id)
                .Select(s => s.Clone())
                .ToList();
        }
    }

    public SubcontractOrder? FindSubcontractOrderById(int bookId, int id)
    {
        lock (_lock)
        {
            return _subcontracts.TryGetValue(id, out var sub) && sub.BookId == bookId ? sub.Clone() : null;
        }
    }

    public SubcontractOrder? FindSubcontractOrderByNo(int bookId, string no)
    {
        var norm = Key(no);
        lock (_lock)
        {
            return _subcontracts.Values
                .FirstOrDefault(s => s.BookId == bookId && s.No.Equals(norm, StringComparison.OrdinalIgnoreCase))
                ?.Clone();
        }
    }

    public SubcontractOrder AddSubcontractOrder(SubcontractOrder order)
    {
        lock (_lock)
        {
            var copy = order.Clone();
            copy.No = Key(copy.No);
            if (_subcontracts.Values.Any(s => s.BookId == copy.BookId && s.No.Equals(copy.No, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("Subcontracting order no. already exists: {0}", copy.No));

            copy.Id = copy.Id > 0 && !_subcontracts.ContainsKey(copy.Id) ? copy.Id : _nextSubcontractId++;
            if (copy.Id >= _nextSubcontractId) _nextSubcontractId = copy.Id + 1;
            _subcontracts[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public SubcontractOrder UpdateSubcontractOrder(SubcontractOrder order)
    {
        lock (_lock)
        {
            if (!_subcontracts.TryGetValue(order.Id, out var existing) || existing.BookId != order.BookId)
                throw new NotFoundDomainException(L.T("Subcontracting order does not exist: #{0}", order.Id));

            var copy = order.Clone();
            copy.No = existing.No;
            _subcontracts[copy.Id] = copy;
            return copy.Clone();
        }
    }
}

/// Thread-safe in-memory implementation of <see cref="IServiceManagementStore"/> returning defensive clones.
public sealed class InMemoryServiceManagementStore : IServiceManagementStore
{
    readonly object _lock = new();
    readonly Dictionary<int, ServiceItem> _items = new();
    readonly Dictionary<int, LoanerItem> _loaners = new();
    readonly Dictionary<int, ServiceContract> _contracts = new();
    readonly Dictionary<int, ServiceOrder> _orders = new();

    int _nextItemId = 1;
    int _nextLoanerId = 1;
    int _nextContractId = 1;
    int _nextOrderId = 1;

    static string Key(string raw) => raw.Trim().ToUpperInvariant();

    // ---------- Service Items ----------

    public IReadOnlyList<ServiceItem> ListServiceItems(int bookId, string? customerCode = null)
    {
        var normCust = string.IsNullOrWhiteSpace(customerCode) ? null : customerCode.Trim();
        lock (_lock)
        {
            IEnumerable<ServiceItem> q = _items.Values.Where(i => i.BookId == bookId);
            if (normCust != null)
                q = q.Where(i => i.CustomerCode.Equals(normCust, StringComparison.OrdinalIgnoreCase));

            return q.OrderBy(i => i.Id)
                .Select(i => i.Clone())
                .ToList();
        }
    }

    public ServiceItem? FindServiceItemById(int bookId, int id)
    {
        lock (_lock)
        {
            return _items.TryGetValue(id, out var item) && item.BookId == bookId ? item.Clone() : null;
        }
    }

    public ServiceItem? FindServiceItemByCode(int bookId, string code)
    {
        var norm = Key(code);
        lock (_lock)
        {
            return _items.Values
                .FirstOrDefault(i => i.BookId == bookId && i.Code.Equals(norm, StringComparison.OrdinalIgnoreCase))
                ?.Clone();
        }
    }

    public bool ServiceItemCodeExists(int bookId, string code, int excludeId = 0)
    {
        var norm = Key(code);
        lock (_lock)
        {
            return _items.Values.Any(i =>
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
            if (_items.Values.Any(i => i.BookId == copy.BookId && i.Code.Equals(copy.Code, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("The service item no. already exists: {0}", copy.Code));

            copy.Id = copy.Id > 0 && !_items.ContainsKey(copy.Id) ? copy.Id : _nextItemId++;
            if (copy.Id >= _nextItemId) _nextItemId = copy.Id + 1;
            _items[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public ServiceItem UpdateServiceItem(ServiceItem item)
    {
        lock (_lock)
        {
            if (!_items.TryGetValue(item.Id, out var existing) || existing.BookId != item.BookId)
                throw new NotFoundDomainException(L.T("Service item does not exist: #{0}", item.Id));

            var copy = item.Clone();
            copy.Code = existing.Code;
            _items[copy.Id] = copy;
            return copy.Clone();
        }
    }

    // ---------- Loaners ----------

    public IReadOnlyList<LoanerItem> ListLoaners(int bookId)
    {
        lock (_lock)
        {
            return _loaners.Values
                .Where(l => l.BookId == bookId)
                .OrderBy(l => l.Id)
                .Select(l => l.Clone())
                .ToList();
        }
    }

    public LoanerItem? FindLoanerById(int bookId, int id)
    {
        lock (_lock)
        {
            return _loaners.TryGetValue(id, out var loaner) && loaner.BookId == bookId ? loaner.Clone() : null;
        }
    }

    public LoanerItem? FindLoanerByCode(int bookId, string code)
    {
        var norm = Key(code);
        lock (_lock)
        {
            return _loaners.Values
                .FirstOrDefault(l => l.BookId == bookId && l.Code.Equals(norm, StringComparison.OrdinalIgnoreCase))
                ?.Clone();
        }
    }

    public bool LoanerCodeExists(int bookId, string code, int excludeId = 0)
    {
        var norm = Key(code);
        lock (_lock)
        {
            return _loaners.Values.Any(l =>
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
            if (_loaners.Values.Any(l => l.BookId == copy.BookId && l.Code.Equals(copy.Code, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("The loaner no. already exists: {0}", copy.Code));

            copy.Id = copy.Id > 0 && !_loaners.ContainsKey(copy.Id) ? copy.Id : _nextLoanerId++;
            if (copy.Id >= _nextLoanerId) _nextLoanerId = copy.Id + 1;
            _loaners[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public LoanerItem UpdateLoaner(LoanerItem loaner)
    {
        lock (_lock)
        {
            if (!_loaners.TryGetValue(loaner.Id, out var existing) || existing.BookId != loaner.BookId)
                throw new NotFoundDomainException(L.T("Loaner does not exist: #{0}", loaner.Id));

            var copy = loaner.Clone();
            copy.Code = existing.Code;
            _loaners[copy.Id] = copy;
            return copy.Clone();
        }
    }

    // ---------- Service Contracts ----------

    public IReadOnlyList<ServiceContract> ListContracts(int bookId, string? customerCode = null, ServiceContractStatus? status = null)
    {
        var normCust = string.IsNullOrWhiteSpace(customerCode) ? null : customerCode.Trim();
        lock (_lock)
        {
            IEnumerable<ServiceContract> q = _contracts.Values.Where(c => c.BookId == bookId);
            if (normCust != null)
                q = q.Where(c => c.CustomerCode.Equals(normCust, StringComparison.OrdinalIgnoreCase));
            if (status is ServiceContractStatus st)
                q = q.Where(c => c.Status == st);

            return q.OrderBy(c => c.Id)
                .Select(c => c.Clone())
                .ToList();
        }
    }

    public ServiceContract? FindContractById(int bookId, int id)
    {
        lock (_lock)
        {
            return _contracts.TryGetValue(id, out var contract) && contract.BookId == bookId ? contract.Clone() : null;
        }
    }

    public ServiceContract? FindContractByNo(int bookId, string no)
    {
        var norm = Key(no);
        lock (_lock)
        {
            return _contracts.Values
                .FirstOrDefault(c => c.BookId == bookId && c.No.Equals(norm, StringComparison.OrdinalIgnoreCase))
                ?.Clone();
        }
    }

    public ServiceContract AddContract(ServiceContract contract)
    {
        lock (_lock)
        {
            var copy = contract.Clone();
            copy.No = Key(copy.No);
            if (_contracts.Values.Any(c => c.BookId == copy.BookId && c.No.Equals(copy.No, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("The service contract no. already exists: {0}", copy.No));

            copy.Id = copy.Id > 0 && !_contracts.ContainsKey(copy.Id) ? copy.Id : _nextContractId++;
            if (copy.Id >= _nextContractId) _nextContractId = copy.Id + 1;
            _contracts[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public ServiceContract UpdateContract(ServiceContract contract)
    {
        lock (_lock)
        {
            if (!_contracts.TryGetValue(contract.Id, out var existing) || existing.BookId != contract.BookId)
                throw new NotFoundDomainException(L.T("Service contract does not exist: #{0}", contract.Id));

            var copy = contract.Clone();
            copy.No = existing.No;
            _contracts[copy.Id] = copy;
            return copy.Clone();
        }
    }

    // ---------- Service Orders ----------

    public IReadOnlyList<ServiceOrder> ListOrders(int bookId, string? customerCode = null, ServiceOrderStatus? status = null)
    {
        var normCust = string.IsNullOrWhiteSpace(customerCode) ? null : customerCode.Trim();
        lock (_lock)
        {
            IEnumerable<ServiceOrder> q = _orders.Values.Where(o => o.BookId == bookId);
            if (normCust != null)
                q = q.Where(o => o.CustomerCode.Equals(normCust, StringComparison.OrdinalIgnoreCase));
            if (status is ServiceOrderStatus st)
                q = q.Where(o => o.Status == st);

            return q.OrderBy(o => o.Id)
                .Select(o => o.Clone())
                .ToList();
        }
    }

    public ServiceOrder? FindOrderById(int bookId, int id)
    {
        lock (_lock)
        {
            return _orders.TryGetValue(id, out var order) && order.BookId == bookId ? order.Clone() : null;
        }
    }

    public ServiceOrder? FindOrderByNo(int bookId, string no)
    {
        var norm = Key(no);
        lock (_lock)
        {
            return _orders.Values
                .FirstOrDefault(o => o.BookId == bookId && o.No.Equals(norm, StringComparison.OrdinalIgnoreCase))
                ?.Clone();
        }
    }

    public ServiceOrder AddOrder(ServiceOrder order)
    {
        lock (_lock)
        {
            var copy = order.Clone();
            copy.No = Key(copy.No);
            if (_orders.Values.Any(o => o.BookId == copy.BookId && o.No.Equals(copy.No, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("The service order no. already exists: {0}", copy.No));

            copy.Id = copy.Id > 0 && !_orders.ContainsKey(copy.Id) ? copy.Id : _nextOrderId++;
            if (copy.Id >= _nextOrderId) _nextOrderId = copy.Id + 1;
            _orders[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public ServiceOrder UpdateOrder(ServiceOrder order)
    {
        lock (_lock)
        {
            if (!_orders.TryGetValue(order.Id, out var existing) || existing.BookId != order.BookId)
                throw new NotFoundDomainException(L.T("Service order does not exist: #{0}", order.Id));

            var copy = order.Clone();
            copy.No = existing.No;
            _orders[copy.Id] = copy;
            return copy.Clone();
        }
    }
}
