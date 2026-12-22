using System.Text;
using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Foundation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Journals;

public sealed record CopyVoucherRequest(DateOnly? PostingDate = null, string? Description = null);
public sealed record BatchPostResult(string BatchCode, int PostedCount, List<int> PostedVoucherIds, List<int> TransactionNos);
public sealed record PaymentFromSuggestionItem(int VendorId, decimal Amount, string Description = "");

public sealed record CreatePaymentFromSuggestionRequest(
    int BankAccountId,
    DateOnly PostingDate,
    List<PaymentFromSuggestionItem> Lines,
    string Description = "Suggested Vendor Payments",
    bool AutoPost = false);

public sealed class JournalsParityService(IBookContextFactory factory, VoucherService voucherSvc)
{
    public Task<JournalVoucher> VoidVoucherAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, true, async db =>
        {
            var v = await db.Set<JournalVoucher>().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Journal voucher #{id} not found.");
            if (v.Status != DocumentStatus.Draft)
                throw new ConflictDomainException($"Only Draft vouchers can be voided (current: {v.Status}).");
            v.Status = DocumentStatus.Voided;
            v.Version++;
            await db.SaveChangesAsync(ct);
            return v;
        }, ct);

    public Task<JournalVoucher> CopyVoucherAsync(CallerContext caller, int id, CopyVoucherRequest? req = null, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, true, async db =>
        {
            var src = await db.Set<JournalVoucher>().AsNoTracking().Include(x => x.Lines)
                .FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Journal voucher #{id} not found.");
            var postDate = req?.PostingDate ?? DateOnly.FromDateTime(DateTime.UtcNow);
            var copy = new JournalVoucher
            {
                VoucherNo = $"JV-COPY-{DateTime.UtcNow:yyyyMMddHHmmss}",
                PostingDate = postDate,
                DocumentDate = postDate,
                Description = string.IsNullOrWhiteSpace(req?.Description) ? $"Copy of {src.VoucherNo}" : req.Description.Trim(),
                ExternalDocumentNo = src.ExternalDocumentNo,
                SourceCode = src.SourceCode,
                ReasonCode = src.ReasonCode,
                Status = DocumentStatus.Draft,
                CreatedBy = caller.Email,
                Lines = src.Lines.OrderBy(l => l.LineNo).Select(l => new JournalVoucherLine
                {
                    LineNo = l.LineNo,
                    AccountType = l.AccountType,
                    SubledgerAccountId = l.SubledgerAccountId,
                    FaBookCode = l.FaBookCode,
                    FaPostingType = l.FaPostingType,
                    AccountId = l.AccountId,
                    Description = l.Description,
                    Amount = l.Amount,
                    Correction = l.Correction,
                    SourceCurrencyCode = l.SourceCurrencyCode,
                    SourceAmount = l.SourceAmount,
                    AcyAmount = l.AcyAmount,
                    DimensionSetId = l.DimensionSetId
                }).ToList()
            };
            db.Set<JournalVoucher>().Add(copy);
            await db.SaveChangesAsync(ct);
            return copy;
        }, ct);

    public async Task<BatchPostResult> PostBatchAsync(CallerContext caller, string batchCode, CancellationToken ct = default)
    {
        var norm = batchCode.Trim().ToUpperInvariant();
        var draftIds = await factory.ReadBookAsync(caller.BookSchema, db => db.Set<JournalVoucher>().AsNoTracking()
            .Where(v => v.Status == DocumentStatus.Draft &&
                        (v.SourceCode.ToUpper() == norm || v.VoucherNo.ToUpper().StartsWith(norm)))
            .OrderBy(v => v.Id)
            .Select(v => v.Id)
            .ToListAsync(ct), ct);

        var postedIds = new List<int>();
        var txNos = new List<int>();
        foreach (var vid in draftIds)
        {
            var posted = await voucherSvc.PostVoucherAsync(caller, vid, ct);
            postedIds.Add(vid);
            txNos.Add(posted.TransactionNo);
        }

        return new BatchPostResult(norm, postedIds.Count, postedIds, txNos);
    }

    public Task<string> ExportVoucherCsvAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var v = await db.Set<JournalVoucher>().AsNoTracking().Include(x => x.Lines)
                .FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Journal voucher #{id} not found.");
            var sb = new StringBuilder();
            sb.AppendLine("VoucherNo,PostingDate,Status,LineNo,AccountType,SubledgerAccountId,AccountId,Description,Debit,Credit");
            foreach (var l in v.Lines.OrderBy(x => x.LineNo))
            {
                var dr = l.Amount > 0m ? l.Amount : 0m;
                var cr = l.Amount < 0m ? Math.Abs(l.Amount) : 0m;
                var desc = (l.Description ?? "").Replace("\"", "\"\"");
                sb.AppendLine($"\"{v.VoucherNo}\",{v.PostingDate:yyyy-MM-dd},{v.Status},{l.LineNo},{l.AccountType},{l.SubledgerAccountId},{l.AccountId},\"{desc}\",{dr:F2},{cr:F2}");
            }
            return sb.ToString();
        }, ct);

    public async Task<VoucherDetailView> CreatePaymentFromSuggestionAsync(CallerContext caller, CreatePaymentFromSuggestionRequest req, CancellationToken ct = default)
    {
        if (req.Lines == null || req.Lines.Count == 0)
            throw new ValidationDomainException("At least one payment suggestion line is required.");

        var total = req.Lines.Sum(l => l.Amount);
        if (total <= 0m)
            throw new ValidationDomainException("Total payment amount must be > 0.");

        var voucherLines = new List<VoucherLineInput>();
        foreach (var l in req.Lines)
        {
            if (l.Amount <= 0m) throw new ValidationDomainException("Each suggested payment amount must be > 0.");
            voucherLines.Add(new VoucherLineInput(
                AccountId: 0,
                Description: string.IsNullOrWhiteSpace(l.Description) ? $"AP Payment Vendor #{l.VendorId}" : l.Description.Trim(),
                Amount: l.Amount,
                AccountType: JournalAccountType.Vendor,
                SubledgerAccountId: l.VendorId));
        }
        voucherLines.Add(new VoucherLineInput(
            AccountId: 0,
            Description: req.Description,
            Amount: -total,
            AccountType: JournalAccountType.BankAccount,
            SubledgerAccountId: req.BankAccountId));

        var draft = await voucherSvc.CreateDraftAsync(caller, new SaveVoucherRequest(
            VoucherNo: null,
            PostingDate: req.PostingDate,
            DocumentDate: req.PostingDate,
            Description: req.Description,
            ExternalDocumentNo: null,
            SourceCode: "PAYJNL",
            ReasonCode: null,
            Lines: voucherLines), ct);

        if (req.AutoPost)
            await voucherSvc.PostVoucherAsync(caller, draft.Id, ct);
        return await voucherSvc.GetVoucherAsync(caller, draft.Id, ct);
    }
}

