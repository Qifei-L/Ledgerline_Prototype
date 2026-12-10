using Ledgerline.Domain.Abstractions.BookStore;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Wms;
using Ledgerline.Infrastructure.Postgres;
using Npgsql;
using NpgsqlTypes;

namespace Ledgerline.Infrastructure.BookStore;

/// The PostgreSQL implementation of advanced warehouse: the tables are in the book schema (Sql/0001_book.sql), and the behavior corresponds one to one to InMemoryWmsStore
/// (ordering, id assignment, reaction when not found, case of numbers, a bin content with quantity 0 is deleted); each method queries the table directly and keeps no working set in memory.
public sealed class PostgresWmsStore : IWmsStore
{
    readonly object _lock = new();
    readonly PgBooks _books;
    readonly PgColl<WarehouseBin> _bins;
    readonly PgColl<BinContent> _binContents;
    readonly PgColl<WarehouseActivity> _activities;
    readonly PgColl<TransferOrder> _transferOrders;
    readonly PgColl<InventoryRevaluation> _revaluations;

    public PostgresWmsStore(PgDatabase db)
    {
        _books = new PgBooks(db);
        _bins = new PgColl<WarehouseBin>(db, "warehouse_bin", b => b.BookId);
        _binContents = new PgColl<BinContent>(db, "bin_content", c => c.BookId);
        _activities = new PgColl<WarehouseActivity>(db, "warehouse_activity", a => a.BookId)
            .Kid("warehouse_activity_line", a => a.Lines, "activity_id");
        _transferOrders = new PgColl<TransferOrder>(db, "transfer_order", o => o.BookId)
            .Kid("transfer_order_line", o => o.Lines, "order_id");
        _revaluations = new PgColl<InventoryRevaluation>(db, "inventory_revaluation", r => r.BookId);
    }

    static string Key(string value) => value.Trim().ToUpperInvariant();
    static string LotKey(string? lot) => string.IsNullOrWhiteSpace(lot) ? "" : lot.Trim().ToUpperInvariant();

    // ---------- Warehouse Bins ----------

    public IReadOnlyList<WarehouseBin> ListBins(int bookId, string? locationCode = null)
    {
        var normLoc = string.IsNullOrWhiteSpace(locationCode) ? null : Key(locationCode);
        lock (_lock)
        {
            IEnumerable<WarehouseBin> q = _bins.ForBook(_books, bookId).Where(b => b.BookId == bookId);
            if (normLoc != null)
                q = q.Where(b => b.LocationCode.Equals(normLoc, StringComparison.OrdinalIgnoreCase));

            return q.OrderBy(b => b.LocationCode, StringComparer.Ordinal)
                .ThenBy(b => b.Code, StringComparer.Ordinal)
                .ToList();
        }
    }

    public WarehouseBin? FindBinById(int bookId, int id)
    {
        lock (_lock)
            return _bins.Get(_books, bookId, id);
    }

    public WarehouseBin? FindBin(int bookId, string locationCode, string binCode)
    {
        var normLoc = Key(locationCode);
        var normBin = Key(binCode);
        lock (_lock)
        {
            return _bins.ForBook(_books, bookId).FirstOrDefault(b =>
                b.BookId == bookId &&
                b.LocationCode.Equals(normLoc, StringComparison.OrdinalIgnoreCase) &&
                b.Code.Equals(normBin, StringComparison.OrdinalIgnoreCase));
        }
    }

