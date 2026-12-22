using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Inventory;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Purchases;

public sealed record CopyPurchaseDocumentRequest(int SourceDocumentId, PurchaseDocType? TargetType = null, DateOnly? PostingDate = null);
public sealed record CombineReceiptsRequest(List<int> ReceiptIds, DateOnly PostingDate, string Description = "");
public sealed record SuggestVendorPaymentsRequest(DateOnly LastPaymentDate, decimal? AvailableAmount = null, int? VendorId = null);
public sealed record SuggestedVendorPaymentLine(int VendorId, string VendorNo, string VendorName, int EntryId, string DocumentNo, DateOnly? DueDate, decimal SuggestedAmount);

public sealed class PurchasesParityService(IBookContextFactory factory, PurchasesService purchSvc, InventoryService invSvc)
{
    public Task<PurchaseDocument> ReleaseAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, true, async db =>
        {
            var doc = await db.Set<PurchaseDocument>().Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == id, ct)
                ?? throw new NotFoundDomainException($"Purchase document #{id} not found.");
            if (doc.Status != PurchaseDocStatus.Draft)
                throw new ConflictDomainException($"Only Draft documents can be released (current: {doc.Status}).");
            if (doc.Lines.Count == 0)
                throw new ValidationDomainException("Cannot release a document with no lines.");
            doc.Status = PurchaseDocStatus.Released;
            doc.Version++;
            await db.SaveChangesAsync(ct);
            return doc;
        }, ct);

    public Task<PurchaseDocument> ReopenAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, true, async db =>
        {
            var doc = await db.Set<PurchaseDocument>().FirstOrDefaultAsync(d => d.Id == id, ct)
                ?? throw new NotFoundDomainException($"Purchase document #{id} not found.");
            if (doc.Status != PurchaseDocStatus.Released)
                throw new ConflictDomainException($"Only Released documents can be reopened (current: {doc.Status}).");
            doc.Status = PurchaseDocStatus.Draft;
            doc.Version++;
            await db.SaveChangesAsync(ct);
            return doc;
        }, ct);

    public Task<PurchaseDocument> VoidAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, true, async db =>
        {
            var doc = await db.Set<PurchaseDocument>().FirstOrDefaultAsync(d => d.Id == id, ct)
                ?? throw new NotFoundDomainException($"Purchase document #{id} not found.");
            if (doc.Status is PurchaseDocStatus.Posted or PurchaseDocStatus.Reversed)
                throw new ConflictDomainException("Posted or reversed documents cannot be voided; use reverse/cancel instead.");
            doc.Status = PurchaseDocStatus.Voided;
            doc.Version++;
            await db.SaveChangesAsync(ct);
            return doc;
        }, ct);

    public Task<PurchaseDocument> ConvertQuoteToOrderAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, true, async db =>
        {
            var quote = await db.Set<PurchaseDocument>().Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == id, ct)
                ?? throw new NotFoundDomainException($"Purchase document #{id} not found.");
            if (quote.DocumentType != PurchaseDocType.Quote)
                throw new ValidationDomainException("Only Quote documents can be converted to an Order.");
            var order = new PurchaseDocument
            {
                DocumentNo = $"PO-{DateTime.UtcNow:yyyyMMddHHmmss}",
                DocumentType = PurchaseDocType.Order,
                SourceOrderId = quote.Id,
                VendorId = quote.VendorId,
                PostingDate = quote.PostingDate,
                DocumentDate = quote.DocumentDate,
                DueDate = quote.DueDate,
                VendorInvoiceNo = quote.VendorInvoiceNo,
                CurrencyCode = quote.CurrencyCode,
                PricesIncludeTax = quote.PricesIncludeTax,
                Description = quote.Description,
                NetAmount = quote.NetAmount,
                TaxAmount = quote.TaxAmount,
                GrossAmount = quote.GrossAmount,
                Status = PurchaseDocStatus.Draft,
                CreatedBy = caller.Email,
                Lines = quote.Lines.Select(l => new PurchaseDocumentLine
                {
                    LineNo = l.LineNo,
                    LineType = l.LineType,
                    GlAccountId = l.GlAccountId,
                    ItemId = l.ItemId,
                    FixedAssetId = l.FixedAssetId,
                    LocationCode = l.LocationCode,
                    FaBookCode = l.FaBookCode,
                    Description = l.Description,
                    Quantity = l.Quantity,
                    UnitCost = l.UnitCost,
                    VatProdGroupCode = l.VatProdGroupCode,
                    LineNetAmount = l.LineNetAmount,
                    LineTaxAmount = l.LineTaxAmount,
                    LineGrossAmount = l.LineGrossAmount
                }).ToList()
            };
            quote.Status = PurchaseDocStatus.Posted;
            db.Set<PurchaseDocument>().Add(order);
            await db.SaveChangesAsync(ct);
            return order;
        }, ct);

    public Task<PurchaseDocument> CopyDocumentAsync(CallerContext caller, CopyPurchaseDocumentRequest req, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, true, async db =>
        {
            var src = await db.Set<PurchaseDocument>().AsNoTracking().Include(d => d.Lines)
                .FirstOrDefaultAsync(d => d.Id == req.SourceDocumentId, ct)
                ?? throw new NotFoundDomainException($"Source purchase document #{req.SourceDocumentId} not found.");
            var targetType = req.TargetType ?? src.DocumentType;
            var postDate = req.PostingDate ?? DateOnly.FromDateTime(DateTime.UtcNow);
            var copy = new PurchaseDocument
            {
                DocumentNo = $"COPY-P-{DateTime.UtcNow:yyyyMMddHHmmss}",
                DocumentType = targetType,
                VendorId = src.VendorId,
                PostingDate = postDate,
                DocumentDate = postDate,
                DueDate = src.DueDate,
                VendorInvoiceNo = src.VendorInvoiceNo,
                CurrencyCode = src.CurrencyCode,
                PricesIncludeTax = src.PricesIncludeTax,
                Description = string.IsNullOrEmpty(src.Description) ? $"Copy of {src.DocumentNo}" : src.Description,
                NetAmount = src.NetAmount,
                TaxAmount = src.TaxAmount,
                GrossAmount = src.GrossAmount,
                Status = PurchaseDocStatus.Draft,
                CreatedBy = caller.Email,
                Lines = src.Lines.Select(l => new PurchaseDocumentLine
                {
                    LineNo = l.LineNo,
                    LineType = l.LineType,
                    GlAccountId = l.GlAccountId,
                    ItemId = l.ItemId,
                    FixedAssetId = l.FixedAssetId,
                    LocationCode = l.LocationCode,
                    FaBookCode = l.FaBookCode,
                    Description = l.Description,
                    Quantity = l.Quantity,
                    UnitCost = l.UnitCost,
                    VatProdGroupCode = l.VatProdGroupCode,
                    LineNetAmount = l.LineNetAmount,
                    LineTaxAmount = l.LineTaxAmount,
                    LineGrossAmount = l.LineGrossAmount
                }).ToList()
            };
            db.Set<PurchaseDocument>().Add(copy);
            await db.SaveChangesAsync(ct);
            return copy;
        }, ct);

    public Task<object> GetStatisticsAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var doc = await db.Set<PurchaseDocument>().AsNoTracking().Include(d => d.Lines)
                .FirstOrDefaultAsync(d => d.Id == id, ct)
                ?? throw new NotFoundDomainException($"Purchase document #{id} not found.");
            return (object)new
            {
                documentId = doc.Id,
                documentNo = doc.DocumentNo,
                documentType = doc.DocumentType.ToString(),
                status = doc.Status.ToString(),
                lineCount = doc.Lines.Count,
                totalQuantity = doc.Lines.Sum(l => l.Quantity),
                totalReceived = doc.Lines.Sum(l => l.QuantityReceived),
                totalInvoiced = doc.Lines.Sum(l => l.QuantityInvoiced),
                netAmount = doc.NetAmount,
                taxAmount = doc.TaxAmount,
                grossAmount = doc.GrossAmount,
                currencyCode = doc.CurrencyCode
            };
        }, ct);

    public Task<object> PreviewPostingAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var doc = await db.Set<PurchaseDocument>().AsNoTracking().Include(d => d.Lines)
                .FirstOrDefaultAsync(d => d.Id == id, ct)
                ?? throw new NotFoundDomainException($"Purchase document #{id} not found.");
            var vendor = await db.Set<Vendor>().AsNoTracking().FirstOrDefaultAsync(v => v.Id == doc.VendorId, ct)
                ?? throw new NotFoundDomainException($"Vendor #{doc.VendorId} not found.");
            var pg = await db.Set<VendorPostingGroup>().AsNoTracking().FirstOrDefaultAsync(g => g.Code == vendor.PostingGroupCode, ct)
                ?? throw new ValidationDomainException($"VendorPostingGroup '{vendor.PostingGroupCode}' not found.");

            var sign = doc.DocumentType == PurchaseDocType.CreditMemo ? -1m : 1m;
            var lines = new List<object>
            {
                new { accountId = pg.PayablesAccountId, side = sign > 0 ? "Credit" : "Debit", amount = Math.Abs(doc.GrossAmount), description = $"AP {vendor.VendorNo} {doc.DocumentNo}" }
            };
            foreach (var l in doc.Lines)
            {
                var expAcc = l.GlAccountId ?? pg.DefaultExpenseAccountId ?? 0;
                lines.Add(new { accountId = expAcc, side = sign > 0 ? "Debit" : "Credit", amount = Math.Abs(l.LineNetAmount), description = l.Description });
            }
            if (doc.TaxAmount != 0m)
                lines.Add(new { accountId = (int?)null, side = sign > 0 ? "Debit" : "Credit", amount = Math.Abs(doc.TaxAmount), description = "Input VAT / WHT (resolved on post)" });

            return (object)new { documentId = doc.Id, documentNo = doc.DocumentNo, previewLines = lines, netAmount = doc.NetAmount, taxAmount = doc.TaxAmount, grossAmount = doc.GrossAmount };
        }, ct);

    public Task<PurchaseDocument> CalculateInvoiceDiscountAsync(CallerContext caller, int id, decimal? discountPct, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, true, async db =>
        {
            var doc = await db.Set<PurchaseDocument>().Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == id, ct)
                ?? throw new NotFoundDomainException($"Purchase document #{id} not found.");
            if (doc.Status != PurchaseDocStatus.Draft)
                throw new ConflictDomainException("Invoice discount can only be calculated on Draft documents.");
            var pct = discountPct ?? 0m;
            if (pct <= 0m)
            {
                var rule = await db.Set<PurchaseInvoiceDiscount>().AsNoTracking()
                    .Where(r => r.MinimumAmount <= doc.NetAmount)
                    .OrderByDescending(r => r.MinimumAmount)
                    .FirstOrDefaultAsync(ct);
                pct = rule?.DiscountPct ?? 0m;
            }
            if (pct > 0m)
            {
                var factor = 1m - (pct / 100m);
                foreach (var l in doc.Lines)
                {
                    l.LineNetAmount = Math.Round(l.LineNetAmount * factor, 2, MidpointRounding.ToEven);
                    l.LineTaxAmount = Math.Round(l.LineTaxAmount * factor, 2, MidpointRounding.ToEven);
                    l.LineGrossAmount = l.LineNetAmount + l.LineTaxAmount;
                }
                doc.NetAmount = doc.Lines.Sum(l => l.LineNetAmount);
                doc.TaxAmount = doc.Lines.Sum(l => l.LineTaxAmount);
                doc.GrossAmount = doc.Lines.Sum(l => l.LineGrossAmount);
                doc.Version++;
                await db.SaveChangesAsync(ct);
            }
            return doc;
        }, ct);

    public async Task<object> UndoReceiptAsync(CallerContext caller, int receiptId, CancellationToken ct = default)
    {
        var rcpt = await factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.Set<PurchaseReceipt>().AsNoTracking().Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == receiptId, ct)
            ?? throw new NotFoundDomainException($"Purchase receipt #{receiptId} not found."), ct);

        if (rcpt.TransactionNo.HasValue)
            await invSvc.ReverseInventoryTransactionAsync(caller, new ReverseInventoryTransactionRequest(rcpt.TransactionNo.Value, DateOnly.FromDateTime(DateTime.UtcNow), $"Undo {rcpt.ReceiptNo}"));

        await factory.WriteBookAsync(caller, true, async db =>
        {
            var orderLines = await db.Set<PurchaseDocumentLine>().Where(l => l.DocumentId == rcpt.OrderId).ToListAsync(ct);
            foreach (var rl in rcpt.Lines)
            {
                var ol = orderLines.FirstOrDefault(x => x.Id == rl.OrderLineId);
                if (ol != null) ol.QuantityReceived = Math.Max(0m, ol.QuantityReceived - rl.Quantity);
            }
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);

        return new { undoneReceiptId = receiptId, receiptNo = rcpt.ReceiptNo, reversedTxNo = rcpt.TransactionNo };
    }

    public Task<PurchaseDocument> GetReceiptLinesIntoInvoiceAsync(CallerContext caller, int invoiceId, List<int> receiptIds, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, true, async db =>
        {
            var inv = await db.Set<PurchaseDocument>().Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == invoiceId, ct)
                ?? throw new NotFoundDomainException($"Purchase invoice #{invoiceId} not found.");
            if (inv.Status != PurchaseDocStatus.Draft)
                throw new ConflictDomainException("Only Draft invoices can pull receipt lines.");

            var receipts = await db.Set<PurchaseReceipt>().AsNoTracking().Include(r => r.Lines)
                .Where(r => receiptIds.Contains(r.Id) && r.VendorId == inv.VendorId)
                .ToListAsync(ct);
            var nextLine = inv.Lines.Count == 0 ? 10 : inv.Lines.Max(l => l.LineNo) + 10;
            foreach (var r in receipts)
            {
                var orderLines = await db.Set<PurchaseDocumentLine>().AsNoTracking().Where(l => l.DocumentId == r.OrderId).ToDictionaryAsync(l => l.Id, ct);
                foreach (var rl in r.Lines)
                {
                    if (!orderLines.TryGetValue(rl.OrderLineId, out var ol)) continue;
                    var net = Math.Round(rl.Quantity * ol.UnitCost, 2, MidpointRounding.ToEven);
                    inv.Lines.Add(new PurchaseDocumentLine
                    {
                        LineNo = nextLine,
                        LineType = ol.LineType,
                        GlAccountId = ol.GlAccountId,
                        ItemId = ol.ItemId,
                        LocationCode = rl.LocationCode,
                        Description = $"{ol.Description} (Rcpt {r.ReceiptNo})",
                        Quantity = rl.Quantity,
                        UnitCost = ol.UnitCost,
                        VatProdGroupCode = ol.VatProdGroupCode,
                        LineNetAmount = net,
                        LineTaxAmount = 0m,
                        LineGrossAmount = net
                    });
                    nextLine += 10;
                }
            }
            inv.NetAmount = inv.Lines.Sum(l => l.LineNetAmount);
            inv.TaxAmount = inv.Lines.Sum(l => l.LineTaxAmount);
            inv.GrossAmount = inv.Lines.Sum(l => l.LineGrossAmount);
            await db.SaveChangesAsync(ct);
            return inv;
        }, ct);

    public async Task<PurchaseDocument> CombineReceiptsToInvoiceAsync(CallerContext caller, CombineReceiptsRequest req, CancellationToken ct = default)
    {
        if (req.ReceiptIds == null || req.ReceiptIds.Count == 0)
            throw new ValidationDomainException("At least one ReceiptId is required.");

        var firstRcpt = await factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.Set<PurchaseReceipt>().AsNoTracking().FirstOrDefaultAsync(r => r.Id == req.ReceiptIds[0], ct)
            ?? throw new NotFoundDomainException($"Purchase receipt #{req.ReceiptIds[0]} not found."), ct);

        var draft = await factory.WriteBookAsync(caller, true, async db =>
        {
            var doc = new PurchaseDocument
            {
                DocumentNo = $"COMB-PI-{DateTime.UtcNow:yyyyMMddHHmmss}",
                DocumentType = PurchaseDocType.Invoice,
                VendorId = firstRcpt.VendorId,
                PostingDate = req.PostingDate,
                DocumentDate = req.PostingDate,
                Description = string.IsNullOrWhiteSpace(req.Description) ? "Combined Receipts Invoice" : req.Description.Trim(),
                Status = PurchaseDocStatus.Draft,
                CreatedBy = caller.Email
            };
            db.Set<PurchaseDocument>().Add(doc);
            await db.SaveChangesAsync(ct);
            return doc;
        }, ct);

        return await GetReceiptLinesIntoInvoiceAsync(caller, draft.Id, req.ReceiptIds, ct);
    }

    public Task<PurchaseDocument> CancelPostedInvoiceAsync(CallerContext caller, int invoiceId, DateOnly? postingDate, CancellationToken ct = default) =>
        purchSvc.ReverseDocumentAsync(caller, invoiceId, new ReversePurchaseDocumentRequest(postingDate ?? DateOnly.FromDateTime(DateTime.UtcNow)), ct);

    public async Task<object> CorrectPostedInvoiceAsync(CallerContext caller, int invoiceId, DateOnly? postingDate, CancellationToken ct = default)
    {
        var cancelled = await purchSvc.ReverseDocumentAsync(caller, invoiceId, new ReversePurchaseDocumentRequest(postingDate ?? DateOnly.FromDateTime(DateTime.UtcNow)), ct);
        var replacement = await CopyDocumentAsync(caller, new CopyPurchaseDocumentRequest(invoiceId, PurchaseDocType.Invoice, postingDate), ct);
        return new { cancelledDocumentId = cancelled.Id, replacementDraftId = replacement.Id, replacementDocumentNo = replacement.DocumentNo };
    }

    public Task<List<SuggestedVendorPaymentLine>> SuggestPaymentsAsync(CallerContext caller, SuggestVendorPaymentsRequest req, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var q = db.Set<VendLedgerEntry>().AsNoTracking()
                .Where(e => e.Open && !e.Reversed && e.RemainingAmount < 0m && (e.DueDate == null || e.DueDate <= req.LastPaymentDate));
            if (req.VendorId.HasValue)
                q = q.Where(e => e.VendorId == req.VendorId.Value);

            var entries = await q.OrderBy(e => e.DueDate).ThenBy(e => e.Id).ToListAsync(ct);
            var vendIds = entries.Select(e => e.VendorId).Distinct().ToList();
            var vendors = await db.Set<Vendor>().AsNoTracking().Where(v => vendIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, ct);

            var remainingBudget = req.AvailableAmount ?? decimal.MaxValue;
            var result = new List<SuggestedVendorPaymentLine>();
            foreach (var e in entries)
            {
                if (remainingBudget <= 0m) break;
                var owed = Math.Abs(e.RemainingAmount);
                var pay = Math.Min(owed, remainingBudget);
                remainingBudget -= pay;
                vendors.TryGetValue(e.VendorId, out var v);
                result.Add(new SuggestedVendorPaymentLine(e.VendorId, v?.VendorNo ?? "", v?.Name ?? "", e.Id, e.DocumentNo, e.DueDate, pay));
            }
            return result;
        }, ct);
}

