using Ledgerline.Core.Primitives;
using System.Text.Json.Serialization;

namespace Ledgerline.Modules.Resources;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ResourceType
{
    Person = 0,
    Machine = 1
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ResourceEntryType
{
    Usage = 0,
    Sale = 1
}

/// <summary>Resource master card (Person or Machine). Immutable SystemId + human ResourceNo.</summary>
public sealed class Resource : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string ResourceNo { get; set; } = "";
    public string Name { get; set; } = "";
    public ResourceType Type { get; set; } = ResourceType.Person;
    public string BaseUom { get; set; } = "HR";
    public decimal DirectUnitCost { get; set; }
    public decimal IndirectCostPct { get; set; }
    public decimal UnitCost { get; set; }
    public decimal UnitPrice { get; set; }
    public int? CostAccountId { get; set; }
    public int? OffsetAccountId { get; set; }
    public bool Blocked { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; }
}

/// <summary>Append-only resource usage/sale ledger entry.</summary>
public sealed class ResourceLedgerEntry : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public int EntryNo { get; set; }
    public int ResourceId { get; set; }
    public DateOnly PostingDate { get; set; }
    public ResourceEntryType EntryType { get; set; } = ResourceEntryType.Usage;
    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal TotalCost { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal TotalPrice { get; set; }
    public int? ProjectId { get; set; }
    public string? TaskCode { get; set; }
    public string DocumentNo { get; set; } = "";
    public string Description { get; set; } = "";
    public string? GlDocNo { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
