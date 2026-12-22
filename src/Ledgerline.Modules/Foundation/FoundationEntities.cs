using Ledgerline.Core.Primitives;

namespace Ledgerline.Modules.Foundation;

public sealed class CompanyInfo : IHasSystemId
{
    public int Id { get; set; } = 1;
    public Guid SystemId { get; set; }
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
    public string LegalName { get; set; } = string.Empty;
    public string Name2 { get; set; } = string.Empty;
    public string RegistrationNo { get; set; } = string.Empty;
    public string PostCode { get; set; } = string.Empty;
    public string County { get; set; } = string.Empty;
    public string HomePage { get; set; } = string.Empty;
    public string BankName { get; set; } = string.Empty;
    public string BankBranchNo { get; set; } = string.Empty;
    public string BankAccountNo { get; set; } = string.Empty;
    public string Iban { get; set; } = string.Empty;
    public string SwiftCode { get; set; } = string.Empty;
    public string DefaultLocationCode { get; set; } = string.Empty;
    public string TimeZone { get; set; } = "Asia/Phnom_Penh";
    public int FiscalYearStartMonth { get; set; } = 1;
    public int? LogoAttachmentId { get; set; }
    public string? LogoBase64 { get; set; }
    public string Language { get; set; } = "en";
    public int Version { get; set; } = 1;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class NoSeries : IHasSystemId
{
    public int Id { get; set; }
    public Guid SystemId { get; set; }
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

/// <summary>
/// Standardized payment terms (due date &amp; cash discount calculation), usable by Sales and Purchases.
/// </summary>
public sealed class PaymentTerms : IHasSystemId
{
    public int Id { get; set; }
    public Guid SystemId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int DueDays { get; set; }
    public bool EndOfMonth { get; set; }
    public int DiscountDays { get; set; }
    public decimal DiscountPct { get; set; }
    public bool Active { get; set; } = true;
    public int Version { get; set; } = 1;

    public DateOnly CalculateDueDate(DateOnly documentDate)
    {
        var anchor = EndOfMonth
            ? new DateOnly(documentDate.Year, documentDate.Month, DateTime.DaysInMonth(documentDate.Year, documentDate.Month))
            : documentDate;
        return anchor.AddDays(DueDays);
    }

    public DateOnly? CalculateDiscountDate(DateOnly documentDate) =>
        DiscountDays > 0 && DiscountPct > 0m ? documentDate.AddDays(DiscountDays) : null;

    public decimal CalculateDiscountAmount(decimal amount) =>
        DiscountPct > 0m
            ? Math.Round(amount * (DiscountPct / 100m), 2, MidpointRounding.ToEven)
            : 0m;
}

/// <summary>
/// Shared unit of measure dictionary (PCS, BOX, KG, L, HR, DAY, etc.).
/// </summary>
public sealed class UnitOfMeasure : IHasSystemId
{
    public int Id { get; set; }
    public Guid SystemId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string IsoCode { get; set; } = string.Empty;
    public bool Active { get; set; } = true;
    public int Version { get; set; } = 1;
}

/// <summary>
/// Polymorphic document/master-record attachment linked via immutable RecordSystemId.
/// </summary>
public sealed class RecordAttachment : IHasSystemId
{
    public int Id { get; set; }
    public Guid SystemId { get; set; }
    public Guid RecordSystemId { get; set; }
    public string EntityType { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = "application/octet-stream";
    public long SizeBytes { get; set; }
    public byte[] Content { get; set; } = [];
    public string UploadedBy { get; set; } = string.Empty;
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
}
