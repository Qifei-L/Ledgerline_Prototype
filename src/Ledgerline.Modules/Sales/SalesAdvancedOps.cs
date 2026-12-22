using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Ledgerline.Modules.Inventory;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using System.Text.Json.Serialization;

namespace Ledgerline.Modules.Sales;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SalesReturnStatus { Open = 0, Received = 1, Credited = 2, Cancelled = 3 }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ReminderStatus { Draft = 0, Issued = 1, Paid = 2, Cancelled = 3 }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DropShipStatus { Linked = 0, Fulfilled = 1 }

/// <summary>Sales Return Order (RMA) tracking customer returns, receipt back to stock, and credit note posting.</summary>
public sealed class SalesReturnOrder : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string ReturnNo { get; set; } = "";
    public int CustomerId { get; set; }
    public string? OriginalInvoiceNo { get; set; }
    public DateOnly OrderDate { get; set; }
    public string LocationCode { get; set; } = "";
    public string ReasonCode { get; set; } = "";
    public SalesReturnStatus Status { get; set; } = SalesReturnStatus.Open;
    public string? PostedCreditDocNo { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; } = 1;
    public List<SalesReturnOrderLine> Lines { get; set; } = [];
}

public sealed class SalesReturnOrderLine
{
    public int Id { get; set; }
    public int SalesReturnOrderId { get; set; }
    public int LineNo { get; set; }
    public int? ItemId { get; set; }
    public string Description { get; set; } = "";
    public decimal Qty { get; set; }
    public decimal QtyReceived { get; set; }
    public decimal UnitPrice { get; set; }
    public SalesReturnOrder? ReturnOrder { get; set; }
}

/// <summary>Sales Debit Note (supplementary upward billing adjustment) posted to AR &amp; Revenue.</summary>
public sealed class SalesDebitNote : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string DebitNoteNo { get; set; } = "";
    public int CustomerId { get; set; }
    public string? ReferenceInvoiceNo { get; set; }
    public DateOnly PostingDate { get; set; }
    public decimal Amount { get; set; }
    public string Reason { get; set; } = "";
    public string? GlDocNo { get; set; }
    public bool Posted { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Sales Prepayment tracking upfront customer deposit invoices and deduction against final invoices.</summary>
public sealed class SalesPrepayment : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string PrepaymentNo { get; set; } = "";
    public int CustomerId { get; set; }
    public int? SalesOrderId { get; set; }
    public DateOnly PostingDate { get; set; }
    public decimal Amount { get; set; }
    public decimal AppliedAmount { get; set; }
    public decimal RemainingAmount => Amount - AppliedAmount;
    public int PrepaymentLiabilityAccountId { get; set; }
    public string? GlDocNo { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; } = 1;
}

/// <summary>AR Overdue Reminder / Finance Charge Memo calculating late fees on overdue open customer invoices.</summary>
public sealed class CustomerReminder : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string ReminderNo { get; set; } = "";
    public int CustomerId { get; set; }
    public DateOnly DocumentDate { get; set; }
    public int ReminderLevel { get; set; } = 1;
    public decimal OverdueAmount { get; set; }
    public decimal InterestRatePct { get; set; }
    public decimal AdditionalFee { get; set; }
    public decimal TotalCharge { get; set; }
    public ReminderStatus Status { get; set; } = ReminderStatus.Draft;
    public string? GlDocNo { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; } = 1;
}

/// <summary>Drop-Shipment link connecting a Sales Order directly to a vendor Purchase Order.</summary>
public sealed class DropShipmentLink : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string LinkNo { get; set; } = "";
    public int SalesOrderId { get; set; }
    public string PurchaseOrderNo { get; set; } = "";
    public DropShipStatus Status { get; set; } = DropShipStatus.Linked;
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public static class SalesAdvancedDbExtensions
{
    extension(BookDbContext db)
    {
        public DbSet<SalesReturnOrder> SalesReturnOrders => db.Set<SalesReturnOrder>();
        public DbSet<SalesReturnOrderLine> SalesReturnOrderLines => db.Set<SalesReturnOrderLine>();
        public DbSet<SalesDebitNote> SalesDebitNotes => db.Set<SalesDebitNote>();
        public DbSet<SalesPrepayment> SalesPrepayments => db.Set<SalesPrepayment>();
        public DbSet<CustomerReminder> CustomerReminders => db.Set<CustomerReminder>();
        public DbSet<DropShipmentLink> DropShipmentLinks => db.Set<DropShipmentLink>();
    }
}

