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
    int ExpectedVersion);

public sealed record SaveNoSeriesRequest(
    string Code,
    string Description,
    string Prefix,
    int PadLength,
    int IncrementBy,
    bool ManualAllowed,
    bool DefaultNos,
    bool Active);

public sealed class FoundationService(IBookContextFactory factory)
{
    public Task<CompanyInfo> GetCompanyInfoAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.CompanyInfos.FirstOrDefaultAsync(x => x.Id == 1, ct)
            ?? throw new NotFoundDomainException("Company information is not initialized."), ct);

    public Task<CompanyInfo> UpdateCompanyInfoAsync(CallerContext caller, UpdateCompanyInfoRequest req, CancellationToken ct = default)
    {
        EnsureWritable(caller);
        if (string.IsNullOrWhiteSpace(req.Name))
            throw new ValidationDomainException("Company name is required.");

        return factory.WriteBookAsync(caller.BookSchema, lockBook: false, async db =>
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
        EnsureWritable(caller);
        var code = CodeNormalizer.NormalizeCode(req.Code, "no_series_code");
        if (req.PadLength is < 1 or > 12)
            throw new ValidationDomainException("Pad length must be between 1 and 12.");
        if (req.IncrementBy <= 0)
            throw new ValidationDomainException("Increment must be > 0.");

        return factory.WriteBookAsync(caller.BookSchema, lockBook: false, async db =>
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

        var state = await db.NoSeriesStates
            .FromSqlRaw($"SELECT * FROM \"{db.SchemaName}\".no_series_state WHERE \"NoSeriesId\" = {{0}} FOR UPDATE", series.Id)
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
        EnsureWritable(caller);
        var code = CodeNormalizer.NormalizeCode(codeRaw, "source_code");
        return factory.WriteBookAsync(caller.BookSchema, lockBook: false, async db =>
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
        EnsureWritable(caller);
        var code = CodeNormalizer.NormalizeCode(codeRaw, "source_code");
        return factory.WriteBookAsync(caller.BookSchema, lockBook: false, async db =>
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
        EnsureWritable(caller);
        var code = CodeNormalizer.NormalizeCode(codeRaw, "reason_code");
        return factory.WriteBookAsync(caller.BookSchema, lockBook: false, async db =>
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
        EnsureWritable(caller);
        var code = CodeNormalizer.NormalizeCode(codeRaw, "reason_code");
        return factory.WriteBookAsync(caller.BookSchema, lockBook: false, async db =>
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