public static class PurchasesParityEndpoints
{
    public static RouteGroupBuilder MapPurchasesParityEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var p = bookGroup.MapGroup("/purchases").WithTags("Purchases Parity");
        p.MapPost("/documents/{id:int}/release", async (HttpContext ctx, string bookSlug, int id, PurchasesParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.ReleaseAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));
        p.MapPost("/documents/{id:int}/reopen", async (HttpContext ctx, string bookSlug, int id, PurchasesParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.ReopenAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));
        p.MapPost("/documents/{id:int}/void", async (HttpContext ctx, string bookSlug, int id, PurchasesParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.VoidAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));
        p.MapPost("/documents/{id:int}/convert-to-order", async (HttpContext ctx, string bookSlug, int id, PurchasesParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.ConvertQuoteToOrderAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));
        p.MapPost("/documents/copy", async (HttpContext ctx, string bookSlug, CopyPurchaseDocumentRequest req, PurchasesParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.CopyDocumentAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        p.MapPost("/documents/{id:int}/preview-posting", async (HttpContext ctx, string bookSlug, int id, PurchasesParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.PreviewPostingAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));
        p.MapGet("/documents/{id:int}/statistics", async (HttpContext ctx, string bookSlug, int id, PurchasesParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetStatisticsAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));
        p.MapPost("/documents/{id:int}/calculate-invoice-discount", async (HttpContext ctx, string bookSlug, int id, decimal? discountPct, PurchasesParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.CalculateInvoiceDiscountAsync(await resolveCaller(ctx, bookSlug, ct), id, discountPct, ct)));
        p.MapPost("/receipts/{id:int}/undo", async (HttpContext ctx, string bookSlug, int id, PurchasesParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.UndoReceiptAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));
        p.MapPost("/documents/{id:int}/get-receipt-lines", async (HttpContext ctx, string bookSlug, int id, List<int> receiptIds, PurchasesParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetReceiptLinesIntoInvoiceAsync(await resolveCaller(ctx, bookSlug, ct), id, receiptIds, ct)));
        p.MapPost("/receipts/combine-invoice", async (HttpContext ctx, string bookSlug, CombineReceiptsRequest req, PurchasesParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.CombineReceiptsToInvoiceAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        p.MapPost("/invoices/{id:int}/cancel", async (HttpContext ctx, string bookSlug, int id, DateOnly? postingDate, PurchasesParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.CancelPostedInvoiceAsync(await resolveCaller(ctx, bookSlug, ct), id, postingDate, ct)));
        p.MapPost("/invoices/{id:int}/correct", async (HttpContext ctx, string bookSlug, int id, DateOnly? postingDate, PurchasesParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.CorrectPostedInvoiceAsync(await resolveCaller(ctx, bookSlug, ct), id, postingDate, ct)));
        p.MapPost("/payments/suggest", async (HttpContext ctx, string bookSlug, SuggestVendorPaymentsRequest req, PurchasesParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.SuggestPaymentsAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        return bookGroup;
    }
}
