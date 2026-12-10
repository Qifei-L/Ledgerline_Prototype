using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

public enum LineAccountType { GL, Customer, Vendor, Bank }

public static class LineAccountTypeText
{
    public static string Text(this LineAccountType t) => t switch
    {
        LineAccountType.Customer => L.T("Customer"),
        LineAccountType.Vendor => L.T("Vendor"),
        LineAccountType.Bank => L.T("Bank account"),
        _ => L.T("G/L account")
    };
}

public enum GlKind
{
    PurchaseInvoice,
    SalesInvoice,
    SalesCreditMemo,
    PurchaseCreditMemo,
    Journal,
    Adjustment,
    Transfer,
    PurchaseReceipt,
    SalesShipment,
    Revaluation,
    ProductionConsumption,
    ProductionOutput,
    SalesDebitNote,
    PurchaseDebitNote,
    SalesReturnReceipt,
    PurchaseReturnShipment
}

public static class GlKindText
{
    public static string Text(this GlKind k) => k switch
    {
        GlKind.PurchaseInvoice => L.T("Purchase invoice"),
        GlKind.SalesInvoice => L.T("Sales invoice"),
        GlKind.SalesCreditMemo => L.T("Sales credit"),
        GlKind.PurchaseCreditMemo => L.T("Purchase credit"),
        GlKind.SalesDebitNote => L.T("Sales debit"),
        GlKind.PurchaseDebitNote => L.T("Purchase debit"),
        GlKind.SalesReturnReceipt => L.T("Sales return receipt"),
        GlKind.PurchaseReturnShipment => L.T("Purchase return shipment"),
        GlKind.Journal => L.T("Ordinary voucher"),
        GlKind.Adjustment => L.T("Stock adjustment"),
        GlKind.Transfer => L.T("Warehouse transfer"),
        GlKind.PurchaseReceipt => L.T("Purchase receipt"),
        GlKind.SalesShipment => L.T("Sales shipment"),
        GlKind.Revaluation => L.T("Inventory revaluation"),
        GlKind.ProductionConsumption => L.T("Production material issue"),
        GlKind.ProductionOutput => L.T("Production completion"),
        _ => "?"
    };

    /// Entry type of a value entry (BC: Entry Type).
    public static string Text(this ValueEntryType t) => t switch
    {
        ValueEntryType.DirectCost => L.T("Direct cost"),
        ValueEntryType.IndirectCost => L.T("Indirect cost"),
        ValueEntryType.Revaluation => L.T("Revaluation"),
        ValueEntryType.Rounding => L.T("Rounding difference"),
        ValueEntryType.Variance => L.T("Variance"),
        _ => "?"
    };

    public static string Prefix(this GlKind k) => k switch
    {
        GlKind.PurchaseInvoice => "PI",
        GlKind.SalesInvoice => "SI",
        GlKind.SalesCreditMemo => "SCM",
        GlKind.PurchaseCreditMemo => "PCM",
        GlKind.SalesDebitNote => "SDN",
        GlKind.PurchaseDebitNote => "PDN",
        GlKind.SalesReturnReceipt => "SRR",
        GlKind.PurchaseReturnShipment => "PRS",
        GlKind.Journal => "JV",
        GlKind.Transfer => "TR",
        GlKind.PurchaseReceipt => "RCPT",
        GlKind.SalesShipment => "SHP",
        GlKind.Revaluation => "REV",
        GlKind.ProductionConsumption => "PCON",
        GlKind.ProductionOutput => "POUT",
        _ => "ADJ"
    };

    public static bool HasItems(this GlKind k) => k is not (GlKind.Journal or GlKind.Revaluation);
}

