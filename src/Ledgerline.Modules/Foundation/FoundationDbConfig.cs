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
        internal DbSet<PaymentTerms> PaymentTerms => db.Set<PaymentTerms>();
        internal DbSet<UnitOfMeasure> UnitsOfMeasure => db.Set<UnitOfMeasure>();
        internal DbSet<RecordAttachment> RecordAttachments => db.Set<RecordAttachment>();
    }
}

public sealed class FoundationDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CompanyInfo>(b =>
        {
            b.ToTable("fnd_company_info", t => t.HasCheckConstraint("chk_company_info_singleton", "\"Id\" = 1"));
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
            b.ToTable("fnd_no_series");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(20).IsRequired();
            b.Property(x => x.Description).HasMaxLength(200).IsRequired();
            b.Property(x => x.Prefix).HasMaxLength(20).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<NoSeriesState>(b =>
        {
            b.ToTable("fnd_no_series_state");
            b.HasKey(x => x.NoSeriesId);
            b.HasOne(x => x.Series).WithOne().HasForeignKey<NoSeriesState>(x => x.NoSeriesId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SourceCode>(b =>
        {
            b.ToTable("fnd_source_code");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(20).IsRequired();
            b.Property(x => x.Description).HasMaxLength(200).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<ReasonCode>(b =>
        {
            b.ToTable("fnd_reason_code");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(20).IsRequired();
            b.Property(x => x.Description).HasMaxLength(200).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<ChangeLogEntry>(b =>
        {
            b.ToTable("fnd_change_log_entry");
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

        modelBuilder.Entity<PaymentTerms>(b =>
        {
            b.ToTable("fnd_payment_terms");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(20).IsRequired();
            b.Property(x => x.Description).HasMaxLength(200).IsRequired();
            b.Property(x => x.DiscountPct).HasPrecision(9, 4);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<UnitOfMeasure>(b =>
        {
            b.ToTable("fnd_unit_of_measure");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(20).IsRequired();
            b.Property(x => x.Description).HasMaxLength(200).IsRequired();
            b.Property(x => x.IsoCode).HasMaxLength(16).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<RecordAttachment>(b =>
        {
            b.ToTable("fnd_record_attachment");
            b.HasKey(x => x.Id);
            b.Property(x => x.EntityType).HasMaxLength(64).IsRequired();
            b.Property(x => x.FileName).HasMaxLength(260).IsRequired();
            b.Property(x => x.ContentType).HasMaxLength(128).IsRequired();
            b.Property(x => x.UploadedBy).HasMaxLength(160).IsRequired();
            b.HasIndex(x => x.RecordSystemId);
            b.HasIndex(x => new { x.EntityType, x.RecordSystemId });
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
            new SourceCode { Code = "EXCHADJ", Description = "Exchange Rate Adjustment", SystemCode = true },
            new SourceCode { Code = "RECURRING", Description = "Recurring Journal", SystemCode = true });

        db.ReasonCodes.AddRange(
            new ReasonCode { Code = "CORR", Description = "Posting Correction" },
            new ReasonCode { Code = "CLOSING", Description = "Year-End Closing" });

        db.PaymentTerms.AddRange(
            new PaymentTerms { Code = "COD", Description = "Cash on Delivery", DueDays = 0, EndOfMonth = false, DiscountDays = 0, DiscountPct = 0m, Active = true },
            new PaymentTerms { Code = "NET15", Description = "Net 15 Days", DueDays = 15, EndOfMonth = false, DiscountDays = 0, DiscountPct = 0m, Active = true },
            new PaymentTerms { Code = "NET30", Description = "Net 30 Days", DueDays = 30, EndOfMonth = false, DiscountDays = 0, DiscountPct = 0m, Active = true },
            new PaymentTerms { Code = "NET60", Description = "Net 60 Days", DueDays = 60, EndOfMonth = false, DiscountDays = 0, DiscountPct = 0m, Active = true },
            new PaymentTerms { Code = "2_10N30", Description = "2% 10 Days, Net 30", DueDays = 30, EndOfMonth = false, DiscountDays = 10, DiscountPct = 2m, Active = true },
            new PaymentTerms { Code = "EOM30", Description = "End of Month + 30 Days", DueDays = 30, EndOfMonth = true, DiscountDays = 0, DiscountPct = 0m, Active = true });

        db.UnitsOfMeasure.AddRange(
            new UnitOfMeasure { Code = "PCS", Description = "Pieces", IsoCode = "H87", Active = true },
            new UnitOfMeasure { Code = "BOX", Description = "Box", IsoCode = "BX", Active = true },
            new UnitOfMeasure { Code = "KG", Description = "Kilogram", IsoCode = "KGM", Active = true },
            new UnitOfMeasure { Code = "L", Description = "Liter", IsoCode = "LTR", Active = true },
            new UnitOfMeasure { Code = "HR", Description = "Hour", IsoCode = "HUR", Active = true },
            new UnitOfMeasure { Code = "DAY", Description = "Day", IsoCode = "DAY", Active = true });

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
