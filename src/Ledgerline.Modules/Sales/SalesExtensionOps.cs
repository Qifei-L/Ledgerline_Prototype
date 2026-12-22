using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Inventory;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Sales;

public sealed record CopySalesDocumentRequest(int SourceDocumentId, SalesDocType? TargetType = null, DateOnly? PostingDate = null);
public sealed record CombineShipmentsRequest(List<int> ShipmentIds, DateOnly PostingDate, string Description = "");
public sealed record SuggestRemindersRequest(DateOnly AsOfDate, int GraceDays = 0, int? CustomerId = null);
public sealed record SuggestedReminderLine(int CustomerId, string CustomerNo, string CustomerName, int EntryId, string DocumentNo, DateOnly? DueDate, int DaysOverdue, decimal RemainingAmount);

public sealed class SalesParityService(IBookContextFactory factory, SalesService salesSvc, InventoryService invSvc)
{
    public Task<SalesDocument> ReleaseAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, true, async db =>
        {
            var doc = await db.Set<SalesDocument>().Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == id, ct)
                ?? throw new NotFoundDomainException($"Sales document #{id} not found.");
            if (doc.Status != SalesDocStatus.Draft)
                throw new ConflictDomainException($"Only Draft documents can be released (current: {doc.Status}).");
            if (doc.Lines.Count == 0)
                throw new ValidationDomainException("Cannot release a document with no lines.");
            doc.Status = SalesDocStatus.Released;
            doc.Version++;
            await db.SaveChangesAsync(ct);
            return doc;
        }, ct);

    public Task<SalesDocument> ReopenAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, true, async db =>
        {
            var doc = await db.Set<SalesDocument>().FirstOrDefaultAsync(d => d.Id == id, ct)
                ?? throw new NotFoundDomainException($"Sales document #{id} not found.");
            if (doc.Status != SalesDocStatus.Released)
                throw new ConflictDomainException($"Only Released documents can be reopened (current: {doc.Status}).");
            doc.Status = SalesDocStatus.Draft;
            doc.Version++;
            await db.SaveChangesAsync(ct);
            return doc;
        }, ct);

    public Task<SalesDocument> VoidAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, true, async db =>
        {
            var doc = await db.Set<SalesDocument>().FirstOrDefaultAsync(d => d.Id == id, ct)
                ?? throw new NotFoundDomainException($"Sales document #{id} not found.");
            if (doc.Status is SalesDocStatus.Posted or SalesDocStatus.Reversed)
                throw new ConflictDomainException("Posted or reversed documents cannot be voided; use reverse/cancel instead.");
            doc.Status = SalesDocStatus.Voided;
            doc.Version++;
            await db.SaveChangesAsync(ct);
            return doc;
        }, ct);

    public Task<SalesDocument> ConvertQuoteToOrderAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, true, async db =>
        {
            var quote = await db.Set<SalesDocument>().Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == id, ct)
                ?? throw new NotFoundDomainException($"Sales document #{id} not found.");
            if (quote.DocumentType != SalesDocType.Quote)
                throw new ValidationDomainException("Only Quote documents can be converted to an Order.");
            var order = new SalesDocument
            {
                DocumentNo = $"SO-{DateTime.UtcNow:yyyyMMddHHmmss}",
                DocumentType = SalesDocType.Order,
                SourceOrderId = quote.Id,
                CustomerId = quote.CustomerId,
                PostingDate = quote.PostingDate,
                DocumentDate = quote.DocumentDate,
                DueDate = quote.DueDate,
                ExternalDocumentNo = quote.ExternalDocumentNo,
                CurrencyCode = quote.CurrencyCode,
                PricesIncludeTax = quote.PricesIncludeTax,
                Description = quote.Description,
                NetAmount = quote.NetAmount,
                TaxAmount = quote.TaxAmount,
                GrossAmount = quote.GrossAmount,
                Status = SalesDocStatus.Draft,
                CreatedBy = caller.Email,
                Lines = quote.Lines.Select(l => new SalesDocumentLine
                {
                    LineNo = l.LineNo,
                    LineType = l.LineType,
                    GlAccountId = l.GlAccountId,
                    ItemId = l.ItemId,
                    LocationCode = l.LocationCode,
                    LotNo = l.LotNo,
                    SerialNo = l.SerialNo,
                    Description = l.Description,
                    Quantity = l.Quantity,
                    UnitPrice = l.UnitPrice,
                    VatProdGroupCode = l.VatProdGroupCode,
                    LineNetAmount = l.LineNetAmount,
                    LineTaxAmount = l.LineTaxAmount,
                    LineGrossAmount = l.LineGrossAmount
                }).ToList()
            };
            quote.Status = SalesDocStatus.Posted;
            db.Set<SalesDocument>().Add(order);
            await db.SaveChangesAsync(ct);
            return order;
        }, ct);

    public Task<SalesDocument> CopyDocumentAsync(CallerContext caller, CopySalesDocumentRequest req, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, true, async db =>
        {
            var src = await db.Set<SalesDocument>().AsNoTracking().Include(d => d.Lines)
                .FirstOrDefaultAsync(d => d.Id == req.SourceDocumentId, ct)
                ?? throw new NotFoundDomainException($"Source sales document #{req.SourceDocumentId} not found.");
            var targetType = req.TargetType ?? src.DocumentType;
            var postDate = req.PostingDate ?? DateOnly.FromDateTime(DateTime.UtcNow);
            var copy = new SalesDocument
            {
                DocumentNo = $"COPY-{DateTime.UtcNow:yyyyMMddHHmmss}",
                DocumentType = targetType,
                CustomerId = src.CustomerId,
                PostingDate = postDate,
                DocumentDate = postDate,
                DueDate = src.DueDate,
                ExternalDocumentNo = src.ExternalDocumentNo,
                CurrencyCode = src.CurrencyCode,
                PricesIncludeTax = src.PricesIncludeTax,
                Description = string.IsNullOrEmpty(src.Description) ? $"Copy of {src.DocumentNo}" : src.Description,
                NetAmount = src.NetAmount,
                TaxAmount = src.TaxAmount,
                GrossAmount = src.GrossAmount,
                Status = SalesDocStatus.Draft,
                CreatedBy = caller.Email,
                Lines = src.Lines.Select(l => new SalesDocumentLine
                {
                    LineNo = l.LineNo,
                    LineType = l.LineType,
                    GlAccountId = l.GlAccountId,
                    ItemId = l.ItemId,
                    LocationCode = l.LocationCode,
                    Description = l.Description,
                    Quantity = l.Quantity,
                    UnitPrice = l.UnitPrice,
                    VatProdGroupCode = l.VatProdGroupCode,
                    LineNetAmount = l.LineNetAmount,
                    LineTaxAmount = l.LineTaxAmount,
                    LineGrossAmount = l.LineGrossAmount
                }).ToList()
            };
            db.Set<SalesDocument>().Add(copy);
            await db.SaveChangesAsync(ct);
            return copy;
        }, ct);

    public Task<object> GetStatisticsAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var doc = await db.Set<SalesDocument>().AsNoTracking().Include(d => d.Lines)
                .FirstOrDefaultAsync(d => d.Id == id, ct)
                ?? throw new NotFoundDomainException($"Sales document #{id} not found.");
            return (object)new
            {
                documentId = doc.Id,
                documentNo = doc.DocumentNo,
                documentType = doc.DocumentType.ToString(),
                status = doc.Status.ToString(),
                lineCount = doc.Lines.Count,
                totalQuantity = doc.Lines.Sum(l => l.Quantity),
                totalShipped = doc.Lines.Sum(l => l.QuantityShipped),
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
            var doc = await db.Set<SalesDocument>().AsNoTracking().Include(d => d.Lines)
                .FirstOrDefaultAsync(d => d.Id == id, ct)
                ?? throw new NotFoundDomainException($"Sales document #{id} not found.");
            var cust = await db.Set<Customer>().AsNoTracking().FirstOrDefaultAsync(c => c.Id == doc.CustomerId, ct)
                ?? throw new NotFoundDomainException($"Customer #{doc.CustomerId} not found.");
            var pg = await db.Set<CustomerPostingGroup>().AsNoTracking().FirstOrDefaultAsync(g => g.Code == cust.PostingGroupCode, ct)
                ?? throw new ValidationDomainException($"CustomerPostingGroup '{cust.PostingGroupCode}' not found.");

            var sign = doc.DocumentType == SalesDocType.CreditMemo ? -1m : 1m;
            var lines = new List<object>
            {
                new { accountId = pg.ReceivablesAccountId, side = sign > 0 ? "Debit" : "Credit", amount = Math.Abs(doc.GrossAmount), description = $"AR {cust.CustomerNo} {doc.DocumentNo}" }
            };
            foreach (var l in doc.Lines)
            {
                var revAcc = l.GlAccountId ?? pg.SalesRevenueAccountId ?? 0;
                lines.Add(new { accountId = revAcc, side = sign > 0 ? "Credit" : "Debit", amount = Math.Abs(l.LineNetAmount), description = l.Description });
            }
            if (doc.TaxAmount != 0m)
                lines.Add(new { accountId = (int?)null, side = sign > 0 ? "Credit" : "Debit", amount = Math.Abs(doc.TaxAmount), description = "Output VAT (resolved on post)" });

            return (object)new { documentId = doc.Id, documentNo = doc.DocumentNo, previewLines = lines, netAmount = doc.NetAmount, taxAmount = doc.TaxAmount, grossAmount = doc.GrossAmount };
        }, ct);

    public Task<SalesDocument> CalculateInvoiceDiscountAsync(CallerContext caller, int id, decimal? discountPct, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, true, async db =>
        {
            var doc = await db.Set<SalesDocument>().Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == id, ct)
                ?? throw new NotFoundDomainException($"Sales document #{id} not found.");
            if (doc.Status != SalesDocStatus.Draft)
                throw new ConflictDomainException("Invoice discount can only be calculated on Draft documents.");
            var pct = discountPct ?? 0m;
            if (pct <= 0m)
            {
                var rule = await db.Set<SalesInvoiceDiscount>().AsNoTracking()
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

    public async Task<object> UndoShipmentAsync(CallerContext caller, int shipmentId, CancellationToken ct = default)
    {
        var ship = await factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.Set<SalesShipment>().AsNoTracking().Include(s => s.Lines).FirstOrDefaultAsync(s => s.Id == shipmentId, ct)
            ?? throw new NotFoundDomainException($"Sales shipment #{shipmentId} not found."), ct);

        if (ship.TransactionNo.HasValue)
            await invSvc.ReverseInventoryTransactionAsync(caller, new ReverseInventoryTransactionRequest(ship.TransactionNo.Value, DateOnly.FromDateTime(DateTime.UtcNow), $"Undo {ship.ShipmentNo}"));

        await factory.WriteBookAsync(caller, true, async db =>
        {
            var orderLines = await db.Set<SalesDocumentLine>().Where(l => l.DocumentId == ship.OrderId).ToListAsync(ct);
            foreach (var sl in ship.Lines)
            {
                var ol = orderLines.FirstOrDefault(x => x.Id == sl.OrderLineId);
                if (ol != null) ol.QuantityShipped = Math.Max(0m, ol.QuantityShipped - sl.Quantity);
            }
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);

        return new { undoneShipmentId = shipmentId, shipmentNo = ship.ShipmentNo, reversedTxNo = ship.TransactionNo };
    }

    public Task<SalesDocument> GetShipmentLinesIntoInvoiceAsync(CallerContext caller, int invoiceId, List<int> shipmentIds, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, true, async db =>
        {
            var inv = await db.Set<SalesDocument>().Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == invoiceId, ct)
                ?? throw new NotFoundDomainException($"Sales invoice #{invoiceId} not found.");
            if (inv.Status != SalesDocStatus.Draft)
                throw new ConflictDomainException("Only Draft invoices can pull shipment lines.");

            var shipments = await db.Set<SalesShipment>().AsNoTracking().Include(s => s.Lines)
                .Where(s => shipmentIds.Contains(s.Id) && s.CustomerId == inv.CustomerId)
                .ToListAsync(ct);
            var nextLine = inv.Lines.Count == 0 ? 10 : inv.Lines.Max(l => l.LineNo) + 10;
            foreach (var s in shipments)
            {
                var orderLines = await db.Set<SalesDocumentLine>().AsNoTracking().Where(l => l.DocumentId == s.OrderId).ToDictionaryAsync(l => l.Id, ct);
                foreach (var sl in s.Lines)
                {
                    if (!orderLines.TryGetValue(sl.OrderLineId, out var ol)) continue;
                    var net = Math.Round(sl.Quantity * ol.UnitPrice, 2, MidpointRounding.ToEven);
                    inv.Lines.Add(new SalesDocumentLine
                    {
                        LineNo = nextLine,
                        LineType = ol.LineType,
                        GlAccountId = ol.GlAccountId,
                        ItemId = ol.ItemId,
                        LocationCode = sl.LocationCode,
                        Description = $"{ol.Description} (Ship {s.ShipmentNo})",
                        Quantity = sl.Quantity,
                        UnitPrice = ol.UnitPrice,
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

    public async Task<SalesDocument> CombineShipmentsToInvoiceAsync(CallerContext caller, CombineShipmentsRequest req, CancellationToken ct = default)
    {
        if (req.ShipmentIds == null || req.ShipmentIds.Count == 0)
            throw new ValidationDomainException("At least one ShipmentId is required.");

        var firstShip = await factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.Set<SalesShipment>().AsNoTracking().FirstOrDefaultAsync(s => s.Id == req.ShipmentIds[0], ct)
            ?? throw new NotFoundDomainException($"Sales shipment #{req.ShipmentIds[0]} not found."), ct);

        var draft = await factory.WriteBookAsync(caller, true, async db =>
        {
            var doc = new SalesDocument
            {
                DocumentNo = $"COMB-SI-{DateTime.UtcNow:yyyyMMddHHmmss}",
                DocumentType = SalesDocType.Invoice,
                CustomerId = firstShip.CustomerId,
                PostingDate = req.PostingDate,
                DocumentDate = req.PostingDate,
                Description = string.IsNullOrWhiteSpace(req.Description) ? "Combined Shipments Invoice" : req.Description.Trim(),
                Status = SalesDocStatus.Draft,
                CreatedBy = caller.Email
            };
            db.Set<SalesDocument>().Add(doc);
            await db.SaveChangesAsync(ct);
            return doc;
        }, ct);

        return await GetShipmentLinesIntoInvoiceAsync(caller, draft.Id, req.ShipmentIds, ct);
    }

    public Task<SalesDocument> CancelPostedInvoiceAsync(CallerContext caller, int invoiceId, DateOnly? postingDate, CancellationToken ct = default) =>
        salesSvc.ReverseDocumentAsync(caller, invoiceId, new ReverseSalesDocumentRequest(postingDate ?? DateOnly.FromDateTime(DateTime.UtcNow)), ct);

    public async Task<object> CorrectPostedInvoiceAsync(CallerContext caller, int invoiceId, DateOnly? postingDate, CancellationToken ct = default)
    {
        var cancelled = await salesSvc.ReverseDocumentAsync(caller, invoiceId, new ReverseSalesDocumentRequest(postingDate ?? DateOnly.FromDateTime(DateTime.UtcNow)), ct);
        var replacement = await CopyDocumentAsync(caller, new CopySalesDocumentRequest(invoiceId, SalesDocType.Invoice, postingDate), ct);
        return new { cancelledDocumentId = cancelled.Id, replacementDraftId = replacement.Id, replacementDocumentNo = replacement.DocumentNo };
    }

    public Task<List<SuggestedReminderLine>> SuggestRemindersAsync(CallerContext caller, SuggestRemindersRequest req, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var cutoff = req.AsOfDate.AddDays(-Math.Max(0, req.GraceDays));
            var q = db.Set<CustLedgerEntry>().AsNoTracking()
                .Where(e => e.Open && !e.Reversed && e.RemainingAmount > 0m && e.DueDate != null && e.DueDate <= cutoff);
            if (req.CustomerId.HasValue)
                q = q.Where(e => e.CustomerId == req.CustomerId.Value);

            var entries = await q.OrderBy(e => e.CustomerId).ThenBy(e => e.DueDate).ToListAsync(ct);
            var custIds = entries.Select(e => e.CustomerId).Distinct().ToList();
            var custs = await db.Set<Customer>().AsNoTracking().Where(c => custIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);

            return entries.Select(e =>
            {
                custs.TryGetValue(e.CustomerId, out var c);
                var days = e.DueDate.HasValue ? req.AsOfDate.DayNumber - e.DueDate.Value.DayNumber : 0;
                return new SuggestedReminderLine(e.CustomerId, c?.CustomerNo ?? "", c?.Name ?? "", e.Id, e.DocumentNo, e.DueDate, days, e.RemainingAmount);
            }).ToList();
        }, ct);
}

public static class SalesParityEndpoints
{
    public static RouteGroupBuilder MapSalesParityEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var s = bookGroup.MapGroup("/sales").WithTags("Sales Parity");
        s.MapPost("/documents/{id:int}/release", async (HttpContext ctx, string bookSlug, int id, SalesParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.ReleaseAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));
        s.MapPost("/documents/{id:int}/reopen", async (HttpContext ctx, string bookSlug, int id, SalesParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.ReopenAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));
        s.MapPost("/documents/{id:int}/void", async (HttpContext ctx, string bookSlug, int id, SalesParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.VoidAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));
        s.MapPost("/documents/{id:int}/convert-to-order", async (HttpContext ctx, string bookSlug, int id, SalesParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.ConvertQuoteToOrderAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));
        s.MapPost("/documents/copy", async (HttpContext ctx, string bookSlug, CopySalesDocumentRequest req, SalesParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.CopyDocumentAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        s.MapPost("/documents/{id:int}/preview-posting", async (HttpContext ctx, string bookSlug, int id, SalesParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.PreviewPostingAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));
        s.MapGet("/documents/{id:int}/statistics", async (HttpContext ctx, string bookSlug, int id, SalesParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetStatisticsAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));
        s.MapPost("/documents/{id:int}/calculate-invoice-discount", async (HttpContext ctx, string bookSlug, int id, decimal? discountPct, SalesParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.CalculateInvoiceDiscountAsync(await resolveCaller(ctx, bookSlug, ct), id, discountPct, ct)));
        s.MapPost("/shipments/{id:int}/undo", async (HttpContext ctx, string bookSlug, int id, SalesParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.UndoShipmentAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));
        s.MapPost("/documents/{id:int}/get-shipment-lines", async (HttpContext ctx, string bookSlug, int id, List<int> shipmentIds, SalesParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetShipmentLinesIntoInvoiceAsync(await resolveCaller(ctx, bookSlug, ct), id, shipmentIds, ct)));
        s.MapPost("/shipments/combine-invoice", async (HttpContext ctx, string bookSlug, CombineShipmentsRequest req, SalesParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.CombineShipmentsToInvoiceAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        s.MapPost("/invoices/{id:int}/cancel", async (HttpContext ctx, string bookSlug, int id, DateOnly? postingDate, SalesParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.CancelPostedInvoiceAsync(await resolveCaller(ctx, bookSlug, ct), id, postingDate, ct)));
        s.MapPost("/invoices/{id:int}/correct", async (HttpContext ctx, string bookSlug, int id, DateOnly? postingDate, SalesParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.CorrectPostedInvoiceAsync(await resolveCaller(ctx, bookSlug, ct), id, postingDate, ct)));
        s.MapPost("/reminders/suggest", async (HttpContext ctx, string bookSlug, SuggestRemindersRequest req, SalesParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.SuggestRemindersAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        return bookGroup;
    }
}