public class GlLine
{
    // Item lines
    public ItemId ItemId { get; set; }
    public decimal Qty { get; set; }
    public decimal Price { get; set; }
    /// Line discount % (0 = no discount): line amount = quantity x unit price x (1 - discount %); posting and tax calculation both use the amount after discount.
    public decimal LineDiscountPct { get; set; }
    /// Taxes applied to this line (immutable Tax.Id list: VAT, WHT, compound taxes, fixed taxes, etc.).
    public List<int> TaxIds { get; set; } = new();
    // Journal lines
    public AccountId AccountId { get; set; }
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
    public string Memo { get; set; } = "";
    /// Dimensions given on the line (override defaults).
    public string? Dept { get; set; }
    public string? Project { get; set; }
    public string? ReasonCode { get; set; }
    /// Item tracking for this line (one lot or serial per line).
    public string? LotNo { get; set; }
    public string? SerialNo { get; set; }
    public DateTime? Expiry { get; set; }
    /// Correction documents: index of the line they correct on the original document.
    public int OrigLine { get; set; } = -1;
    /// Voucher lines on a bank account: immutable bank account Id, display code, and the amount in the bank's currency.
    public BankAccountId BankAccountId { get; set; }
    public string? BankCode { get; set; }
    public decimal BankAmount { get; set; }
    /// Voucher lines: the account as entered (account type + number: G/L account code, customer / vendor name, bank account code).
    public LineAccountType? AccType { get; set; }
    public string? AccNo { get; set; }
    /// Voucher lines with direct tax: posting type (Sale/Purchase) and TaxIds.
    public VatEntryType? VatPostingType { get; set; }
    public decimal? VatBaseOnLine { get; set; }
    /// Voucher lines of a document in a foreign currency (a payment, a bill): the line's amount in the document's currency
    /// (signed, debit positive). Blank = the line is in LCY only.
    public decimal? AmountFcy { get; set; }

    // Recorded at posting
    /// Amount excluding tax: the line amount excluding tax, as the tax engine worked it out (WHT is calculated on it).
    public decimal NetAmount { get; set; }
    public int IleNo { get; set; }
    public AccountId SalesAccountId { get; set; }
    public AccountId CogsAccountId { get; set; }
    public string SalesSource { get; set; } = "";
    public string CogsSource { get; set; } = "";

    /// Additional fee (Charge (Item)) line: immutable item charge Id, code, and how its amount is assigned to item ledger entries
    /// (BC: Item Charge Assignment; method = equally / by amount / by weight / by volume).
    public int ChargeId { get; set; }
    public string? ChargeNo { get; set; }
    public ChargeAssignMethod AssignMethod { get; set; }
    public List<ChargeAssign> Assign { get; set; } = new();
    /// Recorded at posting on an additional fee line: the purchase account its amount went to and the direct cost applied account its assignments
    /// credited (a reversal posts back to exactly these).
    public AccountId ChargeAccountId { get; set; }
    public AccountId DirectCostAppliedId { get; set; }
    /// Invoice line made from a posted receipt line (BC: Get Receipt Lines): the receipt's item ledger entry.
    public int ReceiptIleNo { get; set; }
    /// Sales invoice line made from a posted sales shipment line (BC: Get Shipment Lines): the shipment's item ledger entry.
    public int ShipmentIleNo { get; set; }
    /// Sales credit memo line crediting a posted sales return receipt line (SRR): the return receipt's item ledger entry.
    public int ReturnReceiptIleNo { get; set; }
    /// Purchase credit memo line crediting a posted purchase return shipment line (PRS): the return shipment's item ledger entry.
    public int ReturnShipmentIleNo { get; set; }
    /// Optional explicit ILE to take exact cost from (Exact Cost Reversing on return receipts / return shipments / standalone credit memos).
    public int ApplyFromIleNo { get; set; }
    /// Optional unit of measure and item variant code on the document line.
    public string? UnitOfMeasure { get; set; }
    public string? VariantCode { get; set; }
    /// Component consumption ILEs that produced this inbound output ILE (assembly / production cost rollup chain).
    public List<int>? SourceIleNos { get; set; }
    /// Share of SourceIleNos cost allocated to this output line (1.0 normally; 1/N when split across N serial numbers).
    public decimal SourceShare { get; set; } = 1m;
    /// Optional explicit offset account override (e.g. WIP account for production consumption/output).
    public int? OffsetAccountOverrideId { get; set; }
    /// VAT Base stated on a Full VAT line: the whole line is VAT, so its base comes from the source document
    /// (e.g. import VAT: customs value + duty from the customs declaration). Written to the VAT entries; nothing posts to G/L from it.
    public decimal? VatBase { get; set; }
    /// Positive inventory adjustment at a stated cost (BC: Unit Cost on an item journal line), e.g. assembly output at what its
    /// components cost. Blank = at the item's current average cost.
    public decimal? CostAmount { get; set; }

