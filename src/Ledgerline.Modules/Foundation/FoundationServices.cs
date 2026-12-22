using Ledgerline.Core.Primitives;
using Ledgerline.Modules.Foundation;
using Ledgerline.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Foundation;

public sealed record UpdateCompanyInfoRequest(
    string Name,
    string LocalName,
    string Address,
    string Address2,
    string City,
    string CountryCode,
    string LocalAddress,
    string VatTin,
    string Phone,
    string Email,
    string Language,
    int ExpectedVersion,
    string? LegalName = null,
    string? Name2 = null,
    string? RegistrationNo = null,
    string? PostCode = null,
    string? County = null,
    string? HomePage = null,
    string? BankName = null,
    string? BankBranchNo = null,
    string? BankAccountNo = null,
    string? Iban = null,
    string? SwiftCode = null,
    string? DefaultLocationCode = null,
    string? TimeZone = null,
    int? FiscalYearStartMonth = null,
    int? LogoAttachmentId = null,
    string? LogoBase64 = null);

public sealed record SaveNoSeriesRequest(
    string Code,
    string Description,
    string Prefix,
    int PadLength,
    int IncrementBy,
    bool ManualAllowed,
    bool DefaultNos,
    bool Active);

public sealed record SavePaymentTermsRequest(
    string Code,
    string Description,
    int DueDays,
    bool EndOfMonth = false,
    int DiscountDays = 0,
    decimal DiscountPct = 0m,
    bool Active = true);

public sealed record SaveUnitOfMeasureRequest(
    string Code,
    string Description,
    string IsoCode = "",
    bool Active = true);

public sealed record AttachmentSummary(
    int Id,
    Guid SystemId,
    Guid RecordSystemId,
    string EntityType,
    string FileName,
    string ContentType,
    long SizeBytes,
    string UploadedBy,
    DateTime UploadedAt);

public sealed record UploadAttachmentRequest(
    Guid RecordSystemId,
    string EntityType,
    string FileName,
    string ContentType,
    string ContentBase64);

