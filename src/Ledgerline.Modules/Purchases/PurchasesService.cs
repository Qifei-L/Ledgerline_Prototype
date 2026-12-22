using System.Text.Json;
using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Assets;
using Ledgerline.Modules.Bank;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Ledgerline.Modules.Inventory;
using Ledgerline.Modules.Tax;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Purchases;

public sealed record UpsertVendorPostingGroupRequest(
    string Code,
    string Description,
    int PayablesAccountId,
    int? DefaultExpenseAccountId = null,
    int? PaymentDiscDebitAccountId = null,
    int? PaymentDiscCreditAccountId = null,
    int? PaymentDiscToleranceDebitAccountId = null,
    int? PaymentDiscToleranceCreditAccountId = null,
    int? PaymentToleranceDebitAccountId = null,
    int? PaymentToleranceCreditAccountId = null,
    int? RoundingAccountId = null,
    int? ServiceChargeAccountId = null,
    int? InterestAccountId = null,
    int? AdditionalFeeAccountId = null,
    int? CurrApplnRoundingDebitAccountId = null,
    int? CurrApplnRoundingCreditAccountId = null);

public sealed record UpsertVendorRequest(
    string Name,
    string PostingGroupCode,
    string? VendorNo = null,
    string VatBusGroupCode = "DOMESTIC",
    string CurrencyCode = "",
    string TaxId = "",
    string Email = "",
    string Phone = "",
    string Address = "",
    int PaymentTermsDays = 30,
    bool Blocked = false,
    string? Name2 = null,
    string? LocalName = null,
    string? LocalAddress = null,
    string? Kind = null,
    string? Contact = null,
    string? MobilePhoneNo = null,
    string? HomePage = null,
    string? TaxBranchCode = null,
    string? AddressLine2 = null,
    string? City = null,
    string? CountryCode = null,
    string? PostalCode = null,
    string? DefaultPaymentMethodCode = null,
    string? OverReceiptCode = null,
    string? PurchaserCode = null,
    string? LanguageCode = null,
    decimal? CreditLimit = null,
    bool? PricesIncludingVat = null,
    string? ApplicationMethod = null,
    string? BankName = null,
    string? BankBranchNo = null,
    string? BankAccountNo = null,
    string? Iban = null,
    string? SwiftCode = null);

public sealed record PurchaseLineInput(
    PurchaseLineType LineType,
    decimal Quantity,
    decimal UnitCost,
    int? GlAccountId = null,
    int? ItemId = null,
    int? FixedAssetId = null,
    string LocationCode = "",
    string Description = "",
    string VatProdGroupCode = "",
    string LotNo = "",
    string SerialNo = "",
    string FaBookCode = "COMPANY",
    string? ItemChargeCode = null,
    LandedCostAllocationMethod ChargeAllocationMethod = LandedCostAllocationMethod.Amount,
    List<int>? ChargeTargetEntryIds = null,
    bool ChargeRunAdjustCost = true,
    List<int>? ChargeTargetDocLineNos = null);

public sealed record CreatePurchaseDocumentRequest(
    PurchaseDocType DocumentType,
    int VendorId,
    DateOnly PostingDate,
    IReadOnlyList<PurchaseLineInput> Lines,
    bool PricesIncludeTax = false,
    string Description = "",
    string VendorInvoiceNo = "",
    DateOnly? DocumentDate = null,
    DateOnly? DueDate = null,
    string? DocumentNo = null);

public sealed record PurchaseOrderLineQtyInput(int OrderLineId, decimal Quantity, decimal? ActualUnitCost = null);

public sealed record ReceivePurchaseOrderRequest(
    DateOnly? PostingDate = null,
    string? ReceiptNo = null,
    string Description = "",
    IReadOnlyList<PurchaseOrderLineQtyInput>? Lines = null);

public sealed record InvoicePurchaseOrderRequest(
    DateOnly? PostingDate = null,
    DateOnly? DocumentDate = null,
    DateOnly? DueDate = null,
    string? InvoiceNo = null,
    string VendorInvoiceNo = "",
    string Description = "",
    IReadOnlyList<PurchaseOrderLineQtyInput>? Lines = null);

public sealed record ApApplicationTarget(int InvoiceEntryId, decimal? Amount = null);

public sealed record ApplyVendorEntriesRequest(
    int PaymentEntryId,
    IReadOnlyList<ApApplicationTarget> Targets,
    DateOnly? PostingDate = null);

public sealed record PostVendorPaymentRequest(
    int VendorId,
    int BankAccountId,
    DateOnly PostingDate,
    decimal Amount,
    string Description = "",
    string? DocumentNo = null,
    int? ApplyToInvoiceEntryId = null,
    IReadOnlyList<ApApplicationTarget>? Applications = null);

public sealed record ReversePurchaseDocumentRequest(DateOnly? ReversalDate = null, string? ReasonCode = null, bool NegativeReversal = true);