    public GlLine Copy() => (GlLine)MemberwiseClone();
}

public class GlDoc
{
    public int Id { get; set; }
    public string No { get; set; } = "";
    public GlKind Kind { get; set; }
    public DateTime Date { get; set; }
    public ContactId ContactId { get; set; }
    public LocationId LocationId { get; set; }
    public LocationId ToLocationId { get; set; }
    public List<GlLine> Lines { get; set; } = new();
    public bool Posted { get; set; }
    /// The instant of actual posting (UTC) and the poster (user id, name at that time), stamped at posting; documents posted earlier do not have them. Posting date and document date are not affected.
    public DateTime? PostedAtUtc { get; set; }
    public int? PostedByUserId { get; set; }
    public string PostedBy { get; set; } = "";
    /// The posted document this one corrects (credit memo, reversal).
    public DocId AppliesToDocId { get; set; }
    public int RegisterNo { get; set; }
    /// Dimensions given on the document (override defaults).
    public string? Dept { get; set; }
    public string? Project { get; set; }
    /// Where a journal came from: "", "Recurring journal ...", "Allocation".
    public string Origin { get; set; } = "";
    /// Reason Code, carried onto every entry.
    public string? ReasonCode { get; set; }
    /// Correction: post on the same side with negative amounts (red ink).
    public bool Correction { get; set; }
    /// VAT Date: which VAT return period the document's VAT belongs to; blank = the posting date.
    public DateTime? VatDate { get; set; }
    /// Document Date: blank = the posting date. As BC: the due date and payment discount date count from it, the
    /// customer / vendor ledger entry carries it, a parallel currency translated at the document date takes its rate; the
    /// posting period checks and the VAT date stay on the posting date.
    public DateTime? DocumentDate { get; set; }
    /// Currency (blank = LCY) and the rate it posted at: 1 unit = Rate LCY. Line prices are in the document's currency.
    public string Currency { get; set; } = "";
    public decimal Rate { get; set; } = 1;
    /// The exchange rate the accountant typed on the document (null = the currency exchange rate table's rate on the posting date). When set, posting takes it
    /// as Rate for every conversion to LCY.
    public decimal? EnteredRate { get; set; }
    /// The parallel currency rates the accountant typed on the document: parallel currency -> 1 LCY = ? units of it (as shown, e.g. KHR 4,076).
    /// A currency left out takes the currency exchange rate table's rate on its translation date. Every line of the document (and its tax entries)
    /// is translated into that parallel currency at it.
    public Dictionary<string, decimal>? ParallelRates { get; set; }
    /// Prices including tax: the line amount (quantity x unit price x (1 - discount %)) is the price including tax, and the tax is worked back out of it (false = excluding tax, as before).
    public bool PricesIncludeTax { get; set; }
    /// Salesperson / purchaser code (from Salespeople; empty = none). The party entries carry it too.
    public string? Salesperson { get; set; }
    /// Posting groups changed only for this document (BC's "General Business Posting Group" and "Customer / Vendor Posting Group" on documents; null = those on the party card).
    /// Posting takes accounts, later cost adjustments, receipts and cancellation all by what is on the document (BcMaster.PostingContact).
    public string? GenBus { get; set; }
    public string? PartyGroup { get; set; }
    /// Address snapshot (does not affect the G/L): sales = ship-to address / invoice address; purchases = ship-to (delivery) address / vendor address. Empty = none.
    public DocAddress? ShipTo { get; set; }
    public DocAddress? BillTo { get; set; }
    /// Payment terms, and what it gave: due date, payment discount date, payment discount %.
    public string PaymentTerms { get; set; } = "";
    public DateTime? DueDate { get; set; }
    public DateTime? PmtDiscDate { get; set; }
    public decimal PmtDiscPct { get; set; }
    /// External document no. (the vendor's invoice no., the customer's order no.).
    public string ExtDocNo { get; set; } = "";
    /// Reference to the original posted invoice / document (used by Debit Notes, Credit Memos, and Return Orders).
    public string OriginalDocNo { get; set; } = "";
    /// Remarks: free text on the document; an order's remarks come along when Sales / Purchases setup - copy order comments to the invoice is on.
    public string Comment { get; set; } = "";
}

