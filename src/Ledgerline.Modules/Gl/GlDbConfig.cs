using Ledgerline.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Gl;

internal static class GlDbExtensions
{
    extension(BookDbContext db)
    {
        internal DbSet<GlSetup> GlSetups => db.Set<GlSetup>();
        internal DbSet<GlAccount> GlAccounts => db.Set<GlAccount>();
        internal DbSet<Currency> Currencies => db.Set<Currency>();
        internal DbSet<ExchangeRate> ExchangeRates => db.Set<ExchangeRate>();
        internal DbSet<AccountingPeriod> AccountingPeriods => db.Set<AccountingPeriod>();
        internal DbSet<Dimension> Dimensions => db.Set<Dimension>();
        internal DbSet<DimensionValue> DimensionValues => db.Set<DimensionValue>();
        internal DbSet<DimensionSet> DimensionSets => db.Set<DimensionSet>();
        internal DbSet<DimensionSetEntry> DimensionSetEntries => db.Set<DimensionSetEntry>();
        internal DbSet<AccountDefaultDimension> AccountDefaultDimensions => db.Set<AccountDefaultDimension>();
        internal DbSet<JournalVoucher> JournalVouchers => db.Set<JournalVoucher>();
        internal DbSet<JournalVoucherLine> JournalVoucherLines => db.Set<JournalVoucherLine>();
        internal DbSet<GlSequence> GlSequences => db.Set<GlSequence>();
        internal DbSet<GlEntry> GlEntries => db.Set<GlEntry>();
        internal DbSet<GlRegister> GlRegisters => db.Set<GlRegister>();
    }
}

