using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Foundation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using System.Text.Json.Serialization;

namespace Ledgerline.Modules.Gl;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DeferralStart
{
    PostingMonth = 0,
    NextMonth = 1
}

/// <summary>BC-style Deferral Template for spreading income or expense across monthly periods.</summary>
public sealed class DeferralTemplate : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public int DeferralAccountId { get; set; }
    public int Periods { get; set; } = 12;
    public DeferralStart Start { get; set; } = DeferralStart.PostingMonth;
    public int Version { get; set; } = 1;
}

/// <summary>Posted deferral schedule tied to a source document line with monthly recognition installments.</summary>
public sealed class DeferralSchedule : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string ScheduleNo { get; set; } = "";
    public string SourceDocNo { get; set; } = "";
    public string TemplateCode { get; set; } = "";
    public int DeferralAccountId { get; set; }
    public int AccountId { get; set; }
    public DateOnly PostingDate { get; set; }
    public DateOnly StartDate { get; set; }
    /// <summary>Signed LCY amount moved to deferral account (positive = expense/debit, negative = revenue/credit).</summary>
    public decimal Amount { get; set; }
    public string Description { get; set; } = "";
    public bool Reversed { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; } = 1;
    public List<DeferralScheduleLine> Lines { get; set; } = [];
}

public sealed class DeferralScheduleLine
{
    public int Id { get; set; }
    public int DeferralScheduleId { get; set; }
    public int PeriodNo { get; set; }
    public DateOnly PeriodDate { get; set; }
    public decimal Amount { get; set; }
    public bool Posted { get; set; }
    public string? GlDocNo { get; set; }
    public DeferralSchedule? Schedule { get; set; }
}

public static class GlDeferralDbExtensions
{
    extension(BookDbContext db)
    {
        public DbSet<DeferralTemplate> DeferralTemplates => db.Set<DeferralTemplate>();
        public DbSet<DeferralSchedule> DeferralSchedules => db.Set<DeferralSchedule>();
        public DbSet<DeferralScheduleLine> DeferralScheduleLines => db.Set<DeferralScheduleLine>();
    }
}