/// G/L entry: appended at posting, never changed.
public class GlEntry
{
    public int No { get; set; }
    public DateTime Date { get; set; }
    public DocId DocId { get; set; }
    public string DocNo { get; set; } = "";
    public AccountId AccountId { get; set; }
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
    public ContactId ContactId { get; set; }
    /// Dimension: location.
    public LocationId LocationId { get; set; }
    public string Memo { get; set; } = "";
    /// Bucket and cell the account came from.
    public string Source { get; set; } = "";
    public int RegisterNo { get; set; }
    /// Global dimensions.
    public string? Dept { get; set; }
    public string? Project { get; set; }
    /// Transaction = one posting; reversal works on whole transactions.
    public int TransactionNo { get; set; }
    public bool Reversed { get; set; }
    public int ReversedByNo { get; set; }
    public int ReversalOfNo { get; set; }
    /// Year-end closing entry, dated on the closing date ("C" date).
    public bool Closing { get; set; }
    /// Source Code: which posting process made it.
    public string SourceCode { get; set; } = "";
    public string? ReasonCode { get; set; }
    /// Correction: red-ink entry (negative amount on the same side).
    public bool Correction { get; set; }
    /// Direct tax metadata on G/L entry (when split from a voucher line).
    public VatEntryType? GenPostingType { get; set; }
    public string? TaxCode { get; set; }
    public decimal VatAmount { get; set; }
    /// Transaction currency (blank = LCY) and the line's amount in it, signed (debit positive). A line with no currency of its own (cost,
    /// rounding, an adjustment) is in LCY.
    public string Currency { get; set; } = "";
    public decimal AmountFcy { get; set; }
    /// Parallel-currency amount: the line's amount in each parallel currency of the book, by slot, signed (debit positive); missing = 0.
    public Dictionary<int, decimal>? Parallel { get; set; }
    /// A line in parallel currencies only (debit and credit 0): a translation rounding, a realized gain / loss or a valuation
    /// that exists in a parallel currency and not in LCY.
    public bool ParallelOnly { get; set; }
    public decimal Par(int slot) => Parallel?.GetValueOrDefault(slot) ?? 0;
}

/// One posting batch and the entry numbers it appended.
public class GlRegister
{
    public int No { get; set; }
    public string What { get; set; } = "";
    public int From { get; set; }
    public int To { get; set; }
    public string SourceCode { get; set; } = "";
    /// The instant of actual posting (UTC) and the poster (user id, name at that time); earlier registers do not have them.
    public DateTime? PostedAtUtc { get; set; }
    public int? PostedByUserId { get; set; }
    public string PostedBy { get; set; } = "";
}

/// One item charge assignment line: which item ledger entry, Qty. to Assign and, once posted, Amount to Assign (LCY).
public class ChargeAssign
{
    public IleNo IleNo { get; set; }
    public decimal Qty { get; set; }
    public decimal Amount { get; set; }
}

