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

namespace Ledgerline.Modules.Purchases;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PurchaseReturnStatus { Open = 0, Shipped = 1, Credited = 2, Cancelled = 3 }

/// <summary>Purchase Return Order (RTV) tracking vendor returns, stock issue, and vendor credit note posting.</summary>
public sealed class PurchaseReturnOrder : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string ReturnNo { get; set; } = "";
    public int VendorId { get; set; }
    public string? OriginalBillNo { get; set; }
    public DateOnly OrderDate { get; set; }
    public string LocationCode { get; set; } = "";
    public string ReasonCode { get; set; } = "";
    public PurchaseReturnStatus Status { get; set; } = PurchaseReturnStatus.Open;
    public string? PostedCreditDocNo { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; } = 1;
    public List<PurchaseReturnOrderLine> Lines { get; set; } = [];
}

public sealed class PurchaseReturnOrderLine
{
    public int Id { get; set; }
    public int PurchaseReturnOrderId { get; set; }
    public int LineNo { get; set; }
    public int? ItemId { get; set; }
    public string Description { get; set; } = "";
    public decimal Qty { get; set; }
    public decimal QtyShipped { get; set; }
    public decimal UnitCost { get; set; }
    public PurchaseReturnOrder? ReturnOrder { get; set; }
}

/// <summary>Purchase Debit Note (vendor downward claim / chargeback) reducing AP.</summary>
public sealed class PurchaseDebitNote : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string DebitNoteNo { get; set; } = "";
    public int VendorId { get; set; }
    public string? ReferenceBillNo { get; set; }
    public DateOnly PostingDate { get; set; }
    public decimal Amount { get; set; }
    public string Reason { get; set; } = "";
    public string? GlDocNo { get; set; }
    public bool Posted { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Purchase Prepayment tracking upfront vendor deposits and deduction against final vendor bills.</summary>
public sealed class PurchasePrepayment : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string PrepaymentNo { get; set; } = "";
    public int VendorId { get; set; }
    public int? PurchaseOrderId { get; set; }
    public DateOnly PostingDate { get; set; }
    public decimal Amount { get; set; }
    public decimal AppliedAmount { get; set; }
    public decimal RemainingAmount => Amount - AppliedAmount;
    public int PrepaymentAssetAccountId { get; set; }
    public string? GlDocNo { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; } = 1;
}

public static class PurchasesAdvancedDbExtensions
{
    extension(BookDbContext db)
    {
        public DbSet<PurchaseReturnOrder> PurchaseReturnOrders => db.Set<PurchaseReturnOrder>();
        public DbSet<PurchaseReturnOrderLine> PurchaseReturnOrderLines => db.Set<PurchaseReturnOrderLine>();
        public DbSet<PurchaseDebitNote> PurchaseDebitNotes => db.Set<PurchaseDebitNote>();
        public DbSet<PurchasePrepayment> PurchasePrepayments => db.Set<PurchasePrepayment>();
    }
}

