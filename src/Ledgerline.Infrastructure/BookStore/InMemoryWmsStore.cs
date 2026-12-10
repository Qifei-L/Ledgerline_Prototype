using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Wms;
using Ledgerline.Domain.Abstractions.BookStore;

namespace Ledgerline.Infrastructure.BookStore;

/// Thread-safe in-memory implementation of <see cref="IWmsStore"/> returning defensive clones.
public sealed class InMemoryWmsStore : IWmsStore
{
    readonly object _lock = new();
    readonly Dictionary<int, WarehouseBin> _bins = new();
    readonly Dictionary<(int BookId, string Location, string Bin, string Item, string Lot), BinContent> _binContents = new();
    readonly Dictionary<int, WarehouseActivity> _activities = new();
    readonly Dictionary<int, TransferOrder> _transferOrders = new();
    readonly List<InventoryRevaluation> _revaluations = [];

    int _nextBinId = 1;
    int _nextActivityId = 1;
    int _nextTransferOrderId = 1;
    int _nextRevaluationId = 1;

    static string Key(string value) => value.Trim().ToUpperInvariant();
    static string LotKey(string? lot) => string.IsNullOrWhiteSpace(lot) ? "" : lot.Trim().ToUpperInvariant();

    // ---------- Warehouse Bins ----------

    public IReadOnlyList<WarehouseBin> ListBins(int bookId, string? locationCode = null)
    {
        var normLoc = string.IsNullOrWhiteSpace(locationCode) ? null : Key(locationCode);
        lock (_lock)
        {
            IEnumerable<WarehouseBin> q = _bins.Values.Where(b => b.BookId == bookId);
            if (normLoc != null)
                q = q.Where(b => b.LocationCode.Equals(normLoc, StringComparison.OrdinalIgnoreCase));

            return q.OrderBy(b => b.LocationCode, StringComparer.Ordinal)
                .ThenBy(b => b.Code, StringComparer.Ordinal)
                .Select(b => b.Clone())
                .ToList();
        }
    }

    public WarehouseBin? FindBinById(int bookId, int id)
    {
        lock (_lock)
        {
            return _bins.TryGetValue(id, out var bin) && bin.BookId == bookId
                ? bin.Clone()
                : null;
        }
    }

    public WarehouseBin? FindBin(int bookId, string locationCode, string binCode)
    {
        var normLoc = Key(locationCode);
        var normBin = Key(binCode);
        lock (_lock)
        {
            var found = _bins.Values.FirstOrDefault(b =>
                b.BookId == bookId &&
                b.LocationCode.Equals(normLoc, StringComparison.OrdinalIgnoreCase) &&
                b.Code.Equals(normBin, StringComparison.OrdinalIgnoreCase));
            return found?.Clone();
        }
    }