public sealed class GlDeferralDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<DeferralTemplate>(b =>
        {
            b.ToTable("gl_deferral_template");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Description).HasMaxLength(200).IsRequired();
            b.Property(x => x.Start).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
            b.HasOne<GlAccount>().WithMany().HasForeignKey(x => x.DeferralAccountId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<DeferralSchedule>(b =>
        {
            b.ToTable("gl_deferral_schedule");
            b.HasKey(x => x.Id);
            b.Property(x => x.ScheduleNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.SourceDocNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.TemplateCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.Amount).HasPrecision(20, 4);
            b.Property(x => x.Description).HasMaxLength(300).IsRequired();
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.ScheduleNo).IsUnique();
        });

        modelBuilder.Entity<DeferralScheduleLine>(b =>
        {
            b.ToTable("gl_deferral_schedule_line");
            b.HasKey(x => x.Id);
            b.Property(x => x.Amount).HasPrecision(20, 4);
            b.Property(x => x.GlDocNo).HasMaxLength(64);
            b.HasIndex(x => new { x.DeferralScheduleId, x.PeriodNo }).IsUnique();
            b.HasOne(x => x.Schedule).WithMany(s => s.Lines).HasForeignKey(x => x.DeferralScheduleId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

public sealed record UpsertDeferralTemplateRequest(
    string Code,
    string Description,
    int DeferralAccountId,
    int Periods = 12,
    DeferralStart Start = DeferralStart.PostingMonth);

public sealed record CreateDeferralScheduleRequest(
    string TemplateCode,
    int AccountId,
    DateOnly PostingDate,
    decimal Amount,
    string SourceDocNo = "",
    DateOnly? StartDateOverride = null,
    int? PeriodsOverride = null,
    string Description = "",
    bool PostInitialTransfer = true);

public sealed class GlDeferralService(IBookContextFactory factory)
{
    public Task<List<DeferralTemplate>> ListTemplatesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.DeferralTemplates.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<DeferralTemplate> UpsertTemplateAsync(CallerContext caller, UpsertDeferralTemplateRequest req, CancellationToken ct = default)
    {
        var code = (req.Code ?? "").Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(code)) throw new ValidationDomainException("Template code is required.");
        if (req.Periods is < 1 or > 120) throw new ValidationDomainException("Periods must be between 1 and 120.");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.DeferralTemplates.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null) { row = new DeferralTemplate { Code = code }; db.DeferralTemplates.Add(row); }
            row.Description = req.Description.Trim();
            row.DeferralAccountId = req.DeferralAccountId;
            row.Periods = req.Periods;
            row.Start = req.Start;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteTemplateAsync(CallerContext caller, string codeRaw, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(codeRaw, "deferral_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var tpl = await db.DeferralTemplates.FirstOrDefaultAsync(x => x.Code == code, ct)
                ?? throw new NotFoundDomainException($"Deferral template '{code}' not found.");
            var inUse = await db.DeferralSchedules.AnyAsync(s => s.TemplateCode == code, ct);
            if (inUse)
                throw new ConflictDomainException($"Deferral template '{code}' is referenced by existing schedules.");
            db.DeferralTemplates.Remove(tpl);
            return true;
        }, ct);
    }

    public Task<List<DeferralSchedule>> ListSchedulesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.DeferralSchedules.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.PeriodNo))
                .OrderByDescending(x => x.PostingDate).ThenByDescending(x => x.Id).ToListAsync(ct), ct);

    public Task<DeferralSchedule> CreateScheduleAsync(CallerContext caller, CreateDeferralScheduleRequest req, CancellationToken ct = default)
    {
        if (req.Amount == 0m) throw new ValidationDomainException("Deferral amount must be non-zero.");
        var tmplCode = (req.TemplateCode ?? "").Trim().ToUpperInvariant();

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var tmpl = await db.DeferralTemplates.AsNoTracking().FirstOrDefaultAsync(x => x.Code == tmplCode, ct)
                ?? throw new NotFoundDomainException($"Deferral template '{tmplCode}' not found.");

            var periods = req.PeriodsOverride ?? tmpl.Periods;
            if (periods is < 1 or > 120) throw new ValidationDomainException("Periods must be between 1 and 120.");

            var startDate = req.StartDateOverride ?? (tmpl.Start == DeferralStart.NextMonth
                ? new DateOnly(req.PostingDate.Year, req.PostingDate.Month, 1).AddMonths(1)
                : req.PostingDate);

            var schedNo = await FoundationService.AllocateNextNoAsync(db, "DEF", req.PostingDate, ct);
            var totalAmt = Math.Round(req.Amount, 2, MidpointRounding.ToEven);

            if (req.PostInitialTransfer)
            {
                var desc = string.IsNullOrWhiteSpace(req.Description) ? $"Deferral transfer {schedNo}" : req.Description.Trim();
                await GlPostingEngine.PostEntriesAsync(db, caller,
                [
                    new PostingLineInput(10, tmpl.DeferralAccountId, req.PostingDate, req.PostingDate, schedNo, totalAmt, desc, SourceCode: "DEFERRAL"),
                    new PostingLineInput(20, req.AccountId, req.PostingDate, req.PostingDate, schedNo, -totalAmt, desc, SourceCode: "DEFERRAL")
                ], ct);
            }

            var sched = new DeferralSchedule
            {
                ScheduleNo = schedNo,
                SourceDocNo = string.IsNullOrWhiteSpace(req.SourceDocNo) ? schedNo : req.SourceDocNo.Trim(),
                TemplateCode = tmpl.Code,
                DeferralAccountId = tmpl.DeferralAccountId,
                AccountId = req.AccountId,
                PostingDate = req.PostingDate,
                StartDate = startDate,
                Amount = totalAmt,
                Description = req.Description.Trim(),
                CreatedBy = caller.Email
            };

            var perPeriod = Math.Round(totalAmt / periods, 2, MidpointRounding.ToEven);
            decimal allocated = 0m;
            for (int i = 0; i < periods; i++)
            {
                var amt = i == periods - 1
                    ? Math.Round(totalAmt - allocated, 2, MidpointRounding.ToEven)
                    : perPeriod;
                allocated += amt;
                var dt = i == 0
                    ? startDate
                    : new DateOnly(startDate.Year, startDate.Month, 1).AddMonths(i);
                sched.Lines.Add(new DeferralScheduleLine
                {
                    PeriodNo = i + 1,
                    PeriodDate = dt,
                    Amount = amt,
                    Posted = false
                });
            }

            db.DeferralSchedules.Add(sched);
            await db.SaveChangesAsync(ct);
            return sched;
        }, ct);
    }

    public Task<int> PostDueInstallmentsAsync(CallerContext caller, DateOnly throughDate, int? scheduleId = null, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var q = db.DeferralSchedules.Include(x => x.Lines).Where(x => !x.Reversed);
            if (scheduleId.HasValue) q = q.Where(x => x.Id == scheduleId.Value);
            var schedules = await q.ToListAsync(ct);

            int postedCount = 0;
            foreach (var s in schedules)
            {
                foreach (var l in s.Lines.OrderBy(x => x.PeriodNo).Where(x => !x.Posted && x.PeriodDate <= throughDate && x.Amount != 0m))
                {
                    var docNo = $"{s.ScheduleNo}-P{l.PeriodNo:D2}";
                    var desc = $"Deferral recognition {s.ScheduleNo} ({l.PeriodNo}/{s.Lines.Count})";
                    await GlPostingEngine.PostEntriesAsync(db, caller,
                    [
                        new PostingLineInput(10, s.AccountId, l.PeriodDate, l.PeriodDate, docNo, l.Amount, desc, SourceCode: "DEFERRAL"),
                        new PostingLineInput(20, s.DeferralAccountId, l.PeriodDate, l.PeriodDate, docNo, -l.Amount, desc, SourceCode: "DEFERRAL")
                    ], ct);
                    l.Posted = true;
                    l.GlDocNo = docNo;
                    postedCount++;
                }
            }
            await db.SaveChangesAsync(ct);
            return postedCount;
        }, ct);
    }
}