    public WarehouseBin AddBin(WarehouseBin bin)
    {
        lock (_lock)
        {
            var copy = bin.Clone();
            copy.LocationCode = Key(copy.LocationCode);
            copy.Code = Key(copy.Code);

            using var s = _books.Write(copy.BookId);
            if (_bins.Select(s, "book_id = $1", copy.BookId).Any(b =>
                b.BookId == copy.BookId &&
                b.LocationCode.Equals(copy.LocationCode, StringComparison.OrdinalIgnoreCase) &&
                b.Code.Equals(copy.Code, StringComparison.OrdinalIgnoreCase)))
            {
                throw new ConflictDomainException(L.T("The bin code already exists in warehouse {0}: {1}", copy.LocationCode, copy.Code));
            }

            copy.Id = _books.AllocateId(s, "warehouse_bin", copy.Id);
            _bins.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public WarehouseBin UpdateBin(WarehouseBin bin)
    {
        lock (_lock)
        {
            using var s = _books.Write(bin.BookId);
            if (_bins.One(s, bin.Id) is not { } existing || existing.BookId != bin.BookId)
                throw new NotFoundDomainException(L.T("Bin does not exist: #{0}", bin.Id));

            var copy = bin.Clone();
            copy.LocationCode = existing.LocationCode;
            copy.Code = existing.Code;
            _bins.Put(s, copy);
            s.Commit();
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
            IEnumerable<BinContent> q = _binContents.ForBook(_books, bookId).Where(c => c.BookId == bookId && c.Qty != 0m);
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
                .ToList();
        }
    }

    public BinContent? FindBinContent(int bookId, string locationCode, string binCode, string itemCode, string? lotNo = null)
    {
        var loc = Key(locationCode);
        var bin = Key(binCode);
        var item = Key(itemCode);
        var lot = LotKey(lotNo);
        lock (_lock)
        {
            using var s = _books.TryRead(bookId);
            if (s == null) return null;
            return _binContents.Select(s,
                "book_id = $1 and location_code = $2 and bin_code = $3 and item_code = $4 and lot_key = $5",
                bookId, loc, bin, item, lot).FirstOrDefault();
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

            var lot = LotKey(copy.LotNo);
            using var s = _books.Write(copy.BookId);
            var table = PgRows.Q(s.Schema, "bin_content");
            if (copy.Qty == 0m)
            {
                using var del = s.Cmd(
                    $"delete from {table} where book_id = $1 and location_code = $2 and bin_code = $3 and item_code = $4 and lot_key = $5",
                    copy.BookId, copy.LocationCode, copy.BinCode, copy.ItemCode, lot);
                del.ExecuteNonQuery();
                s.Commit();
                return copy.Clone();
            }

            var at = copy.UpdatedAtUtc;
            var utc = at.Kind == DateTimeKind.Utc ? at : at.Kind == DateTimeKind.Local ? at.ToUniversalTime() : DateTime.SpecifyKind(at, DateTimeKind.Utc);
            using var cmd = s.Cmd(
                $"insert into {table} (book_id, location_code, bin_code, item_code, lot_key, lot_no, qty, updated_at_utc) " +
                "values ($1, $2, $3, $4, $5, $6, $7, $8) " +
                "on conflict (book_id, location_code, bin_code, item_code, lot_key) do update set " +
                "lot_no = excluded.lot_no, qty = excluded.qty, updated_at_utc = excluded.updated_at_utc",
                copy.BookId, copy.LocationCode, copy.BinCode, copy.ItemCode, lot, copy.LotNo, copy.Qty);
            cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = utc });
            cmd.ExecuteNonQuery();
            s.Commit();
            return copy.Clone();
        }
    }

    public decimal GetBinTotalQty(int bookId, string locationCode, string binCode)
    {
        var normLoc = Key(locationCode);
        var normBin = Key(binCode);
        lock (_lock)
        {
            return _binContents.ForBook(_books, bookId)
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
            IEnumerable<WarehouseActivity> q = _activities.ForBook(_books, bookId).Where(a => a.BookId == bookId);
            if (type is WmsActivityType t)
                q = q.Where(a => a.Type == t);
            if (status is WmsActivityStatus st)
                q = q.Where(a => a.Status == st);
            if (normLoc != null)
                q = q.Where(a => a.LocationCode.Equals(normLoc, StringComparison.OrdinalIgnoreCase));

            return q.OrderBy(a => a.Id)
                .ToList();
        }
    }

    public WarehouseActivity? FindActivityById(int bookId, int id)
    {
        lock (_lock)
            return _activities.Get(_books, bookId, id);
    }

    public WarehouseActivity? FindActivityByNo(int bookId, string no)
    {
        var normNo = Key(no);
        lock (_lock)
        {
            return _activities.ForBook(_books, bookId).FirstOrDefault(a =>
                a.BookId == bookId && a.No.Equals(normNo, StringComparison.OrdinalIgnoreCase));
        }
    }