    public WarehouseBin AddBin(WarehouseBin bin)
    {
        lock (_lock)
        {
            var copy = bin.Clone();
            copy.LocationCode = Key(copy.LocationCode);
            copy.Code = Key(copy.Code);

            if (_bins.Values.Any(b =>
                b.BookId == copy.BookId &&
                b.LocationCode.Equals(copy.LocationCode, StringComparison.OrdinalIgnoreCase) &&
                b.Code.Equals(copy.Code, StringComparison.OrdinalIgnoreCase)))
            {
                throw new ConflictDomainException(L.T("The bin code already exists in warehouse {0}: {1}", copy.LocationCode, copy.Code));
            }

            copy.Id = copy.Id > 0 && !_bins.ContainsKey(copy.Id) ? copy.Id : _nextBinId++;
            if (copy.Id >= _nextBinId) _nextBinId = copy.Id + 1;
            _bins[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public WarehouseBin UpdateBin(WarehouseBin bin)
    {
        lock (_lock)
        {
            if (!_bins.TryGetValue(bin.Id, out var existing) || existing.BookId != bin.BookId)
                throw new NotFoundDomainException(L.T("Bin does not exist: #{0}", bin.Id));

            var copy = bin.Clone();
            copy.LocationCode = existing.LocationCode;
            copy.Code = existing.Code;
            _bins[copy.Id] = copy;
            return copy.Clone();
        }
    }

    // ---------- Bin Contents ----------

    public IReadOnlyList<BinContent> ListBinContents(int bookId, string? locationCode = null, string? itemCode = null, string? binCode = null)
    {
        var normLoc = string.IsNullOrWhiteSpace(locationCode) ? null : Key(locationCode);
        var normItem = string.IsNullOrWhiteSpace(itemCode) ? null : Key(itemCode);
        var normBin = string.IsNullOrWhiteSpace(binCode) ? null : Key(binCode);

        lock (_lock)
        {
            IEnumerable<BinContent> q = _binContents.Values.Where(c => c.BookId == bookId && c.Qty != 0m);
            if (normLoc != null)
                q = q.Where(c => c.LocationCode.Equals(normLoc, StringComparison.OrdinalIgnoreCase));
            if (normItem != null)
                q = q.Where(c => c.ItemCode.Equals(normItem, StringComparison.OrdinalIgnoreCase));
            if (normBin != null)
                q = q.Where(c => c.BinCode.Equals(normBin, StringComparison.OrdinalIgnoreCase));

            return q.OrderBy(c => c.LocationCode, StringComparer.Ordinal)
                .ThenBy(c => c.BinCode, StringComparer.Ordinal)
                .ThenBy(c => c.ItemCode, StringComparer.Ordinal)
                .ThenBy(c => c.LotNo ?? "", StringComparer.Ordinal)
                .Select(c => c.Clone())
                .ToList();
        }
    }

    public BinContent? FindBinContent(int bookId, string locationCode, string binCode, string itemCode, string? lotNo = null)
    {
        var k = (bookId, Key(locationCode), Key(binCode), Key(itemCode), LotKey(lotNo));
        lock (_lock)
        {
            return _binContents.TryGetValue(k, out var content) ? content.Clone() : null;
        }
    }

    public BinContent UpsertBinContent(BinContent content)
    {
        lock (_lock)
        {
            var copy = content.Clone();
            copy.LocationCode = Key(copy.LocationCode);
            copy.BinCode = Key(copy.BinCode);
            copy.ItemCode = Key(copy.ItemCode);
            copy.LotNo = string.IsNullOrWhiteSpace(copy.LotNo) ? null : copy.LotNo.Trim();
            copy.UpdatedAtUtc = content.UpdatedAtUtc == default ? DateTime.UtcNow : content.UpdatedAtUtc;

            var k = (copy.BookId, copy.LocationCode, copy.BinCode, copy.ItemCode, LotKey(copy.LotNo));
            if (copy.Qty == 0m)
            {
                _binContents.Remove(k);
                return copy.Clone();
            }

            _binContents[k] = copy;
            return copy.Clone();
        }
    }

    public decimal GetBinTotalQty(int bookId, string locationCode, string binCode)
    {
        var normLoc = Key(locationCode);
        var normBin = Key(binCode);
        lock (_lock)
        {
            return _binContents.Values
                .Where(c => c.BookId == bookId
                    && c.LocationCode.Equals(normLoc, StringComparison.OrdinalIgnoreCase)
                    && c.BinCode.Equals(normBin, StringComparison.OrdinalIgnoreCase)
                    && c.Qty > 0m)
                .Sum(c => c.Qty);
        }
    }

    // ---------- Warehouse Activities ----------

    public IReadOnlyList<WarehouseActivity> ListActivities(
        int bookId,
        WmsActivityType? type = null,
        WmsActivityStatus? status = null,
        string? locationCode = null)
    {
        var normLoc = string.IsNullOrWhiteSpace(locationCode) ? null : Key(locationCode);
        lock (_lock)
        {
            IEnumerable<WarehouseActivity> q = _activities.Values.Where(a => a.BookId == bookId);
            if (type is WmsActivityType t)
                q = q.Where(a => a.Type == t);
            if (status is WmsActivityStatus s)
                q = q.Where(a => a.Status == s);
            if (normLoc != null)
                q = q.Where(a => a.LocationCode.Equals(normLoc, StringComparison.OrdinalIgnoreCase));

            return q.OrderBy(a => a.Id)
                .Select(a => a.Clone())
                .ToList();
        }
    }

    public WarehouseActivity? FindActivityById(int bookId, int id)
    {
        lock (_lock)
        {
            return _activities.TryGetValue(id, out var act) && act.BookId == bookId
                ? act.Clone()
                : null;
        }
    }

    public WarehouseActivity? FindActivityByNo(int bookId, string no)
    {
        var normNo = Key(no);
        lock (_lock)
        {
            var found = _activities.Values.FirstOrDefault(a =>
                a.BookId == bookId && a.No.Equals(normNo, StringComparison.OrdinalIgnoreCase));
            return found?.Clone();
        }
    }

    public WarehouseActivity AddActivity(WarehouseActivity activity)
    {
        lock (_lock)
        {
            var copy = activity.Clone();
            copy.No = Key(copy.No);
            copy.LocationCode = Key(copy.LocationCode);

            if (_activities.Values.Any(a => a.BookId == copy.BookId && a.No.Equals(copy.No, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("The warehouse activity no. already exists: {0}", copy.No));

            copy.Id = copy.Id > 0 && !_activities.ContainsKey(copy.Id) ? copy.Id : _nextActivityId++;
            if (copy.Id >= _nextActivityId) _nextActivityId = copy.Id + 1;
            _activities[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public WarehouseActivity UpdateActivity(WarehouseActivity activity)
    {
        lock (_lock)
        {
            if (!_activities.TryGetValue(activity.Id, out var existing) || existing.BookId != activity.BookId)
                throw new NotFoundDomainException(L.T("Warehouse activity does not exist: #{0}", activity.Id));

            var copy = activity.Clone();
            copy.No = existing.No;
            copy.LocationCode = existing.LocationCode;
            _activities[copy.Id] = copy;
            return copy.Clone();
        }
    }

    // ---------- Transfer Orders ----------

    public IReadOnlyList<TransferOrder> ListTransferOrders(int bookId, TransferOrderStatus? status = null)
    {
        lock (_lock)
        {
            IEnumerable<TransferOrder> q = _transferOrders.Values.Where(o => o.BookId == bookId);
            if (status is TransferOrderStatus s)
                q = q.Where(o => o.Status == s);

            return q.OrderBy(o => o.Id)
                .Select(o => o.Clone())
                .ToList();
        }
    }

    public TransferOrder? FindTransferOrderById(int bookId, int id)
    {
        lock (_lock)
        {
            return _transferOrders.TryGetValue(id, out var order) && order.BookId == bookId
                ? order.Clone()
                : null;
        }
    }

    public TransferOrder? FindTransferOrderByNo(int bookId, string no)
    {
        var normNo = Key(no);
        lock (_lock)
        {
            var found = _transferOrders.Values.FirstOrDefault(o =>
                o.BookId == bookId && o.No.Equals(normNo, StringComparison.OrdinalIgnoreCase));
            return found?.Clone();
        }
    }

    public TransferOrder AddTransferOrder(TransferOrder order)
    {
        lock (_lock)
        {
            var copy = order.Clone();
            copy.No = Key(copy.No);
            copy.FromLocationCode = Key(copy.FromLocationCode);
            copy.InTransitLocationCode = Key(copy.InTransitLocationCode);
            copy.ToLocationCode = Key(copy.ToLocationCode);

            if (_transferOrders.Values.Any(o => o.BookId == copy.BookId && o.No.Equals(copy.No, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("The transfer order no. already exists: {0}", copy.No));

            copy.Id = copy.Id > 0 && !_transferOrders.ContainsKey(copy.Id) ? copy.Id : _nextTransferOrderId++;
            if (copy.Id >= _nextTransferOrderId) _nextTransferOrderId = copy.Id + 1;
            _transferOrders[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public TransferOrder UpdateTransferOrder(TransferOrder order)
    {
        lock (_lock)
        {
            if (!_transferOrders.TryGetValue(order.Id, out var existing) || existing.BookId != order.BookId)
                throw new NotFoundDomainException(L.T("Transfer order does not exist: #{0}", order.Id));

            var copy = order.Clone();
            copy.No = existing.No;
            copy.FromLocationCode = existing.FromLocationCode;
            copy.InTransitLocationCode = existing.InTransitLocationCode;
            copy.ToLocationCode = existing.ToLocationCode;
            _transferOrders[copy.Id] = copy;
            return copy.Clone();
        }
    }

    // ---------- Inventory Revaluations ----------

    public IReadOnlyList<InventoryRevaluation> ListRevaluations(int bookId, string? itemCode = null)
    {
        var normItem = string.IsNullOrWhiteSpace(itemCode) ? null : Key(itemCode);
        lock (_lock)
        {
            IEnumerable<InventoryRevaluation> q = _revaluations.Where(r => r.BookId == bookId);
            if (normItem != null)
                q = q.Where(r => r.ItemCode.Equals(normItem, StringComparison.OrdinalIgnoreCase));

            return q.OrderByDescending(r => r.PostingDate)
                .ThenByDescending(r => r.Id)
                .Select(r => r.Clone())
                .ToList();
        }
    }

    public InventoryRevaluation? FindRevaluationById(int bookId, int id)
    {
        lock (_lock)
        {
            return _revaluations.FirstOrDefault(r => r.BookId == bookId && r.Id == id)?.Clone();
        }
    }

    public InventoryRevaluation AddRevaluation(InventoryRevaluation revaluation)
    {
        lock (_lock)
        {
            var copy = revaluation.Clone();
            copy.ItemCode = Key(copy.ItemCode);
            copy.Id = _nextRevaluationId++;
            _revaluations.Add(copy);
            return copy.Clone();
        }
    }
}
