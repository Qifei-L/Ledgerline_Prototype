namespace Ledgerline.Prototypes.GeneralLedger;

public enum GlKind { PurchaseInvoice, SalesInvoice, SalesCreditMemo, PurchaseCreditMemo, Journal, Adjustment, Transfer, PurchaseReceipt, ReturnShipment, TransferShipment, TransferReceipt, Assembly }

public static class GlKindText
{
    public static string Text(this GlKind k) => k switch
    {
        GlKind.PurchaseInvoice => "采购发票",
        GlKind.SalesInvoice => "销售发票",
        GlKind.SalesCreditMemo => "销售贷项",
        GlKind.PurchaseCreditMemo => "采购贷项",
        GlKind.Journal => "普通凭证",
        GlKind.Adjustment => "库存调整",
        GlKind.Transfer => "仓库调拨",
        GlKind.PurchaseReceipt => "采购收货",
        GlKind.ReturnShipment => "退货发货",
        GlKind.TransferShipment => "调拨发货",
        GlKind.TransferReceipt => "调拨收货",
        GlKind.Assembly => "组装单",
        _ => "?"
    };

    public static string Prefix(this GlKind k) => k switch
    {
        GlKind.PurchaseInvoice => "PI", GlKind.SalesInvoice => "SI", GlKind.SalesCreditMemo => "SCM",
        GlKind.PurchaseCreditMemo => "PCM", GlKind.Journal => "JV", GlKind.Transfer => "TR", GlKind.PurchaseReceipt => "RCPT",
        GlKind.ReturnShipment => "RSHP", GlKind.TransferShipment => "TSHP", GlKind.TransferReceipt => "TRCP", GlKind.Assembly => "PAO", _ => "ADJ"
    };

    public static bool HasItems(this GlKind k) => k != GlKind.Journal;

    /// Moves stock between locations at the same cost (two item ledger entries per line, no offset account).
    public static bool IsTransfer(this GlKind k) => k is GlKind.Transfer or GlKind.TransferShipment or GlKind.TransferReceipt;
}

public partial class GlLine
{
    // Item lines
    public int ItemId { get; set; }
    public decimal Qty { get; set; }
    public decimal Price { get; set; }
    public int TaxCodeId { get; set; }
    // Journal lines
    public int AccountId { get; set; }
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
    /// 预扣税产品过账组 for this line (calculated when the invoice is paid).
    public string? WhtProd { get; set; }
    /// Journal lines on a bank account: which bank and the amount in the bank's currency (for its bank ledger entry).
    public string? BankCode { get; set; }
    public decimal BankAmount { get; set; }
    /// Journal lines: the account as entered (科目类型 + 编号: G/L account code, customer / vendor name, bank account code).
    /// Blank on books posted before it was kept; the document card then works it out from the entries the line wrote.
    public JnlAccType? AccType { get; set; }
    public string? AccNo { get; set; }

    // Recorded at posting
    /// 不含税金额: the line amount excluding tax, as the tax engine worked it out (WHT is calculated on it).
    public decimal NetAmount { get; set; }
    /// 直接单位成本 (Direct Unit Cost) before the line discount, per the line's unit, of a purchase invoice / credit memo line posted from a
    /// draft with a 行折扣 % (Price is the cost after it): BC's Line Discount Amount = qty × this − the line amount. Blank without a discount
    /// (and on every line posted before it was kept).
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public decimal? DirectUnitCost { get; set; }
    public int IleNo { get; set; }
    public int SalesAccountId { get; set; }
    public int CogsAccountId { get; set; }
    public string SalesSource { get; set; } = "";
    public string CogsSource { get; set; } = "";

