using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using System.Text.Json.Serialization;

namespace Ledgerline.Modules.Sales;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FinanceChargeMemoStatus { Draft = 0, Issued = 1, Cancelled = 2 }

public sealed class CustomerPriceGroup : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public bool PricesIncludeVat { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class CustomerDiscountGroup : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public int Version { get; set; } = 1;
}

public sealed class SalesInvoiceDiscount : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string CurrencyCode { get; set; } = "";
    public decimal MinimumAmount { get; set; }
    public decimal DiscountPct { get; set; }
    public decimal ServiceCharge { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class RecurringSalesLine : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public int? DefaultCustomerId { get; set; }
    public int Version { get; set; } = 1;
    public List<RecurringSalesLineItem> Items { get; set; } = [];
}

public sealed class RecurringSalesLineItem
{
    public int Id { get; set; }
    public int RecurringSalesLineId { get; set; }
    public int LineNo { get; set; }
    public int? ItemId { get; set; }
    public int? GlAccountId { get; set; }
    public string Description { get; set; } = "";
    public decimal Quantity { get; set; } = 1m;
    public decimal UnitPrice { get; set; }
    public RecurringSalesLine? RecurringSalesLine { get; set; }
}

public sealed class FinanceChargeTerm : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public decimal InterestRatePct { get; set; }
    public int InterestPeriodDays { get; set; } = 30;
    public int GracePeriodDays { get; set; } = 5;
    public decimal AdditionalFee { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class FinanceChargeMemo : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string MemoNo { get; set; } = "";
    public int CustomerId { get; set; }
    public string TermCode { get; set; } = "";
    public DateOnly DocumentDate { get; set; }
    public DateOnly DueDate { get; set; }
    public decimal InterestAmount { get; set; }
    public decimal AdditionalFee { get; set; }
    public decimal TotalAmount { get; set; }
    public FinanceChargeMemoStatus Status { get; set; } = FinanceChargeMemoStatus.Draft;
    public int? PostedTransactionNo { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; } = 1;
}

public static class SalesPartnerAndArDbExtensions
{
    extension(BookDbContext db)
    {
        public DbSet<CustomerPriceGroup> CustomerPriceGroups => db.Set<CustomerPriceGroup>();
        public DbSet<CustomerDiscountGroup> CustomerDiscountGroups => db.Set<CustomerDiscountGroup>();
        public DbSet<SalesInvoiceDiscount> SalesInvoiceDiscounts => db.Set<SalesInvoiceDiscount>();
        public DbSet<RecurringSalesLine> RecurringSalesLines => db.Set<RecurringSalesLine>();
        public DbSet<RecurringSalesLineItem> RecurringSalesLineItems => db.Set<RecurringSalesLineItem>();
        public DbSet<FinanceChargeTerm> FinanceChargeTerms => db.Set<FinanceChargeTerm>();
        public DbSet<FinanceChargeMemo> FinanceChargeMemos => db.Set<FinanceChargeMemo>();
    }
}

public sealed class SalesPartnerAndArDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CustomerPriceGroup>(b =>
        {
            b.ToTable("sales_customer_price_group");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Description).HasMaxLength(200);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<CustomerDiscountGroup>(b =>
        {
            b.ToTable("sales_customer_disc_group");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Description).HasMaxLength(200);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<SalesInvoiceDiscount>(b =>
        {
            b.ToTable("sales_invoice_discount");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.CurrencyCode).HasMaxLength(10);
            b.Property(x => x.MinimumAmount).HasPrecision(18, 2);
            b.Property(x => x.DiscountPct).HasPrecision(9, 4);
            b.Property(x => x.ServiceCharge).HasPrecision(18, 2);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => new { x.Code, x.CurrencyCode, x.MinimumAmount }).IsUnique();
        });

        modelBuilder.Entity<RecurringSalesLine>(b =>
        {
            b.ToTable("sales_recurring_line");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Description).HasMaxLength(200);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
            b.HasMany(x => x.Items).WithOne(i => i.RecurringSalesLine).HasForeignKey(i => i.RecurringSalesLineId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RecurringSalesLineItem>(b =>
        {
            b.ToTable("sales_recurring_line_item");
            b.HasKey(x => x.Id);
            b.Property(x => x.Description).HasMaxLength(240);
            b.Property(x => x.Quantity).HasPrecision(18, 4);
            b.Property(x => x.UnitPrice).HasPrecision(18, 4);
        });

        modelBuilder.Entity<FinanceChargeTerm>(b =>
        {
            b.ToTable("sales_finance_charge_term");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Description).HasMaxLength(200);
            b.Property(x => x.InterestRatePct).HasPrecision(9, 4);
            b.Property(x => x.AdditionalFee).HasPrecision(18, 2);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<FinanceChargeMemo>(b =>
        {
            b.ToTable("sales_finance_charge_memo");
            b.HasKey(x => x.Id);
            b.Property(x => x.MemoNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.TermCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.InterestAmount).HasPrecision(18, 2);
            b.Property(x => x.AdditionalFee).HasPrecision(18, 2);
            b.Property(x => x.TotalAmount).HasPrecision(18, 2);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.CreatedBy).HasMaxLength(160);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.MemoNo).IsUnique();
        });
    }
}

