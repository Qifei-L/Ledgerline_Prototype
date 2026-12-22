using Ledgerline.Core.Primitives;
using System.Text.Json.Serialization;

namespace Ledgerline.Modules.Sales;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SalesDocType
{
    Order,
    Invoice,
    CreditMemo,
    Quote
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SalesDocStatus
{
    Draft,
    PartiallyFulfilled,
    Posted,
    Reversed,
    Released,
    Voided
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SalesLineType
{
    GlAccount,
    Item
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CustLedgerDocType
{
    Invoice,
    CreditMemo,
    Payment,
    Refund
}

public sealed class CustomerPostingGroup
{
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public int ReceivablesAccountId { get; set; }
    public int? SalesRevenueAccountId { get; set; }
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

public sealed class Customer : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string CustomerNo { get; set; } = "";
    public string Name { get; set; } = "";
    public string PostingGroupCode { get; set; } = "";
    public string VatBusGroupCode { get; set; } = "DOMESTIC";
    public string CurrencyCode { get; set; } = "";
    public string TaxId { get; set; } = "";
    public string Email { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Address { get; set; } = "";
    public int PaymentTermsDays { get; set; } = 30;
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
    public string SalespersonCode { get; set; } = "";
    public string LanguageCode { get; set; } = "";
    public bool PricesIncludingVat { get; set; }
    public string ApplicationMethod { get; set; } = "Manual";
    public string ReminderTermsCode { get; set; } = "";
    public string FinanceChargeTermsCode { get; set; } = "";
    public string CustomerPriceGroupCode { get; set; } = "";
    public string CustomerDiscountGroupCode { get; set; } = "";
    public decimal CreditLimit { get; set; }
    public bool Blocked { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; }
}

public sealed class SalesDocument : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string DocumentNo { get; set; } = "";
    public SalesDocType DocumentType { get; set; } = SalesDocType.Invoice;
    public int? SourceOrderId { get; set; }
    public int CustomerId { get; set; }
    public DateOnly PostingDate { get; set; }
    public DateOnly DocumentDate { get; set; }
    public DateOnly? DueDate { get; set; }
    public string ExternalDocumentNo { get; set; } = "";
    public string CurrencyCode { get; set; } = "";
    public bool PricesIncludeTax { get; set; }
    public string Description { get; set; } = "";
    public decimal NetAmount { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal GrossAmount { get; set; }
    public SalesDocStatus Status { get; internal set; } = SalesDocStatus.Draft;
    public int? TransactionNo { get; internal set; }
    public int? ReversalTransactionNo { get; internal set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? PostedBy { get; internal set; }
    public DateTimeOffset? PostedAt { get; internal set; }
    public int Version { get; set; }

    public List<SalesDocumentLine> Lines { get; set; } = [];

    internal void EnsureDraft()
    {
        if (Status != SalesDocStatus.Draft)
            throw new Ledgerline.Core.Primitives.ConflictDomainException($"Sales document '{DocumentNo}' is already {Status}.");
    }

    internal int EnsurePostedForReversal()
    {
        if (Status != SalesDocStatus.Posted || !TransactionNo.HasValue)
            throw new Ledgerline.Core.Primitives.ConflictDomainException($"Sales document '{DocumentNo}' is not posted.");
        return TransactionNo.Value;
    }

    internal void MarkPosted(int transactionNo, string postedBy)
    {
        Status = SalesDocStatus.Posted;
        TransactionNo = transactionNo;
        PostedBy = postedBy;
        PostedAt = DateTimeOffset.UtcNow;
        Version++;
    }

    internal void MarkReversed(int reversalTransactionNo)
    {
        Status = SalesDocStatus.Reversed;
        ReversalTransactionNo = reversalTransactionNo;
        Version++;
    }
}

public sealed class SalesDocumentLine
{
    public int Id { get; set; }
    public int DocumentId { get; set; }
    public int LineNo { get; set; }
    public SalesLineType LineType { get; set; } = SalesLineType.GlAccount;
    public int? GlAccountId { get; set; }
    public int? ItemId { get; set; }
    public string LocationCode { get; set; } = "";
    public string LotNo { get; set; } = "";
    public string SerialNo { get; set; } = "";
    public string Description { get; set; } = "";
    public decimal Quantity { get; set; } = 1m;
    public decimal QuantityShipped { get; set; }
    public decimal QuantityInvoiced { get; set; }
    public decimal UnitPrice { get; set; }
    public string VatProdGroupCode { get; set; } = "";
    public decimal LineNetAmount { get; set; }
    public decimal LineTaxAmount { get; set; }
    public decimal LineGrossAmount { get; set; }

    public SalesDocument? Document { get; set; }
}

public sealed class SalesShipment : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string ShipmentNo { get; set; } = "";
    public int OrderId { get; set; }
    public int CustomerId { get; set; }
    public DateOnly PostingDate { get; set; }
    public int? TransactionNo { get; set; }
    public string Description { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public List<SalesShipmentLine> Lines { get; set; } = [];
}

public sealed class SalesShipmentLine
{
    public int Id { get; set; }
    public int ShipmentId { get; set; }
    public int OrderLineId { get; set; }
    public int? ItemId { get; set; }
    public string LocationCode { get; set; } = "";
    public string LotNo { get; set; } = "";
    public string SerialNo { get; set; } = "";
    public decimal Quantity { get; set; }
    public decimal QuantityInvoiced { get; set; }
    public int? ItemLedgerEntryId { get; set; }

    public SalesShipment? Shipment { get; set; }
}

/// <summary>
/// Customer (AR) subledger entry owned directly by L4 Sales module.
/// </summary>
public sealed class CustLedgerEntry : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public int EntryNo { get; init; }
    public int TransactionNo { get; init; }
    public int CustomerId { get; init; }
    public DateOnly PostingDate { get; init; }
    public DateOnly DocumentDate { get; init; }
    public DateOnly? DueDate { get; init; }
    public CustLedgerDocType DocumentType { get; init; }
    public string DocumentNo { get; init; } = "";
    public string ExternalDocumentNo { get; init; } = "";
    public string Description { get; init; } = "";
    public string CurrencyCode { get; init; } = "";
    /// <summary>Signed AR amount (+ debit receivable for invoice, - credit for payment/credit memo).</summary>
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
                $"Sales document '{documentNo}' has applied payments; unapply them before reversing.");
    }

    internal CustLedgerEntry CreateReversal(int reversalEntryNo, int reversalTxNo, DateOnly revDate, string createdBy)
    {
        Reversed = true;
        ReversedByTransactionNo = reversalTxNo;
        Open = false;
        RemainingAmount = 0m;
        return new CustLedgerEntry
        {
            EntryNo = reversalEntryNo,
            TransactionNo = reversalTxNo,
            CustomerId = CustomerId,
            PostingDate = revDate,
            DocumentDate = revDate,
            DueDate = DueDate,
            DocumentType = DocumentType,
            DocumentNo = $"REV-{DocumentNo}",
            ExternalDocumentNo = ExternalDocumentNo,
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

public sealed class CustApplicationEntry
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
