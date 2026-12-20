using Ledgerline.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Foundation;

internal static class FoundationDbExtensions
{
    extension(BookDbContext db)
    {
        internal DbSet<CompanyInfo> CompanyInfos => db.Set<CompanyInfo>();
        internal DbSet<NoSeries> NoSeries => db.Set<NoSeries>();
        internal DbSet<NoSeriesState> NoSeriesStates => db.Set<NoSeriesState>();
        internal DbSet<SourceCode> SourceCodes => db.Set<SourceCode>();
        internal DbSet<ReasonCode> ReasonCodes => db.Set<ReasonCode>();
        internal DbSet<ChangeLogEntry> ChangeLogs => db.Set<ChangeLogEntry>();
    }
}

public sealed class FoundationDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CompanyInfo>(b =>
        {
            b.ToTable("company_info", t => t.HasCheckConstraint("chk_company_info_singleton", "\"Id\" = 1"));
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).ValueGeneratedNever();
            b.Property(x => x.Name).HasMaxLength(200).IsRequired();
            b.Property(x => x.LocalName).HasMaxLength(200).IsRequired();
            b.Property(x => x.Address).HasMaxLength(250).IsRequired();
            b.Property(x => x.Address2).HasMaxLength(250).IsRequired();
            b.Property(x => x.City).HasMaxLength(100).IsRequired();
            b.Property(x => x.CountryCode).HasMaxLength(10).IsRequired();
            b.Property(x => x.LocalAddress).HasMaxLength(400).IsRequired();
            b.Property(x => x.VatTin).HasMaxLength(64).IsRequired();
            b.Property(x => x.Phone).HasMaxLength(64).IsRequired();
            b.Property(x => x.Email).HasMaxLength(160).IsRequired();
            b.Property(x => x.Language).HasMaxLength(10).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
        });

        modelBuilder.Entity<NoSeries>(b =>
        {
            b.ToTable("no_series");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(20).IsRequired();
            b.Property(x => x.Description).HasMaxLength(200).IsRequired();
            b.Property(x => x.Prefix).HasMaxLength(20).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<NoSeriesState>(b =>
        {
            b.ToTable("no_series_state");
            b.HasKey(x => x.NoSeriesId);
            b.HasOne(x => x.Series).WithOne().HasForeignKey<NoSeriesState>(x => x.NoSeriesId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SourceCode>(b =>
        {
            b.ToTable("source_code");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(20).IsRequired();
            b.Property(x => x.Description).HasMaxLength(200).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<ReasonCode>(b =>
        {
            b.ToTable("reason_code");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(20).IsRequired();
            b.Property(x => x.Description).HasMaxLength(200).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<ChangeLogEntry>(b =>
        {
            b.ToTable("change_log_entry");
            b.HasKey(x => x.Id);
            b.Property(x => x.TableName).HasMaxLength(64).IsRequired();
            b.Property(x => x.RecordKey).HasMaxLength(64).IsRequired();
            b.Property(x => x.ChangeType).HasMaxLength(24).IsRequired();
            b.Property(x => x.FieldName).HasMaxLength(64).IsRequired();
            b.Property(x => x.OldValue).HasMaxLength(500).IsRequired();
            b.Property(x => x.NewValue).HasMaxLength(500).IsRequired();
            b.Property(x => x.Actor).HasMaxLength(160).IsRequired();
            b.HasIndex(x => x.CreatedAt);
            b.HasIndex(x => new { x.TableName, x.RecordKey });
        });
    }
}

public sealed class FoundationBookSeeder : IBookDataSeeder
{
    public int Order => 10;

    public async Task SeedAsync(BookDbContext db, BookSeedContext ctx, CancellationToken ct = default)
    {
        db.CompanyInfos.Add(new CompanyInfo
        {
            Id = 1,
            Name = ctx.Name,
            LocalName = ctx.LocalName,
            LocalAddress = ctx.LocalAddress,
            VatTin = ctx.VatTin,
            CountryCode = ctx.CountryCode,
            Language = "en"
        });

        var jvSeries = new NoSeries
        {
            Code = "JV",
            Description = "General Journal Vouchers",
            Prefix = "JV-",
            PadLength = 5,
            IncrementBy = 1,
            ManualAllowed = true,
            DefaultNos = true,
            Active = true
        };
        db.NoSeries.Add(jvSeries);
        await db.SaveChangesAsync(ct);
        db.NoSeriesStates.Add(new NoSeriesState { NoSeriesId = jvSeries.Id, LastNumberUsed = 0 });

        db.SourceCodes.AddRange(
            new SourceCode { Code = "GENJNL", Description = "General Journal", SystemCode = true },
            new SourceCode { Code = "REVERSAL", Description = "G/L Reversal", SystemCode = true },
            new SourceCode { Code = "CLSINCOME", Description = "Close Income Statement", SystemCode = true },
            new SourceCode { Code = "EXCHADJ", Description = "Exchange Rate Adjustment", SystemCode = true });

        db.ReasonCodes.AddRange(
            new ReasonCode { Code = "CORR", Description = "Posting Correction" },
            new ReasonCode { Code = "CLOSING", Description = "Year-End Closing" });

        db.ChangeLogs.Add(new ChangeLogEntry
        {
            TableName = "book",
            RecordKey = ctx.Slug,
            ChangeType = "Insert",
            FieldName = "schema",
            OldValue = "",
            NewValue = ctx.SchemaName,
            Actor = ctx.ActorEmail
        });
    }
}
