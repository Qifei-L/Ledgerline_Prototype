using Ledgerline.Domain.Platform;
using Ledgerline.Domain.TradeExt;
using Ledgerline.Domain.Abstractions.BookStore;

namespace Ledgerline.Infrastructure.BookStore;

/// Thread-safe in-memory implementation of <see cref="ITradeExtStore"/> returning defensive clones.
public sealed class InMemoryTradeExtStore : ITradeExtStore
{
    readonly object _lock = new();
    readonly Dictionary<int, BlanketOrder> _blanketOrders = new();
    readonly Dictionary<int, PurchaseRequisition> _requisitions = new();
    readonly Dictionary<int, DropShipmentLink> _dropShipments = new();
    readonly Dictionary<int, TieredPriceRule> _priceRules = new();
    readonly List<FulfillmentUndoRecord> _fulfillmentUndos = [];
    readonly Dictionary<(int BookId, int RuleId), int> _priceRuleLines = new();

    int _nextBlanketId = 1;
    int _nextRequisitionId = 1;
    int _nextDropShipId = 1;
    int _nextPriceRuleId = 1;
    int _nextUndoId = 1;

    static string Key(string value) => value.Trim().ToUpperInvariant();

    // ---------- Blanket Orders ----------

    public IReadOnlyList<BlanketOrder> ListBlanketOrders(int bookId)
    {
        lock (_lock)
        {
            return _blanketOrders.Values
                .Where(b => b.BookId == bookId)
                .OrderBy(b => b.Id)
                .Select(b => b.Clone())
                .ToList();
        }
    }

    public BlanketOrder? FindBlanketOrder(int bookId, int id)
    {
        lock (_lock)
        {
            return _blanketOrders.TryGetValue(id, out var bo) && bo.BookId == bookId
                ? bo.Clone()
                : null;
        }
    }

    public BlanketOrder? FindBlanketOrderByNo(int bookId, string no)
    {
        var norm = Key(no);
        lock (_lock)
        {
            var found = _blanketOrders.Values.FirstOrDefault(b =>
                b.BookId == bookId && b.No.Equals(norm, StringComparison.OrdinalIgnoreCase));
            return found?.Clone();
        }
    }

