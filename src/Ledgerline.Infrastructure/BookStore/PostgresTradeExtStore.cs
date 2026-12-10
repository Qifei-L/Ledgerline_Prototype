using Ledgerline.Domain.Abstractions.BookStore;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.TradeExt;
using Ledgerline.Infrastructure.Postgres;

namespace Ledgerline.Infrastructure.BookStore;

/// The PostgreSQL implementation of advanced trade: the tables are in the book schema (Sql/0001_book.sql), and the behavior corresponds one to one to InMemoryTradeExtStore
/// (ordering, id assignment, reaction when not found, case of numbers); each method queries the table directly and keeps no working set in memory.
public sealed class PostgresTradeExtStore : ITradeExtStore
{
    readonly object _lock = new();
    readonly PgBooks _books;
    readonly PgColl<BlanketOrder> _blanketOrders;
    readonly PgColl<PurchaseRequisition> _requisitions;
    readonly PgColl<DropShipmentLink> _dropShipments;
    readonly PgColl<TieredPriceRule> _priceRules;
    readonly PgColl<FulfillmentUndoRecord> _fulfillmentUndos;

    public PostgresTradeExtStore(PgDatabase db)
    {
        _books = new PgBooks(db);
        _blanketOrders = new PgColl<BlanketOrder>(db, "blanket_order", b => b.BookId)
            .Kid("blanket_order_line", b => b.Lines, "order_id");
        _requisitions = new PgColl<PurchaseRequisition>(db, "purchase_requisition", r => r.BookId)
            .Kid("requisition_line", r => r.Lines, "requisition_id");
        _dropShipments = new PgColl<DropShipmentLink>(db, "drop_shipment_link", d => d.BookId);
        _priceRules = new PgColl<TieredPriceRule>(db, "tiered_price_rule", r => r.BookId);
        _fulfillmentUndos = new PgColl<FulfillmentUndoRecord>(db, "fulfillment_undo", u => u.BookId);
    }

    static string Key(string value) => value.Trim().ToUpperInvariant();

    // ---------- Blanket Orders ----------

    public IReadOnlyList<BlanketOrder> ListBlanketOrders(int bookId)
    {
        lock (_lock)
        {
            return _blanketOrders.ForBook(_books, bookId)
                .Where(b => b.BookId == bookId)
                .OrderBy(b => b.Id)
                .ToList();
        }
    }

    public BlanketOrder? FindBlanketOrder(int bookId, int id)
    {
        lock (_lock)
            return _blanketOrders.Get(_books, bookId, id);
    }

    public BlanketOrder? FindBlanketOrderByNo(int bookId, string no)
    {
        var norm = Key(no);
        lock (_lock)
        {
            return _blanketOrders.ForBook(_books, bookId).FirstOrDefault(b =>
                b.BookId == bookId && b.No.Equals(norm, StringComparison.OrdinalIgnoreCase));
        }
    }

