namespace Ledgerline.Prototypes.InventoryBuckets;

/// The only rounding helper: half away from zero, 2 decimals.
public static class Money
{
    public static decimal Round(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
    public static decimal RoundUnit(decimal v) => Math.Round(v, 4, MidpointRounding.AwayFromZero);
}

public class Account
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Label => $"{Code} {Name}";
}

public enum CostingMethod { None = 0, MovingAverage = 1, Fifo = 2 }

public static class CostingMethodText
{
    public static string Text(this CostingMethod m) => m switch
    {
        CostingMethod.MovingAverage => "移动加权平均",
        CostingMethod.Fifo => "先进先出",
        CostingMethod.None => "（继承上级）",
        _ => "?"
    };
}

public enum BucketKind { Costing, ItemPosting, InventoryPosting, Tax }

public static class BucketKindText
{
    public static string Text(this BucketKind b) => b switch
    {
        BucketKind.Costing => "① 计价方法",
        BucketKind.ItemPosting => "② 商品过账组",
        BucketKind.InventoryPosting => "③ 存货过账组",
        BucketKind.Tax => "④ 税组",
        _ => "?"
    };
}

public class TagGroup
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public bool MultiSelect { get; set; }
    public bool Required { get; set; }
}

public class TagNode
{
    public int Id { get; set; }
    public int GroupId { get; set; }
    public int? ParentId { get; set; }
    public string Name { get; set; } = "";
}

public class NamedRow
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

public class Contact
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public bool IsCustomer { get; set; }
    public bool IsSupplier { get; set; }
    public int BusinessPostingGroupId { get; set; }
    public int BusinessTaxGroupId { get; set; }
}

public class TaxCode
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public decimal Rate { get; set; }
    public int OutputAccountId { get; set; }
    public int InputAccountId { get; set; }
    public string Label => $"{Code} {Name}";
}

/// A bucket (posting group): a name, one kind of setting, and optional rows.
/// Items record which bucket of each kind they use.
public class Bucket
{
    public int Id { get; set; }
    public BucketKind Kind { get; set; }
    public string Name { get; set; } = "";
    // ①
    public CostingMethod Method { get; set; } = CostingMethod.MovingAverage;
    // ② defaults
    public int SalesAccountId { get; set; }
    public int CogsAccountId { get; set; }
    public int PurchaseAccountId { get; set; }
    public int AdjustmentAccountId { get; set; }
    // ③ default
    public int InventoryAccountId { get; set; }
    // ④ default
    public int TaxCodeId { get; set; }
    /// Optional rows inside the bucket: ② per business posting group, ③ per location, ④ per business tax group.
    public List<BucketRow> Rows { get; set; } = new();

    public Bucket Copy() => new()
    {
        Id = Id, Kind = Kind, Name = Name, Method = Method,
        SalesAccountId = SalesAccountId, CogsAccountId = CogsAccountId, PurchaseAccountId = PurchaseAccountId,
        AdjustmentAccountId = AdjustmentAccountId, InventoryAccountId = InventoryAccountId, TaxCodeId = TaxCodeId,
        Rows = Rows.Select(r => new BucketRow
        {
            KeyId = r.KeyId, SalesAccountId = r.SalesAccountId, CogsAccountId = r.CogsAccountId,
            PurchaseAccountId = r.PurchaseAccountId, AdjustmentAccountId = r.AdjustmentAccountId,
            InventoryAccountId = r.InventoryAccountId, TaxCodeId = r.TaxCodeId
        }).ToList()
    };
}

/// "Item is / is not node N (including sub-nodes)". N can be in any tag group.
public class Cond
{
    public bool Negate { get; set; }
    public int NodeId { get; set; }
    public bool IncludeSub { get; set; } = true;
    public Cond Copy() => new() { Negate = Negate, NodeId = NodeId, IncludeSub = IncludeSub };
}

/// Saved filter: "items matching these conditions get bucket B of this kind".
/// Applied only on demand (bulk assign) or to pre-fill new items; list order = priority.
public class AssignRule
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public BucketKind Kind { get; set; }
    public int BucketId { get; set; }
    public List<Cond> Conditions { get; set; } = new();
}

/// One row inside a bucket. A field left 0 falls back to the bucket's own default.
public class BucketRow
{
    public int KeyId { get; set; }
    public int SalesAccountId { get; set; }
    public int CogsAccountId { get; set; }
    public int PurchaseAccountId { get; set; }
    public int AdjustmentAccountId { get; set; }
    public int InventoryAccountId { get; set; }
    public int TaxCodeId { get; set; }
}