public sealed record UpsertCustomerPriceGroupRequest(string Code, string Description, bool PricesIncludeVat = false);
public sealed record UpsertCustomerDiscGroupRequest(string Code, string Description);
public sealed record UpsertSalesInvoiceDiscountRequest(string Code, string CurrencyCode, decimal MinimumAmount, decimal DiscountPct, decimal ServiceCharge = 0m);
public sealed record RecurringSalesItemInput(int? ItemId, int? GlAccountId, string Description, decimal Quantity, decimal UnitPrice);
public sealed record UpsertRecurringSalesLineRequest(string Code, string Description, int? DefaultCustomerId = null, List<RecurringSalesItemInput>? Items = null);
public sealed record UpsertFinanceChargeTermRequest(string Code, string Description, decimal InterestRatePct, int InterestPeriodDays = 30, int GracePeriodDays = 5, decimal AdditionalFee = 0m);
public sealed record CreateFinanceChargeMemoRequest(int CustomerId, string TermCode, DateOnly DocumentDate, DateOnly DueDate);
public sealed record IssueFinanceChargeMemoRequest(DateOnly PostingDate, int InterestIncomeAccountId);
public sealed record CustomerStatementLine(DateOnly PostingDate, string DocumentType, string DocumentNo, string Description, decimal Amount, decimal RemainingAmount, decimal RunningBalance);
public sealed record CustomerStatementReport(int CustomerId, string CustomerNo, string CustomerName, DateOnly FromDate, DateOnly ToDate, decimal OpeningBalance, decimal ClosingBalance, List<CustomerStatementLine> Lines);

public sealed class SalesPartnerAndArService(IBookContextFactory factory)
{
    public Task<List<CustomerPriceGroup>> ListPriceGroupsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.CustomerPriceGroups.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<CustomerPriceGroup> UpsertPriceGroupAsync(CallerContext caller, UpsertCustomerPriceGroupRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "price_group_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.CustomerPriceGroups.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null) { row = new CustomerPriceGroup { Code = code }; db.CustomerPriceGroups.Add(row); }
            row.Description = req.Description.Trim();
            row.PricesIncludeVat = req.PricesIncludeVat;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeletePriceGroupAsync(CallerContext caller, string codeRaw, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(codeRaw, "price_group_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.CustomerPriceGroups.FirstOrDefaultAsync(x => x.Code == code, ct)
                ?? throw new NotFoundDomainException($"Customer price group '{code}' not found.");
            db.CustomerPriceGroups.Remove(row);
            return true;
        }, ct);
    }

    public Task<List<CustomerDiscountGroup>> ListDiscGroupsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.CustomerDiscountGroups.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<CustomerDiscountGroup> UpsertDiscGroupAsync(CallerContext caller, UpsertCustomerDiscGroupRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "disc_group_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.CustomerDiscountGroups.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null) { row = new CustomerDiscountGroup { Code = code }; db.CustomerDiscountGroups.Add(row); }
            row.Description = req.Description.Trim();
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteDiscGroupAsync(CallerContext caller, string codeRaw, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(codeRaw, "disc_group_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.CustomerDiscountGroups.FirstOrDefaultAsync(x => x.Code == code, ct)
                ?? throw new NotFoundDomainException($"Customer discount group '{code}' not found.");
            db.CustomerDiscountGroups.Remove(row);
            return true;
        }, ct);
    }

