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
        BucketKind.ItemPosting => "② 商品过账组 × 业务过账组",
        BucketKind.InventoryPosting => "③ 存货过账组 × 仓库",
        BucketKind.Tax => "④ 税组 × 业务税组",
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
    /// Bucket ①: None = inherit from nearest ancestor.
    public CostingMethod Costing { get; set; }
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

/// Matrix ②. OtherId = business posting group, 0 = blank ("any").
public class ItemPostingCell
{
    public int Id { get; set; }
    public int NodeId { get; set; }
    public int OtherId { get; set; }
    public int SalesAccountId { get; set; }
    public int CogsAccountId { get; set; }
    public int PurchaseAccountId { get; set; }
    public int AdjustmentAccountId { get; set; }
}

/// Matrix ③. OtherId = location, 0 = blank.
public class InventoryPostingCell
{
    public int Id { get; set; }
    public int NodeId { get; set; }
    public int OtherId { get; set; }
    public int InventoryAccountId { get; set; }
}

/// Matrix ④. OtherId = business tax group, 0 = blank.
public class TaxCell
{
    public int Id { get; set; }
    public int NodeId { get; set; }
    public int OtherId { get; set; }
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

    public Item Copy() => new()
    {
        Id = Id, Name = Name, Unit = Unit,
        SingleTags = new Dictionary<int, int>(SingleTags),
        MultiTags = new HashSet<int>(MultiTags)
    };
}

public enum DocKind { Purchase, Sale, Transfer, Adjustment }

public static class DocKindText
{
    public static string Text(this DocKind k) => k switch
    {
        DocKind.Purchase => "采购发票",
        DocKind.Sale => "销售发票",
        DocKind.Transfer => "仓库调拨",
        DocKind.Adjustment => "库存调整",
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

    public Doc Copy() => new()
    {
        Id = Id, Seq = Seq, Kind = Kind, No = No, Date = Date, ContactId = ContactId,
        LocationId = LocationId, ToLocationId = ToLocationId,
        Lines = Lines.Select(l => l.Copy()).ToList()
    };
}

public class DocLine
{
    public int ItemId { get; set; }
    /// Adjustment: signed. Others: positive.
    public decimal Qty { get; set; }
    /// Unit price excl. tax (purchase / sale).
    public decimal Price { get; set; }
    public int TaxCodeId { get; set; }

    public DocLine Copy() => new() { ItemId = ItemId, Qty = Qty, Price = Price, TaxCodeId = TaxCodeId };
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
}

public record Step(string Text, bool Hit);

public record Resolution<T>(T? Value, string Source, List<Step> Steps);