public class Item
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Unit { get; set; } = "";
    /// Single-select groups: group id -> node id.
    public Dictionary<int, int> SingleTags { get; set; } = new();
    /// Multi-select tags (search / filter only).
    public HashSet<int> MultiTags { get; set; } = new();
    /// The item's own four buckets (kind -> bucket id). Posting reads only these.
    public Dictionary<BucketKind, int> Buckets { get; set; } = new();

    public Item Copy() => new()
    {
        Id = Id, Name = Name, Unit = Unit,
        SingleTags = new Dictionary<int, int>(SingleTags),
        MultiTags = new HashSet<int>(MultiTags),
        Buckets = new Dictionary<BucketKind, int>(Buckets)
    };
}

public enum DocKind { Purchase, Sale, SalesReturn, Transfer, Adjustment, BucketChange }

public static class DocKindText
{
    public static string Text(this DocKind k) => k switch
    {
        DocKind.Purchase => "采购发票",
        DocKind.Sale => "销售发票",
        DocKind.Transfer => "仓库调拨",
        DocKind.Adjustment => "库存调整",
        DocKind.SalesReturn => "销售退货",
        DocKind.BucketChange => "过账组变更单",
        _ => "?"
    };
}

public class Doc
{
    public int Id { get; set; }
    /// Creation order; breaks same-day ties. Kept on edit.
    public int Seq { get; set; }
    public DocKind Kind { get; set; }
    public string No { get; set; } = "";
    public DateTime Date { get; set; } = new(2026, 11, 20);
    public int ContactId { get; set; }
    public int LocationId { get; set; }
    public int ToLocationId { get; set; }
    public List<DocLine> Lines { get; set; } = new();
    /// Sales return: the invoice it returns.
    public int OriginalDocId { get; set; }
    /// Bucket change, items: the kind and the bucket the listed items move to.
    public BucketKind ChangeKind { get; set; }
    public int TargetBucketId { get; set; }
    /// Bucket change, settings: new versions of buckets (name, defaults, cells) from this date.
    public List<Bucket> Versions { get; set; } = new();
    public bool IsSettingChange => Versions.Count > 0;

    /// Position in time: date, then creation order. Unsaved drafts sort last on their date.
    public At At => new(Date, Seq == 0 ? int.MaxValue : Seq);

    public Doc Copy() => new()
    {
        Id = Id, Seq = Seq, Kind = Kind, No = No, Date = Date, ContactId = ContactId,
        LocationId = LocationId, ToLocationId = ToLocationId,
        Lines = Lines.Select(l => l.Copy()).ToList(),
        OriginalDocId = OriginalDocId, ChangeKind = ChangeKind, TargetBucketId = TargetBucketId,
        Versions = Versions.Select(v => v.Copy()).ToList()
    };
}

/// A point in time for resolving dated history.
public readonly record struct At(DateTime Date, int Seq)
{
    public bool Before(At o) => Date < o.Date || (Date == o.Date && Seq < o.Seq);
    public static At Max => new(DateTime.MaxValue, int.MaxValue);
}

public class DocLine
{
    public int ItemId { get; set; }
    /// Adjustment: signed. Others: positive.
    public decimal Qty { get; set; }
    /// Unit price excl. tax (purchase / sale).
    public decimal Price { get; set; }
    public int TaxCodeId { get; set; }
    /// Sales return: index of the line on the original invoice.
    public int OriginalLine { get; set; } = -1;

    public DocLine Copy() => new() { ItemId = ItemId, Qty = Qty, Price = Price, TaxCodeId = TaxCodeId, OriginalLine = OriginalLine };
}

/// One stock movement, derived from a document line. Cost fields filled by replay.
public class Movement
{
    public int DocId { get; set; }
    public string DocNo { get; set; } = "";
    public DocKind Kind { get; set; }
    public DateTime Date { get; set; }
    public int Seq { get; set; }
    public int LineNo { get; set; }
    public int ItemId { get; set; }
    public int LocationId { get; set; }
    public decimal Qty { get; set; }
    /// Inbound amount from the document (purchase). Null = computed by replay.
    public decimal? InAmount { get; set; }
    /// Transfer legs move quantity between locations but not total value.
    public bool IsTransferLeg { get; set; }
    /// Sales return: comes back at the cost the original sale line went out at.
    public int ReturnOfDocId { get; set; }
    public int ReturnOfLine { get; set; }
    public At At => new(Date, Seq);

    // Filled by replay
    public decimal Cost { get; set; }          // value of this movement (+ in, − out)
    public decimal Residual { get; set; }      // value written off to COGS when qty hits 0
    public decimal RunQty { get; set; }
    public decimal RunValue { get; set; }
    public decimal UnitCost { get; set; }
}

public class JournalLine
{
    public int AccountId { get; set; }
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
    public string Memo { get; set; } = "";
    /// Where the account came from: bucket (name at that date) and grid cell.
    public string Source { get; set; } = "";
}

/// An account (or tax code) with the bucket and cell it came from.
public record Cell(int Id, string Source);

public record Step(string Text, bool Hit);

/// The item's bucket of one kind -> row used.
public record BucketResolution(Bucket? Bucket, BucketRow? Row, string RowText);