    public Task<List<SalesInvoiceDiscount>> ListInvoiceDiscountsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.SalesInvoiceDiscounts.AsNoTracking().OrderBy(x => x.Code).ThenBy(x => x.MinimumAmount).ToListAsync(ct), ct);

    public Task<SalesInvoiceDiscount> UpsertInvoiceDiscountAsync(CallerContext caller, UpsertSalesInvoiceDiscountRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "inv_disc_code");
        var ccy = string.IsNullOrWhiteSpace(req.CurrencyCode) ? "" : req.CurrencyCode.Trim().ToUpperInvariant();
        var minAmt = Math.Round(req.MinimumAmount, 2, MidpointRounding.ToEven);
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.SalesInvoiceDiscounts.FirstOrDefaultAsync(x => x.Code == code && x.CurrencyCode == ccy && x.MinimumAmount == minAmt, ct);
            if (row == null) { row = new SalesInvoiceDiscount { Code = code, CurrencyCode = ccy, MinimumAmount = minAmt }; db.SalesInvoiceDiscounts.Add(row); }
            row.DiscountPct = req.DiscountPct;
            row.ServiceCharge = Math.Round(req.ServiceCharge, 2, MidpointRounding.ToEven);
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteInvoiceDiscountAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.SalesInvoiceDiscounts.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Sales invoice discount #{id} not found.");
            db.SalesInvoiceDiscounts.Remove(row);
            return true;
        }, ct);
    }

    public Task<List<RecurringSalesLine>> ListRecurringLinesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.RecurringSalesLines.AsNoTracking().Include(x => x.Items.OrderBy(i => i.LineNo)).OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<RecurringSalesLine> UpsertRecurringLineAsync(CallerContext caller, UpsertRecurringSalesLineRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "recurring_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.RecurringSalesLines.Include(x => x.Items).FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null) { row = new RecurringSalesLine { Code = code }; db.RecurringSalesLines.Add(row); }
            else { db.RecurringSalesLineItems.RemoveRange(row.Items); row.Items.Clear(); }
            row.Description = req.Description.Trim();
            row.DefaultCustomerId = req.DefaultCustomerId;
            row.Version++;
            var ln = 10;
            foreach (var it in req.Items ?? [])
            {
                row.Items.Add(new RecurringSalesLineItem
                {
                    LineNo = ln,
                    ItemId = it.ItemId,
                    GlAccountId = it.GlAccountId,
                    Description = it.Description.Trim(),
                    Quantity = it.Quantity,
                    UnitPrice = it.UnitPrice
                });
                ln += 10;
            }
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteRecurringLineAsync(CallerContext caller, string codeRaw, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(codeRaw, "recurring_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.RecurringSalesLines.FirstOrDefaultAsync(x => x.Code == code, ct)
                ?? throw new NotFoundDomainException($"Recurring sales line '{code}' not found.");
            db.RecurringSalesLines.Remove(row);
            return true;
        }, ct);
    }

    public Task<List<FinanceChargeTerm>> ListFinanceChargeTermsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.FinanceChargeTerms.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<FinanceChargeTerm> UpsertFinanceChargeTermAsync(CallerContext caller, UpsertFinanceChargeTermRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "fin_charge_term_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.FinanceChargeTerms.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null) { row = new FinanceChargeTerm { Code = code }; db.FinanceChargeTerms.Add(row); }
            row.Description = req.Description.Trim();
            row.InterestRatePct = req.InterestRatePct;
            row.InterestPeriodDays = Math.Max(1, req.InterestPeriodDays);
            row.GracePeriodDays = Math.Max(0, req.GracePeriodDays);
            row.AdditionalFee = Math.Round(req.AdditionalFee, 2, MidpointRounding.ToEven);
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteFinanceChargeTermAsync(CallerContext caller, string codeRaw, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(codeRaw, "fin_charge_term_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.FinanceChargeTerms.FirstOrDefaultAsync(x => x.Code == code, ct)
                ?? throw new NotFoundDomainException($"Finance charge term '{code}' not found.");
            db.FinanceChargeTerms.Remove(row);
            return true;
        }, ct);
    }

    public Task<List<FinanceChargeMemo>> ListFinanceChargeMemosAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.FinanceChargeMemos.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(ct), ct);

    public Task<FinanceChargeMemo> CreateFinanceChargeMemoAsync(CallerContext caller, CreateFinanceChargeMemoRequest req, CancellationToken ct = default)
    {
        var termCode = CodeNormalizer.NormalizeCode(req.TermCode, "fin_charge_term_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var term = await db.FinanceChargeTerms.AsNoTracking().FirstOrDefaultAsync(x => x.Code == termCode, ct)
                ?? throw new NotFoundDomainException($"Finance charge term '{termCode}' not found.");
            var overdueEntries = await db.CustLedgerEntries.AsNoTracking()
                .Where(e => e.CustomerId == req.CustomerId && e.Open && !e.Reversed && e.RemainingAmount > 0m && e.DueDate.HasValue)
                .ToListAsync(ct);

            decimal interest = 0m;
            foreach (var e in overdueEntries)
            {
                var daysLate = req.DocumentDate.DayNumber - e.DueDate!.Value.DayNumber;
                if (daysLate <= term.GracePeriodDays) continue;
                interest += e.RemainingAmount * (term.InterestRatePct / 100m) * ((decimal)daysLate / term.InterestPeriodDays);
            }
            interest = Math.Round(interest, 2, MidpointRounding.ToEven);
            var total = interest + term.AdditionalFee;
            if (total <= 0m) throw new ValidationDomainException("No overdue receivables qualify for finance charges.");

            var memoNo = $"FCM-{req.DocumentDate:yyyyMMdd}-{await db.FinanceChargeMemos.CountAsync(ct) + 1:D4}";
            var memo = new FinanceChargeMemo
            {
                MemoNo = memoNo,
                CustomerId = req.CustomerId,
                TermCode = termCode,
                DocumentDate = req.DocumentDate,
                DueDate = req.DueDate,
                InterestAmount = interest,
                AdditionalFee = term.AdditionalFee,
                TotalAmount = total,
                Status = FinanceChargeMemoStatus.Draft,
                CreatedBy = caller.Email
            };
            db.FinanceChargeMemos.Add(memo);
            await db.SaveChangesAsync(ct);
            return memo;
        }, ct);
    }

    public Task<FinanceChargeMemo> IssueFinanceChargeMemoAsync(CallerContext caller, int id, IssueFinanceChargeMemoRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var memo = await db.FinanceChargeMemos.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Finance charge memo #{id} not found.");
            if (memo.Status != FinanceChargeMemoStatus.Draft)
                throw new ConflictDomainException($"Finance charge memo '{memo.MemoNo}' is already {memo.Status}.");

            var cust = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == memo.CustomerId, ct)
                ?? throw new NotFoundDomainException($"Customer #{memo.CustomerId} not found.");
            var pg = await db.CustomerPostingGroups.AsNoTracking().FirstOrDefaultAsync(p => p.Code == cust.PostingGroupCode, ct)
                ?? throw new NotFoundDomainException($"Customer posting group '{cust.PostingGroupCode}' not found.");

            var posted = await GlPostingEngine.PostEntriesAsync(db, caller, [
                new(10, pg.ReceivablesAccountId, req.PostingDate, memo.DocumentDate, memo.MemoNo, memo.TotalAmount, $"Finance Charge {memo.MemoNo}", SourceCode: "SALES", SystemCreated: true),
                new(20, req.InterestIncomeAccountId, req.PostingDate, memo.DocumentDate, memo.MemoNo, -memo.TotalAmount, $"Finance Charge {memo.MemoNo}", SourceCode: "SALES", SystemCreated: true)
            ], ct);

            var nextEntryNo = await GlPostingEngine.NextSequenceAsync(db, "cust_ledger_entry", 1, ct);
            db.CustLedgerEntries.Add(new CustLedgerEntry
            {
                EntryNo = nextEntryNo,
                TransactionNo = posted.TransactionNo,
                CustomerId = cust.Id,
                PostingDate = req.PostingDate,
                DocumentDate = memo.DocumentDate,
                DueDate = memo.DueDate,
                DocumentType = CustLedgerDocType.Invoice,
                DocumentNo = memo.MemoNo,
                Description = $"Finance charge memo ({memo.TermCode})",
                CurrencyCode = caller.BaseCurrency,
                Amount = memo.TotalAmount,
                RemainingAmount = memo.TotalAmount,
                Open = true,
                CreatedBy = caller.Email
            });

            memo.Status = FinanceChargeMemoStatus.Issued;
            memo.PostedTransactionNo = posted.TransactionNo;
            memo.Version++;
            await db.SaveChangesAsync(ct);
            return memo;
        }, ct);
    }

    public Task<CustomerStatementReport> GetCustomerStatementAsync(CallerContext caller, int customerId, DateOnly fromDate, DateOnly toDate, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var cust = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == customerId, ct)
                ?? throw new NotFoundDomainException($"Customer #{customerId} not found.");
            var opening = await db.CustLedgerEntries.AsNoTracking()
                .Where(e => e.CustomerId == customerId && !e.Reversed && e.PostingDate < fromDate)
                .SumAsync(e => e.Amount, ct);
            var period = await db.CustLedgerEntries.AsNoTracking()
                .Where(e => e.CustomerId == customerId && !e.Reversed && e.PostingDate >= fromDate && e.PostingDate <= toDate)
                .OrderBy(e => e.PostingDate).ThenBy(e => e.EntryNo)
                .ToListAsync(ct);

            var running = opening;
            var lines = new List<CustomerStatementLine>(period.Count);
            foreach (var e in period)
            {
                running += e.Amount;
                lines.Add(new CustomerStatementLine(e.PostingDate, e.DocumentType.ToString(), e.DocumentNo, e.Description, e.Amount, e.RemainingAmount, running));
            }
            return new CustomerStatementReport(cust.Id, cust.CustomerNo, cust.Name, fromDate, toDate, opening, running, lines);
        }, ct);
}

