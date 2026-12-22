using System.Text.Json;
using System.Text.Json.Serialization;
using Ledgerline.Core.Primitives;
using Ledgerline.Modules.Inventory;

namespace Ledgerline.Modules.Purchases;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PurchaseDocType
{
    Order,
    Invoice,
    CreditMemo,
    Quote
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PurchaseDocStatus
{
    Draft,
    PartiallyFulfilled,
    Posted,
    Reversed,
    Released,
    Voided
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PurchaseLineType
{
    GlAccount,
    Item,
    FixedAsset,
    ItemCharge
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum VendLedgerDocType
{
    Invoice,
    CreditMemo,
    Payment,
    Refund
}

public sealed class VendorPostingGroup
{
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public int PayablesAccountId { get; set; }
    public int? DefaultExpenseAccountId { get; set; }
    public int? PaymentDiscDebitAccountId { get; set; }
    public int? PaymentDiscCreditAccountId { get; set; }
    public int? PaymentDiscToleranceDebitAccountId { get; set; }
    public int? PaymentDiscToleranceCreditAccountId { get; set; }
    public int? PaymentToleranceDebitAccountId { get; set; }
    public int? PaymentToleranceCreditAccountId { get; set; }
    public int? RoundingAccountId { get; set; }
    public int? ServiceChargeAccountId { get; set; }
    public int? InterestAccountId { get; set; }
    public int? AdditionalFeeAccountId { get; set; }
    public int? CurrApplnRoundingDebitAccountId { get; set; }
    public int? CurrApplnRoundingCreditAccountId { get; set; }
    public int Version { get; set; }
}

public sealed class Vendor : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string VendorNo { get; set; } = "";
    public string Name { get; set; } = "";
    public string PostingGroupCode { get; set; } = "";
    public string VatBusGroupCode { get; set; } = "DOMESTIC";
    public string CurrencyCode { get; set; } = "";
    public string TaxId { get; set; } = "";
    public string Email { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Address { get; set; } = "";
    public string Name2 { get; set; } = "";
    public string LocalName { get; set; } = "";
    public string LocalAddress { get; set; } = "";
    public string Kind { get; set; } = "Company";
    public string Contact { get; set; } = "";
    public string MobilePhoneNo { get; set; } = "";
    public string HomePage { get; set; } = "";
    public string TaxBranchCode { get; set; } = "";
    public string AddressLine2 { get; set; } = "";
    public string City { get; set; } = "";
    public string CountryCode { get; set; } = "";
    public string PostalCode { get; set; } = "";
    public string DefaultPaymentMethodCode { get; set; } = "";
    public string OverReceiptCode { get; set; } = "";
    public string PurchaserCode { get; set; } = "";
    public string LanguageCode { get; set; } = "";
    public decimal CreditLimit { get; set; }
    public bool PricesIncludingVat { get; set; }
    public string ApplicationMethod { get; set; } = "Manual";
    public string BankName { get; set; } = "";
    public string BankBranchNo { get; set; } = "";
    public string BankAccountNo { get; set; } = "";
    public string Iban { get; set; } = "";
    public string SwiftCode { get; set; } = "";
    public int PaymentTermsDays { get; set; } = 30;
    public bool Blocked { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; }
}

public sealed class PurchaseDocument : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string DocumentNo { get; set; } = "";
    public PurchaseDocType DocumentType { get; set; } = PurchaseDocType.Invoice;
    public int? SourceOrderId { get; set; }
    public int VendorId { get; set; }
    public DateOnly PostingDate { get; set; }
    public DateOnly DocumentDate { get; set; }
    public DateOnly? DueDate { get; set; }
    public string VendorInvoiceNo { get; set; } = "";
    public string CurrencyCode { get; set; } = "";
    public bool PricesIncludeTax { get; set; }
    public string Description { get; set; } = "";
    public decimal NetAmount { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal GrossAmount { get; set; }
    public PurchaseDocStatus Status { get; internal set; } = PurchaseDocStatus.Draft;
    public int? TransactionNo { get; internal set; }
    public int? ReversalTransactionNo { get; internal set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? PostedBy { get; internal set; }
    public DateTimeOffset? PostedAt { get; internal set; }
    public int Version { get; set; }

    public List<PurchaseDocumentLine> Lines { get; set; } = [];

    internal void EnsureDraft()
    {
        if (Status != PurchaseDocStatus.Draft)
            throw new Ledgerline.Core.Primitives.ConflictDomainException($"Purchase document '{DocumentNo}' is already {Status}.");
    }

    internal int EnsurePostedForReversal()
    {
        if (Status != PurchaseDocStatus.Posted || !TransactionNo.HasValue)
            throw new Ledgerline.Core.Primitives.ConflictDomainException($"Purchase document '{DocumentNo}' is not posted.");
        return TransactionNo.Value;
    }

    internal void MarkPosted(int transactionNo, string postedBy)
    {
        Status = PurchaseDocStatus.Posted;
        TransactionNo = transactionNo;
        PostedBy = postedBy;
        PostedAt = DateTimeOffset.UtcNow;
        Version++;
    }

    internal void MarkReversed(int reversalTransactionNo)
    {
        Status = PurchaseDocStatus.Reversed;
        ReversalTransactionNo = reversalTransactionNo;
        Version++;
    }
}

public sealed class PurchaseDocumentLine
{
    public int Id { get; set; }
    public int DocumentId { get; set; }
    public int LineNo { get; set; }
    public PurchaseLineType LineType { get; set; } = PurchaseLineType.GlAccount;
    public int? GlAccountId { get; set; }
    public int? ItemId { get; set; }
    public int? FixedAssetId { get; set; }
    public string LocationCode { get; set; } = "";
    public string LotNo { get; set; } = "";
    public string SerialNo { get; set; } = "";
    public string FaBookCode { get; set; } = "COMPANY";
    public string Description { get; set; } = "";
    public decimal Quantity { get; set; } = 1m;
    public decimal QuantityReceived { get; set; }
    public decimal QuantityInvoiced { get; set; }
    public decimal UnitCost { get; set; }
    public string VatProdGroupCode { get; set; } = "";
    public decimal LineNetAmount { get; set; }
    public decimal LineTaxAmount { get; set; }
    public decimal LineGrossAmount { get; set; }
    public string ItemChargeCode { get; set; } = "";
    public LandedCostAllocationMethod ChargeAllocationMethod { get; set; } = LandedCostAllocationMethod.Amount;
    public string ChargeTargetEntryIdsJson { get; set; } = "";
    public string ChargeTargetDocLineNosJson { get; set; } = "";
    public bool ChargeRunAdjustCost { get; set; } = true;

    public PurchaseDocument? Document { get; set; }

    internal List<int> ParseAndValidateChargeTargets(
        IReadOnlyDictionary<int, int>? currentDocLineInboundEntryIds = null,
        bool allowCurrentDocLines = true)
    {
        if (string.IsNullOrWhiteSpace(ItemChargeCode))
            throw new ValidationDomainException(
                $"Purchase line {LineNo} (ItemCharge) must specify an ItemChargeCode before posting.");

        var resolved = new List<int>();
        if (!string.IsNullOrWhiteSpace(ChargeTargetEntryIdsJson))
        {
            try
            {
                var ids = JsonSerializer.Deserialize<List<int>>(ChargeTargetEntryIdsJson);
                if (ids != null) resolved.AddRange(ids.Where(id => id > 0));
            }
            catch (JsonException)
            {
                throw new ValidationDomainException(
                    $"Purchase line {LineNo} (ItemCharge '{ItemChargeCode}') has invalid charge target entry IDs JSON.");
            }
        }

        if (!string.IsNullOrWhiteSpace(ChargeTargetDocLineNosJson))
        {
            List<int>? docLineNos;
            try
            {
                docLineNos = JsonSerializer.Deserialize<List<int>>(ChargeTargetDocLineNosJson);
            }
            catch (JsonException)
            {
                throw new ValidationDomainException(
                    $"Purchase line {LineNo} (ItemCharge '{ItemChargeCode}') has invalid same-document target line numbers JSON.");
            }
            var validLineNos = (docLineNos ?? []).Where(n => n > 0).Distinct().ToList();
            if (validLineNos.Count > 0)
            {
                if (!allowCurrentDocLines)
                    throw new ValidationDomainException(
                        $"Purchase line {LineNo} (ItemCharge '{ItemChargeCode}') cannot assign to same-document item lines on a Credit Memo.");
                foreach (var targetLineNo in validLineNos)
                {
                    if (currentDocLineInboundEntryIds == null || !currentDocLineInboundEntryIds.TryGetValue(targetLineNo, out var entryId))
                        throw new ValidationDomainException(
                            $"Purchase line {LineNo} (ItemCharge '{ItemChargeCode}') references document line {targetLineNo}, which is not an inventory item line on this invoice.");
                    resolved.Add(entryId);
                }
            }
        }

        var distinct = resolved.Distinct().ToList();
        if (distinct.Count == 0)
            throw new ValidationDomainException(
                $"Purchase line {LineNo} (ItemCharge '{ItemChargeCode}') must be assigned to at least one inbound item ledger entry or current-invoice item line before posting.");
        return distinct;
    }
}

public sealed class PurchaseReceipt : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string ReceiptNo { get; set; } = "";
    public int OrderId { get; set; }
    public int VendorId { get; set; }
    public DateOnly PostingDate { get; set; }
    public int? TransactionNo { get; set; }
    public string Description { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public List<PurchaseReceiptLine> Lines { get; set; } = [];
}

public sealed class PurchaseReceiptLine
{
    public int Id { get; set; }
    public int ReceiptId { get; set; }
    public int OrderLineId { get; set; }
    public int? ItemId { get; set; }
    public string LocationCode { get; set; } = "";
    public string LotNo { get; set; } = "";
    public string SerialNo { get; set; } = "";
    public decimal Quantity { get; set; }
    public decimal QuantityInvoiced { get; set; }
    public decimal ExpectedUnitCost { get; set; }
    public int? ItemLedgerEntryId { get; set; }

    public PurchaseReceipt? Receipt { get; set; }
}

/// <summary>
/// Vendor (AP) subledger entry owned directly by L4 Purchases module.
/// </summary>
public sealed class VendLedgerEntry : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public int EntryNo { get; init; }
    public int TransactionNo { get; init; }
    public int VendorId { get; init; }
    public DateOnly PostingDate { get; init; }
    public DateOnly DocumentDate { get; init; }
    public DateOnly? DueDate { get; init; }
    public VendLedgerDocType DocumentType { get; init; }
    public string DocumentNo { get; init; } = "";
    public string VendorInvoiceNo { get; init; } = "";
    public string Description { get; init; } = "";
    public string CurrencyCode { get; init; } = "";
    /// <summary>Signed AP amount (- credit payable for invoice, + debit for payment/credit memo).</summary>
    public decimal Amount { get; init; }
    public decimal RemainingAmount { get; set; }
    public bool Open { get; set; } = true;
    public bool Reversed { get; set; }
    public int? ReversedByTransactionNo { get; set; }
    public string CreatedBy { get; init; } = "";
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    internal void EnsureUnapplied(string documentNo)
    {
        if (RemainingAmount != Amount)
            throw new Ledgerline.Core.Primitives.ConflictDomainException(
                $"Purchase document '{documentNo}' has applied payments; unapply them before reversing.");
    }

    internal VendLedgerEntry CreateReversal(int reversalEntryNo, int reversalTxNo, DateOnly revDate, string createdBy)
    {
        Reversed = true;
        ReversedByTransactionNo = reversalTxNo;
        Open = false;
        RemainingAmount = 0m;
        return new VendLedgerEntry
        {
            EntryNo = reversalEntryNo,
            TransactionNo = reversalTxNo,
            VendorId = VendorId,
            PostingDate = revDate,
            DocumentDate = revDate,
            DueDate = DueDate,
            DocumentType = DocumentType,
            DocumentNo = $"REV-{DocumentNo}",
            VendorInvoiceNo = VendorInvoiceNo,
            Description = $"Reversal of {DocumentNo}",
            CurrencyCode = CurrencyCode,
            Amount = -Amount,
            RemainingAmount = 0m,
            Open = false,
            Reversed = true,
            CreatedBy = createdBy
        };
    }
}

public sealed class VendApplicationEntry
{
    public int Id { get; set; }
    public int InvoiceEntryId { get; set; }
    public int PaymentEntryId { get; set; }
    public decimal AppliedAmount { get; set; }
    public DateOnly PostingDate { get; set; }
    public bool Unapplied { get; set; }
    public DateTimeOffset? UnappliedAt { get; set; }
    public string? UnappliedBy { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