public sealed class SalesAdvancedDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SalesReturnOrder>(b =>
        {
            b.ToTable("sales_return_order");
            b.HasKey(x => x.Id);
            b.Property(x => x.ReturnNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.OriginalInvoiceNo).HasMaxLength(64);
            b.Property(x => x.LocationCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.ReasonCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.PostedCreditDocNo).HasMaxLength(64);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.ReturnNo).IsUnique();
            b.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<SalesReturnOrderLine>(b =>
        {
            b.ToTable("sales_return_order_line");
            b.HasKey(x => x.Id);
            b.Property(x => x.Description).HasMaxLength(240).IsRequired();
            b.Property(x => x.Qty).HasPrecision(20, 6);
            b.Property(x => x.QtyReceived).HasPrecision(20, 6);
            b.Property(x => x.UnitPrice).HasPrecision(20, 6);
            b.HasIndex(x => new { x.SalesReturnOrderId, x.LineNo }).IsUnique();
            b.HasOne(x => x.ReturnOrder).WithMany(r => r.Lines).HasForeignKey(x => x.SalesReturnOrderId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SalesDebitNote>(b =>
        {
            b.ToTable("sales_debit_note");
            b.HasKey(x => x.Id);
            b.Property(x => x.DebitNoteNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.ReferenceInvoiceNo).HasMaxLength(64);
            b.Property(x => x.Amount).HasPrecision(20, 4);
            b.Property(x => x.Reason).HasMaxLength(300).IsRequired();
            b.Property(x => x.GlDocNo).HasMaxLength(64);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.HasIndex(x => x.DebitNoteNo).IsUnique();
            b.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<SalesPrepayment>(b =>
        {
            b.ToTable("sales_prepayment");
            b.HasKey(x => x.Id);
            b.Property(x => x.PrepaymentNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.Amount).HasPrecision(20, 4);
            b.Property(x => x.AppliedAmount).HasPrecision(20, 4);
            b.Ignore(x => x.RemainingAmount);
            b.Property(x => x.GlDocNo).HasMaxLength(64);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.PrepaymentNo).IsUnique();
            b.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CustomerReminder>(b =>
        {
            b.ToTable("sales_reminder");
            b.HasKey(x => x.Id);
            b.Property(x => x.ReminderNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.OverdueAmount).HasPrecision(20, 4);
            b.Property(x => x.InterestRatePct).HasPrecision(10, 4);
            b.Property(x => x.AdditionalFee).HasPrecision(20, 4);
            b.Property(x => x.TotalCharge).HasPrecision(20, 4);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.GlDocNo).HasMaxLength(64);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.ReminderNo).IsUnique();
            b.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<DropShipmentLink>(b =>
        {
            b.ToTable("sales_drop_shipment");
            b.HasKey(x => x.Id);
            b.Property(x => x.LinkNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.PurchaseOrderNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.HasIndex(x => x.LinkNo).IsUnique();
        });
    }
}

public sealed record SalesReturnLineInput(int? ItemId, string Description, decimal Qty, decimal UnitPrice);
public sealed record CreateSalesReturnRequest(int CustomerId, DateOnly OrderDate, string LocationCode, IReadOnlyList<SalesReturnLineInput> Lines, string? OriginalInvoiceNo = null, string ReasonCode = "");
public sealed record PostSalesDebitNoteRequest(int CustomerId, DateOnly PostingDate, decimal Amount, int RevenueAccountId, string Reason, string? ReferenceInvoiceNo = null);
public sealed record PostSalesPrepaymentRequest(int CustomerId, DateOnly PostingDate, decimal Amount, int PrepaymentLiabilityAccountId, int? SalesOrderId = null);
public sealed record CreateReminderRequest(int CustomerId, DateOnly DocumentDate, int ReminderLevel = 1, decimal InterestRatePct = 0m, decimal AdditionalFee = 0m);
public sealed record IssueReminderRequest(int FeeIncomeAccountId);
public sealed record PostArRealizedFxRequest(int CustomerId, string CurrencyCode, DateOnly PostingDate, decimal ForeignAmount, decimal InvoiceFxRate, decimal SettlementFxRate, string DocumentNo = "");

public sealed class SalesAdvancedService(IBookContextFactory factory, InventoryService inventory)
{
    // ── Sales Return Orders ───────────────────────────────────────────────────

    public Task<SalesReturnOrder> GetReturnOrderAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.SalesReturnOrders.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundDomainException($"Sales return order #{id} not found."), ct);

    public Task<SalesReturnOrder> CancelReturnOrderAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var rma = await db.SalesReturnOrders.Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Sales return order #{id} not found.");
            if (rma.Status != SalesReturnStatus.Open)
                throw new ConflictDomainException($"Only Open sales return orders can be cancelled (current status: {rma.Status}).");
            rma.Status = SalesReturnStatus.Cancelled;
            rma.Version++;
            await db.SaveChangesAsync(ct);
            return rma;
        }, ct);
    }

    public Task<List<SalesReturnOrder>> ListReturnOrdersAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.SalesReturnOrders.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).OrderByDescending(x => x.Id).ToListAsync(ct), ct);

    public Task<SalesReturnOrder> CreateReturnOrderAsync(CallerContext caller, CreateSalesReturnRequest req, CancellationToken ct = default)
    {
        if (req.Lines.Count == 0) throw new ValidationDomainException("Return order requires at least one line.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var no = await FoundationService.AllocateNextNoAsync(db, "SRO", req.OrderDate, ct);
            var rma = new SalesReturnOrder
            {
                ReturnNo = no,
                CustomerId = req.CustomerId,
                OriginalInvoiceNo = req.OriginalInvoiceNo?.Trim(),
                OrderDate = req.OrderDate,
                LocationCode = req.LocationCode.Trim().ToUpperInvariant(),
                ReasonCode = req.ReasonCode.Trim().ToUpperInvariant(),
                CreatedBy = caller.Email
            };
            var lineNo = 10;
            foreach (var l in req.Lines)
            {
                if (l.Qty <= 0m) throw new ValidationDomainException("Return quantity must be positive.");
                rma.Lines.Add(new SalesReturnOrderLine { LineNo = lineNo, ItemId = l.ItemId, Description = l.Description.Trim(), Qty = l.Qty, UnitPrice = l.UnitPrice });
                lineNo += 10;
            }
            db.SalesReturnOrders.Add(rma);
            await db.SaveChangesAsync(ct);
            return rma;
        }, ct);
    }

    public async Task<SalesReturnOrder> ReceiveAndCreditReturnAsync(CallerContext caller, int id, DateOnly postingDate, int revenueAccountId, CancellationToken ct = default)
    {
        var rma = await factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.SalesReturnOrders.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundDomainException($"Sales return order #{id} not found."), ct);
        if (rma.Status is SalesReturnStatus.Credited or SalesReturnStatus.Cancelled)
            throw new ConflictDomainException($"Sales return order '{rma.ReturnNo}' is already {rma.Status}.");

        foreach (var l in rma.Lines.Where(x => x.ItemId.HasValue && x.Qty > x.QtyReceived))
        {
            var rem = l.Qty - l.QtyReceived;
            await inventory.PostAdjustmentAsync(caller, new PostInventoryAdjustmentRequest(
                l.ItemId!.Value, rma.LocationCode, postingDate, rem,
                DocumentNo: $"{rma.ReturnNo}-RCV-{l.LineNo}", Description: $"Sales return receipt {rma.ReturnNo}"), ct);
        }

        return await factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var tracked = await db.SalesReturnOrders.Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstAsync(x => x.Id == id, ct);
            var cust = await db.Customers.AsNoTracking().FirstAsync(x => x.Id == tracked.CustomerId, ct);
            var grp = await db.CustomerPostingGroups.AsNoTracking().FirstAsync(x => x.Code == cust.PostingGroupCode, ct);

            var total = Math.Round(tracked.Lines.Sum(l => l.Qty * l.UnitPrice), 2, MidpointRounding.ToEven);
            var creditNo = $"{tracked.ReturnNo}-CR";
            if (total > 0m)
            {
                await GlPostingEngine.PostEntriesAsync(db, caller,
                [
                    new PostingLineInput(10, revenueAccountId, postingDate, postingDate, creditNo, total, $"Sales return credit {tracked.ReturnNo}", SourceCode: "SALES"),
                    new PostingLineInput(20, grp.ReceivablesAccountId, postingDate, postingDate, creditNo, -total, $"Sales return credit {tracked.ReturnNo}", SourceCode: "SALES")
                ], ct);
            }

            foreach (var l in tracked.Lines) l.QtyReceived = l.Qty;
            tracked.Status = SalesReturnStatus.Credited;
            tracked.PostedCreditDocNo = creditNo;
            tracked.Version++;
            await db.SaveChangesAsync(ct);
            return tracked;
        }, ct);
    }

    // ── Sales Debit Notes ─────────────────────────────────────────────────────

    public Task<List<SalesDebitNote>> ListDebitNotesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.SalesDebitNotes.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(ct), ct);

    public Task<SalesDebitNote> PostDebitNoteAsync(CallerContext caller, PostSalesDebitNoteRequest req, CancellationToken ct = default)
    {
        if (req.Amount <= 0m) throw new ValidationDomainException("Debit note amount must be positive.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var cust = await db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == req.CustomerId, ct)
                ?? throw new NotFoundDomainException($"Customer #{req.CustomerId} not found.");
            var grp = await db.CustomerPostingGroups.AsNoTracking().FirstAsync(x => x.Code == cust.PostingGroupCode, ct);

            var no = await FoundationService.AllocateNextNoAsync(db, "SDN", req.PostingDate, ct);
            var amt = Math.Round(req.Amount, 2, MidpointRounding.ToEven);
            var desc = string.IsNullOrWhiteSpace(req.Reason) ? $"Sales debit note {no}" : req.Reason.Trim();

            await GlPostingEngine.PostEntriesAsync(db, caller,
            [
                new PostingLineInput(10, grp.ReceivablesAccountId, req.PostingDate, req.PostingDate, no, amt, desc, SourceCode: "SALES"),
                new PostingLineInput(20, req.RevenueAccountId, req.PostingDate, req.PostingDate, no, -amt, desc, SourceCode: "SALES")
            ], ct);

            var dn = new SalesDebitNote
            {
                DebitNoteNo = no,
                CustomerId = cust.Id,
                ReferenceInvoiceNo = req.ReferenceInvoiceNo?.Trim(),
                PostingDate = req.PostingDate,
                Amount = amt,
                Reason = desc,
                GlDocNo = no,
                Posted = true,
                CreatedBy = caller.Email
            };
            db.SalesDebitNotes.Add(dn);
            await db.SaveChangesAsync(ct);
            return dn;
        }, ct);
    }

    // ── Sales Prepayments ─────────────────────────────────────────────────────

    public Task<List<SalesPrepayment>> ListPrepaymentsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.SalesPrepayments.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(ct), ct);

    public Task<SalesPrepayment> PostPrepaymentAsync(CallerContext caller, PostSalesPrepaymentRequest req, CancellationToken ct = default)
    {
        if (req.Amount <= 0m) throw new ValidationDomainException("Prepayment amount must be positive.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var cust = await db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == req.CustomerId, ct)
                ?? throw new NotFoundDomainException($"Customer #{req.CustomerId} not found.");
            var grp = await db.CustomerPostingGroups.AsNoTracking().FirstAsync(x => x.Code == cust.PostingGroupCode, ct);

            var no = await FoundationService.AllocateNextNoAsync(db, "SPREP", req.PostingDate, ct);
            var amt = Math.Round(req.Amount, 2, MidpointRounding.ToEven);

            await GlPostingEngine.PostEntriesAsync(db, caller,
            [
                new PostingLineInput(10, grp.ReceivablesAccountId, req.PostingDate, req.PostingDate, no, amt, $"Sales prepayment {no}", SourceCode: "SALES"),
                new PostingLineInput(20, req.PrepaymentLiabilityAccountId, req.PostingDate, req.PostingDate, no, -amt, $"Sales prepayment {no}", SourceCode: "SALES")
            ], ct);

            var prep = new SalesPrepayment
            {
                PrepaymentNo = no,
                CustomerId = cust.Id,
                SalesOrderId = req.SalesOrderId,
                PostingDate = req.PostingDate,
                Amount = amt,
                PrepaymentLiabilityAccountId = req.PrepaymentLiabilityAccountId,
                GlDocNo = no,
                CreatedBy = caller.Email
            };
            db.SalesPrepayments.Add(prep);
            await db.SaveChangesAsync(ct);
            return prep;
        }, ct);
    }

    public Task<SalesPrepayment> ApplyPrepaymentAsync(CallerContext caller, int id, DateOnly postingDate, decimal applyAmount, CancellationToken ct = default)
    {
        if (applyAmount <= 0m) throw new ValidationDomainException("Apply amount must be positive.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var prep = await db.SalesPrepayments.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Sales prepayment #{id} not found.");
            var amt = Math.Round(applyAmount, 2, MidpointRounding.ToEven);
            if (amt > prep.RemainingAmount)
                throw new ValidationDomainException($"Apply amount ({amt}) exceeds remaining prepayment ({prep.RemainingAmount}).");

            var cust = await db.Customers.AsNoTracking().FirstAsync(x => x.Id == prep.CustomerId, ct);
            var grp = await db.CustomerPostingGroups.AsNoTracking().FirstAsync(x => x.Code == cust.PostingGroupCode, ct);
            var docNo = $"{prep.PrepaymentNo}-APP";

            await GlPostingEngine.PostEntriesAsync(db, caller,
            [
                new PostingLineInput(10, prep.PrepaymentLiabilityAccountId, postingDate, postingDate, docNo, amt, $"Apply sales prepayment {prep.PrepaymentNo}", SourceCode: "SALES"),
                new PostingLineInput(20, grp.ReceivablesAccountId, postingDate, postingDate, docNo, -amt, $"Apply sales prepayment {prep.PrepaymentNo}", SourceCode: "SALES")
            ], ct);

            prep.AppliedAmount = Math.Round(prep.AppliedAmount + amt, 2, MidpointRounding.ToEven);
            prep.Version++;
            await db.SaveChangesAsync(ct);
            return prep;
        }, ct);
    }

    // ── AR Overdue Reminders & Finance Charges ────────────────────────────────

    public Task<List<CustomerReminder>> ListRemindersAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.CustomerReminders.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(ct), ct);

    public Task<CustomerReminder> CreateReminderAsync(CallerContext caller, CreateReminderRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var overdueEntries = await db.CustLedgerEntries.AsNoTracking()
                .Where(x => x.CustomerId == req.CustomerId && x.Open && x.RemainingAmount > 0m && x.DueDate.HasValue && x.DueDate.Value < req.DocumentDate)
                .ToListAsync(ct);

            var overdueTotal = Math.Round(overdueEntries.Sum(x => x.RemainingAmount), 2, MidpointRounding.ToEven);
            if (overdueTotal <= 0m)
                throw new ValidationDomainException($"No overdue receivables found for customer #{req.CustomerId} as of {req.DocumentDate:yyyy-MM-dd}.");

            decimal interest = 0m;
            if (req.InterestRatePct > 0m)
            {
                foreach (var e in overdueEntries)
                {
                    var days = req.DocumentDate.DayNumber - e.DueDate!.Value.DayNumber;
                    if (days > 0)
                        interest += e.RemainingAmount * (req.InterestRatePct / 100m) * (days / 365m);
                }
            }
            var totalCharge = Math.Round(interest + req.AdditionalFee, 2, MidpointRounding.ToEven);
            var no = await FoundationService.AllocateNextNoAsync(db, "REM", req.DocumentDate, ct);

            var rem = new CustomerReminder
            {
                ReminderNo = no,
                CustomerId = req.CustomerId,
                DocumentDate = req.DocumentDate,
                ReminderLevel = req.ReminderLevel,
                OverdueAmount = overdueTotal,
                InterestRatePct = req.InterestRatePct,
                AdditionalFee = Math.Round(req.AdditionalFee, 2, MidpointRounding.ToEven),
                TotalCharge = totalCharge,
                CreatedBy = caller.Email
            };
            db.CustomerReminders.Add(rem);
            await db.SaveChangesAsync(ct);
            return rem;
        }, ct);
    }

    public Task<CustomerReminder> IssueReminderAsync(CallerContext caller, int id, IssueReminderRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var rem = await db.CustomerReminders.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Reminder #{id} not found.");
            if (rem.Status != ReminderStatus.Draft)
                throw new ConflictDomainException($"Reminder '{rem.ReminderNo}' is already {rem.Status}.");

            if (rem.TotalCharge > 0m)
            {
                var cust = await db.Customers.AsNoTracking().FirstAsync(x => x.Id == rem.CustomerId, ct);
                var grp = await db.CustomerPostingGroups.AsNoTracking().FirstAsync(x => x.Code == cust.PostingGroupCode, ct);
                await GlPostingEngine.PostEntriesAsync(db, caller,
                [
                    new PostingLineInput(10, grp.ReceivablesAccountId, rem.DocumentDate, rem.DocumentDate, rem.ReminderNo, rem.TotalCharge, $"Finance charge / reminder {rem.ReminderNo}", SourceCode: "REMINDER"),
                    new PostingLineInput(20, req.FeeIncomeAccountId, rem.DocumentDate, rem.DocumentDate, rem.ReminderNo, -rem.TotalCharge, $"Finance charge / reminder {rem.ReminderNo}", SourceCode: "REMINDER")
                ], ct);
                rem.GlDocNo = rem.ReminderNo;
            }

            rem.Status = ReminderStatus.Issued;
            rem.Version++;
            await db.SaveChangesAsync(ct);
            return rem;
        }, ct);
    }

    // ── Drop Shipments & Realized FX Gain/Loss ────────────────────────────────

    public Task<List<DropShipmentLink>> ListDropShipmentsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.DropShipmentLinks.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(ct), ct);

    public Task<DropShipmentLink> CreateDropShipmentAsync(CallerContext caller, int salesOrderId, string purchaseOrderNo, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(purchaseOrderNo)) throw new ValidationDomainException("Purchase order number is required.");
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var no = await FoundationService.AllocateNextNoAsync(db, "DSH", DateOnly.FromDateTime(DateTime.UtcNow), ct);
            var link = new DropShipmentLink { LinkNo = no, SalesOrderId = salesOrderId, PurchaseOrderNo = purchaseOrderNo.Trim(), CreatedBy = caller.Email };
            db.DropShipmentLinks.Add(link);
            await db.SaveChangesAsync(ct);
            return link;
        }, ct);
    }

    /// <summary>Posts Realized FX Gain/Loss on foreign-currency AR settlement using Currency.RealizedGains/LossesAccountId.</summary>
    public Task<object> PostRealizedFxGainLossAsync(CallerContext caller, PostArRealizedFxRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var ccyCode = req.CurrencyCode.Trim().ToUpperInvariant();
            var ccy = await db.Currencies.AsNoTracking().FirstOrDefaultAsync(x => x.Code == ccyCode, ct)
                ?? throw new NotFoundDomainException($"Currency '{ccyCode}' not found.");
            var cust = await db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == req.CustomerId, ct)
                ?? throw new NotFoundDomainException($"Customer #{req.CustomerId} not found.");
            var grp = await db.CustomerPostingGroups.AsNoTracking().FirstAsync(x => x.Code == cust.PostingGroupCode, ct);

            var invLcy = Math.Round(req.ForeignAmount * req.InvoiceFxRate, 2, MidpointRounding.ToEven);
            var setLcy = Math.Round(req.ForeignAmount * req.SettlementFxRate, 2, MidpointRounding.ToEven);
            var gainLoss = Math.Round(setLcy - invLcy, 2, MidpointRounding.ToEven);
            if (gainLoss == 0m) return (object)new { posted = false, realizedGainLoss = 0m };

            var fxAccountId = gainLoss > 0m
                ? (ccy.RealizedGainsAccountId ?? throw new ValidationDomainException($"Currency '{ccyCode}' has no Realized Gains account configured."))
                : (ccy.RealizedLossesAccountId ?? throw new ValidationDomainException($"Currency '{ccyCode}' has no Realized Losses account configured."));

            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
                ? await FoundationService.AllocateNextNoAsync(db, "FX-AR", req.PostingDate, ct)
                : req.DocumentNo.Trim();
            var desc = $"Realized FX {(gainLoss > 0m ? "gain" : "loss")} on AR ({ccyCode} {req.ForeignAmount:N2})";

            await GlPostingEngine.PostEntriesAsync(db, caller,
            [
                new PostingLineInput(10, grp.ReceivablesAccountId, req.PostingDate, req.PostingDate, docNo, gainLoss, desc, SourceCode: "EXCHADJ"),
                new PostingLineInput(20, fxAccountId, req.PostingDate, req.PostingDate, docNo, -gainLoss, desc, SourceCode: "EXCHADJ")
            ], ct);

            return (object)new { posted = true, documentNo = docNo, realizedGainLoss = gainLoss };
        }, ct);
    }
}