public static class SalesPartnerAndArEndpoints
{
    public static RouteGroupBuilder MapSalesPartnerAndArEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var grp = bookGroup.MapGroup("/sales").WithTags("Sales & AR");

        grp.MapGet("/customer-price-groups", async (HttpContext ctx, string bookSlug, SalesPartnerAndArService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListPriceGroupsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        grp.MapPost("/customer-price-groups", async (HttpContext ctx, string bookSlug, UpsertCustomerPriceGroupRequest req, SalesPartnerAndArService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertPriceGroupAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        grp.MapDelete("/customer-price-groups/{code}", async (HttpContext ctx, string bookSlug, string code, SalesPartnerAndArService svc, CancellationToken ct) =>
        {
            await svc.DeletePriceGroupAsync(await resolveCaller(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });

        grp.MapGet("/customer-disc-groups", async (HttpContext ctx, string bookSlug, SalesPartnerAndArService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListDiscGroupsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        grp.MapPost("/customer-disc-groups", async (HttpContext ctx, string bookSlug, UpsertCustomerDiscGroupRequest req, SalesPartnerAndArService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertDiscGroupAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        grp.MapDelete("/customer-disc-groups/{code}", async (HttpContext ctx, string bookSlug, string code, SalesPartnerAndArService svc, CancellationToken ct) =>
        {
            await svc.DeleteDiscGroupAsync(await resolveCaller(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });

        grp.MapGet("/invoice-discounts", async (HttpContext ctx, string bookSlug, SalesPartnerAndArService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListInvoiceDiscountsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        grp.MapPost("/invoice-discounts", async (HttpContext ctx, string bookSlug, UpsertSalesInvoiceDiscountRequest req, SalesPartnerAndArService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertInvoiceDiscountAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        grp.MapDelete("/invoice-discounts/{id:int}", async (HttpContext ctx, string bookSlug, int id, SalesPartnerAndArService svc, CancellationToken ct) =>
        {
            await svc.DeleteInvoiceDiscountAsync(await resolveCaller(ctx, bookSlug, ct), id, ct);
            return Results.NoContent();
        });

        grp.MapGet("/recurring-lines", async (HttpContext ctx, string bookSlug, SalesPartnerAndArService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListRecurringLinesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        grp.MapPost("/recurring-lines", async (HttpContext ctx, string bookSlug, UpsertRecurringSalesLineRequest req, SalesPartnerAndArService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertRecurringLineAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        grp.MapDelete("/recurring-lines/{code}", async (HttpContext ctx, string bookSlug, string code, SalesPartnerAndArService svc, CancellationToken ct) =>
        {
            await svc.DeleteRecurringLineAsync(await resolveCaller(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });

        grp.MapGet("/finance-charge-terms", async (HttpContext ctx, string bookSlug, SalesPartnerAndArService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListFinanceChargeTermsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        grp.MapPost("/finance-charge-terms", async (HttpContext ctx, string bookSlug, UpsertFinanceChargeTermRequest req, SalesPartnerAndArService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertFinanceChargeTermAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        grp.MapDelete("/finance-charge-terms/{code}", async (HttpContext ctx, string bookSlug, string code, SalesPartnerAndArService svc, CancellationToken ct) =>
        {
            await svc.DeleteFinanceChargeTermAsync(await resolveCaller(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });

        grp.MapGet("/finance-charge-memos", async (HttpContext ctx, string bookSlug, SalesPartnerAndArService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListFinanceChargeMemosAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        grp.MapPost("/finance-charge-memos", async (HttpContext ctx, string bookSlug, CreateFinanceChargeMemoRequest req, SalesPartnerAndArService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateFinanceChargeMemoAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        grp.MapPost("/finance-charge-memos/{id:int}/issue", async (HttpContext ctx, string bookSlug, int id, IssueFinanceChargeMemoRequest req, SalesPartnerAndArService svc, CancellationToken ct) =>
            Results.Ok(await svc.IssueFinanceChargeMemoAsync(await resolveCaller(ctx, bookSlug, ct), id, req, ct)));

        grp.MapGet("/customers/{customerId:int}/statement", async (HttpContext ctx, string bookSlug, int customerId, DateOnly fromDate, DateOnly toDate, SalesPartnerAndArService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetCustomerStatementAsync(await resolveCaller(ctx, bookSlug, ct), customerId, fromDate, toDate, ct)));

        return bookGroup;
    }
}