public sealed class GlDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<GlSetup>(b =>
        {
            b.ToTable("gl_setup", t => t.HasCheckConstraint("chk_gl_setup_singleton", "\"Id\" = 1"));
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).ValueGeneratedNever();
            b.Property(x => x.LcyCode).HasMaxLength(10).IsRequired();
            b.Property(x => x.AmountRoundingPrecision).HasPrecision(20, 6);
            b.Property(x => x.AdditionalReportingCurrency).HasMaxLength(10);
            b.Property(x => x.AcyRoundingPrecision).HasPrecision(20, 6);
            b.Property(x => x.DefaultVoucherNoSeries).HasMaxLength(20);
            b.Property(x => x.Version).IsConcurrencyToken();
        });

        modelBuilder.Entity<GlAccount>(b =>
        {
            b.ToTable("gl_account");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(20).IsRequired();
            b.Property(x => x.Name).HasMaxLength(200).IsRequired();
            b.Property(x => x.AccountType).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.IncomeBalance).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.Category).HasConversion<string>().HasMaxLength(32);
            b.Property(x => x.DebitCredit).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.SourceCurrencyPosting).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.SourceCurrencyCode).HasMaxLength(10);
            b.Property(x => x.Totaling).HasMaxLength(200);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<Currency>(b =>
        {
            b.ToTable("currency");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(10).IsRequired();
            b.Property(x => x.Name).HasMaxLength(100).IsRequired();
            b.Property(x => x.Symbol).HasMaxLength(16).IsRequired();
            b.Property(x => x.AmountRoundingPrecision).HasPrecision(20, 6);
            b.Property(x => x.UnitAmountRoundingPrecision).HasPrecision(20, 6);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<ExchangeRate>(b =>
        {
            b.ToTable("exchange_rate");
            b.HasKey(x => x.Id);
            b.Property(x => x.CurrencyCode).HasMaxLength(10).IsRequired();
            b.Property(x => x.CurrencyAmount).HasPrecision(20, 6);
            b.Property(x => x.RelationalAmount).HasPrecision(20, 6);
            b.HasIndex(x => new { x.CurrencyCode, x.StartingDate }).IsUnique();
        });

        modelBuilder.Entity<AccountingPeriod>(b =>
        {
            b.ToTable("accounting_period");
            b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(64).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.StartingDate).IsUnique();
        });

        modelBuilder.Entity<Dimension>(b =>
        {
            b.ToTable("dimension");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(20).IsRequired();
            b.Property(x => x.Name).HasMaxLength(100).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<DimensionValue>(b =>
        {
            b.ToTable("dimension_value");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(20).IsRequired();
            b.Property(x => x.Name).HasMaxLength(100).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => new { x.DimensionId, x.Code }).IsUnique();
            b.HasOne(x => x.Dimension).WithMany(d => d.Values).HasForeignKey(x => x.DimensionId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DimensionSet>(b =>
        {
            b.ToTable("dimension_set");
            b.HasKey(x => x.Id);
            b.Property(x => x.SignatureHash).HasMaxLength(64).IsRequired();
            b.HasIndex(x => x.SignatureHash).IsUnique();
        });

        modelBuilder.Entity<DimensionSetEntry>(b =>
        {
            b.ToTable("dimension_set_entry");
            b.HasKey(x => new { x.DimensionSetId, x.DimensionCode });
            b.Property(x => x.DimensionCode).HasMaxLength(20).IsRequired();
            b.Property(x => x.DimensionValueCode).HasMaxLength(20).IsRequired();
            b.HasOne(x => x.DimensionSet).WithMany(s => s.Entries).HasForeignKey(x => x.DimensionSetId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AccountDefaultDimension>(b =>
        {
            b.ToTable("account_default_dimension");
            b.HasKey(x => x.Id);
            b.Property(x => x.DimensionCode).HasMaxLength(20).IsRequired();
            b.Property(x => x.DimensionValueCode).HasMaxLength(20);
            b.Property(x => x.ValuePosting).HasConversion<string>().HasMaxLength(24);
            b.HasIndex(x => new { x.AccountId, x.DimensionCode }).IsUnique();
        });

        modelBuilder.Entity<JournalVoucher>(b =>
        {
            b.ToTable("journal_voucher");
            b.HasKey(x => x.Id);
            b.Property(x => x.VoucherNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.Description).HasMaxLength(300).IsRequired();
            b.Property(x => x.ExternalDocumentNo).HasMaxLength(64);
            b.Property(x => x.SourceCode).HasMaxLength(20).IsRequired();
            b.Property(x => x.ReasonCode).HasMaxLength(20);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.PostedBy).HasMaxLength(160);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.VoucherNo).IsUnique();
        });

        modelBuilder.Entity<JournalVoucherLine>(b =>
        {
            b.ToTable("journal_voucher_line");
            b.HasKey(x => x.Id);
            b.Property(x => x.Description).HasMaxLength(300).IsRequired();
            b.Property(x => x.Amount).HasPrecision(20, 6);
            b.Property(x => x.SourceCurrencyCode).HasMaxLength(10);
            b.Property(x => x.SourceAmount).HasPrecision(20, 6);
            b.Property(x => x.AcyAmount).HasPrecision(20, 6);
            b.HasIndex(x => new { x.VoucherId, x.LineNo }).IsUnique();
            b.HasOne(x => x.Voucher).WithMany(v => v.Lines).HasForeignKey(x => x.VoucherId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<GlSequence>(b =>
        {
            b.ToTable("gl_sequence");
            b.HasKey(x => x.Name);
            b.Property(x => x.Name).HasMaxLength(32).IsRequired();
        });

        modelBuilder.Entity<GlEntry>(b =>
        {
            b.ToTable("gl_entry");
            b.HasKey(x => x.EntryNo);
            b.Property(x => x.EntryNo).ValueGeneratedNever();
            b.Property(x => x.AccountCode).HasMaxLength(20).IsRequired();
            b.Property(x => x.DocumentNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.DocumentType).HasMaxLength(32);
            b.Property(x => x.ExternalDocumentNo).HasMaxLength(64);
            b.Property(x => x.Description).HasMaxLength(300).IsRequired();
            b.Property(x => x.Amount).HasPrecision(20, 6);
            b.Property(x => x.DebitAmount).HasPrecision(20, 6);
            b.Property(x => x.CreditAmount).HasPrecision(20, 6);
            b.Property(x => x.SourceCurrencyCode).HasMaxLength(10);
            b.Property(x => x.SourceAmount).HasPrecision(20, 6);
            b.Property(x => x.AcyAmount).HasPrecision(20, 6);
            b.Property(x => x.AcyDebitAmount).HasPrecision(20, 6);
            b.Property(x => x.AcyCreditAmount).HasPrecision(20, 6);
            b.Property(x => x.SourceCode).HasMaxLength(20).IsRequired();
            b.Property(x => x.ReasonCode).HasMaxLength(20);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.HasIndex(x => x.TransactionNo);
            b.HasIndex(x => new { x.AccountId, x.PostingDate });
            b.HasIndex(x => x.PostingDate);
            b.HasIndex(x => x.DocumentNo);
            b.HasIndex(x => x.DimensionSetId);
        });

        modelBuilder.Entity<GlRegister>(b =>
        {
            b.ToTable("gl_register");
            b.HasKey(x => x.RegisterNo);
            b.Property(x => x.RegisterNo).ValueGeneratedNever();
            b.Property(x => x.DocumentNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.SourceCode).HasMaxLength(20).IsRequired();
            b.Property(x => x.ReasonCode).HasMaxLength(20);
            b.Property(x => x.UserId).HasMaxLength(160).IsRequired();
            b.HasIndex(x => x.TransactionNo).IsUnique();
        });
    }
}

public sealed class GlImmutabilityInitializer : IBookSchemaInitializer
{
    public Task InitializeAsync(BookDbContext db, string safeSchemaName, CancellationToken ct = default)
    {
        var sql = $"""
            CREATE OR REPLACE FUNCTION "{safeSchemaName}".fn_gl_entry_immutable()
            RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'gl_entry is append-only and cannot be deleted';
                END IF;
                IF TG_OP = 'UPDATE' THEN
                    IF OLD."Reversed" = TRUE THEN
                        RAISE EXCEPTION 'gl_entry #% is already reversed and cannot be modified', OLD."EntryNo";
                    END IF;
                    IF NEW."EntryNo" <> OLD."EntryNo"
                       OR NEW."TransactionNo" <> OLD."TransactionNo"
                       OR NEW."AccountId" <> OLD."AccountId"
                       OR NEW."Amount" <> OLD."Amount"
                       OR NEW."DebitAmount" <> OLD."DebitAmount"
                       OR NEW."CreditAmount" <> OLD."CreditAmount"
                       OR NEW."PostingDate" <> OLD."PostingDate"
                       OR NEW."DocumentNo" <> OLD."DocumentNo" THEN
                        RAISE EXCEPTION 'gl_entry #% financial fields are immutable', OLD."EntryNo";
                    END IF;
                END IF;
                RETURN NEW;
            END;
            $$;

            DROP TRIGGER IF EXISTS trg_gl_entry_immutable ON "{safeSchemaName}".gl_entry;
            CREATE TRIGGER trg_gl_entry_immutable
            BEFORE UPDATE OR DELETE ON "{safeSchemaName}".gl_entry
            FOR EACH ROW EXECUTE FUNCTION "{safeSchemaName}".fn_gl_entry_immutable();

            CREATE OR REPLACE FUNCTION "{safeSchemaName}".fn_gl_register_immutable()
            RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                RAISE EXCEPTION 'gl_register is append-only and immutable';
            END;
            $$;

            DROP TRIGGER IF EXISTS trg_gl_register_immutable ON "{safeSchemaName}".gl_register;
            CREATE TRIGGER trg_gl_register_immutable
            BEFORE UPDATE OR DELETE ON "{safeSchemaName}".gl_register
            FOR EACH ROW EXECUTE FUNCTION "{safeSchemaName}".fn_gl_register_immutable();
            """;
        return db.Database.ExecuteSqlRawAsync(sql, ct);
    }
}

public sealed class GlBookSeeder : IBookDataSeeder
{
    public int Order => 20;

    public Task SeedAsync(BookDbContext db, BookSeedContext ctx, CancellationToken ct = default)
    {
        db.GlSetups.Add(new GlSetup
        {
            Id = 1,
            LcyCode = ctx.BaseCurrency,
            AmountRoundingPrecision = ctx.AmountRoundingPrecision,
            DefaultVoucherNoSeries = "JV"
        });

        db.GlSequences.AddRange(
            new GlSequence { Name = "entry_no", LastValue = 0 },
            new GlSequence { Name = "transaction_no", LastValue = 0 },
            new GlSequence { Name = "register_no", LastValue = 0 });

        var year = DateTime.UtcNow.Year;
        for (var m = 1; m <= 12; m++)
        {
            var start = new DateOnly(year, m, 1);
            var end = start.AddMonths(1).AddDays(-1);
            db.AccountingPeriods.Add(new AccountingPeriod
            {
                Name = $"{year}-{m:D2}",
                StartingDate = start,
                EndDate = end,
                NewFiscalYear = m == 1,
                Closed = false
            });
        }

        return Task.CompletedTask;
    }
}