public static class SalesAdvancedEndpoints
{
    public static RouteGroupBuilder MapSalesAdvancedEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var grp = bookGroup.MapGroup("/sales").WithTags("Sales");

        grp.MapGet("/returns", async (HttpContext ctx, string bookSlug, SalesAdvancedService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListReturnOrdersAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        grp.MapGet("/returns/{id:int}", async (HttpContext ctx, string bookSlug, int id, SalesAdvancedService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetReturnOrderAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));
        grp.MapPost("/returns", async (HttpContext ctx, string bookSlug, CreateSalesReturnRequest req, SalesAdvancedService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateReturnOrderAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        grp.MapPost("/returns/{id:int}/cancel", async (HttpContext ctx, string bookSlug, int id, SalesAdvancedService svc, CancellationToken ct) =>
            Results.Ok(await svc.CancelReturnOrderAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));
        grp.MapPost("/returns/{id:int}/receive-credit", async (HttpContext ctx, string bookSlug, int id, DateOnly postingDate, int revenueAccountId, SalesAdvancedService svc, CancellationToken ct) =>
            Results.Ok(await svc.ReceiveAndCreditReturnAsync(await resolveCaller(ctx, bookSlug, ct), id, postingDate, revenueAccountId, ct)));

        grp.MapGet("/debit-notes", async (HttpContext ctx, string bookSlug, SalesAdvancedService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListDebitNotesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        grp.MapPost("/debit-notes", async (HttpContext ctx, string bookSlug, PostSalesDebitNoteRequest req, SalesAdvancedService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostDebitNoteAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        grp.MapGet("/prepayments", async (HttpContext ctx, string bookSlug, SalesAdvancedService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListPrepaymentsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        grp.MapPost("/prepayments", async (HttpContext ctx, string bookSlug, PostSalesPrepaymentRequest req, SalesAdvancedService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostPrepaymentAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        grp.MapPost("/prepayments/{id:int}/apply", async (HttpContext ctx, string bookSlug, int id, DateOnly postingDate, decimal amount, SalesAdvancedService svc, CancellationToken ct) =>
            Results.Ok(await svc.ApplyPrepaymentAsync(await resolveCaller(ctx, bookSlug, ct), id, postingDate, amount, ct)));

        grp.MapGet("/reminders", async (HttpContext ctx, string bookSlug, SalesAdvancedService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListRemindersAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        grp.MapPost("/reminders", async (HttpContext ctx, string bookSlug, CreateReminderRequest req, SalesAdvancedService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateReminderAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        grp.MapPost("/reminders/{id:int}/issue", async (HttpContext ctx, string bookSlug, int id, IssueReminderRequest req, SalesAdvancedService svc, CancellationToken ct) =>
            Results.Ok(await svc.IssueReminderAsync(await resolveCaller(ctx, bookSlug, ct), id, req, ct)));

        grp.MapGet("/drop-shipments", async (HttpContext ctx, string bookSlug, SalesAdvancedService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListDropShipmentsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        grp.MapPost("/drop-shipments", async (HttpContext ctx, string bookSlug, int salesOrderId, string purchaseOrderNo, SalesAdvancedService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateDropShipmentAsync(await resolveCaller(ctx, bookSlug, ct), salesOrderId, purchaseOrderNo, ct)));

        grp.MapPost("/realized-fx", async (HttpContext ctx, string bookSlug, PostArRealizedFxRequest req, SalesAdvancedService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostRealizedFxGainLossAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        return bookGroup;
    }
}