public static class GlDeferralEndpoints
{
    public static RouteGroupBuilder MapGlDeferralEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var grp = bookGroup.MapGroup("/gl/deferrals").WithTags("General Ledger");

        grp.MapGet("/templates", async (HttpContext ctx, string bookSlug, GlDeferralService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListTemplatesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        grp.MapPost("/templates", async (HttpContext ctx, string bookSlug, UpsertDeferralTemplateRequest req, GlDeferralService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertTemplateAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        grp.MapDelete("/templates/{code}", async (HttpContext ctx, string bookSlug, string code, GlDeferralService svc, CancellationToken ct) =>
        {
            await svc.DeleteTemplateAsync(await resolveCaller(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });

        grp.MapGet("/schedules", async (HttpContext ctx, string bookSlug, GlDeferralService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListSchedulesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        grp.MapPost("/schedules", async (HttpContext ctx, string bookSlug, CreateDeferralScheduleRequest req, GlDeferralService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateScheduleAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        grp.MapPost("/post-due", async (HttpContext ctx, string bookSlug, DateOnly throughDate, int? scheduleId, GlDeferralService svc, CancellationToken ct) =>
            Results.Ok(new { posted = await svc.PostDueInstallmentsAsync(await resolveCaller(ctx, bookSlug, ct), throughDate, scheduleId, ct) }));

        return bookGroup;
    }
}