public sealed class FoundationService(IBookContextFactory factory)
{
    public Task<CompanyInfo> GetCompanyInfoAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.CompanyInfos.FirstOrDefaultAsync(x => x.Id == 1, ct)
            ?? throw new NotFoundDomainException("Company information is not initialized."), ct);

    public Task<CompanyInfo> UpdateCompanyInfoAsync(CallerContext caller, UpdateCompanyInfoRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Name))
            throw new ValidationDomainException("Company name is required.");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var info = await db.CompanyInfos.FirstOrDefaultAsync(x => x.Id == 1, ct)
                ?? throw new NotFoundDomainException("Company information is not initialized.");
            if (info.Version != req.ExpectedVersion)
                throw new ConflictDomainException("Company information was modified by another user. Refresh and retry.");

            RecordDiff(db, "company_info", "1", "name", info.Name, req.Name.Trim(), caller.Email);
            RecordDiff(db, "company_info", "1", "local_name", info.LocalName, req.LocalName.Trim(), caller.Email);
            RecordDiff(db, "company_info", "1", "vat_tin", info.VatTin, req.VatTin.Trim(), caller.Email);

            info.Name = req.Name.Trim();
            info.LocalName = req.LocalName.Trim();
            info.Address = req.Address.Trim();
            info.Address2 = req.Address2.Trim();
            info.City = req.City.Trim();
            info.CountryCode = string.IsNullOrWhiteSpace(req.CountryCode) ? info.CountryCode : req.CountryCode.Trim().ToUpperInvariant();
            info.LocalAddress = req.LocalAddress.Trim();
            info.VatTin = req.VatTin.Trim();
            info.Phone = req.Phone.Trim();
            info.Email = req.Email.Trim();
            info.Language = req.Language == "zh" ? "zh" : "en";
            if (req.LegalName is not null) info.LegalName = req.LegalName.Trim();
            if (req.Name2 is not null) info.Name2 = req.Name2.Trim();
            if (req.RegistrationNo is not null) info.RegistrationNo = req.RegistrationNo.Trim();
            if (req.PostCode is not null) info.PostCode = req.PostCode.Trim();
            if (req.County is not null) info.County = req.County.Trim();
            if (req.HomePage is not null) info.HomePage = req.HomePage.Trim();
            if (req.BankName is not null) info.BankName = req.BankName.Trim();
            if (req.BankBranchNo is not null) info.BankBranchNo = req.BankBranchNo.Trim();
            if (req.BankAccountNo is not null) info.BankAccountNo = req.BankAccountNo.Trim();
            if (req.Iban is not null) info.Iban = req.Iban.Trim();
            if (req.SwiftCode is not null) info.SwiftCode = req.SwiftCode.Trim();
            if (req.DefaultLocationCode is not null) info.DefaultLocationCode = req.DefaultLocationCode.Trim().ToUpperInvariant();
            if (req.TimeZone is not null) info.TimeZone = req.TimeZone.Trim();
            if (req.FiscalYearStartMonth.HasValue)
            {
                if (req.FiscalYearStartMonth.Value is < 1 or > 12)
                    throw new ValidationDomainException("FiscalYearStartMonth must be between 1 and 12.");
                info.FiscalYearStartMonth = req.FiscalYearStartMonth.Value;
            }
            if (req.LogoAttachmentId.HasValue) info.LogoAttachmentId = req.LogoAttachmentId.Value;
            if (req.LogoBase64 is not null) info.LogoBase64 = req.LogoBase64;
            info.Version += 1;
            info.UpdatedAt = DateTime.UtcNow;
            return info;
        }, ct);
    }

    public Task<List<NoSeries>> ListNoSeriesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.NoSeries.OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<NoSeries> UpsertNoSeriesAsync(CallerContext caller, SaveNoSeriesRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "no_series_code");
        if (req.PadLength is < 1 or > 12)
            throw new ValidationDomainException("Pad length must be between 1 and 12.");
        if (req.IncrementBy <= 0)
            throw new ValidationDomainException("Increment must be > 0.");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var existing = await db.NoSeries.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (existing == null)
            {
                var entity = new NoSeries
                {
                    Code = code,
                    Description = req.Description.Trim(),
                    Prefix = req.Prefix.Trim().ToUpperInvariant(),
                    PadLength = req.PadLength,
                    IncrementBy = req.IncrementBy,
                    ManualAllowed = req.ManualAllowed,
                    DefaultNos = req.DefaultNos,
                    Active = req.Active
                };
                db.NoSeries.Add(entity);
                await db.SaveChangesAsync(ct);
                db.NoSeriesStates.Add(new NoSeriesState { NoSeriesId = entity.Id, LastNumberUsed = 0 });
                RecordChange(db, "no_series", code, "Insert", "prefix", "", entity.Prefix, caller.Email);
                return entity;
            }

            existing.Description = req.Description.Trim();
            existing.Prefix = req.Prefix.Trim().ToUpperInvariant();
            existing.PadLength = req.PadLength;
            existing.IncrementBy = req.IncrementBy;
            existing.ManualAllowed = req.ManualAllowed;
            existing.DefaultNos = req.DefaultNos;
            existing.Active = req.Active;
            existing.Version += 1;
            RecordChange(db, "no_series", code, "Modify", "prefix", "", existing.Prefix, caller.Email);
            return existing;
        }, ct);
    }

    public static async Task<string> AllocateNextNoAsync(BookDbContext db, string seriesCode, DateOnly docDate, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(seriesCode, "no_series_code");
        var series = await db.NoSeries.FirstOrDefaultAsync(x => x.Code == code && x.Active, ct)
            ?? throw new NotFoundDomainException($"Active number series '{code}' was not found.");

        var safeSchema = PostgresBookContextFactory.ValidateSchemaName(db.SchemaName);
        var stateSql = string.Concat("SELECT * FROM \"", safeSchema, "\".fnd_no_series_state WHERE \"NoSeriesId\" = {0} FOR UPDATE");
        var state = await db.NoSeriesStates
            .FromSqlRaw(stateSql, series.Id)
            .FirstOrDefaultAsync(ct);

        if (state == null)
        {
            state = new NoSeriesState { NoSeriesId = series.Id, LastNumberUsed = 0 };
            db.NoSeriesStates.Add(state);
        }

        state.LastNumberUsed += series.IncrementBy;
        state.LastDateUsed = docDate;
        await db.SaveChangesAsync(ct);
        return $"{series.Prefix}{state.LastNumberUsed.ToString().PadLeft(series.PadLength, '0')}";
    }

    public Task<string> PreviewNextNoAsync(CallerContext caller, string seriesCode, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => PreviewNextNoAsync(db, seriesCode, ct), ct);

    public static async Task<string> PreviewNextNoAsync(BookDbContext db, string seriesCode, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(seriesCode, "no_series_code");
        var series = await db.NoSeries.AsNoTracking().FirstOrDefaultAsync(x => x.Code == code && x.Active, ct)
            ?? throw new NotFoundDomainException($"Active number series '{code}' was not found.");
        var state = await db.NoSeriesStates.AsNoTracking().FirstOrDefaultAsync(x => x.NoSeriesId == series.Id, ct);
        var next = (state?.LastNumberUsed ?? 0) + series.IncrementBy;
        return $"{series.Prefix}{next.ToString().PadLeft(series.PadLength, '0')}";
    }

    public Task<List<SourceCode>> ListSourceCodesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.SourceCodes.OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<SourceCode> UpsertSourceCodeAsync(CallerContext caller, string codeRaw, string description, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(codeRaw, "source_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var existing = await db.SourceCodes.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (existing == null)
            {
                var sc = new SourceCode { Code = code, Description = description.Trim(), SystemCode = false };
                db.SourceCodes.Add(sc);
                RecordChange(db, "source_code", code, "Insert", "description", "", sc.Description, caller.Email);
                return sc;
            }
            existing.Description = description.Trim();
            existing.Version += 1;
            RecordChange(db, "source_code", code, "Modify", "description", "", existing.Description, caller.Email);
            return existing;
        }, ct);
    }

    public Task DeleteSourceCodeAsync(CallerContext caller, string codeRaw, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(codeRaw, "source_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var existing = await db.SourceCodes.FirstOrDefaultAsync(x => x.Code == code, ct)
                ?? throw new NotFoundDomainException($"Source code '{code}' not found.");
            if (existing.SystemCode)
                throw new ValidationDomainException($"System source code '{code}' cannot be deleted.");
            db.SourceCodes.Remove(existing);
            RecordChange(db, "source_code", code, "Delete", "code", code, "", caller.Email);
            return true;
        }, ct);
    }

    public Task<List<ReasonCode>> ListReasonCodesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.ReasonCodes.OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<ReasonCode> UpsertReasonCodeAsync(CallerContext caller, string codeRaw, string description, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(codeRaw, "reason_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var existing = await db.ReasonCodes.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (existing == null)
            {
                var rc = new ReasonCode { Code = code, Description = description.Trim() };
                db.ReasonCodes.Add(rc);
                RecordChange(db, "reason_code", code, "Insert", "description", "", rc.Description, caller.Email);
                return rc;
            }
            existing.Description = description.Trim();
            existing.Version += 1;
            RecordChange(db, "reason_code", code, "Modify", "description", "", existing.Description, caller.Email);
            return existing;
        }, ct);
    }

    public Task DeleteReasonCodeAsync(CallerContext caller, string codeRaw, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(codeRaw, "reason_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var existing = await db.ReasonCodes.FirstOrDefaultAsync(x => x.Code == code, ct)
                ?? throw new NotFoundDomainException($"Reason code '{code}' not found.");
            db.ReasonCodes.Remove(existing);
            RecordChange(db, "reason_code", code, "Delete", "code", code, "", caller.Email);
            return true;
        }, ct);
    }

    public Task<List<ChangeLogEntry>> ListChangeLogsAsync(CallerContext caller, string? tableFilter = null, int limit = 200, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.ChangeLogs.AsQueryable();
            if (!string.IsNullOrWhiteSpace(tableFilter))
                q = q.Where(x => x.TableName == tableFilter.Trim());
            return q.OrderByDescending(x => x.Id).Take(Math.Clamp(limit, 1, 1000)).ToListAsync(ct);
        }, ct);


    // ── Payment Terms ────────────────────────────────────────────────────

    public Task<List<PaymentTerms>> ListPaymentTermsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.PaymentTerms.OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<PaymentTerms> UpsertPaymentTermsAsync(CallerContext caller, SavePaymentTermsRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "payment_terms_code");
        if (req.DueDays < 0 || req.DueDays > 3650)
            throw new ValidationDomainException("DueDays must be between 0 and 3650.");
        if (req.DiscountDays < 0 || req.DiscountPct is < 0m or > 100m)
            throw new ValidationDomainException("DiscountDays must be >= 0 and DiscountPct between 0 and 100.");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var existing = await db.PaymentTerms.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (existing == null)
            {
                var pt = new PaymentTerms
                {
                    Code = code,
                    Description = req.Description.Trim(),
                    DueDays = req.DueDays,
                    EndOfMonth = req.EndOfMonth,
                    DiscountDays = req.DiscountDays,
                    DiscountPct = req.DiscountPct,
                    Active = req.Active
                };
                db.PaymentTerms.Add(pt);
                RecordChange(db, "payment_terms", code, "Insert", "due_days", "", pt.DueDays.ToString(), caller.Email);
                return pt;
            }

            existing.Description = req.Description.Trim();
            existing.DueDays = req.DueDays;
            existing.EndOfMonth = req.EndOfMonth;
            existing.DiscountDays = req.DiscountDays;
            existing.DiscountPct = req.DiscountPct;
            existing.Active = req.Active;
            existing.Version += 1;
            RecordChange(db, "payment_terms", code, "Modify", "due_days", "", existing.DueDays.ToString(), caller.Email);
            return existing;
        }, ct);
    }

    public Task DeletePaymentTermsAsync(CallerContext caller, string codeRaw, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(codeRaw, "payment_terms_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var existing = await db.PaymentTerms.FirstOrDefaultAsync(x => x.Code == code, ct)
                ?? throw new NotFoundDomainException($"Payment terms '{code}' not found.");
            db.PaymentTerms.Remove(existing);
            RecordChange(db, "payment_terms", code, "Delete", "code", code, "", caller.Email);
            return true;
        }, ct);
    }

    internal static Task<PaymentTerms?> FindPaymentTermsInTxAsync(BookDbContext db, string? code, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(code)) return Task.FromResult<PaymentTerms?>(null);
        var norm = CodeNormalizer.NormalizeCode(code, "payment_terms_code");
        return db.PaymentTerms.AsNoTracking().FirstOrDefaultAsync(x => x.Code == norm && x.Active, ct);
    }

    // ── Units of Measure ─────────────────────────────────────────────────

    public Task<List<UnitOfMeasure>> ListUnitsOfMeasureAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.UnitsOfMeasure.OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<UnitOfMeasure> UpsertUnitOfMeasureAsync(CallerContext caller, SaveUnitOfMeasureRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "uom_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var existing = await db.UnitsOfMeasure.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (existing == null)
            {
                var u = new UnitOfMeasure
                {
                    Code = code,
                    Description = req.Description.Trim(),
                    IsoCode = (req.IsoCode ?? "").Trim().ToUpperInvariant(),
                    Active = req.Active
                };
                db.UnitsOfMeasure.Add(u);
                RecordChange(db, "unit_of_measure", code, "Insert", "description", "", u.Description, caller.Email);
                return u;
            }

            existing.Description = req.Description.Trim();
            existing.IsoCode = (req.IsoCode ?? "").Trim().ToUpperInvariant();
            existing.Active = req.Active;
            existing.Version += 1;
            RecordChange(db, "unit_of_measure", code, "Modify", "description", "", existing.Description, caller.Email);
            return existing;
        }, ct);
    }

    public Task DeleteUnitOfMeasureAsync(CallerContext caller, string codeRaw, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(codeRaw, "uom_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var existing = await db.UnitsOfMeasure.FirstOrDefaultAsync(x => x.Code == code, ct)
                ?? throw new NotFoundDomainException($"Unit of measure '{code}' not found.");
            db.UnitsOfMeasure.Remove(existing);
            RecordChange(db, "unit_of_measure", code, "Delete", "code", code, "", caller.Email);
            return true;
        }, ct);
    }

    // ── Record Attachments (linked by immutable SystemId) ────────────────

    public Task<List<AttachmentSummary>> ListAttachmentsAsync(CallerContext caller, Guid recordSystemId, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.RecordAttachments
                .Where(x => x.RecordSystemId == recordSystemId)
                .OrderByDescending(x => x.UploadedAt)
                .Select(x => new AttachmentSummary(x.Id, x.SystemId, x.RecordSystemId, x.EntityType, x.FileName, x.ContentType, x.SizeBytes, x.UploadedBy, x.UploadedAt))
                .ToListAsync(ct), ct);

    public Task<AttachmentSummary> UploadAttachmentAsync(CallerContext caller, UploadAttachmentRequest req, CancellationToken ct = default)
    {
        if (req.RecordSystemId == Guid.Empty)
            throw new ValidationDomainException("RecordSystemId is required.");
        if (string.IsNullOrWhiteSpace(req.FileName))
            throw new ValidationDomainException("FileName is required.");

        byte[] bytes;
        try { bytes = Convert.FromBase64String(req.ContentBase64 ?? ""); }
        catch (FormatException) { throw new ValidationDomainException("ContentBase64 is not valid base64."); }

        if (bytes.Length == 0 || bytes.Length > 10 * 1024 * 1024)
            throw new ValidationDomainException("Attachment size must be between 1 byte and 10 MB.");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var att = new RecordAttachment
            {
                RecordSystemId = req.RecordSystemId,
                EntityType = string.IsNullOrWhiteSpace(req.EntityType) ? "Record" : req.EntityType.Trim(),
                FileName = Path.GetFileName(req.FileName.Trim()),
                ContentType = string.IsNullOrWhiteSpace(req.ContentType) ? "application/octet-stream" : req.ContentType.Trim(),
                SizeBytes = bytes.Length,
                Content = bytes,
                UploadedBy = caller.Email
            };
            db.RecordAttachments.Add(att);
            await db.SaveChangesAsync(ct);
            RecordChange(db, "record_attachment", att.SystemId.ToString(), "Insert", "file_name", "", att.FileName, caller.Email);
            return new AttachmentSummary(att.Id, att.SystemId, att.RecordSystemId, att.EntityType, att.FileName, att.ContentType, att.SizeBytes, att.UploadedBy, att.UploadedAt);
        }, ct);
    }

    public Task<RecordAttachment> GetAttachmentAsync(CallerContext caller, Guid attachmentSystemId, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.RecordAttachments.FirstOrDefaultAsync(x => x.SystemId == attachmentSystemId, ct)
            ?? throw new NotFoundDomainException($"Attachment '{attachmentSystemId}' not found."), ct);

    public Task DeleteAttachmentAsync(CallerContext caller, Guid attachmentSystemId, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var att = await db.RecordAttachments.FirstOrDefaultAsync(x => x.SystemId == attachmentSystemId, ct)
                ?? throw new NotFoundDomainException($"Attachment '{attachmentSystemId}' not found.");
            db.RecordAttachments.Remove(att);
            RecordChange(db, "record_attachment", att.SystemId.ToString(), "Delete", "file_name", att.FileName, "", caller.Email);
            return true;
        }, ct);
    }

    public static void RecordChange(BookDbContext db, string table, string key, string changeType, string field, string oldVal, string newVal, string actor)
    {
        db.ChangeLogs.Add(new ChangeLogEntry
        {
            TableName = table,
            RecordKey = key,
            ChangeType = changeType,
            FieldName = field,
            OldValue = Truncate(oldVal, 500),
            NewValue = Truncate(newVal, 500),
            Actor = actor
        });
    }

    public static void RecordDiff(BookDbContext db, string table, string key, string field, string oldVal, string newVal, string actor)
    {
        if (!string.Equals(oldVal, newVal, StringComparison.Ordinal))
            RecordChange(db, table, key, "Modify", field, oldVal, newVal, actor);
    }

    public static void EnsureWritable(CallerContext caller)
    {
        if (caller.ReadOnly)
            throw new PermissionDeniedDomainException("Read-only users cannot modify book data.");
    }

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..max];
}