public static class JournalsParityEndpoints
{
    public static RouteGroupBuilder MapJournalsParityEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var j = bookGroup.MapGroup("/journals").WithTags("Journals Parity");

        j.MapPost("/vouchers/{id:int}/void", async (HttpContext ctx, string bookSlug, int id, JournalsParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.VoidVoucherAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));
        j.MapPost("/vouchers/{id:int}/copy", async (HttpContext ctx, string bookSlug, int id, CopyVoucherRequest? req, JournalsParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.CopyVoucherAsync(await resolveCaller(ctx, bookSlug, ct), id, req, ct)));
        j.MapPost("/batches/{batchCode}/post", async (HttpContext ctx, string bookSlug, string batchCode, JournalsParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostBatchAsync(await resolveCaller(ctx, bookSlug, ct), batchCode, ct)));
        j.MapGet("/vouchers/{id:int}/export", async (HttpContext ctx, string bookSlug, int id, JournalsParityService svc, CancellationToken ct) =>
        {
            var csv = await svc.ExportVoucherCsvAsync(await resolveCaller(ctx, bookSlug, ct), id, ct);
            return Results.File(Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8", $"voucher-{id}.csv");
        });
        j.MapPost("/payments/from-suggestion", async (HttpContext ctx, string bookSlug, CreatePaymentFromSuggestionRequest req, JournalsParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreatePaymentFromSuggestionAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        return bookGroup;
    }
}