/// Item ledger entry: quantity movement, appended at posting.
public class Ile
{
    public int No { get; set; }
    public DateTime Date { get; set; }
    public DocId DocId { get; set; }
    public string DocNo { get; set; } = "";
    public ItemId ItemId { get; set; }
    public LocationId LocationId { get; set; }
    public decimal Qty { get; set; }
    /// Purchase receipt: its invoiced amount.
    public decimal? FixedAmount { get; set; }
    /// Correction: the entry whose cost this one takes (return of a sale, return to a vendor, reverse adjustment).
    public int ApplyFromIle { get; set; }
    /// Inventory account in force at posting: inbound goes into it; outbound with no stock left uses it.
    public AccountId InvAccountId { get; set; }
    /// Where cost differences go: COGS (sales) or the adjustment account.
    public AccountId OffsetAccountId { get; set; }
    public string SourceCode { get; set; } = "";
    /// Tracking: lot / serial (and the lot's expiry) this entry moved.
    public string? LotNo { get; set; }
    public string? SerialNo { get; set; }
    public DateTime? Expiry { get; set; }
    /// Posted purchase receipt (not invoiced yet): the interim accounts its expected cost went to (BC: Inventory Account (Interim), Invt. Accrual Acc. (Interim)).
    public bool FromReceipt { get; set; }
    /// Posted sales shipment (not invoiced yet): expected COGS interim accounts until invoiced.
    public bool FromShipment { get; set; }
    /// Posted sales return receipt (not credited yet): expected cost interim accounts until credited by SalesCreditMemo.
    public bool FromReturnReceipt { get; set; }
    /// Posted purchase return shipment (not credited yet): expected cost interim accounts until credited by PurchaseCreditMemo.
    public bool FromReturnShipment { get; set; }
    public AccountId InterimAccountId { get; set; }
    public AccountId AccrualAccountId { get; set; }
    /// Optional item variant code carried onto the item ledger entry.
    public string? VariantCode { get; set; }
    /// Assembly / Production output: the component consumption ILEs whose total cost (including later Adjust Cost) rolls up into this output.
    public List<int>? SourceIleNos { get; set; }
    /// Share of SourceIleNos cost allocated to this output ILE (1.0 normally; partQty/totalQty when split across serial outputs).
    public decimal SourceShare { get; set; } = 1m;
    /// Optional non-inventory cost (capacity + subcontracting) added on top of SourceIleNos for production output.
    public decimal ExtraOutputCost { get; set; }
}

/// IndirectCost (indirect cost): the item's indirect cost % of a purchase's direct cost, put into inventory against Overhead applied.
public enum ValueEntryType { DirectCost, Rounding, Revaluation, Variance, IndirectCost }

/// Cost application link between an inbound ILE and an outbound ILE (BC: Item Application Entry / Rust: ItemApplication).
public class ItemApplication
{
    public int No { get; set; }
    public IleNo InboundIleNo { get; set; }
    public IleNo OutboundIleNo { get; set; }
    public decimal Qty { get; set; }
    public decimal CostAllocated { get; set; }
    public bool FillsNegative { get; set; }
}

/// Value entry: cost amount for an item ledger entry on one inventory account; appended, never changed.
public class ValueEntry
{
    public int No { get; set; }
    public IleNo IleNo { get; set; }
    public DateTime Date { get; set; }
    public string DocNo { get; set; } = "";
    public ItemId ItemId { get; set; }
    public decimal Amount { get; set; }
    public AccountId InvAccountId { get; set; }
    public AccountId OffsetAccountId { get; set; }
    public bool IsAdjustment { get; set; }
    public ValueEntryType EntryType { get; set; } = ValueEntryType.DirectCost;
    /// Optional unit cost recorded on Revaluation entries (for Standard Cost history & audit).
    public decimal? RevalUnitCost { get; set; }
    /// The date the cost belongs to (the item ledger entry's date).
    public DateTime ValuationDate { get; set; }
    public string SourceCode { get; set; } = "";
    /// Cost Amount (Expected): the part of Amount that is expected cost; the rest is Cost Amount (Actual).
    public decimal ExpectedAmount { get; set; }
    /// Expected Cost: the entry records a receipt's expected cost.
    public bool ExpectedCost { get; set; }
    /// Expected Cost Posted to G/L.
    public decimal ExpectedPostedToGl { get; set; }
    /// Item Ledger Entry Quantity and Invoiced Quantity.
    public decimal IleQty { get; set; }
    public decimal InvoicedQty { get; set; }
    /// Item Charge No.
    public string? ChargeNo { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public decimal ActualAmount => Amount - ExpectedAmount;
}