public sealed class PurchasesAdvancedDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PurchaseReturnOrder>(b =>
        {
            b.ToTable("purch_return_order");
            b.HasKey(x => x.Id);
            b.Property(x => x.ReturnNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.OriginalBillNo).HasMaxLength(64);
            b.Property(x => x.LocationCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.ReasonCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.PostedCreditDocNo).HasMaxLength(64);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.ReturnNo).IsUnique();
            b.HasOne<Vendor>().WithMany().HasForeignKey(x => x.VendorId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PurchaseReturnOrderLine>(b =>
        {
            b.ToTable("purch_return_order_line");
            b.HasKey(x => x.Id);
            b.Property(x => x.Description).HasMaxLength(240).IsRequired();
            b.Property(x => x.Qty).HasPrecision(20, 6);
            b.Property(x => x.QtyShipped).HasPrecision(20, 6);
            b.Property(x => x.UnitCost).HasPrecision(20, 6);
            b.HasIndex(x => new { x.PurchaseReturnOrderId, x.LineNo }).IsUnique();
            b.HasOne(x => x.ReturnOrder).WithMany(r => r.Lines).HasForeignKey(x => x.PurchaseReturnOrderId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PurchaseDebitNote>(b =>
        {
            b.ToTable("purch_debit_note");
            b.HasKey(x => x.Id);
            b.Property(x => x.DebitNoteNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.ReferenceBillNo).HasMaxLength(64);
            b.Property(x => x.Amount).HasPrecision(20, 4);
            b.Property(x => x.Reason).HasMaxLength(300).IsRequired();
            b.Property(x => x.GlDocNo).HasMaxLength(64);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.HasIndex(x => x.DebitNoteNo).IsUnique();
            b.HasOne<Vendor>().WithMany().HasForeignKey(x => x.VendorId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PurchasePrepayment>(b =>
        {
            b.ToTable("purch_prepayment");
            b.HasKey(x => x.Id);
            b.Property(x => x.PrepaymentNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.Amount).HasPrecision(20, 4);
            b.Property(x => x.AppliedAmount).HasPrecision(20, 4);
            b.Ignore(x => x.RemainingAmount);
            b.Property(x => x.GlDocNo).HasMaxLength(64);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.PrepaymentNo).IsUnique();
            b.HasOne<Vendor>().WithMany().HasForeignKey(x => x.VendorId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}

public sealed record PurchaseReturnLineInput(int? ItemId, string Description, decimal Qty, decimal UnitCost);
public sealed record CreatePurchaseReturnRequest(int VendorId, DateOnly OrderDate, string LocationCode, IReadOnlyList<PurchaseReturnLineInput> Lines, string? OriginalBillNo = null, string ReasonCode = "");
public sealed record PostPurchaseDebitNoteRequest(int VendorId, DateOnly PostingDate, decimal Amount, int OffsetExpenseAccountId, string Reason, string? ReferenceBillNo = null);
public sealed record PostPurchasePrepaymentRequest(int VendorId, DateOnly PostingDate, decimal Amount, int PrepaymentAssetAccountId, int? PurchaseOrderId = null);
public sealed record PostApRealizedFxRequest(int VendorId, string CurrencyCode, DateOnly PostingDate, decimal ForeignAmount, decimal BillFxRate, decimal SettlementFxRate, string DocumentNo = "");

public sealed class PurchasesAdvancedService(IBookContextFactory factory, InventoryService inventory)
{
    public Task<PurchaseReturnOrder> GetReturnOrderAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.PurchaseReturnOrders.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundDomainException($"Purchase return order #{id} not found."), ct);

    public Task<PurchaseReturnOrder> CancelReturnOrderAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var rtv = await db.PurchaseReturnOrders.Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Purchase return order #{id} not found.");
            if (rtv.Status != PurchaseReturnStatus.Open)
                throw new ConflictDomainException($"Only Open purchase return orders can be cancelled (current status: {rtv.Status}).");
            rtv.Status = PurchaseReturnStatus.Cancelled;
            rtv.Version++;
            await db.SaveChangesAsync(ct);
            return rtv;
        }, ct);
    }

    public Task<List<PurchaseReturnOrder>> ListReturnOrdersAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.PurchaseReturnOrders.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).OrderByDescending(x => x.Id).ToListAsync(ct), ct);

    public Task<PurchaseReturnOrder> CreateReturnOrderAsync(CallerContext caller, CreatePurchaseReturnRequest req, CancellationToken ct = default)
    {
        if (req.Lines.Count == 0) throw new ValidationDomainException("Purchase return order requires at least one line.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var no = await FoundationService.AllocateNextNoAsync(db, "PRO", req.OrderDate, ct);
            var rtv = new PurchaseReturnOrder
            {
                ReturnNo = no,
                VendorId = req.VendorId,
                OriginalBillNo = req.OriginalBillNo?.Trim(),
                OrderDate = req.OrderDate,
                LocationCode = req.LocationCode.Trim().ToUpperInvariant(),
                ReasonCode = req.ReasonCode.Trim().ToUpperInvariant(),
                CreatedBy = caller.Email
            };
            var lineNo = 10;
            foreach (var l in req.Lines)
            {
                if (l.Qty <= 0m) throw new ValidationDomainException("Return quantity must be positive.");
                rtv.Lines.Add(new PurchaseReturnOrderLine { LineNo = lineNo, ItemId = l.ItemId, Description = l.Description.Trim(), Qty = l.Qty, UnitCost = l.UnitCost });
                lineNo += 10;
            }
            db.PurchaseReturnOrders.Add(rtv);
            await db.SaveChangesAsync(ct);
            return rtv;
        }, ct);
    }

    public async Task<PurchaseReturnOrder> ShipAndCreditReturnAsync(CallerContext caller, int id, DateOnly postingDate, int offsetAccountId, CancellationToken ct = default)
    {
        var rtv = await factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.PurchaseReturnOrders.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundDomainException($"Purchase return order #{id} not found."), ct);
        if (rtv.Status is PurchaseReturnStatus.Credited or PurchaseReturnStatus.Cancelled)
            throw new ConflictDomainException($"Purchase return order '{rtv.ReturnNo}' is already {rtv.Status}.");

        foreach (var l in rtv.Lines.Where(x => x.ItemId.HasValue && x.Qty > x.QtyShipped))
        {
            var rem = l.Qty - l.QtyShipped;
            await inventory.PostAdjustmentAsync(caller, new PostInventoryAdjustmentRequest(
                l.ItemId!.Value, rtv.LocationCode, postingDate, -rem,
                DocumentNo: $"{rtv.ReturnNo}-SHP-{l.LineNo}", Description: $"Purchase return shipment {rtv.ReturnNo}"), ct);
        }

        return await factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var tracked = await db.PurchaseReturnOrders.Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstAsync(x => x.Id == id, ct);
            var vend = await db.Vendors.AsNoTracking().FirstAsync(x => x.Id == tracked.VendorId, ct);
            var grp = await db.VendorPostingGroups.AsNoTracking().FirstAsync(x => x.Code == vend.PostingGroupCode, ct);

            var total = Math.Round(tracked.Lines.Sum(l => l.Qty * l.UnitCost), 2, MidpointRounding.ToEven);
            var creditNo = $"{tracked.ReturnNo}-CR";
            if (total > 0m)
            {
                await GlPostingEngine.PostEntriesAsync(db, caller,
                [
                    new PostingLineInput(10, grp.PayablesAccountId, postingDate, postingDate, creditNo, total, $"Purchase return credit {tracked.ReturnNo}", SourceCode: "PURCHASES"),
                    new PostingLineInput(20, offsetAccountId, postingDate, postingDate, creditNo, -total, $"Purchase return credit {tracked.ReturnNo}", SourceCode: "PURCHASES")
                ], ct);
            }

            foreach (var l in tracked.Lines) l.QtyShipped = l.Qty;
            tracked.Status = PurchaseReturnStatus.Credited;
            tracked.PostedCreditDocNo = creditNo;
            tracked.Version++;
            await db.SaveChangesAsync(ct);
            return tracked;
        }, ct);
    }

    public Task<List<PurchaseDebitNote>> ListDebitNotesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.PurchaseDebitNotes.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(ct), ct);

    public Task<PurchaseDebitNote> PostDebitNoteAsync(CallerContext caller, PostPurchaseDebitNoteRequest req, CancellationToken ct = default)
    {
        if (req.Amount <= 0m) throw new ValidationDomainException("Debit note amount must be positive.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var vend = await db.Vendors.AsNoTracking().FirstOrDefaultAsync(x => x.Id == req.VendorId, ct)
                ?? throw new NotFoundDomainException($"Vendor #{req.VendorId} not found.");
            var grp = await db.VendorPostingGroups.AsNoTracking().FirstAsync(x => x.Code == vend.PostingGroupCode, ct);

            var no = await FoundationService.AllocateNextNoAsync(db, "PDN", req.PostingDate, ct);
            var amt = Math.Round(req.Amount, 2, MidpointRounding.ToEven);
            var desc = string.IsNullOrWhiteSpace(req.Reason) ? $"Purchase debit note {no}" : req.Reason.Trim();

            await GlPostingEngine.PostEntriesAsync(db, caller,
            [
                new PostingLineInput(10, grp.PayablesAccountId, req.PostingDate, req.PostingDate, no, amt, desc, SourceCode: "PURCHASES"),
                new PostingLineInput(20, req.OffsetExpenseAccountId, req.PostingDate, req.PostingDate, no, -amt, desc, SourceCode: "PURCHASES")
            ], ct);

            var dn = new PurchaseDebitNote
            {
                DebitNoteNo = no,
                VendorId = vend.Id,
                ReferenceBillNo = req.ReferenceBillNo?.Trim(),
                PostingDate = req.PostingDate,
                Amount = amt,
                Reason = desc,
                GlDocNo = no,
                Posted = true,
                CreatedBy = caller.Email
            };
            db.PurchaseDebitNotes.Add(dn);
            await db.SaveChangesAsync(ct);
            return dn;
        }, ct);
    }

    public Task<List<PurchasePrepayment>> ListPrepaymentsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.PurchasePrepayments.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(ct), ct);

    public Task<PurchasePrepayment> PostPrepaymentAsync(CallerContext caller, PostPurchasePrepaymentRequest req, CancellationToken ct = default)
    {
        if (req.Amount <= 0m) throw new ValidationDomainException("Prepayment amount must be positive.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var vend = await db.Vendors.AsNoTracking().FirstOrDefaultAsync(x => x.Id == req.VendorId, ct)
                ?? throw new NotFoundDomainException($"Vendor #{req.VendorId} not found.");
            var grp = await db.VendorPostingGroups.AsNoTracking().FirstAsync(x => x.Code == vend.PostingGroupCode, ct);

            var no = await FoundationService.AllocateNextNoAsync(db, "PPREP", req.PostingDate, ct);
            var amt = Math.Round(req.Amount, 2, MidpointRounding.ToEven);

            await GlPostingEngine.PostEntriesAsync(db, caller,
            [
                new PostingLineInput(10, req.PrepaymentAssetAccountId, req.PostingDate, req.PostingDate, no, amt, $"Purchase prepayment {no}", SourceCode: "PURCHASES"),
                new PostingLineInput(20, grp.PayablesAccountId, req.PostingDate, req.PostingDate, no, -amt, $"Purchase prepayment {no}", SourceCode: "PURCHASES")
            ], ct);

            var prep = new PurchasePrepayment
            {
                PrepaymentNo = no,
                VendorId = vend.Id,
                PurchaseOrderId = req.PurchaseOrderId,
                PostingDate = req.PostingDate,
                Amount = amt,
                PrepaymentAssetAccountId = req.PrepaymentAssetAccountId,
                GlDocNo = no,
                CreatedBy = caller.Email
            };
            db.PurchasePrepayments.Add(prep);
            await db.SaveChangesAsync(ct);
            return prep;
        }, ct);
    }

    public Task<PurchasePrepayment> ApplyPrepaymentAsync(CallerContext caller, int id, DateOnly postingDate, decimal applyAmount, CancellationToken ct = default)
    {
        if (applyAmount <= 0m) throw new ValidationDomainException("Apply amount must be positive.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var prep = await db.PurchasePrepayments.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Purchase prepayment #{id} not found.");
            var amt = Math.Round(applyAmount, 2, MidpointRounding.ToEven);
            if (amt > prep.RemainingAmount)
                throw new ValidationDomainException($"Apply amount ({amt}) exceeds remaining prepayment ({prep.RemainingAmount}).");

            var vend = await db.Vendors.AsNoTracking().FirstAsync(x => x.Id == prep.VendorId, ct);
            var grp = await db.VendorPostingGroups.AsNoTracking().FirstAsync(x => x.Code == vend.PostingGroupCode, ct);
            var docNo = $"{prep.PrepaymentNo}-APP";

            await GlPostingEngine.PostEntriesAsync(db, caller,
            [
                new PostingLineInput(10, grp.PayablesAccountId, postingDate, postingDate, docNo, amt, $"Apply purchase prepayment {prep.PrepaymentNo}", SourceCode: "PURCHASES"),
                new PostingLineInput(20, prep.PrepaymentAssetAccountId, postingDate, postingDate, docNo, -amt, $"Apply purchase prepayment {prep.PrepaymentNo}", SourceCode: "PURCHASES")
            ], ct);

            prep.AppliedAmount = Math.Round(prep.AppliedAmount + amt, 2, MidpointRounding.ToEven);
            prep.Version++;
            await db.SaveChangesAsync(ct);
            return prep;
        }, ct);
    }

    /// <summary>Posts Realized FX Gain/Loss on foreign-currency AP settlement using Currency.RealizedGains/LossesAccountId.</summary>
    public Task<object> PostRealizedFxGainLossAsync(CallerContext caller, PostApRealizedFxRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var ccyCode = req.CurrencyCode.Trim().ToUpperInvariant();
            var ccy = await db.Currencies.AsNoTracking().FirstOrDefaultAsync(x => x.Code == ccyCode, ct)
                ?? throw new NotFoundDomainException($"Currency '{ccyCode}' not found.");
            var vend = await db.Vendors.AsNoTracking().FirstOrDefaultAsync(x => x.Id == req.VendorId, ct)
                ?? throw new NotFoundDomainException($"Vendor #{req.VendorId} not found.");
            var grp = await db.VendorPostingGroups.AsNoTracking().FirstAsync(x => x.Code == vend.PostingGroupCode, ct);

            var billLcy = Math.Round(req.ForeignAmount * req.BillFxRate, 2, MidpointRounding.ToEven);
            var setLcy = Math.Round(req.ForeignAmount * req.SettlementFxRate, 2, MidpointRounding.ToEven);
            // For AP: paying less LCY than billed = Gain (positive); paying more LCY than billed = Loss (negative)
            var gainLoss = Math.Round(billLcy - setLcy, 2, MidpointRounding.ToEven);
            if (gainLoss == 0m) return (object)new { posted = false, realizedGainLoss = 0m };

            var fxAccountId = gainLoss > 0m
                ? (ccy.RealizedGainsAccountId ?? throw new ValidationDomainException($"Currency '{ccyCode}' has no Realized Gains account configured."))
                : (ccy.RealizedLossesAccountId ?? throw new ValidationDomainException($"Currency '{ccyCode}' has no Realized Losses account configured."));

            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
                ? await FoundationService.AllocateNextNoAsync(db, "FX-AP", req.PostingDate, ct)
                : req.DocumentNo.Trim();
            var desc = $"Realized FX {(gainLoss > 0m ? "gain" : "loss")} on AP ({ccyCode} {req.ForeignAmount:N2})";

            await GlPostingEngine.PostEntriesAsync(db, caller,
            [
                new PostingLineInput(10, grp.PayablesAccountId, req.PostingDate, req.PostingDate, docNo, gainLoss, desc, SourceCode: "EXCHADJ"),
                new PostingLineInput(20, fxAccountId, req.PostingDate, req.PostingDate, docNo, -gainLoss, desc, SourceCode: "EXCHADJ")
            ], ct);

            return (object)new { posted = true, documentNo = docNo, realizedGainLoss = gainLoss };
        }, ct);
    }
}