    public BlanketOrder AddBlanketOrder(BlanketOrder order)
    {
        lock (_lock)
        {
            var copy = order.Clone();
            copy.No = Key(copy.No);
            if (_blanketOrders.Values.Any(b => b.BookId == copy.BookId && b.No.Equals(copy.No, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("The blanket order no. already exists: {0}", copy.No));

            copy.Id = copy.Id > 0 && !_blanketOrders.ContainsKey(copy.Id) ? copy.Id : _nextBlanketId++;
            if (copy.Id >= _nextBlanketId) _nextBlanketId = copy.Id + 1;
            _blanketOrders[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public BlanketOrder UpdateBlanketOrder(BlanketOrder order)
    {
        lock (_lock)
        {
            if (!_blanketOrders.TryGetValue(order.Id, out var existing) || existing.BookId != order.BookId)
                throw new NotFoundDomainException(L.T("Blanket order does not exist: #{0}", order.Id));

            var copy = order.Clone();
            copy.No = existing.No;
            _blanketOrders[copy.Id] = copy;
            return copy.Clone();
        }
    }

    // ---------- Purchase Requisitions ----------

    public IReadOnlyList<PurchaseRequisition> ListRequisitions(int bookId)
    {
        lock (_lock)
        {
            return _requisitions.Values
                .Where(r => r.BookId == bookId)
                .OrderBy(r => r.Id)
                .Select(r => r.Clone())
                .ToList();
        }
    }

    public PurchaseRequisition? FindRequisition(int bookId, int id)
    {
        lock (_lock)
        {
            return _requisitions.TryGetValue(id, out var pr) && pr.BookId == bookId
                ? pr.Clone()
                : null;
        }
    }

    public PurchaseRequisition? FindRequisitionByNo(int bookId, string no)
    {
        var norm = Key(no);
        lock (_lock)
        {
            var found = _requisitions.Values.FirstOrDefault(r =>
                r.BookId == bookId && r.No.Equals(norm, StringComparison.OrdinalIgnoreCase));
            return found?.Clone();
        }
    }

    public PurchaseRequisition AddRequisition(PurchaseRequisition requisition)
    {
        lock (_lock)
        {
            var copy = requisition.Clone();
            copy.No = Key(copy.No);
            if (_requisitions.Values.Any(r => r.BookId == copy.BookId && r.No.Equals(copy.No, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("The purchase requisition no. already exists: {0}", copy.No));

            copy.Id = copy.Id > 0 && !_requisitions.ContainsKey(copy.Id) ? copy.Id : _nextRequisitionId++;
            if (copy.Id >= _nextRequisitionId) _nextRequisitionId = copy.Id + 1;
            _requisitions[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public PurchaseRequisition UpdateRequisition(PurchaseRequisition requisition)
    {
        lock (_lock)
        {
            if (!_requisitions.TryGetValue(requisition.Id, out var existing) || existing.BookId != requisition.BookId)
                throw new NotFoundDomainException(L.T("Purchase requisition does not exist: #{0}", requisition.Id));

            var copy = requisition.Clone();
            copy.No = existing.No;
            _requisitions[copy.Id] = copy;
            return copy.Clone();
        }
    }

    // ---------- Drop Shipment Links ----------

    public IReadOnlyList<DropShipmentLink> ListDropShipments(int bookId)
    {
        lock (_lock)
        {
            return _dropShipments.Values
                .Where(d => d.BookId == bookId)
                .OrderBy(d => d.Id)
                .Select(d => d.Clone())
                .ToList();
        }
    }

    public DropShipmentLink? FindDropShipment(int bookId, int id)
    {
        lock (_lock)
        {
            return _dropShipments.TryGetValue(id, out var link) && link.BookId == bookId
                ? link.Clone()
                : null;
        }
    }

    public DropShipmentLink AddDropShipment(DropShipmentLink link)
    {
        lock (_lock)
        {
            var copy = link.Clone();
            copy.Id = copy.Id > 0 && !_dropShipments.ContainsKey(copy.Id) ? copy.Id : _nextDropShipId++;
            if (copy.Id >= _nextDropShipId) _nextDropShipId = copy.Id + 1;
            _dropShipments[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public DropShipmentLink UpdateDropShipment(DropShipmentLink link)
    {
        lock (_lock)
        {
            if (!_dropShipments.TryGetValue(link.Id, out var existing) || existing.BookId != link.BookId)
                throw new NotFoundDomainException(L.T("Drop shipment link does not exist: #{0}", link.Id));

            var copy = link.Clone();
            _dropShipments[copy.Id] = copy;
            return copy.Clone();
        }
    }

    // ---------- Tiered Price Rules ----------

    public IReadOnlyList<TieredPriceRule> ListPriceRules(int bookId)
    {
        lock (_lock)
        {
            return _priceRules.Values
                .Where(r => r.BookId == bookId)
                .OrderByDescending(r => r.Priority)
                .ThenBy(r => r.Id)
                .Select(r => r.Clone())
                .ToList();
        }
    }

    public TieredPriceRule? FindPriceRule(int bookId, int id)
    {
        lock (_lock)
        {
            return _priceRules.TryGetValue(id, out var rule) && rule.BookId == bookId
                ? rule.Clone()
                : null;
        }
    }

    public TieredPriceRule AddPriceRule(TieredPriceRule rule)
    {
        lock (_lock)
        {
            var copy = rule.Clone();
            copy.Id = copy.Id > 0 && !_priceRules.ContainsKey(copy.Id) ? copy.Id : _nextPriceRuleId++;
            if (copy.Id >= _nextPriceRuleId) _nextPriceRuleId = copy.Id + 1;
            _priceRules[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public TieredPriceRule UpdatePriceRule(TieredPriceRule rule)
    {
        lock (_lock)
        {
            if (!_priceRules.TryGetValue(rule.Id, out var existing) || existing.BookId != rule.BookId)
                throw new NotFoundDomainException(L.T("Tiered price rule does not exist: #{0}", rule.Id));

            var copy = rule.Clone();
            _priceRules[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public bool DeletePriceRule(int bookId, int id)
    {
        lock (_lock)
        {
            if (!_priceRules.TryGetValue(id, out var existing) || existing.BookId != bookId)
                return false;
            return _priceRules.Remove(id);
        }
    }

    public int? FindPriceRuleLine(int bookId, int ruleId)
    {
        lock (_lock)
            return _priceRuleLines.TryGetValue((bookId, ruleId), out var lineId) ? lineId : null;
    }

    public void SetPriceRuleLine(int bookId, int ruleId, int priceLineId)
    {
        lock (_lock)
            _priceRuleLines[(bookId, ruleId)] = priceLineId;
    }

    public void RemovePriceRuleLine(int bookId, int ruleId)
    {
        lock (_lock)
            _priceRuleLines.Remove((bookId, ruleId));
    }

    // ---------- Fulfillment Undo Records ----------

    public IReadOnlyList<FulfillmentUndoRecord> ListFulfillmentUndos(int bookId, string? orderNo = null)
    {
        var filterOrder = string.IsNullOrWhiteSpace(orderNo) ? null : orderNo.Trim();
        lock (_lock)
        {
            IEnumerable<FulfillmentUndoRecord> q = _fulfillmentUndos.Where(u => u.BookId == bookId);
            if (filterOrder != null)
                q = q.Where(u => u.OrderNo.Equals(filterOrder, StringComparison.OrdinalIgnoreCase));

            return q.OrderByDescending(u => u.UndoneAtUtc)
                .ThenByDescending(u => u.Id)
                .Select(u => u.Clone())
                .ToList();
        }
    }

    public FulfillmentUndoRecord AddFulfillmentUndo(FulfillmentUndoRecord record)
    {
        lock (_lock)
        {
            var copy = record.Clone();
            copy.Id = _nextUndoId++;
            _fulfillmentUndos.Add(copy);
            return copy.Clone();
        }
    }
}
