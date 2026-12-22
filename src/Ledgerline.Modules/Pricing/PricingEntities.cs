using System.Text.Json.Serialization;
using Ledgerline.Core.Primitives;

namespace Ledgerline.Modules.Pricing;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PriceSide
{
    Sales = 0,
    Purchase = 1
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PriceScope
{
    All = 0,
    Party = 1,
    PriceGroup = 2
}

public sealed class PriceListLine : IHasSystemId
{
    public int Id { get; set; }
    public Guid SystemId { get; set; }
    public PriceSide Side { get; set; } = PriceSide.Sales;
    public PriceScope Scope { get; set; } = PriceScope.All;
    public string ScopeCode { get; set; } = "";
    public int ItemId { get; set; }
    public string UnitOfMeasureCode { get; set; } = "";
    public string CurrencyCode { get; set; } = "";
    public decimal MinimumQuantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal LineDiscountPct { get; set; }
    public DateOnly? StartingDate { get; set; }
    public DateOnly? EndingDate { get; set; }
    public bool Active { get; set; } = true;
    public int Version { get; set; } = 1;
}

public sealed class LineDiscountRule : IHasSystemId
{
    public int Id { get; set; }
    public Guid SystemId { get; set; }
    public PriceSide Side { get; set; } = PriceSide.Sales;
    public PriceScope Scope { get; set; } = PriceScope.All;
    public string ScopeCode { get; set; } = "";
    public int? ItemId { get; set; }
    public decimal MinimumQuantity { get; set; }
    public decimal DiscountPct { get; set; }
    public DateOnly? StartingDate { get; set; }
    public DateOnly? EndingDate { get; set; }
    public bool Active { get; set; } = true;
    public int Version { get; set; } = 1;
}