public static class PurchasesAdvancedEndpoints
{
    public static RouteGroupBuilder MapPurchasesAdvancedEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var grp = bookGroup.MapGroup("/purchases").WithTags("Purchases");

        grp.MapGet("/returns", async (HttpContext ctx, string bookSlug, PurchasesAdvancedService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListReturnOrdersAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        grp.MapGet("/returns/{id:int}", async (HttpContext ctx, string bookSlug, int id, PurchasesAdvancedService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetReturnOrderAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));
        grp.MapPost("/returns", async (HttpContext ctx, string bookSlug, CreatePurchaseReturnRequest req, PurchasesAdvancedService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateReturnOrderAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        grp.MapPost("/returns/{id:int}/cancel", async (HttpContext ctx, string bookSlug, int id, PurchasesAdvancedService svc, CancellationToken ct) =>
            Results.Ok(await svc.CancelReturnOrderAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));
        grp.MapPost("/returns/{id:int}/ship-credit", async (HttpContext ctx, string bookSlug, int id, DateOnly postingDate, int offsetAccountId, PurchasesAdvancedService svc, CancellationToken ct) =>
            Results.Ok(await svc.ShipAndCreditReturnAsync(await resolveCaller(ctx, bookSlug, ct), id, postingDate, offsetAccountId, ct)));

        grp.MapGet("/debit-notes", async (HttpContext ctx, string bookSlug, PurchasesAdvancedService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListDebitNotesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        grp.MapPost("/debit-notes", async (HttpContext ctx, string bookSlug, PostPurchaseDebitNoteRequest req, PurchasesAdvancedService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostDebitNoteAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        grp.MapGet("/prepayments", async (HttpContext ctx, string bookSlug, PurchasesAdvancedService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListPrepaymentsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        grp.MapPost("/prepayments", async (HttpContext ctx, string bookSlug, PostPurchasePrepaymentRequest req, PurchasesAdvancedService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostPrepaymentAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        grp.MapPost("/prepayments/{id:int}/apply", async (HttpContext ctx, string bookSlug, int id, DateOnly postingDate, decimal amount, PurchasesAdvancedService svc, CancellationToken ct) =>
            Results.Ok(await svc.ApplyPrepaymentAsync(await resolveCaller(ctx, bookSlug, ct), id, postingDate, amount, ct)));

        grp.MapPost("/realized-fx", async (HttpContext ctx, string bookSlug, PostApRealizedFxRequest req, PurchasesAdvancedService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostRealizedFxGainLossAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        return bookGroup;
    }
}