    public WarehouseActivity AddActivity(WarehouseActivity activity)
    {
        lock (_lock)
        {
            var copy = activity.Clone();
            copy.No = Key(copy.No);
            copy.LocationCode = Key(copy.LocationCode);

            using var s = _books.Write(copy.BookId);
            if (_activities.Select(s, "book_id = $1", copy.BookId).Any(a => a.BookId == copy.BookId && a.No.Equals(copy.No, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("The warehouse activity no. already exists: {0}", copy.No));

            copy.Id = _books.AllocateId(s, "warehouse_activity", copy.Id);
            _activities.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public WarehouseActivity UpdateActivity(WarehouseActivity activity)
    {
        lock (_lock)
        {
            using var s = _books.Write(activity.BookId);
            if (_activities.One(s, activity.Id) is not { } existing || existing.BookId != activity.BookId)
                throw new NotFoundDomainException(L.T("Warehouse activity does not exist: #{0}", activity.Id));

            var copy = activity.Clone();
            copy.No = existing.No;
            copy.LocationCode = existing.LocationCode;
            _activities.Put(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    // ---------- Transfer Orders ----------

    public IReadOnlyList<TransferOrder> ListTransferOrders(int bookId, TransferOrderStatus? status = null)
    {
        lock (_lock)
        {
            IEnumerable<TransferOrder> q = _transferOrders.ForBook(_books, bookId).Where(o => o.BookId == bookId);
            if (status is TransferOrderStatus st)
                q = q.Where(o => o.Status == st);

            return q.OrderBy(o => o.Id)
                .ToList();
        }
    }

    public TransferOrder? FindTransferOrderById(int bookId, int id)
    {
        lock (_lock)
            return _transferOrders.Get(_books, bookId, id);
    }

    public TransferOrder? FindTransferOrderByNo(int bookId, string no)
    {
        var normNo = Key(no);
        lock (_lock)
        {
            return _transferOrders.ForBook(_books, bookId).FirstOrDefault(o =>
                o.BookId == bookId && o.No.Equals(normNo, StringComparison.OrdinalIgnoreCase));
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

            using var s = _books.Write(copy.BookId);
            if (_transferOrders.Select(s, "book_id = $1", copy.BookId).Any(o => o.BookId == copy.BookId && o.No.Equals(copy.No, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("The transfer order no. already exists: {0}", copy.No));

            copy.Id = _books.AllocateId(s, "transfer_order", copy.Id);
            _transferOrders.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public TransferOrder UpdateTransferOrder(TransferOrder order)
    {
        lock (_lock)
        {
            using var s = _books.Write(order.BookId);
            if (_transferOrders.One(s, order.Id) is not { } existing || existing.BookId != order.BookId)
                throw new NotFoundDomainException(L.T("Transfer order does not exist: #{0}", order.Id));

            var copy = order.Clone();
            copy.No = existing.No;
            copy.FromLocationCode = existing.FromLocationCode;
            copy.InTransitLocationCode = existing.InTransitLocationCode;
            copy.ToLocationCode = existing.ToLocationCode;
            _transferOrders.Put(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    // ---------- Inventory Revaluations ----------

    public IReadOnlyList<InventoryRevaluation> ListRevaluations(int bookId, string? itemCode = null)
    {
        var normItem = string.IsNullOrWhiteSpace(itemCode) ? null : Key(itemCode);
        lock (_lock)
        {
            IEnumerable<InventoryRevaluation> q = _revaluations.ForBook(_books, bookId).Where(r => r.BookId == bookId);
            if (normItem != null)
                q = q.Where(r => r.ItemCode.Equals(normItem, StringComparison.OrdinalIgnoreCase));

            return q.OrderByDescending(r => r.PostingDate)
                .ThenByDescending(r => r.Id)
                .ToList();
        }
    }

    public InventoryRevaluation? FindRevaluationById(int bookId, int id)
    {
        lock (_lock)
            return _revaluations.Get(_books, bookId, id);
    }

    public InventoryRevaluation AddRevaluation(InventoryRevaluation revaluation)
    {
        lock (_lock)
        {
            var copy = revaluation.Clone();
            copy.ItemCode = Key(copy.ItemCode);
            using var s = _books.Write(copy.BookId);
            copy.Id = _books.NextId(s, "inventory_revaluation");
            _revaluations.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }
}