    /// 附加费 (Charge (Item)) line: the item charge no., and how its amount is assigned to item ledger entries
    /// (BC: 商品附加费分配 / Item Charge Assignment; method = 平均 / 按金额 / 按重量 / 按体积).
    public string? ChargeNo { get; set; }
    public string AssignMethod { get; set; } = "";
    public List<ChargeAssign> Assign { get; set; } = new();
    /// Invoice line made from a posted receipt line (BC: 获取收货行 / Get Receipt Lines): the receipt's item ledger entry.
    public int ReceiptIleNo { get; set; }
    /// 增值税基数 (VAT Base) stated on a 全额税 (Full VAT) line: the whole line is VAT, so its base comes from the source document
    /// (e.g. import VAT: customs value + duty from the customs declaration). Written to the VAT entries; nothing posts to G/L from it.
    public decimal? VatBase { get; set; }
    /// 应用到商品分录 (Appl.-to Item Entry): a credit memo / return shipment line takes the cost of this inbound entry (exact cost reversing).
    public int ApplToIleNo { get; set; }
    /// Credit memo line made from a posted return shipment line: the shipment's item ledger entry.
    public int ShipmentIleNo { get; set; }
    /// Item journals and transfers (存货第二期): the line's own location (0 = the document's) and, on a transfer / reclassification
    /// line, where it goes (0 = the document's 调入) with its new lot / serial / expiry (blank = unchanged).
    public int LocationId { get; set; }
    public int NewLocationId { get; set; }
    public string? NewLotNo { get; set; }
    public string? NewSerialNo { get; set; }
    public DateTime? NewExpiry { get; set; }
    /// 单位金额 (Unit Amount) of a positive adjustment from an item journal: its inbound cost (blank = the replay's average).
    public decimal? UnitCost { get; set; }
    /// 单位代码 / 每单位数量 / 数量 in that unit (ItemUoms.cs), on an item line in a unit other than the item's base unit
    /// (blank = base unit, as every line posted before units of measure). Qty stays the base quantity (BC: Quantity (Base)) that the
    /// item ledger uses; Price (and UnitCost) are per this unit, so the line amount = UomQty × Price.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Uom { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public decimal? QtyPerUom { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public decimal? UomQty { get; set; }
    /// The quantity the price is per: the quantity in the line's unit (the base quantity on a base-unit line).
    [System.Text.Json.Serialization.JsonIgnore]
    public decimal PriceQty => UomQty ?? Qty;
    /// 库位代码 (Bin Code, Warehouse.cs): the bin the line's item ledger entry moves at a bin-mandatory location; on a transfer /
    /// reclassification line the outbound (调出) leg's bin, NewBinCode the inbound leg's. Blank: the default bin, set at posting.
    /// Lines at locations without 库位强制 (and every line posted before bins) have none.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? BinCode { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? NewBinCode { get; set; }
    /// While posting only (Reservations.cs): the reservation entry this outbound part consumes (0 = none).
    [System.Text.Json.Serialization.JsonIgnore]
    public int ResNo { get; set; }

    /// 变体代码 (Variant Code, PurchPricing.cs) of an item line; its item ledger entries carry it. Blank = none (every line before variants).
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? VariantCode { get; set; }
    /// 商品参考编号 (Item Reference No.) of a purchase line posted from a draft (shown on the posted document). Blank = none.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ItemRefNo { get; set; }
    /// 发票折扣金额 (Inv. Discount Amount) of the line, in the document's currency: the line amount (and VAT base, cost) is
    /// |数量| × 单价 − this (PurchPricing.cs). Blank = none (every line before invoice discounts).
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public decimal? InvDiscAmount { get; set; }

    /// 预付款扣除 (prepayment deduction) line of a final invoice (PurchaseDocs.cs), while posting: its VAT stays purchase VAT.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool PrepmtDeduction { get; set; }
    /// The line amount (excl. VAT) in LCY when the posting gives it instead of the document's rate: a foreign-currency prepayment
    /// deduction or prepayment credit memo takes back what the prepayment invoices posted (BC: Prepmt. Amount Inv. (LCY)). Posting only.
    [System.Text.Json.Serialization.JsonIgnore]
    public decimal? LcyAmount { get; set; }

    public GlLine Copy() => (GlLine)MemberwiseClone();
}