    public BlanketOrder AddBlanketOrder(BlanketOrder order)
    {
        lock (_lock)
        {
            var copy = order.Clone();
            copy.No = Key(copy.No);
            using var s = _books.Write(copy.BookId);
            if (_blanketOrders.Select(s, "book_id = $1", copy.BookId).Any(b => b.BookId == copy.BookId && b.No.Equals(copy.No, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("The blanket order no. already exists: {0}", copy.No));

            copy.Id = _books.AllocateId(s, "blanket_order", copy.Id);
            _blanketOrders.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public BlanketOrder UpdateBlanketOrder(BlanketOrder order)
    {
        lock (_lock)
        {
            using var s = _books.Write(order.BookId);
            if (_blanketOrders.One(s, order.Id) is not { } existing || existing.BookId != order.BookId)
                throw new NotFoundDomainException(L.T("Blanket order does not exist: #{0}", order.Id));

            var copy = order.Clone();
            copy.No = existing.No;
            _blanketOrders.Put(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    // ---------- Purchase Requisitions ----------

    public IReadOnlyList<PurchaseRequisition> ListRequisitions(int bookId)
    {
        lock (_lock)
        {
            return _requisitions.ForBook(_books, bookId)
                .Where(r => r.BookId == bookId)
                .OrderBy(r => r.Id)
                .ToList();
        }
    }

    public PurchaseRequisition? FindRequisition(int bookId, int id)
    {
        lock (_lock)
            return _requisitions.Get(_books, bookId, id);
    }

    public PurchaseRequisition? FindRequisitionByNo(int bookId, string no)
    {
        var norm = Key(no);
        lock (_lock)
        {
            return _requisitions.ForBook(_books, bookId).FirstOrDefault(r =>
                r.BookId == bookId && r.No.Equals(norm, StringComparison.OrdinalIgnoreCase));
        }
    }

    public PurchaseRequisition AddRequisition(PurchaseRequisition requisition)
    {
        lock (_lock)
        {
            var copy = requisition.Clone();
            copy.No = Key(copy.No);
            using var s = _books.Write(copy.BookId);
            if (_requisitions.Select(s, "book_id = $1", copy.BookId).Any(r => r.BookId == copy.BookId && r.No.Equals(copy.No, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("The purchase requisition no. already exists: {0}", copy.No));

            copy.Id = _books.AllocateId(s, "purchase_requisition", copy.Id);
            _requisitions.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public PurchaseRequisition UpdateRequisition(PurchaseRequisition requisition)
    {
        lock (_lock)
        {
            using var s = _books.Write(requisition.BookId);
            if (_requisitions.One(s, requisition.Id) is not { } existing || existing.BookId != requisition.BookId)
                throw new NotFoundDomainException(L.T("Purchase requisition does not exist: #{0}", requisition.Id));

            var copy = requisition.Clone();
            copy.No = existing.No;
            _requisitions.Put(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    // ---------- Drop Shipment Links ----------

    public IReadOnlyList<DropShipmentLink> ListDropShipments(int bookId)
    {
        lock (_lock)
        {
            return _dropShipments.ForBook(_books, bookId)
                .Where(d => d.BookId == bookId)
                .OrderBy(d => d.Id)
                .ToList();
        }
    }

    public DropShipmentLink? FindDropShipment(int bookId, int id)
    {
        lock (_lock)
            return _dropShipments.Get(_books, bookId, id);
    }

    public DropShipmentLink AddDropShipment(DropShipmentLink link)
    {
        lock (_lock)
        {
            var copy = link.Clone();
            using var s = _books.Write(copy.BookId);
            copy.Id = _books.AllocateId(s, "drop_shipment_link", copy.Id);
            _dropShipments.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public DropShipmentLink UpdateDropShipment(DropShipmentLink link)
    {
        lock (_lock)
        {
            using var s = _books.Write(link.BookId);
            if (_dropShipments.One(s, link.Id) is not { } existing || existing.BookId != link.BookId)
                throw new NotFoundDomainException(L.T("Drop shipment link does not exist: #{0}", link.Id));

            var copy = link.Clone();
            _dropShipments.Put(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    // ---------- Tiered Price Rules ----------

    public IReadOnlyList<TieredPriceRule> ListPriceRules(int bookId)
    {
        lock (_lock)
        {
            return _priceRules.ForBook(_books, bookId)
                .Where(r => r.BookId == bookId)
                .OrderByDescending(r => r.Priority)
                .ThenBy(r => r.Id)
                .ToList();
        }
    }

    public TieredPriceRule? FindPriceRule(int bookId, int id)
    {
        lock (_lock)
            return _priceRules.Get(_books, bookId, id);
    }

    public TieredPriceRule AddPriceRule(TieredPriceRule rule)
    {
        lock (_lock)
        {
            var copy = rule.Clone();
            using var s = _books.Write(copy.BookId);
            copy.Id = _books.AllocateId(s, "tiered_price_rule", copy.Id);
            _priceRules.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public TieredPriceRule UpdatePriceRule(TieredPriceRule rule)
    {
        lock (_lock)
        {
            using var s = _books.Write(rule.BookId);
            if (_priceRules.One(s, rule.Id) is not { } existing || existing.BookId != rule.BookId)
                throw new NotFoundDomainException(L.T("Tiered price rule does not exist: #{0}", rule.Id));

            var copy = rule.Clone();
            _priceRules.Put(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public bool DeletePriceRule(int bookId, int id)
    {
        lock (_lock)
        {
            using var s = _books.TryWrite(bookId);
            if (s == null) return false;
            if (_priceRules.One(s, id) is not { } existing || existing.BookId != bookId)
                return false;
            var removed = _priceRules.DeleteWhere(s, "id = $1", id) > 0;
            s.Commit();
            return removed;
        }
    }

    // ---------- Tiered Price Rule -> synced price line ----------

    public int? FindPriceRuleLine(int bookId, int ruleId)
    {
        lock (_lock)
        {
            using var s = _books.TryRead(bookId);
            if (s == null) return null;
            using var cmd = s.Cmd($"select price_line_id from {PgRows.Q(s.Schema, "tiered_price_rule_link")} where rule_id = $1 and book_id = $2", ruleId, bookId);
            return cmd.ExecuteScalar() is int lineId ? lineId : null;
        }
    }

    public void SetPriceRuleLine(int bookId, int ruleId, int priceLineId)
    {
        lock (_lock)
        {
            using var s = _books.TryWrite(bookId);
            if (s == null) return;
            using var cmd = s.Cmd($"insert into {PgRows.Q(s.Schema, "tiered_price_rule_link")} (rule_id, book_id, price_line_id) values ($1, $2, $3) " +
                                  "on conflict (rule_id) do update set book_id = excluded.book_id, price_line_id = excluded.price_line_id",
                ruleId, bookId, priceLineId);
            cmd.ExecuteNonQuery();
            s.Commit();
        }
    }

    public void RemovePriceRuleLine(int bookId, int ruleId)
    {
        lock (_lock)
        {
            using var s = _books.TryWrite(bookId);
            if (s == null) return;
            using var cmd = s.Cmd($"delete from {PgRows.Q(s.Schema, "tiered_price_rule_link")} where rule_id = $1 and book_id = $2", ruleId, bookId);
            cmd.ExecuteNonQuery();
            s.Commit();
        }
    }

    // ---------- Fulfillment Undo Records ----------

    public IReadOnlyList<FulfillmentUndoRecord> ListFulfillmentUndos(int bookId, string? orderNo = null)
    {
        var filterOrder = string.IsNullOrWhiteSpace(orderNo) ? null : orderNo.Trim();
        lock (_lock)
        {
            IEnumerable<FulfillmentUndoRecord> q = _fulfillmentUndos.ForBook(_books, bookId).Where(u => u.BookId == bookId);
            if (filterOrder != null)
                q = q.Where(u => u.OrderNo.Equals(filterOrder, StringComparison.OrdinalIgnoreCase));

            return q.OrderByDescending(u => u.UndoneAtUtc)
                .ThenByDescending(u => u.Id)
                .ToList();
        }
    }

    public FulfillmentUndoRecord AddFulfillmentUndo(FulfillmentUndoRecord record)
    {
        lock (_lock)
        {
            var copy = record.Clone();
            using var s = _books.Write(copy.BookId);
            copy.Id = _books.NextId(s, "fulfillment_undo");
            _fulfillmentUndos.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }
}