public sealed class PurchasesService(IBookContextFactory factory)
{
    private static string Norm(string raw, string field)
    {
        var s = (raw ?? "").Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(s))
            throw new ValidationDomainException($"{field} is required.");
        return s.Length > 32 ? s[..32] : s;
    }

    public Task<List<VendorPostingGroup>> ListPostingGroupsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.VendorPostingGroups.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<VendorPostingGroup> UpsertPostingGroupAsync(CallerContext caller, UpsertVendorPostingGroupRequest req, CancellationToken ct = default)
    {
        var code = Norm(req.Code, "Posting group code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.VendorPostingGroups.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null) { row = new VendorPostingGroup { Code = code }; db.VendorPostingGroups.Add(row); }
            row.Description = req.Description.Trim();
            row.PayablesAccountId = req.PayablesAccountId;
            row.DefaultExpenseAccountId = req.DefaultExpenseAccountId;
            row.PaymentDiscDebitAccountId = req.PaymentDiscDebitAccountId;
            row.PaymentDiscCreditAccountId = req.PaymentDiscCreditAccountId;
            row.PaymentDiscToleranceDebitAccountId = req.PaymentDiscToleranceDebitAccountId;
            row.PaymentDiscToleranceCreditAccountId = req.PaymentDiscToleranceCreditAccountId;
            row.PaymentToleranceDebitAccountId = req.PaymentToleranceDebitAccountId;
            row.PaymentToleranceCreditAccountId = req.PaymentToleranceCreditAccountId;
            row.RoundingAccountId = req.RoundingAccountId;
            row.ServiceChargeAccountId = req.ServiceChargeAccountId;
            row.InterestAccountId = req.InterestAccountId;
            row.AdditionalFeeAccountId = req.AdditionalFeeAccountId;
            row.CurrApplnRoundingDebitAccountId = req.CurrApplnRoundingDebitAccountId;
            row.CurrApplnRoundingCreditAccountId = req.CurrApplnRoundingCreditAccountId;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task<Vendor> GetVendorAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.Vendors.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundDomainException($"Vendor #{id} not found."), ct);

    public Task<List<Vendor>> ListVendorsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.Vendors.AsNoTracking().OrderBy(x => x.VendorNo).ToListAsync(ct), ct);

    public Task<Vendor> UpsertVendorAsync(CallerContext caller, UpsertVendorRequest req, CancellationToken ct = default)
    {
        var pgCode = Norm(req.PostingGroupCode, "Posting group code");
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var vendNo = string.IsNullOrWhiteSpace(req.VendorNo)
                ? await FoundationService.AllocateNextNoAsync(db, "VEND", DateOnly.FromDateTime(DateTime.UtcNow), ct)
                : req.VendorNo.Trim().ToUpperInvariant();

            var row = await db.Vendors.FirstOrDefaultAsync(x => x.VendorNo == vendNo, ct);
            if (row == null) { row = new Vendor { VendorNo = vendNo, CreatedBy = caller.Email }; db.Vendors.Add(row); }
            row.Name = req.Name.Trim();
            row.PostingGroupCode = pgCode;
            row.VatBusGroupCode = string.IsNullOrWhiteSpace(req.VatBusGroupCode) ? "DOMESTIC" : req.VatBusGroupCode.Trim().ToUpperInvariant();
            row.CurrencyCode = string.IsNullOrWhiteSpace(req.CurrencyCode) ? caller.BaseCurrency : req.CurrencyCode.Trim().ToUpperInvariant();
            row.TaxId = req.TaxId.Trim();
            row.Email = req.Email.Trim();
            row.Phone = req.Phone.Trim();
            row.Address = req.Address.Trim();
            row.PaymentTermsDays = Math.Max(0, req.PaymentTermsDays);
            row.Blocked = req.Blocked;
            if (req.Name2 is not null) row.Name2 = req.Name2.Trim();
            if (req.LocalName is not null) row.LocalName = req.LocalName.Trim();
            if (req.LocalAddress is not null) row.LocalAddress = req.LocalAddress.Trim();
            if (req.Kind is not null) row.Kind = req.Kind.Trim();
            if (req.Contact is not null) row.Contact = req.Contact.Trim();
            if (req.MobilePhoneNo is not null) row.MobilePhoneNo = req.MobilePhoneNo.Trim();
            if (req.HomePage is not null) row.HomePage = req.HomePage.Trim();
            if (req.TaxBranchCode is not null) row.TaxBranchCode = req.TaxBranchCode.Trim();
            if (req.AddressLine2 is not null) row.AddressLine2 = req.AddressLine2.Trim();
            if (req.City is not null) row.City = req.City.Trim();
            if (req.CountryCode is not null) row.CountryCode = req.CountryCode.Trim().ToUpperInvariant();
            if (req.PostalCode is not null) row.PostalCode = req.PostalCode.Trim();
            if (req.DefaultPaymentMethodCode is not null) row.DefaultPaymentMethodCode = req.DefaultPaymentMethodCode.Trim().ToUpperInvariant();
            if (req.OverReceiptCode is not null) row.OverReceiptCode = req.OverReceiptCode.Trim().ToUpperInvariant();
            if (req.PurchaserCode is not null) row.PurchaserCode = req.PurchaserCode.Trim().ToUpperInvariant();
            if (req.LanguageCode is not null) row.LanguageCode = req.LanguageCode.Trim();
            if (req.CreditLimit.HasValue) row.CreditLimit = req.CreditLimit.Value;
            if (req.PricesIncludingVat.HasValue) row.PricesIncludingVat = req.PricesIncludingVat.Value;
            if (req.ApplicationMethod is not null) row.ApplicationMethod = req.ApplicationMethod.Trim();
            if (req.BankName is not null) row.BankName = req.BankName.Trim();
            if (req.BankBranchNo is not null) row.BankBranchNo = req.BankBranchNo.Trim();
            if (req.BankAccountNo is not null) row.BankAccountNo = req.BankAccountNo.Trim();
            if (req.Iban is not null) row.Iban = req.Iban.Trim();
            if (req.SwiftCode is not null) row.SwiftCode = req.SwiftCode.Trim();
            row.UpdatedAt = DateTimeOffset.UtcNow;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task<PurchaseDocument> GetDocumentAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.PurchaseDocuments.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundDomainException($"Purchase document #{id} not found."), ct);

    public Task DeleteDraftDocumentAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var doc = await db.PurchaseDocuments.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Purchase document #{id} not found.");
            doc.EnsureDraft();
            db.PurchaseDocuments.Remove(doc);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
    }

    public Task<List<PurchaseDocument>> ListDocumentsAsync(CallerContext caller, int? vendorId = null, PurchaseDocStatus? status = null, PurchaseDocType? docType = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.PurchaseDocuments.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).AsQueryable();
            if (vendorId.HasValue) q = q.Where(x => x.VendorId == vendorId.Value);
            if (status.HasValue) q = q.Where(x => x.Status == status.Value);
            if (docType.HasValue) q = q.Where(x => x.DocumentType == docType.Value);
            return q.OrderByDescending(x => x.PostingDate).ThenByDescending(x => x.Id).Take(200).ToListAsync(ct);
        }, ct);

    public Task<List<PurchaseReceipt>> ListReceiptsAsync(CallerContext caller, int? orderId = null, int? vendorId = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.PurchaseReceipts.AsNoTracking().Include(x => x.Lines).AsQueryable();
            if (orderId.HasValue) q = q.Where(x => x.OrderId == orderId.Value);
            if (vendorId.HasValue) q = q.Where(x => x.VendorId == vendorId.Value);
            return q.OrderByDescending(x => x.PostingDate).ThenByDescending(x => x.Id).Take(200).ToListAsync(ct);
        }, ct);

    public Task<List<VendLedgerEntry>> ListVendorEntriesAsync(CallerContext caller, int? vendorId = null, bool openOnly = false, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.VendLedgerEntries.AsNoTracking().AsQueryable();
            if (vendorId.HasValue) q = q.Where(x => x.VendorId == vendorId.Value);
            if (openOnly) q = q.Where(x => x.Open && !x.Reversed);
            return q.OrderByDescending(x => x.PostingDate).ThenByDescending(x => x.EntryNo).Take(500).ToListAsync(ct);
        }, ct);

    public Task<List<VendApplicationEntry>> ListApplicationsAsync(CallerContext caller, int? vendorId = null, int? entryId = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var q = db.VendApplicationEntries.AsNoTracking().AsQueryable();
            if (entryId.HasValue)
                q = q.Where(x => x.InvoiceEntryId == entryId.Value || x.PaymentEntryId == entryId.Value);
            if (vendorId.HasValue)
            {
                var ids = await db.VendLedgerEntries.AsNoTracking()
                    .Where(x => x.VendorId == vendorId.Value)
                    .Select(x => x.Id)
                    .ToListAsync(ct);
                q = q.Where(x => ids.Contains(x.InvoiceEntryId) || ids.Contains(x.PaymentEntryId));
            }
            return await q.OrderByDescending(x => x.PostingDate).ThenByDescending(x => x.Id).Take(500).ToListAsync(ct);
        }, ct);

    public Task<PurchaseDocument> CreateDocumentAsync(CallerContext caller, CreatePurchaseDocumentRequest req, CancellationToken ct = default)
    {
        if (req.Lines.Count == 0)
            throw new ValidationDomainException("At least one purchase document line is required.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var vend = await db.Vendors.AsNoTracking().FirstOrDefaultAsync(x => x.Id == req.VendorId, ct)
                ?? throw new NotFoundDomainException($"Vendor #{req.VendorId} not found.");
            if (vend.Blocked)
                throw new ValidationDomainException($"Vendor '{vend.VendorNo}' is blocked.");

            var series = req.DocumentType switch
            {
                PurchaseDocType.Order => "P-ORD",
                PurchaseDocType.CreditMemo => "P-CM",
                _ => "P-INV"
            };
            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
                ? await FoundationService.AllocateNextNoAsync(db, series, req.PostingDate, ct)
                : req.DocumentNo.Trim();

            var doc = new PurchaseDocument
            {
                DocumentNo = docNo,
                DocumentType = req.DocumentType,
                VendorId = vend.Id,
                PostingDate = req.PostingDate,
                DocumentDate = req.DocumentDate ?? req.PostingDate,
                DueDate = req.DueDate ?? req.PostingDate.AddDays(vend.PaymentTermsDays),
                VendorInvoiceNo = req.VendorInvoiceNo.Trim(),
                CurrencyCode = vend.CurrencyCode,
                PricesIncludeTax = req.PricesIncludeTax,
                Description = req.Description.Trim(),
                Status = PurchaseDocStatus.Draft,
                CreatedBy = caller.Email
            };

            var lineNo = 10;
            foreach (var l in req.Lines)
            {
                var rawAmt = Math.Round(l.Quantity * l.UnitCost, 2, MidpointRounding.ToEven);
                doc.Lines.Add(new PurchaseDocumentLine
                {
                    LineNo = lineNo,
                    LineType = l.LineType,
                    GlAccountId = l.GlAccountId,
                    ItemId = l.ItemId,
                    FixedAssetId = l.FixedAssetId,
                    LocationCode = l.LocationCode.Trim().ToUpperInvariant(),
                    LotNo = l.LotNo.Trim(),
                    SerialNo = l.SerialNo.Trim(),
                    FaBookCode = string.IsNullOrWhiteSpace(l.FaBookCode) ? "COMPANY" : l.FaBookCode.Trim().ToUpperInvariant(),
                    Description = l.Description.Trim(),
                    Quantity = l.Quantity,
                    UnitCost = l.UnitCost,
                    VatProdGroupCode = l.VatProdGroupCode.Trim().ToUpperInvariant(),
                    LineNetAmount = rawAmt,
                    LineTaxAmount = 0m,
                    LineGrossAmount = rawAmt,
                    ItemChargeCode = string.IsNullOrWhiteSpace(l.ItemChargeCode) ? "" : l.ItemChargeCode.Trim().ToUpperInvariant(),
                    ChargeAllocationMethod = l.ChargeAllocationMethod,
                    ChargeTargetEntryIdsJson = l.ChargeTargetEntryIds is { Count: > 0 } ? JsonSerializer.Serialize(l.ChargeTargetEntryIds.Distinct().ToList()) : "",
                    ChargeTargetDocLineNosJson = l.ChargeTargetDocLineNos is { Count: > 0 } ? JsonSerializer.Serialize(l.ChargeTargetDocLineNos.Distinct().ToList()) : "",
                    ChargeRunAdjustCost = l.ChargeRunAdjustCost
                });
                lineNo += 10;
            }
            doc.NetAmount = doc.Lines.Sum(x => x.LineNetAmount);
            doc.GrossAmount = doc.NetAmount;

            db.PurchaseDocuments.Add(doc);
            await db.SaveChangesAsync(ct);
            return doc;
        }, ct);
    }

    /// <summary>
    /// Receives inventory lines on a Purchase Order using Expected Cost (BC 3-way matching Step 2),
    /// posting Dr Expected Cost Inventory / Cr Expected Cost Interim (GR/IR Accrual) atomically.
    /// </summary>
    public Task<PurchaseReceipt> ReceiveOrderAsync(CallerContext caller, int orderId, ReceivePurchaseOrderRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            _ = await LoadRequiredPurchasesSetupAsync(db, requireTrade: true, ct);
            var order = await db.PurchaseDocuments.Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == orderId, ct)
                ?? throw new NotFoundDomainException($"Purchase order #{orderId} not found.");
            if (order.DocumentType != PurchaseDocType.Order)
                throw new ValidationDomainException($"Purchase document '{order.DocumentNo}' is not a Purchase Order.");
            if (order.Status is not (PurchaseDocStatus.Draft or PurchaseDocStatus.PartiallyFulfilled))
                throw new ConflictDomainException($"Purchase order '{order.DocumentNo}' cannot be received in status '{order.Status}'.");

            var vend = await db.Vendors.AsNoTracking().FirstAsync(x => x.Id == order.VendorId, ct);
            var pg = await db.VendorPostingGroups.AsNoTracking().FirstOrDefaultAsync(x => x.Code == vend.PostingGroupCode, ct)
                ?? throw new NotFoundDomainException($"Vendor posting group '{vend.PostingGroupCode}' not found.");

            var qtyOverrides = req.Lines?.ToDictionary(x => x.OrderLineId, x => x);
            var postDate = req.PostingDate ?? order.PostingDate;
            var rcptNo = string.IsNullOrWhiteSpace(req.ReceiptNo)
                ? await FoundationService.AllocateNextNoAsync(db, "P-RCP", postDate, ct)
                : req.ReceiptNo.Trim();

            var postingLines = new List<PostingLineInput>();
            var createdIles = new List<ItemLedgerEntry>();
            var receiptLines = new List<PurchaseReceiptLine>();
            var nextGlLine = 10;

            foreach (var line in order.Lines)
            {
                var remaining = line.Quantity - line.QuantityReceived;
                if (remaining <= 0m) continue;

                decimal qtyToRec;
                if (qtyOverrides != null)
                {
                    if (!qtyOverrides.TryGetValue(line.Id, out var ov) || ov.Quantity <= 0m) continue;
                    qtyToRec = ov.Quantity;
                }
                else
                {
                    qtyToRec = remaining;
                }

                if (qtyToRec > remaining)
                    throw new ValidationDomainException($"Line {line.LineNo} cannot receive {qtyToRec}; only {remaining} remaining.");

                int? ileId = null;
                if (line.LineType == PurchaseLineType.Item)
                {
                    if (!line.ItemId.HasValue)
                        throw new ValidationDomainException($"Purchase order line {line.LineNo} is of type Item but has no ItemId.");
                    var itemRow = await db.Items.AsNoTracking().FirstOrDefaultAsync(x => x.Id == line.ItemId.Value, ct)
                        ?? throw new NotFoundDomainException($"Item #{line.ItemId.Value} not found.");
                    if (itemRow.Blocked)
                        throw new ValidationDomainException($"Item '{itemRow.ItemNo}' is blocked.");

                    if (itemRow.Type == ItemType.Inventory)
                    {
                        var loc = Norm(line.LocationCode, $"Purchase order line {line.LineNo} location code");
                        var (invItem, invSetup) = await InventoryService.LoadItemAndSetupAsync(db, itemRow.Id, loc, ct);
                        var invDesc = string.IsNullOrWhiteSpace(line.Description) ? $"Receive {invItem.ItemNo} ({order.DocumentNo})" : line.Description;

                        var inIle = await InventoryService.PostInboundCoreAsync(db, caller, new InboundPostingInput(
                            invItem, invSetup, invSetup.LocationCode, postDate, ItemLedgerEntryType.Purchase,
                            rcptNo, invDesc, qtyToRec, line.UnitCost, pg.PayablesAccountId,
                            ExpectedCost: true, line.LotNo, line.SerialNo, PostToGl: false), ct);
                        createdIles.Add(inIle);
                        ileId = inIle.Id;

                        var expectedAmt = await db.ItemValueEntries.AsNoTracking()
                            .Where(v => v.ItemLedgerEntryId == inIle.Id)
                            .SumAsync(v => v.CostAmountExpected, ct);
                        if (expectedAmt != 0m)
                        {
                            var expInvAcct = invSetup.ExpectedCostAccountId ?? invSetup.InventoryAccountId;
                            var expInterimAcct = invSetup.ExpectedCostInterimAccountId ?? pg.PayablesAccountId;
                            postingLines.Add(new PostingLineInput(nextGlLine, expInvAcct, postDate, postDate, rcptNo,
                                expectedAmt, $"Expected inv {invItem.ItemNo} ({order.DocumentNo})", SourceCode: "PURCH", SystemCreated: true));
                            nextGlLine += 10;
                            postingLines.Add(new PostingLineInput(nextGlLine, expInterimAcct, postDate, postDate, rcptNo,
                                -expectedAmt, $"GR/IR accrual {invItem.ItemNo} ({order.DocumentNo})", SourceCode: "PURCH", SystemCreated: true));
                            nextGlLine += 10;
                        }
                    }
                }

                line.QuantityReceived += qtyToRec;
                receiptLines.Add(new PurchaseReceiptLine
                {
                    OrderLineId = line.Id,
                    ItemId = line.ItemId,
                    LocationCode = line.LocationCode,
                    LotNo = line.LotNo,
                    SerialNo = line.SerialNo,
                    Quantity = qtyToRec,
                    QuantityInvoiced = 0m,
                    ExpectedUnitCost = line.UnitCost,
                    ItemLedgerEntryId = ileId
                });
            }

            if (receiptLines.Count == 0)
                throw new ValidationDomainException($"Purchase order '{order.DocumentNo}' has no remaining quantity to receive.");

            int? txNo = null;
            if (postingLines.Count > 0)
            {
                var posted = await GlPostingEngine.PostEntriesAsync(db, caller, postingLines, ct);
                txNo = posted.TransactionNo;
                if (createdIles.Count > 0)
                {
                    var ileIds = createdIles.Select(x => x.Id).ToList();
                    foreach (var ile in createdIles) ile.TransactionNo = txNo;
                    var ves = await db.ItemValueEntries.Where(x => ileIds.Contains(x.ItemLedgerEntryId)).ToListAsync(ct);
                    foreach (var ve in ves) ve.TransactionNo = txNo;
                }
            }

            var receipt = new PurchaseReceipt
            {
                ReceiptNo = rcptNo,
                OrderId = order.Id,
                VendorId = order.VendorId,
                PostingDate = postDate,
                TransactionNo = txNo,
                Description = string.IsNullOrWhiteSpace(req.Description) ? $"Receipt for {order.DocumentNo}" : req.Description.Trim(),
                CreatedBy = caller.Email,
                Lines = receiptLines
            };
            db.PurchaseReceipts.Add(receipt);

            order.Status = order.Lines.All(l => l.QuantityReceived >= l.Quantity && l.QuantityInvoiced >= l.Quantity)
                ? PurchaseDocStatus.Posted
                : PurchaseDocStatus.PartiallyFulfilled;
            order.Version++;

            await db.SaveChangesAsync(ct);
            return receipt;
        }, ct);
    }

    /// <summary>
    /// Invoices received (or non-inventory/FA) lines on a Purchase Order (3-way matching: PO -> Receipt -> Invoice).
    /// Reverses Expected Cost (GR/IR accrual), books Actual Cost (+ Standard Variance), VAT, AP, and FA acquisitions atomically.
    /// </summary>
    public Task<PurchaseDocument> InvoiceOrderAsync(CallerContext caller, int orderId, InvoicePurchaseOrderRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var purchSetup = await LoadRequiredPurchasesSetupAsync(db, requireTrade: true, ct);
            var order = await db.PurchaseDocuments.Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == orderId, ct)
                ?? throw new NotFoundDomainException($"Purchase order #{orderId} not found.");
            if (order.DocumentType != PurchaseDocType.Order)
                throw new ValidationDomainException($"Purchase document '{order.DocumentNo}' is not a Purchase Order.");
            if (order.Status is not (PurchaseDocStatus.Draft or PurchaseDocStatus.PartiallyFulfilled))
                throw new ConflictDomainException($"Purchase order '{order.DocumentNo}' cannot be invoiced in status '{order.Status}'.");

            var vend = await db.Vendors.AsNoTracking().FirstAsync(x => x.Id == order.VendorId, ct);
            var pg = await db.VendorPostingGroups.AsNoTracking().FirstOrDefaultAsync(x => x.Code == vend.PostingGroupCode, ct)
                ?? throw new NotFoundDomainException($"Vendor posting group '{vend.PostingGroupCode}' not found.");

            var postDate = req.PostingDate ?? order.PostingDate;
            var docDate = req.DocumentDate ?? postDate;
            var dueDate = req.DueDate ?? postDate.AddDays(vend.PaymentTermsDays);
            var invNo = string.IsNullOrWhiteSpace(req.InvoiceNo)
                ? await FoundationService.AllocateNextNoAsync(db, "P-INV", postDate, ct)
                : req.InvoiceNo.Trim();
            var vendInvNo = string.IsNullOrWhiteSpace(req.VendorInvoiceNo) ? order.VendorInvoiceNo : req.VendorInvoiceNo.Trim();
            if (purchSetup.ExtDocNoMandatory && string.IsNullOrWhiteSpace(vendInvNo))
                throw new ValidationDomainException("External / Vendor Invoice No. is mandatory per Purchases & Payables Setup.");
            var overrides = req.Lines?.ToDictionary(x => x.OrderLineId, x => x);

            var orderLineIds = order.Lines.Select(l => l.Id).ToList();
            var openRcptLines = await db.PurchaseReceiptLines
                .Where(r => r.Quantity > r.QuantityInvoiced && orderLineIds.Contains(r.OrderLineId))
                .OrderBy(r => r.Id)
                .ToListAsync(ct);

            var invDoc = new PurchaseDocument
            {
                DocumentNo = invNo,
                DocumentType = PurchaseDocType.Invoice,
                SourceOrderId = order.Id,
                VendorId = vend.Id,
                PostingDate = postDate,
                DocumentDate = docDate,
                DueDate = dueDate,
                VendorInvoiceNo = vendInvNo,
                CurrencyCode = order.CurrencyCode,
                PricesIncludeTax = order.PricesIncludeTax,
                Description = string.IsNullOrWhiteSpace(req.Description) ? $"Invoice for {order.DocumentNo}" : req.Description.Trim(),
                Status = PurchaseDocStatus.Posted,
                CreatedBy = caller.Email,
                PostedBy = caller.Email,
                PostedAt = DateTimeOffset.UtcNow
            };

            var postingLines = new List<PostingLineInput>();
            var taxEntriesToAdd = new List<(ComputedTaxLine Tax, string ProdCode)>();
            var whtEntriesToAdd = new List<(ComputedTaxLine Tax, string ProdCode)>();
            var createdValueEntries = new List<ItemValueEntry>();
            var pendingFaAcquisitions = new List<(FixedAsset Asset, FaDepreciationBookSetup Setup, decimal SignedAmount, string Description)>();
            var nextGlLine = 10;
            var invLineNo = 10;
            var totalNet = 0m;
            var totalTax = 0m;
            var totalWht = 0m;

            foreach (var oLine in order.Lines)
            {
                bool isInventoryItem = false;
                if (oLine.LineType == PurchaseLineType.Item && oLine.ItemId.HasValue)
                {
                    var itemRow = await db.Items.AsNoTracking().FirstOrDefaultAsync(x => x.Id == oLine.ItemId.Value, ct)
                        ?? throw new NotFoundDomainException($"Item #{oLine.ItemId.Value} not found.");
                    isInventoryItem = itemRow.Type == ItemType.Inventory;
                    if (string.IsNullOrWhiteSpace(oLine.VatProdGroupCode) && !string.IsNullOrWhiteSpace(itemRow.VatProdGroupCode))
                        oLine.VatProdGroupCode = itemRow.VatProdGroupCode;
                }

                var maxInvoiceable = isInventoryItem
                    ? oLine.QuantityReceived - oLine.QuantityInvoiced
                    : oLine.Quantity - oLine.QuantityInvoiced;

                decimal qtyToInv;
                decimal unitCost = oLine.UnitCost;
                if (overrides != null)
                {
                    if (!overrides.TryGetValue(oLine.Id, out var ov) || ov.Quantity <= 0m) continue;
                    qtyToInv = ov.Quantity;
                    if (ov.ActualUnitCost.HasValue) unitCost = ov.ActualUnitCost.Value;
                }
                else
                {
                    if (maxInvoiceable <= 0m) continue;
                    qtyToInv = maxInvoiceable;
                }

                if (qtyToInv > maxInvoiceable)
                    throw new ValidationDomainException(
                        isInventoryItem
                            ? $"Order line {oLine.LineNo} cannot invoice {qtyToInv}; only {maxInvoiceable} received-not-invoiced."
                            : $"Order line {oLine.LineNo} cannot invoice {qtyToInv}; only {maxInvoiceable} remaining.");

                var rawAmt = qtyToInv * unitCost;
                var calc = await CalculateTaxAsync(db, vend.VatBusGroupCode, oLine.VatProdGroupCode, rawAmt, order.PricesIncludeTax, ct);

                invDoc.Lines.Add(new PurchaseDocumentLine
                {
                    LineNo = invLineNo,
                    LineType = oLine.LineType,
                    GlAccountId = oLine.GlAccountId,
                    ItemId = oLine.ItemId,
                    FixedAssetId = oLine.FixedAssetId,
                    LocationCode = oLine.LocationCode,
                    LotNo = oLine.LotNo,
                    SerialNo = oLine.SerialNo,
                    FaBookCode = oLine.FaBookCode,
                    Description = oLine.Description,
                    Quantity = qtyToInv,
                    QuantityReceived = isInventoryItem ? qtyToInv : 0m,
                    QuantityInvoiced = qtyToInv,
                    UnitCost = unitCost,
                    VatProdGroupCode = oLine.VatProdGroupCode,
                    LineNetAmount = calc.NetAmount,
                    LineTaxAmount = calc.TotalTaxAmount,
                    LineGrossAmount = calc.GrossAmount
                });
                invLineNo += 10;

                totalNet += calc.NetAmount;
                totalTax += calc.TotalTaxAmount;

                int lineGlAcctId;
                if (isInventoryItem)
                {
                    var remQty = qtyToInv;
                    var remNet = calc.NetAmount;
                    lineGlAcctId = 0;

                    var matchingRcpts = openRcptLines.Where(r => r.OrderLineId == oLine.Id && r.Quantity > r.QuantityInvoiced).ToList();
                    for (int i = 0; i < matchingRcpts.Count && remQty > 0m; i++)
                    {
                        var rl = matchingRcpts[i];
                        var take = Math.Min(remQty, rl.Quantity - rl.QuantityInvoiced);
                        var isLastSlice = take == remQty;
                        var sliceNet = isLastSlice ? remNet : Math.Round(calc.NetAmount * (take / qtyToInv), 2, MidpointRounding.ToEven);
                        var markComplete = rl.QuantityInvoiced + take >= rl.Quantity;

                        if (!rl.ItemLedgerEntryId.HasValue)
                            throw new ConflictDomainException($"Receipt line #{rl.Id} has no linked ItemLedgerEntry.");

                        var settlement = await InventoryService.InvoiceReceiptLayerInTxAsync(
                            db, caller, rl.ItemLedgerEntryId.Value, take, sliceNet, markComplete,
                            postDate, invNo, string.IsNullOrWhiteSpace(oLine.Description) ? $"Invoice PO {order.DocumentNo}" : oLine.Description,
                            pg.PayablesAccountId, ct);

                        lineGlAcctId = settlement.InventoryAccountId;
                        createdValueEntries.AddRange(settlement.CreatedValueEntries);

                        if (settlement.ReversedExpectedCost != 0m)
                        {
                            postingLines.Add(new PostingLineInput(nextGlLine, settlement.ExpectedCostInterimAccountId, postDate, docDate, invNo,
                                settlement.ReversedExpectedCost, $"Clear GR/IR accrual ({order.DocumentNo})", ExternalDocumentNo: vendInvNo, SourceCode: "PURCH", SystemCreated: true));
                            nextGlLine += 10;
                            postingLines.Add(new PostingLineInput(nextGlLine, settlement.ExpectedCostAccountId, postDate, docDate, invNo,
                                -settlement.ReversedExpectedCost, $"Reverse expected inv ({order.DocumentNo})", ExternalDocumentNo: vendInvNo, SourceCode: "PURCH", SystemCreated: true));
                            nextGlLine += 10;
                        }
                        if (settlement.ActualInventoryCost != 0m)
                        {
                            postingLines.Add(new PostingLineInput(nextGlLine, settlement.InventoryAccountId, postDate, docDate, invNo,
                                settlement.ActualInventoryCost, oLine.Description, ExternalDocumentNo: vendInvNo, SourceCode: "PURCH", SystemCreated: true));
                            nextGlLine += 10;
                        }
                        if (settlement.VarianceAmount != 0m)
                        {
                            postingLines.Add(new PostingLineInput(nextGlLine, settlement.VarianceAccountId, postDate, docDate, invNo,
                                settlement.VarianceAmount, $"Purchase price variance ({order.DocumentNo})", ExternalDocumentNo: vendInvNo, SourceCode: "PURCH", SystemCreated: true));
                            nextGlLine += 10;
                        }

                        rl.QuantityInvoiced += take;
                        remQty -= take;
                        remNet -= sliceNet;
                    }
                }
                else if (oLine.LineType == PurchaseLineType.FixedAsset)
                {
                    if (!oLine.FixedAssetId.HasValue)
                        throw new ValidationDomainException($"Purchase order line {oLine.LineNo} is of type FixedAsset but has no FixedAssetId.");
                    var (asset, faSetup, faPg, _) = await AssetsService.ResolveAssetForPostingInTxAsync(db, oLine.FixedAssetId.Value, oLine.FaBookCode, ct);
                    lineGlAcctId = oLine.GlAccountId ?? faPg.AcquisitionAccountId;
                    var faDesc = string.IsNullOrWhiteSpace(oLine.Description) ? $"Acquire {asset.AssetNo} ({invNo})" : oLine.Description;
                    postingLines.Add(new PostingLineInput(nextGlLine, lineGlAcctId, postDate, docDate, invNo,
                        calc.NetAmount, faDesc, ExternalDocumentNo: vendInvNo, SourceCode: "PURCH", SystemCreated: true));
                    nextGlLine += 10;
                    pendingFaAcquisitions.Add((asset, faSetup, calc.NetAmount, faDesc));
                }
                else
                {
                    lineGlAcctId = oLine.GlAccountId ?? pg.DefaultExpenseAccountId
                        ?? throw new ValidationDomainException($"Purchase order line {oLine.LineNo} has no G/L account and posting group '{pg.Code}' has no default expense account.");
                    postingLines.Add(new PostingLineInput(nextGlLine, lineGlAcctId, postDate, docDate, invNo,
                        calc.NetAmount, oLine.Description, ExternalDocumentNo: vendInvNo, SourceCode: "PURCH", SystemCreated: true));
                    nextGlLine += 10;
                }

                foreach (var tx in calc.Taxes)
                {
                    var taxSign = tx.Kind == TaxKind.Wht ? -1m : 1m;
                    foreach (var leg in tx.Legs)
                    {
                        var taxAcct = leg.AccountSource == TaxAccountSource.LineAccount ? lineGlAcctId : leg.AccountId!.Value;
                        postingLines.Add(new PostingLineInput(nextGlLine, taxAcct, postDate, docDate, invNo,
                            taxSign * leg.Amount, $"{tx.TaxTypeCode} ({invNo})", ExternalDocumentNo: vendInvNo, SourceCode: "PURCH", SystemCreated: true));
                        nextGlLine += 10;
                    }
                    if (tx.Kind == TaxKind.Wht)
                    {
                        totalWht += tx.TaxAmount;
                        if (tx.InRegister)
                            whtEntriesToAdd.Add((tx, oLine.VatProdGroupCode));
                    }
                    else if (tx.InRegister && tx.Kind == TaxKind.Vat)
                    {
                        taxEntriesToAdd.Add((tx, oLine.VatProdGroupCode));
                    }
                }

                oLine.QuantityInvoiced += qtyToInv;
            }

            if (invDoc.Lines.Count == 0)
                throw new ValidationDomainException($"Purchase order '{order.DocumentNo}' has no received/remaining quantity ready to invoice.");

            var gross = totalNet + totalTax;
            var apPayable = gross - totalWht;
            postingLines.Add(new PostingLineInput(nextGlLine, pg.PayablesAccountId, postDate, docDate, invNo,
                -apPayable, invDoc.Description, ExternalDocumentNo: vendInvNo, SourceCode: "PURCH", SystemCreated: true));

            var posted = await GlPostingEngine.PostEntriesAsync(db, caller, postingLines, ct);

            foreach (var ve in createdValueEntries)
                ve.TransactionNo = posted.TransactionNo;

            foreach (var (asset, faSetup, faAmt, faDesc) in pendingFaAcquisitions)
                await AssetsService.RecordAcquisitionInTxAsync(db, caller, asset, faSetup, postDate, docDate, invNo, faAmt, faDesc, posted.TransactionNo, ct);

            invDoc.NetAmount = totalNet;
            invDoc.TaxAmount = totalTax;
            invDoc.GrossAmount = gross;
            invDoc.TransactionNo = posted.TransactionNo;
            invDoc.Version = 1;
            db.PurchaseDocuments.Add(invDoc);

            var vendEntryNo = await GlPostingEngine.NextSequenceAsync(db, "vend_entry_no", 1, ct);
            db.VendLedgerEntries.Add(new VendLedgerEntry
            {
                EntryNo = vendEntryNo,
                TransactionNo = posted.TransactionNo,
                VendorId = vend.Id,
                PostingDate = postDate,
                DocumentDate = docDate,
                DueDate = dueDate,
                DocumentType = VendLedgerDocType.Invoice,
                DocumentNo = invNo,
                VendorInvoiceNo = vendInvNo,
                Description = invDoc.Description,
                CurrencyCode = invDoc.CurrencyCode,
                Amount = -apPayable,
                RemainingAmount = -apPayable,
                Open = true,
                CreatedBy = caller.Email
            });

            if (taxEntriesToAdd.Count > 0)
            {
                var vatSeq = await GlPostingEngine.NextSequenceAsync(db, "vat_entry_no", taxEntriesToAdd.Count, ct);
                foreach (var (tx, prodCode) in taxEntriesToAdd)
                {
                    db.VatEntries.Add(new VatEntry
                    {
                        EntryNo = vatSeq++,
                        TransactionNo = posted.TransactionNo,
                        PostingDate = postDate,
                        VatDate = docDate,
                        DocumentNo = invNo,
                        Type = TaxEntryType.Purchase,
                        TaxTypeCode = tx.TaxTypeCode,
                        BusCode = vend.VatBusGroupCode,
                        ProdCode = prodCode,
                        BaseAmount = tx.BaseAmount,
                        VatAmount = tx.TaxAmount,
                        Unrealized = tx.Unrealized,
                        CreatedBy = caller.Email
                    });
                }
            }
            if (whtEntriesToAdd.Count > 0)
            {
                var whtSeq = await GlPostingEngine.NextSequenceAsync(db, "wht_entry_no", whtEntriesToAdd.Count, ct);
                foreach (var (tx, prodCode) in whtEntriesToAdd)
                {
                    db.WhtEntries.Add(new WhtEntry
                    {
                        EntryNo = whtSeq++,
                        TransactionNo = posted.TransactionNo,
                        PostingDate = postDate,
                        DocumentNo = invNo,
                        Type = TaxEntryType.Purchase,
                        TaxTypeCode = tx.TaxTypeCode,
                        BusCode = vend.VatBusGroupCode,
                        ProdCode = prodCode,
                        BaseAmount = tx.BaseAmount,
                        WhtAmount = tx.TaxAmount,
                        CreatedBy = caller.Email
                    });
                }
            }

            order.Status = order.Lines.All(l => l.QuantityInvoiced >= l.Quantity && (l.LineType != PurchaseLineType.Item || l.QuantityReceived >= l.Quantity))
                ? PurchaseDocStatus.Posted
                : PurchaseDocStatus.PartiallyFulfilled;
            order.Version++;

            await db.SaveChangesAsync(ct);
            return invDoc;
        }, ct);
    }

    public Task<PurchaseDocument> PostDocumentAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true,
            async db => (await PostDocumentCoreAsync(db, caller, id, ct)).Doc, ct);
    }

    public Task<PostedBatchResult> PreviewPostDocumentAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        return factory.PreviewBookAsync(caller.BookSchema,
            async db => (await PostDocumentCoreAsync(db, caller, id, ct)).Posted, ct);
    }

    private async Task<(PurchaseDocument Doc, PostedBatchResult Posted)> PostDocumentCoreAsync(BookDbContext db, CallerContext caller, int id, CancellationToken ct)
    {
            var purchSetup = await LoadRequiredPurchasesSetupAsync(db, requireTrade: true, ct);
            var doc = await db.PurchaseDocuments.Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Purchase document #{id} not found.");
            if (doc.DocumentType == PurchaseDocType.Order)
                throw new ValidationDomainException($"Purchase order '{doc.DocumentNo}' must be fulfilled using Receive and Invoice actions.");
            doc.EnsureDraft();
            if (purchSetup.ExtDocNoMandatory && string.IsNullOrWhiteSpace(doc.VendorInvoiceNo))
                throw new ValidationDomainException("External / Vendor Invoice No. is mandatory per Purchases & Payables Setup.");

            var vend = await db.Vendors.AsNoTracking().FirstAsync(x => x.Id == doc.VendorId, ct);
            var pg = await db.VendorPostingGroups.AsNoTracking().FirstOrDefaultAsync(x => x.Code == vend.PostingGroupCode, ct)
                ?? throw new NotFoundDomainException($"Vendor posting group '{vend.PostingGroupCode}' not found.");

            var sign = doc.DocumentType == PurchaseDocType.Invoice ? 1m : -1m;
            var postingLines = new List<PostingLineInput>();
            var taxEntriesToAdd = new List<(ComputedTaxLine Tax, string ProdCode)>();
            var whtEntriesToAdd = new List<(ComputedTaxLine Tax, string ProdCode)>();
            var createdInventoryEntries = new List<ItemLedgerEntry>();
            var pendingFaAcquisitions = new List<(FixedAsset Asset, FaDepreciationBookSetup Setup, decimal SignedAmount, string Description)>();
            var pendingItemCharges = new List<(PreparedItemChargeAllocation Prep, string Description, bool RunAdjustCost)>();
            var docLineInboundEntryIds = new Dictionary<int, int>();
            var nextGlLine = 10;
            var totalNet = 0m;
            var totalTax = 0m;
            var totalWht = 0m;

            foreach (var line in doc.Lines.OrderBy(l => l.LineType == PurchaseLineType.ItemCharge ? 1 : 0).ThenBy(l => l.LineNo))
            {
                Item? invItem = null;
                InventoryPostingSetup? invSetup = null;
                (FixedAsset Asset, FaDepreciationBookSetup Setup, FaPostingGroup Pg, DepreciationBook Book)? faCtx = null;

                if (line.LineType == PurchaseLineType.Item)
                {
                    if (!line.ItemId.HasValue)
                        throw new ValidationDomainException($"Purchase line {line.LineNo} is of type Item but has no ItemId.");
                    var itemRow = await db.Items.AsNoTracking().FirstOrDefaultAsync(x => x.Id == line.ItemId.Value, ct)
                        ?? throw new NotFoundDomainException($"Item #{line.ItemId.Value} not found.");
                    if (itemRow.Blocked)
                        throw new ValidationDomainException($"Item '{itemRow.ItemNo}' is blocked.");
                    if (string.IsNullOrWhiteSpace(line.VatProdGroupCode) && !string.IsNullOrWhiteSpace(itemRow.VatProdGroupCode))
                        line.VatProdGroupCode = itemRow.VatProdGroupCode;

                    if (itemRow.Type == ItemType.Inventory)
                    {
                        var loc = Norm(line.LocationCode, $"Purchase line {line.LineNo} location code");
                        (invItem, invSetup) = await InventoryService.LoadItemAndSetupAsync(db, itemRow.Id, loc, ct);
                    }
                }
                else if (line.LineType == PurchaseLineType.FixedAsset)
                {
                    if (!line.FixedAssetId.HasValue)
                        throw new ValidationDomainException($"Purchase line {line.LineNo} is of type FixedAsset but has no FixedAssetId.");
                    faCtx = await AssetsService.ResolveAssetForPostingInTxAsync(db, line.FixedAssetId.Value, line.FaBookCode, ct);
                }

                var rawAmt = line.Quantity * line.UnitCost;
                var calc = await CalculateTaxAsync(db, vend.VatBusGroupCode, line.VatProdGroupCode, rawAmt, doc.PricesIncludeTax, ct);

                line.LineNetAmount = calc.NetAmount;
                line.LineTaxAmount = calc.TotalTaxAmount;
                line.LineGrossAmount = calc.GrossAmount;
                line.QuantityInvoiced = line.Quantity;
                totalNet += calc.NetAmount;
                totalTax += calc.TotalTaxAmount;

                int lineGlAcctId;
                PreparedItemChargeAllocation? currentChargePrep = null;
                if (invItem != null && invSetup != null && line.Quantity > 0m)
                {
                    line.QuantityReceived = line.Quantity;
                    lineGlAcctId = invSetup.InventoryAccountId;
                    var invDesc = string.IsNullOrWhiteSpace(line.Description) ? $"{doc.DocumentType} {invItem.ItemNo}" : line.Description;

                    if (doc.DocumentType == PurchaseDocType.Invoice)
                    {
                        var netUnitCost = calc.NetAmount / line.Quantity;
                        var inIle = await InventoryService.PostInboundCoreAsync(db, caller, new InboundPostingInput(
                            invItem, invSetup, invSetup.LocationCode, doc.PostingDate, ItemLedgerEntryType.Purchase,
                            doc.DocumentNo, invDesc, line.Quantity, netUnitCost, pg.PayablesAccountId,
                            ExpectedCost: false, line.LotNo, line.SerialNo, PostToGl: false), ct);
                        createdInventoryEntries.Add(inIle);
                        docLineInboundEntryIds[line.LineNo] = inIle.Id;

                        var invVal = await db.ItemValueEntries.AsNoTracking()
                            .Where(v => v.ItemLedgerEntryId == inIle.Id)
                            .SumAsync(v => v.CostAmountActual, ct);
                        var variance = calc.NetAmount - invVal;

                        if (invVal != 0m)
                        {
                            postingLines.Add(new PostingLineInput(nextGlLine, invSetup.InventoryAccountId, doc.PostingDate, doc.DocumentDate, doc.DocumentNo,
                                invVal, invDesc, ExternalDocumentNo: doc.VendorInvoiceNo, SourceCode: "PURCH", SystemCreated: true));
                            nextGlLine += 10;
                        }
                        if (variance != 0m)
                        {
                            var varAcct = invSetup.VarianceAccountId ?? invSetup.AdjustmentAccountId;
                            postingLines.Add(new PostingLineInput(nextGlLine, varAcct, doc.PostingDate, doc.DocumentDate, doc.DocumentNo,
                                variance, $"Purchase variance {invItem.ItemNo}", ExternalDocumentNo: doc.VendorInvoiceNo, SourceCode: "PURCH", SystemCreated: true));
                            nextGlLine += 10;
                        }
                    }
                    else
                    {
                        var outIle = await InventoryService.PostOutboundCoreAsync(db, caller, new OutboundPostingInput(
                            invItem, invSetup, invSetup.LocationCode, doc.PostingDate, ItemLedgerEntryType.Purchase,
                            doc.DocumentNo, invDesc, line.Quantity, pg.PayablesAccountId, SalesAmount: 0m,
                            line.LotNo, line.SerialNo, PostToGl: false), ct);
                        createdInventoryEntries.Add(outIle);

                        var outCost = Math.Abs(await db.ItemValueEntries.AsNoTracking()
                            .Where(v => v.ItemLedgerEntryId == outIle.Id)
                            .SumAsync(v => v.CostAmountActual, ct));
                        var diff = calc.NetAmount - outCost;

                        if (outCost != 0m)
                        {
                            postingLines.Add(new PostingLineInput(nextGlLine, invSetup.InventoryAccountId, doc.PostingDate, doc.DocumentDate, doc.DocumentNo,
                                -outCost, invDesc, ExternalDocumentNo: doc.VendorInvoiceNo, SourceCode: "PURCH", SystemCreated: true));
                            nextGlLine += 10;
                        }
                        if (diff != 0m)
                        {
                            var varAcct = invSetup.VarianceAccountId ?? invSetup.AdjustmentAccountId;
                            postingLines.Add(new PostingLineInput(nextGlLine, varAcct, doc.PostingDate, doc.DocumentDate, doc.DocumentNo,
                                -diff, $"Purchase return variance {invItem.ItemNo}", ExternalDocumentNo: doc.VendorInvoiceNo, SourceCode: "PURCH", SystemCreated: true));
                            nextGlLine += 10;
                        }
                    }
                }
                else if (faCtx.HasValue)
                {
                    var (asset, faSetup, faPg, _) = faCtx.Value;
                    lineGlAcctId = line.GlAccountId ?? faPg.AcquisitionAccountId;
                    var faDesc = string.IsNullOrWhiteSpace(line.Description) ? $"Acquire {asset.AssetNo} ({doc.DocumentNo})" : line.Description;
                    postingLines.Add(new PostingLineInput(nextGlLine, lineGlAcctId, doc.PostingDate, doc.DocumentDate, doc.DocumentNo,
                        sign * calc.NetAmount, faDesc, ExternalDocumentNo: doc.VendorInvoiceNo, SourceCode: "PURCH", SystemCreated: true));
                    nextGlLine += 10;
                    pendingFaAcquisitions.Add((asset, faSetup, sign * calc.NetAmount, faDesc));
                }
                else if (line.LineType == PurchaseLineType.ItemCharge)
                {
                    var targetIds = line.ParseAndValidateChargeTargets(
                        docLineInboundEntryIds,
                        allowCurrentDocLines: doc.DocumentType == PurchaseDocType.Invoice);
                    line.ChargeTargetEntryIdsJson = JsonSerializer.Serialize(targetIds);
                    var prep = await InventoryService.PrepareItemChargeAllocationInTxAsync(
                        db, targetIds, line.ChargeAllocationMethod, sign * calc.NetAmount, doc.PostingDate, ct);
                    currentChargePrep = prep;
                    var chgDesc = string.IsNullOrWhiteSpace(line.Description)
                        ? $"Item charge {line.ItemChargeCode} ({doc.DocumentNo})"
                        : line.Description;
                    lineGlAcctId = prep.Lines[0].GlAccountId;
                    foreach (var cl in prep.Lines)
                    {
                        if (cl.AllocatedAmount == 0m) continue;
                        postingLines.Add(new PostingLineInput(nextGlLine, cl.GlAccountId, doc.PostingDate, doc.DocumentDate, doc.DocumentNo,
                            cl.AllocatedAmount, $"{chgDesc} - {cl.ItemNo}", ExternalDocumentNo: doc.VendorInvoiceNo, SourceCode: "PURCH", SystemCreated: true));
                        nextGlLine += 10;
                    }
                    pendingItemCharges.Add((prep, chgDesc, line.ChargeRunAdjustCost));
                }
                else
                {
                    lineGlAcctId = line.GlAccountId ?? pg.DefaultExpenseAccountId
                        ?? throw new ValidationDomainException($"Purchase line {line.LineNo} has no G/L account and posting group '{pg.Code}' has no default expense account.");
                    postingLines.Add(new PostingLineInput(nextGlLine, lineGlAcctId, doc.PostingDate, doc.DocumentDate, doc.DocumentNo,
                        sign * calc.NetAmount, line.Description, ExternalDocumentNo: doc.VendorInvoiceNo, SourceCode: "PURCH", SystemCreated: true));
                    nextGlLine += 10;
                }

                foreach (var tx in calc.Taxes)
                {
                    var taxSign = tx.Kind == TaxKind.Wht ? -sign : sign;
                    foreach (var leg in tx.Legs)
                    {
                        if (leg.AccountSource == TaxAccountSource.LineAccount && currentChargePrep != null && currentChargePrep.Lines.Count > 1)
                        {
                            var totalAlloc = currentChargePrep.Lines.Sum(x => Math.Abs(x.AllocatedAmount));
                            var totalTaxLeg = taxSign * leg.Amount;
                            decimal runningTax = 0m;
                            for (int ci = 0; ci < currentChargePrep.Lines.Count; ci++)
                            {
                                var cl = currentChargePrep.Lines[ci];
                                var part = ci == currentChargePrep.Lines.Count - 1
                                    ? Math.Round(totalTaxLeg - runningTax, 2, MidpointRounding.ToEven)
                                    : (totalAlloc > 0m ? Math.Round(totalTaxLeg * (Math.Abs(cl.AllocatedAmount) / totalAlloc), 2, MidpointRounding.ToEven) : 0m);
                                if (ci < currentChargePrep.Lines.Count - 1) runningTax += part;
                                if (part == 0m) continue;
                                postingLines.Add(new PostingLineInput(nextGlLine, cl.GlAccountId, doc.PostingDate, doc.DocumentDate, doc.DocumentNo,
                                    part, $"{tx.TaxTypeCode} ({doc.DocumentNo}) - {cl.ItemNo}", ExternalDocumentNo: doc.VendorInvoiceNo, SourceCode: "PURCH", SystemCreated: true));
                                nextGlLine += 10;
                            }
                        }
                        else
                        {
                            var taxAcct = leg.AccountSource == TaxAccountSource.LineAccount ? lineGlAcctId : leg.AccountId!.Value;
                            postingLines.Add(new PostingLineInput(nextGlLine, taxAcct, doc.PostingDate, doc.DocumentDate, doc.DocumentNo,
                                taxSign * leg.Amount, $"{tx.TaxTypeCode} ({doc.DocumentNo})", ExternalDocumentNo: doc.VendorInvoiceNo, SourceCode: "PURCH", SystemCreated: true));
                            nextGlLine += 10;
                        }
                    }
                    if (tx.Kind == TaxKind.Wht)
                    {
                        totalWht += tx.TaxAmount;
                        if (tx.InRegister)
                            whtEntriesToAdd.Add((tx, line.VatProdGroupCode));
                    }
                    else if (tx.InRegister && tx.Kind == TaxKind.Vat)
                    {
                        taxEntriesToAdd.Add((tx, line.VatProdGroupCode));
                    }
                }
            }

            var gross = totalNet + totalTax;
            var apSigned = -sign * (gross - totalWht);
            postingLines.Add(new PostingLineInput(nextGlLine, pg.PayablesAccountId, doc.PostingDate, doc.DocumentDate, doc.DocumentNo,
                apSigned, string.IsNullOrWhiteSpace(doc.Description) ? $"{doc.DocumentType} {vend.Name}" : doc.Description,
                ExternalDocumentNo: doc.VendorInvoiceNo, SourceCode: "PURCH", SystemCreated: true));

            var posted = await GlPostingEngine.PostEntriesAsync(db, caller, postingLines, ct);

            if (createdInventoryEntries.Count > 0)
            {
                var ileIds = createdInventoryEntries.Select(x => x.Id).ToList();
                foreach (var ile in createdInventoryEntries) ile.TransactionNo = posted.TransactionNo;
                var ves = await db.ItemValueEntries.Where(x => ileIds.Contains(x.ItemLedgerEntryId)).ToListAsync(ct);
                foreach (var ve in ves) ve.TransactionNo = posted.TransactionNo;
            }

            foreach (var (asset, faSetup, faAmt, faDesc) in pendingFaAcquisitions)
                await AssetsService.RecordAcquisitionInTxAsync(db, caller, asset, faSetup, doc.PostingDate, doc.DocumentDate, doc.DocumentNo, faAmt, faDesc, posted.TransactionNo, ct);

            foreach (var (prep, chgDesc, runAdj) in pendingItemCharges)
                await InventoryService.CommitItemChargeAllocationInTxAsync(db, caller, prep, posted.TransactionNo, doc.PostingDate, doc.DocumentNo, chgDesc, runAdj, ct);

            var vendEntryNo = await GlPostingEngine.NextSequenceAsync(db, "vend_entry_no", 1, ct);
            db.VendLedgerEntries.Add(new VendLedgerEntry
            {
                EntryNo = vendEntryNo,
                TransactionNo = posted.TransactionNo,
                VendorId = vend.Id,
                PostingDate = doc.PostingDate,
                DocumentDate = doc.DocumentDate,
                DueDate = doc.DueDate,
                DocumentType = doc.DocumentType == PurchaseDocType.Invoice ? VendLedgerDocType.Invoice : VendLedgerDocType.CreditMemo,
                DocumentNo = doc.DocumentNo,
                VendorInvoiceNo = doc.VendorInvoiceNo,
                Description = doc.Description,
                CurrencyCode = doc.CurrencyCode,
                Amount = apSigned,
                RemainingAmount = apSigned,
                Open = true,
                CreatedBy = caller.Email
            });

            if (taxEntriesToAdd.Count > 0)
            {
                var vatSeq = await GlPostingEngine.NextSequenceAsync(db, "vat_entry_no", taxEntriesToAdd.Count, ct);
                foreach (var (tx, prodCode) in taxEntriesToAdd)
                {
                    db.VatEntries.Add(new VatEntry
                    {
                        EntryNo = vatSeq++,
                        TransactionNo = posted.TransactionNo,
                        PostingDate = doc.PostingDate,
                        VatDate = doc.DocumentDate,
                        DocumentNo = doc.DocumentNo,
                        Type = TaxEntryType.Purchase,
                        TaxTypeCode = tx.TaxTypeCode,
                        BusCode = vend.VatBusGroupCode,
                        ProdCode = prodCode,
                        BaseAmount = sign * tx.BaseAmount,
                        VatAmount = sign * tx.TaxAmount,
                        Unrealized = tx.Unrealized,
                        CreatedBy = caller.Email
                    });
                }
            }
            if (whtEntriesToAdd.Count > 0)
            {
                var whtSeq = await GlPostingEngine.NextSequenceAsync(db, "wht_entry_no", whtEntriesToAdd.Count, ct);
                foreach (var (tx, prodCode) in whtEntriesToAdd)
                {
                    db.WhtEntries.Add(new WhtEntry
                    {
                        EntryNo = whtSeq++,
                        TransactionNo = posted.TransactionNo,
                        PostingDate = doc.PostingDate,
                        DocumentNo = doc.DocumentNo,
                        Type = TaxEntryType.Purchase,
                        TaxTypeCode = tx.TaxTypeCode,
                        BusCode = vend.VatBusGroupCode,
                        ProdCode = prodCode,
                        BaseAmount = sign * tx.BaseAmount,
                        WhtAmount = sign * tx.TaxAmount,
                        CreatedBy = caller.Email
                    });
                }
            }

            doc.NetAmount = totalNet;
            doc.TaxAmount = totalTax;
            doc.GrossAmount = gross;
            doc.MarkPosted(posted.TransactionNo, caller.Email);

            await db.SaveChangesAsync(ct);
            return (doc, posted);
    }

    public Task<PurchaseDocument> ReverseDocumentAsync(CallerContext caller, int id, ReversePurchaseDocumentRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true,
            async db => (await ReverseDocumentCoreAsync(db, caller, id, req, ct)).Doc, ct);
    }

    public Task<PostedBatchResult> PreviewReverseDocumentAsync(CallerContext caller, int id, ReversePurchaseDocumentRequest req, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        return factory.PreviewBookAsync(caller.BookSchema,
            async db => (await ReverseDocumentCoreAsync(db, caller, id, req, ct)).Reversed, ct);
    }

    private async Task<(PurchaseDocument Doc, PostedBatchResult Reversed)> ReverseDocumentCoreAsync(BookDbContext db, CallerContext caller, int id, ReversePurchaseDocumentRequest req, CancellationToken ct)
    {
            var doc = await db.PurchaseDocuments.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Purchase document #{id} not found.");
            var origTxNo = doc.EnsurePostedForReversal();

            var vendEntries = await db.VendLedgerEntries.Where(x => x.TransactionNo == origTxNo).ToListAsync(ct);
            foreach (var ve in vendEntries) ve.EnsureUnapplied(doc.DocumentNo);

            var rev = await GlReversalService.ReverseCoreAsync(db, caller, origTxNo, req.ReversalDate, req.ReasonCode, ct, req.NegativeReversal);
            var revDate = req.ReversalDate ?? doc.PostingDate;

            await InventoryService.ReverseEntriesInTxAsync(db, caller, origTxNo, rev.TransactionNo, revDate, ct);
            await AssetsService.ReverseEntriesInTxAsync(db, caller, origTxNo, rev.TransactionNo, revDate, ct);

            var vendRevSeq = vendEntries.Count > 0 ? await GlPostingEngine.NextSequenceAsync(db, "vend_entry_no", vendEntries.Count, ct) : 0;
            foreach (var ve in vendEntries)
                db.VendLedgerEntries.Add(ve.CreateReversal(vendRevSeq++, rev.TransactionNo, revDate, caller.Email));

            var vatEntries = await db.VatEntries.Where(x => x.TransactionNo == origTxNo).ToListAsync(ct);
            var vatRevSeq = vatEntries.Count > 0 ? await GlPostingEngine.NextSequenceAsync(db, "vat_entry_no", vatEntries.Count, ct) : 0;
            foreach (var te in vatEntries)
                db.VatEntries.Add(te.CreateReversal(vatRevSeq++, rev.TransactionNo, revDate, caller.Email));

            var whtEntries = await db.WhtEntries.Where(x => x.TransactionNo == origTxNo).ToListAsync(ct);
            var whtRevSeq = whtEntries.Count > 0 ? await GlPostingEngine.NextSequenceAsync(db, "wht_entry_no", whtEntries.Count, ct) : 0;
            foreach (var we in whtEntries)
            {
                we.Reversed = true;
                we.ReversedByTransactionNo = rev.TransactionNo;
                db.WhtEntries.Add(new WhtEntry
                {
                    EntryNo = whtRevSeq++,
                    TransactionNo = rev.TransactionNo,
                    PostingDate = revDate,
                    DocumentNo = $"REV-{we.DocumentNo}",
                    Type = we.Type,
                    TaxTypeCode = we.TaxTypeCode,
                    BusCode = we.BusCode,
                    ProdCode = we.ProdCode,
                    BaseAmount = -we.BaseAmount,
                    WhtAmount = -we.WhtAmount,
                    CreatedBy = caller.Email
                });
            }

            doc.MarkReversed(rev.TransactionNo);

            await db.SaveChangesAsync(ct);
            return (doc, rev);
    }

    public Task<VendLedgerEntry> PostPaymentAsync(CallerContext caller, PostVendorPaymentRequest req, CancellationToken ct = default)
    {
        if (req.Amount <= 0m)
            throw new ValidationDomainException("Payment amount must be positive.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            _ = await LoadRequiredPurchasesSetupAsync(db, requireTrade: false, ct);
            var vend = await db.Vendors.AsNoTracking().FirstOrDefaultAsync(x => x.Id == req.VendorId, ct)
                ?? throw new NotFoundDomainException($"Vendor #{req.VendorId} not found.");
            var vpg = await db.VendorPostingGroups.AsNoTracking().FirstOrDefaultAsync(x => x.Code == vend.PostingGroupCode, ct)
                ?? throw new NotFoundDomainException($"Vendor posting group '{vend.PostingGroupCode}' not found.");
            var bank = await db.BankAccounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == req.BankAccountId, ct)
                ?? throw new NotFoundDomainException($"Bank account #{req.BankAccountId} not found.");
            var bpg = await db.BankPostingGroups.AsNoTracking().FirstOrDefaultAsync(x => x.Code == bank.PostingGroupCode, ct)
                ?? throw new NotFoundDomainException($"Bank posting group '{bank.PostingGroupCode}' not found.");

            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
                ? await FoundationService.AllocateNextNoAsync(db, "P-PMT", req.PostingDate, ct)
                : req.DocumentNo.Trim();
            var desc = string.IsNullOrWhiteSpace(req.Description) ? $"Payment to {vend.Name}" : req.Description.Trim();

            var posted = await GlPostingEngine.PostEntriesAsync(db, caller,
            [
                new PostingLineInput(10, vpg.PayablesAccountId, req.PostingDate, req.PostingDate, docNo, req.Amount, desc, SourceCode: "PURCH", SystemCreated: true),
                new PostingLineInput(20, bpg.GlAccountId, req.PostingDate, req.PostingDate, docNo, -req.Amount, desc, SourceCode: "PURCH", SystemCreated: true)
            ], ct);

            var bankEntryNo = await GlPostingEngine.NextSequenceAsync(db, "bank_entry_no", 1, ct);
            db.BankLedgerEntries.Add(new BankLedgerEntry
            {
                EntryNo = bankEntryNo, TransactionNo = posted.TransactionNo, BankAccountId = bank.Id,
                PostingDate = req.PostingDate, DocumentDate = req.PostingDate, DocumentType = BankDocumentType.Payment,
                DocumentNo = docNo, Description = desc, CurrencyCode = bank.CurrencyCode,
                Amount = -req.Amount, AmountLcy = -req.Amount, RemainingAmount = -req.Amount, Open = true, CreatedBy = caller.Email
            });

            var vendEntryNo = await GlPostingEngine.NextSequenceAsync(db, "vend_entry_no", 1, ct);
            var pmt = new VendLedgerEntry
            {
                EntryNo = vendEntryNo, TransactionNo = posted.TransactionNo, VendorId = vend.Id,
                PostingDate = req.PostingDate, DocumentDate = req.PostingDate, DocumentType = VendLedgerDocType.Payment,
                DocumentNo = docNo, Description = desc, CurrencyCode = vend.CurrencyCode,
                Amount = req.Amount, RemainingAmount = req.Amount, Open = true, CreatedBy = caller.Email
            };
            db.VendLedgerEntries.Add(pmt);
            await db.SaveChangesAsync(ct);

            var targets = new List<ApApplicationTarget>();
            if (req.Applications is { Count: > 0 })
                targets.AddRange(req.Applications);
            else if (req.ApplyToInvoiceEntryId.HasValue)
                targets.Add(new ApApplicationTarget(req.ApplyToInvoiceEntryId.Value));

            if (targets.Count > 0)
            {
                await ApplyEntriesInTxAsync(db, caller, pmt, targets, req.PostingDate, ct);
                await db.SaveChangesAsync(ct);
            }

            return pmt;
        }, ct);
    }

    public Task<List<VendApplicationEntry>> ApplyVendorEntriesAsync(CallerContext caller, ApplyVendorEntriesRequest req, CancellationToken ct = default)
    {
        if (req.Targets.Count == 0)
            throw new ValidationDomainException("At least one target vendor invoice entry is required.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var debit = await db.VendLedgerEntries.FirstOrDefaultAsync(x => x.Id == req.PaymentEntryId && !x.Reversed, ct)
                ?? throw new NotFoundDomainException($"Vendor payment/credit entry #{req.PaymentEntryId} not found.");
            if (!debit.Open || debit.RemainingAmount <= 0m)
                throw new ValidationDomainException($"Vendor entry #{debit.EntryNo} has no open payment/credit balance to apply.");

            var postDate = req.PostingDate ?? DateOnly.FromDateTime(DateTime.UtcNow);
            var created = await ApplyEntriesInTxAsync(db, caller, debit, req.Targets, postDate, ct);
            await db.SaveChangesAsync(ct);
            return created;
        }, ct);
    }

    public Task<VendApplicationEntry> UnapplyVendorEntryAsync(CallerContext caller, int applicationId, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var app = await db.VendApplicationEntries.FirstOrDefaultAsync(x => x.Id == applicationId, ct)
                ?? throw new NotFoundDomainException($"Vendor application #{applicationId} not found.");
            if (app.Unapplied)
                throw new ConflictDomainException($"Vendor application #{applicationId} is already unapplied.");

            var inv = await db.VendLedgerEntries.FirstAsync(x => x.Id == app.InvoiceEntryId, ct);
            var pmt = await db.VendLedgerEntries.FirstAsync(x => x.Id == app.PaymentEntryId, ct);
            if (inv.Reversed || pmt.Reversed)
                throw new ConflictDomainException("Cannot unapply an application linked to a reversed entry.");

            inv.RemainingAmount -= app.AppliedAmount;
            inv.Open = inv.RemainingAmount != 0m;
            pmt.RemainingAmount += app.AppliedAmount;
            pmt.Open = pmt.RemainingAmount != 0m;

            app.Unapplied = true;
            app.UnappliedAt = DateTimeOffset.UtcNow;
            app.UnappliedBy = caller.Email;

            await db.SaveChangesAsync(ct);
            return app;
        }, ct);
    }

    private static async Task<List<VendApplicationEntry>> ApplyEntriesInTxAsync(
        BookDbContext db,
        CallerContext caller,
        VendLedgerEntry debitEntry,
        IReadOnlyList<ApApplicationTarget> targets,
        DateOnly postingDate,
        CancellationToken ct)
    {
        var created = new List<VendApplicationEntry>();
        foreach (var target in targets)
        {
            var available = debitEntry.RemainingAmount;
            if (available <= 0m) break;

            var inv = await db.VendLedgerEntries.FirstOrDefaultAsync(
                x => x.Id == target.InvoiceEntryId && x.VendorId == debitEntry.VendorId && x.Open && !x.Reversed && x.RemainingAmount < 0m, ct)
                ?? throw new NotFoundDomainException($"Open vendor invoice entry #{target.InvoiceEntryId} not found.");

            var openPayable = -inv.RemainingAmount;
            var requested = target.Amount ?? openPayable;
            if (requested <= 0m)
                throw new ValidationDomainException("Applied amount must be positive.");

            var applyAmt = Math.Min(requested, Math.Min(openPayable, available));
            if (applyAmt <= 0m) continue;

            inv.RemainingAmount += applyAmt;
            if (inv.RemainingAmount == 0m) inv.Open = false;
            debitEntry.RemainingAmount -= applyAmt;
            if (debitEntry.RemainingAmount == 0m) debitEntry.Open = false;

            var app = new VendApplicationEntry
            {
                InvoiceEntryId = inv.Id,
                PaymentEntryId = debitEntry.Id,
                AppliedAmount = applyAmt,
                PostingDate = postingDate,
                CreatedBy = caller.Email
            };
            db.VendApplicationEntries.Add(app);
            created.Add(app);
        }
        return created;
    }

    private static async Task<PurchasesModuleSetup> LoadRequiredPurchasesSetupAsync(BookDbContext db, bool requireTrade, CancellationToken ct)
    {
        var arApSwitch = await db.ModuleSwitches.AsNoTracking()
            .FirstOrDefaultAsync(x => x.ModuleKey == "ArAp", ct)
            ?? throw new ConflictDomainException("Module switch 'ArAp' is missing from module_switches; seed Rust setup rows before posting purchases/AP.");
        if (!arApSwitch.Enabled)
            throw new ConflictDomainException("AR/AP module is disabled in Module Switches.");

        if (requireTrade)
        {
            var tradeSwitch = await db.ModuleSwitches.AsNoTracking()
                .FirstOrDefaultAsync(x => x.ModuleKey == "Trade", ct)
                ?? throw new ConflictDomainException("Module switch 'Trade' is missing from module_switches; seed Rust setup rows before posting purchase documents.");
            if (!tradeSwitch.Enabled)
                throw new ConflictDomainException("Trade module is disabled in Module Switches.");
        }

        return await db.PurchasesModuleSetups.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == 1, ct)
            ?? throw new ConflictDomainException("PurchasesModuleSetup (Id=1) is missing; seed Rust setup rows before posting purchases.");
    }

    private static async Task<TaxCalculationResult> CalculateTaxAsync(
        BookDbContext db,
        string vatBusCode,
        string vatProdCode,
        decimal rawAmt,
        bool pricesIncludeTax,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(vatProdCode))
            return new TaxCalculationResult(rawAmt, pricesIncludeTax, rawAmt, 0m, rawAmt, []);

        var setup = await db.VatPostingSetups.AsNoTracking()
            .Include(x => x.Taxes.OrderBy(t => t.Seq))
            .FirstOrDefaultAsync(x => x.BusCode == vatBusCode && x.ProdCode == vatProdCode, ct);
        if (setup == null || setup.Taxes.Count == 0)
            return new TaxCalculationResult(rawAmt, pricesIncludeTax, rawAmt, 0m, rawAmt, []);

        var codes = setup.Taxes.Select(t => t.TaxTypeCode).ToList();
        var types = await db.TaxTypes.AsNoTracking()
            .Include(x => x.Allocations.OrderBy(a => a.LineNo))
            .Where(x => codes.Contains(x.Code))
            .ToDictionaryAsync(x => x.Code, StringComparer.Ordinal, ct);
        var ordered = setup.Taxes.OrderBy(x => x.Seq).Select(t => (types[t.TaxTypeCode], t.AffectsSubsequentBase)).ToList();
        return TaxEngine.Calculate(rawAmt, pricesIncludeTax, TaxDirection.Purchase, ordered);
    }
}