public class GlDoc
{
    public int Id { get; set; }
    public string No { get; set; } = "";
    public GlKind Kind { get; set; }
    public DateTime Date { get; set; }
    public int ContactId { get; set; }
    public int LocationId { get; set; }
    public int ToLocationId { get; set; }
    public List<GlLine> Lines { get; set; } = new();
    public bool Posted { get; set; }
    /// The posted document this one corrects (credit memo, reversal).
    public int AppliesToDocId { get; set; }
    public int RegisterNo { get; set; }
    /// Dimensions given on the document (override defaults).
    public string? Dept { get; set; }
    public string? Project { get; set; }
    /// Where a journal came from: "", "定期日记账 …", "分摊".
    public string Origin { get; set; } = "";
    /// 原因代码 (Reason Code), carried onto every entry.
    public string? ReasonCode { get; set; }
    /// 更正 (Correction): post on the same side with negative amounts (red ink).
    public bool Correction { get; set; }
    /// 增值税日期 (VAT Date): which VAT return period the document's VAT belongs to; blank = the posting date.
    public DateTime? VatDate { get; set; }
    /// 币种 (blank = LCY) and the rate it posted at: 1 unit = Rate LCY. Line prices are in the document's currency.
    public string Currency { get; set; } = "";
    public decimal Rate { get; set; } = 1;
    /// 付款条件, and what it gave: 到期日, 付款折扣日期, 付款折扣 %.
    public string PaymentTerms { get; set; } = "";
    public DateTime? DueDate { get; set; }
    public DateTime? PmtDiscDate { get; set; }
    public decimal PmtDiscPct { get; set; }
    /// 外部单据号 (the vendor's invoice no., the customer's order no.).
    public string ExtDocNo { get; set; } = "";
    /// 订单编号 / 退货订单编号 (Order No. / Return Order No.): the purchase order / return order this was posted from.
    public string OrderNo { get; set; } = "";
    /// 已过账调拨发货 / 收货 (Posted Transfer Shipment / Receipt): the transfer order's 调出 and 调入 locations
    /// (the document's own locations are 调出 → 在途, or 在途 → 调入).
    public int TransferFromId { get; set; }
    public int TransferToId { get; set; }
    /// 购货供应商 (Buy-from Vendor) of a purchase document whose 付款供应商 (Pay-to Vendor) is another vendor: ContactId is then the
    /// pay-to vendor (vendor ledger entry, payables, posting groups, VAT), this the vendor the goods come from (item / value entries'
    /// source). Blank = the same vendor (every document posted before pay-to vendors, and every REST-posted document).
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? BuyFromId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public int BuyFrom => BuyFromId ?? ContactId;
    /// 您的参考 (Your Reference) and 过账说明 (Posting Description, the vendor ledger entry's description) of a document posted from
    /// a purchase draft; blank on older documents (the description is then "<kind> <no.>").
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? YourReference { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? PostingDescription { get; set; }
    /// 预付款订单编号 (Prepayment Order No.): set on a posted prepayment invoice / credit memo (BC: Prepayment Invoice = Yes).
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? PrepaymentOrderNo { get; set; }
}

/// G/L entry: appended at posting, never changed.
public class GlEntry
{
    public int No { get; set; }
    public DateTime Date { get; set; }
    public int DocId { get; set; }
    public string DocNo { get; set; } = "";
    public int AccountId { get; set; }
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
    public int ContactId { get; set; }
    /// Dimension: location.
    public int LocationId { get; set; }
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
    /// 来源代码 (Source Code): which posting process made it.
    public string SourceCode { get; set; } = "";
    public string? ReasonCode { get; set; }
    /// 更正: red-ink entry (negative amount on the same side).
    public bool Correction { get; set; }
    /// General journal lines with VAT: 过账类型, VAT groups and the VAT amount split off this line.
    public VatEntryType? GenPostingType { get; set; }
    public string? VatBus { get; set; }
    public string? VatProd { get; set; }
    public decimal VatAmount { get; set; }
    /// 附加币种金额 (Additional-Currency Amount): the amount in the 附加报告币种, with the amount's sign (debit +). Blank while the book
    /// has no additional reporting currency (and on every entry of an older book).
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public decimal? AddCurrAmount { get; set; }
}

/// One posting batch and the entry numbers it appended.
public class GlRegister
{
    public int No { get; set; }
    public string What { get; set; } = "";
    public int From { get; set; }
    public int To { get; set; }
    public string SourceCode { get; set; } = "";
}

/// One item charge assignment line: which item ledger entry, 分配数量 (Qty. to Assign) and, once posted, 分配金额 (Amount to Assign, LCY).
public class ChargeAssign
{
    public int IleNo { get; set; }
    public decimal Qty { get; set; }
    public decimal Amount { get; set; }
}

/// Item ledger entry: quantity movement, appended at posting.
public class Ile
{
    public int No { get; set; }
    public DateTime Date { get; set; }
    public int DocId { get; set; }
    public string DocNo { get; set; } = "";
    public int ItemId { get; set; }
    public int LocationId { get; set; }
    public decimal Qty { get; set; }
    /// Purchase receipt: its invoiced amount.
    public decimal? FixedAmount { get; set; }
    /// Correction: the entry whose cost this one takes (return of a sale, return to a vendor, reverse adjustment).
    public int ApplyFromIle { get; set; }
    /// Inventory account in force at posting: inbound goes into it; outbound with no stock left uses it.
    public int InvAccountId { get; set; }
    /// Where cost differences go: COGS (sales) or the adjustment account.
    public int OffsetAccountId { get; set; }
    public string SourceCode { get; set; } = "";
    /// 追踪: lot / serial (and the lot's expiry) this entry moved.
    public string? LotNo { get; set; }
    public string? SerialNo { get; set; }
    public DateTime? Expiry { get; set; }
    /// Posted purchase receipt (not invoiced yet): the interim accounts its expected cost went to (BC: 存货科目（暂估）, 存货应计科目（暂估）).
    public bool FromReceipt { get; set; }
    public int InterimAccountId { get; set; }
    public int AccrualAccountId { get; set; }
    /// Posted return shipment (not credited yet): its expected cost, like a receipt's, until the credit memo comes.
    public bool FromShipment { get; set; }
    /// 组装产出 (Assembly Output, Assembly.cs): the assembled item's inbound entry; its cost is what the consumption entries of the same
    /// posted assembly order cost (a standard cost item: standard, the difference is material variance). Older books: never set.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool AsmOutput { get; set; }
    /// 变体代码 (Variant Code, PurchPricing.cs): the variant this entry moved; the cost replay keeps each variant apart. Blank = none.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? VariantCode { get; set; }
}

/// Value entry: cost amount for an item ledger entry on one inventory account; appended, never changed.
public class ValueEntry
{
    public int No { get; set; }
    public int IleNo { get; set; }
    public DateTime Date { get; set; }
    public string DocNo { get; set; } = "";
    public int ItemId { get; set; }
    public decimal Amount { get; set; }
    public int InvAccountId { get; set; }
    public int OffsetAccountId { get; set; }
    public bool IsAdjustment { get; set; }
    /// The date the cost belongs to (the item ledger entry's date).
    public DateTime ValuationDate { get; set; }
    public string SourceCode { get; set; } = "";
    /// 成本金额（预期）(Cost Amount (Expected)): the part of Amount that is expected cost; the rest is 成本金额（实际）.
    public decimal ExpectedAmount { get; set; }
    /// 预期成本 (Expected Cost): the entry records a receipt's expected cost.
    public bool ExpectedCost { get; set; }
    /// 已过账到总账的预期成本 (Expected Cost Posted to G/L).
    public decimal ExpectedPostedToGl { get; set; }
    /// 商品分类账分录数量 (Item Ledger Entry Quantity) and 已开票数量 (Invoiced Quantity).
    public decimal IleQty { get; set; }
    public decimal InvoicedQty { get; set; }
    /// 商品附加费编号 (Item Charge No.).
    public string? ChargeNo { get; set; }
    /// 分录类型 (Entry Type): 直接成本 / 差异 / 重估 / 舍入 / 间接成本 (StandardCost.cs). Older books: all 直接成本.
    public ValueEntryType EntryType { get; set; }
    /// 重估 entries: how many item ledger entries existed when it was posted; the cost replay puts it after them on its date.
    public int RevalAfterIle { get; set; }
    /// 变体代码 (Variant Code): its item ledger entry's. Blank = none.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? VariantCode { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public decimal ActualAmount => Amount - ExpectedAmount;
}
