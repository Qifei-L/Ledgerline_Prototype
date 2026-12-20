namespace Ledgerline.Modules.Foundation;

public sealed class CompanyInfo
{
    public int Id { get; set; } = 1;
    public string Name { get; set; } = string.Empty;
    public string LocalName { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string Address2 { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string CountryCode { get; set; } = "KH";
    public string LocalAddress { get; set; } = string.Empty;
    public string VatTin { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Language { get; set; } = "en";
    public int Version { get; set; } = 1;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class NoSeries
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Prefix { get; set; } = string.Empty;
    public int PadLength { get; set; } = 5;
    public int IncrementBy { get; set; } = 1;
    public bool ManualAllowed { get; set; } = true;
    public bool DefaultNos { get; set; } = true;
    public bool Active { get; set; } = true;
    public int Version { get; set; } = 1;
}

public sealed class NoSeriesState
{
    public int NoSeriesId { get; set; }
    public long LastNumberUsed { get; set; }
    public DateOnly? LastDateUsed { get; set; }
    public NoSeries Series { get; set; } = null!;
}

public sealed class SourceCode
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool SystemCode { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class ReasonCode
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int Version { get; set; } = 1;
}

public sealed class ChangeLogEntry
{
    public long Id { get; set; }
    public string TableName { get; set; } = string.Empty;
    public string RecordKey { get; set; } = string.Empty;
    public string ChangeType { get; set; } = string.Empty;
    public string FieldName { get; set; } = string.Empty;
    public string OldValue { get; set; } = string.Empty;
    public string NewValue { get; set; } = string.Empty;
    public string Actor { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
