using System.Collections.Concurrent;
using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Approval;
using Ledgerline.Domain.BcConfig;
using Ledgerline.Domain.Platform;
using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Application.BcConfig;

// ---------- Request & Response DTOs ----------

public sealed record UpdateGlSetupReq(
    DateTime? AllowPostingFrom = null,
    DateTime? AllowPostingTo = null,
    bool? RegisterTime = null,
    bool? CheckGlAccountUsage = null,
    decimal? InvoiceRoundingPrecision = null,
    string? LocalCurrencyCode = null,
    bool? UnrealizedVatEnabled = null,
    VatRoundingType? VatRoundingType = null);

public sealed record UpdateSalesSetupReq(
    bool? ExactCostReversingMandatory = null,
    bool? CreditLimitWarning = null,
    bool? BlockOverCreditLimit = null,
    bool? InvoiceRounding = null,
    bool? DefaultShipmentOnInvoice = null,
    bool? AllowDirectCreditMemo = null,
    bool? AllowDirectDebitNote = null,
    bool? CopyCommentsToInvoice = null);

public sealed record UpdatePurchaseSetupReq(
    bool? ExactCostReversingMandatory = null,
    bool? ExtDocNoMandatory = null,
    bool? ReceiptOnInvoice = null,
    bool? AllowDirectCreditMemo = null,
    bool? AllowDirectDebitNote = null,
    bool? StrictPurchasePricing = null);

public sealed record UpsertUserPostingSetupReq(
    UserId UserId,
    DateTime? AllowPostingFrom = null,
    DateTime? AllowPostingTo = null,
    bool RegisterTime = false,
    string? SalesRespCenter = null,
    string? PurchaseRespCenter = null,
    string? Notes = null);

public sealed record UpsertDimensionValueReq(
    string Code,
    string Name,
    DimensionValueType ValueType = DimensionValueType.Standard,
    bool Blocked = false);

public sealed record UpsertDimensionReq(
    string Code,
    string Name,
    string? CodeCaption = null,
    bool Blocked = false,
    bool IsGlobal1 = false,
    bool IsGlobal2 = false,
    List<UpsertDimensionValueReq>? Values = null);

public sealed record UpsertDefaultDimensionReq(
    int? Id,
    DefaultDimEntityType EntityType,
    string EntityCode,
    string DimensionCode,
    string? DimensionValueCode = null,
    DimensionValuePosting ValuePosting = DimensionValuePosting.Optional);

public sealed record UpsertDimensionCombinationReq(
    int? Id,
    string Dimension1Code,
    string Dimension2Code,
    DimensionCombinationRuleType RuleType = DimensionCombinationRuleType.Blocked,
    List<DimValuePair>? BlockedPairs = null);

public sealed record ValidateDimensionsReq(
    Dictionary<string, string?>? DimensionValues = null,
    string? AccountCode = null,
    string? ContactCode = null,
    string? ItemCode = null,
    string? BankCode = null);

public sealed record DimensionValidationResult(
    bool Valid,
    IReadOnlyDictionary<string, string> ResolvedDimensions,
    int CheckedRuleCount,
    string Message);

/// 信用额度检查: Balance + Amount = Total (LCY) against CreditLimit (0 = no limit); Warn / Block per Sales Setup.
public sealed record CreditCheckResult(
    string Customer,
    decimal CreditLimit,
    decimal Balance,
    decimal Amount,
    decimal Total,
    bool Over,
    bool Warn,
    bool Block);

public sealed record UpsertItemUomReq(
    int? Id,
    string ItemCode,
    string Code,
    decimal QtyPerUnitOfMeasure = 1m,
    bool IsBase = false,
    decimal Length = 0m,
    decimal Width = 0m,
    decimal Height = 0m,
    decimal Weight = 0m);

public sealed record UomConversionResult(
    string ItemCode,
    ItemId ItemId,
    string UomCode,
    decimal Qty,
    string BaseUomCode,
    decimal QtyPerUnitOfMeasure,
    decimal BaseQty);

public sealed record UpsertItemVariantReq(
    int? Id,
    string ItemCode,
    string Code,
    string? Description = null,
    bool Blocked = false);

/// Business Central configuration & customization engine (G/L, Sales, Purchases, User Posting Windows,
/// Multi-Dimensions + Default/Combination Validation, Item UOMs, Item Variants, and Live Role Centers).
public sealed class BcConfigService(
    MultiBookManager books,
    AccessControlService access,
    ApprovalService approvals,
    IBookClock clock,
    IMembershipStore memberships,
    IRoleStore roles) : IUserPostingWindowProvider, IBookPrePostValidator
{
    readonly ConcurrentDictionary<BookId, BookBcConfigState> _states = new();

    // ============================================================
    // IUserPostingWindowProvider
    // ============================================================

    /// Supplies per-user posting date windows to BookCommandExecutor without creating circular dependencies.
    public (DateTime? AllowFrom, DateTime? AllowTo)? GetWindow(int bookId, int userId)
    {
        if (bookId <= 0 || userId <= 0) return null;
        if (!_states.TryGetValue(BookId.From(bookId), out var state)) return null;

        lock (state.Sync)
        {
            if (!state.UserSetups.TryGetValue(UserId.From(userId), out var setup))
                return null;
            if (setup.AllowPostingFrom == null && setup.AllowPostingTo == null)
                return null;
            return (setup.AllowPostingFrom, setup.AllowPostingTo);
        }
    }

    // ============================================================
    // IBookPrePostValidator
    // ============================================================

    /// Validates BC Purchase/Sales setup flags, Item Variants, and Dimension Combination / Default rules before any GlBook.Post writes entries.
    public void ValidateBeforePost(int bookId, GlBook gl, GlDoc doc)
    {
        if (bookId <= 0) return;
        if (!_states.TryGetValue(BookId.From(bookId), out var state)) return;

        bool extDocMandatory;
        bool hasDimRules;
        bool hasVariants;
        bool salesExactCost, purchExactCost, salesDirectCm, salesDirectDn, purchDirectCm, purchDirectDn;
        bool invRounding, strictPurchPrice, receiptOnInvoice, shipmentOnInvoice;
        decimal roundingPrecision;
        List<(string Dim, string? Value, string? Name)> blockedDims;
        lock (state.Sync)
        {
            extDocMandatory = state.PurchaseSetup.ExtDocNoMandatory;
            hasDimRules = state.DimensionCombinations.Count > 0 || state.DefaultDimensions.Count > 0;
            hasVariants = state.ItemVariants.Count > 0;
            salesExactCost = state.SalesSetup.ExactCostReversingMandatory;
            purchExactCost = state.PurchaseSetup.ExactCostReversingMandatory;
            salesDirectCm = state.SalesSetup.AllowDirectCreditMemo;
            salesDirectDn = state.SalesSetup.AllowDirectDebitNote;
            purchDirectCm = state.PurchaseSetup.AllowDirectCreditMemo;
            purchDirectDn = state.PurchaseSetup.AllowDirectDebitNote;
            invRounding = state.SalesSetup.InvoiceRounding;
            roundingPrecision = state.GlSetup.InvoiceRoundingPrecision;
            strictPurchPrice = state.PurchaseSetup.StrictPurchasePricing;
            receiptOnInvoice = state.PurchaseSetup.ReceiptOnInvoice;
            shipmentOnInvoice = state.SalesSetup.DefaultShipmentOnInvoice;
            // Value null = the whole dimension is blocked; a value matches by code or by name (as FindDimensionValue does).
            blockedDims = state.Dimensions.Values.Where(x => x.Blocked).Select(x => (x.Code, (string?)null, (string?)null))
                .Concat(state.Dimensions.Values.SelectMany(x => x.Values.Where(v => v.Blocked).Select(v => (x.Code, (string?)v.Code, (string?)v.Name))))
                .ToList();
        }

        if (extDocMandatory && doc.Kind is GlKind.PurchaseInvoice or GlKind.PurchaseDebitNote && string.IsNullOrWhiteSpace(doc.ExtDocNo))
            throw new ValidationDomainException("采购设置已启用「外部单据号必填」，请填写供应商发票/单据号后再过账");

        // 允许独立贷项 / 借项通知单 off: the note must name the posted invoice it corrects.
        var direct = doc.AppliesToDocId == 0 && string.IsNullOrWhiteSpace(doc.OriginalDocNo);
        if (direct)
        {
            var refused = doc.Kind switch
            {
                GlKind.SalesCreditMemo => !salesDirectCm ? "销售设置没有开「允许独立销售贷项通知单」" : null,
                GlKind.SalesDebitNote => !salesDirectDn ? "销售设置没有开「允许独立销售借项通知单」" : null,
                GlKind.PurchaseCreditMemo => !purchDirectCm ? "采购设置没有开「允许独立采购贷项通知单」" : null,
                GlKind.PurchaseDebitNote => !purchDirectDn ? "采购设置没有开「允许独立采购借项通知单」" : null,
                _ => null
            };
            if (refused != null)
                throw new ValidationDomainException($"{refused}：{doc.Kind.Text()}要指定原发票后再过账");
        }

        // 强制精确成本回冲: every stock item coming back (sales return / credit memo) or going back (purchase return / credit memo)
        // must take its cost from the original item entry: an apply-from entry, a line of the original invoice, or a return line.
        var exact = doc.Kind switch
        {
            GlKind.SalesCreditMemo or GlKind.SalesReturnReceipt => salesExactCost,
            GlKind.PurchaseCreditMemo or GlKind.PurchaseReturnShipment => purchExactCost,
            _ => false
        };
        var undo = doc.Kind is GlKind.SalesReturnReceipt or GlKind.PurchaseReturnShipment && doc.AppliesToDocId != 0;
        if (exact && !undo)
        {
            foreach (var l in doc.Lines)
            {
                if (l.ItemId == 0 || l.ChargeNo != null) continue;
                var item = gl.M.ItemById(l.ItemId);
                if (item == null || item.Type != ItemType.Inventory) continue;
                var linked = l.ApplyFromIleNo != 0 || l.ReturnReceiptIleNo != 0 || l.ReturnShipmentIleNo != 0
                    || l.OrigLine >= 0 && doc.AppliesToDocId != 0;
                if (!linked)
                    throw new ValidationDomainException(
                        $"{(doc.Kind is GlKind.SalesCreditMemo or GlKind.SalesReturnReceipt ? "销售" : "采购")}设置开了「强制精确成本回冲」：" +
                        $"{item.Name} 要指定原出入库分录（按原单退货）后再过账");
            }
        }

        // 发票舍入: the sales document's total is rounded to G/L Setup's precision when it posts.
        doc.InvRoundingPrecision = invRounding && doc.Kind is GlKind.SalesInvoice or GlKind.SalesCreditMemo or GlKind.SalesDebitNote
            ? roundingPrecision : 0m;

        // 开票时默认自动收货 / 发货 off: an invoice can't move stock itself; its stock lines come from posted receipt / shipment lines.
        if (!receiptOnInvoice && doc.Kind == GlKind.PurchaseInvoice || !shipmentOnInvoice && doc.Kind == GlKind.SalesInvoice)
        {
            var purchase = doc.Kind == GlKind.PurchaseInvoice;
            foreach (var l in doc.Lines)
            {
                if (l.ItemId == 0 || l.ChargeNo != null || (purchase ? l.ReceiptIleNo : l.ShipmentIleNo) != 0) continue;
                var item = gl.M.ItemById(l.ItemId);
                if (item == null || item.Type != ItemType.Inventory) continue;
                throw new ValidationDomainException(purchase
                    ? $"采购设置没有开「开票时默认自动收货」：{item.Name} 要先过账收货，再从收货行开票"
                    : $"销售设置没有开「开票时默认自动发货」：{item.Name} 要先过账发货，再从发货行开票");
            }
        }

        // 严格采购定价校验: a purchase line's unit price must be the price list's price for the vendor, item, currency, quantity
        // and date (GlBook.PriceFor); an item with no applicable price-list line is not checked.
        if (strictPurchPrice && doc.Kind is GlKind.PurchaseInvoice or GlKind.PurchaseReceipt && doc.AppliesToDocId == 0)
        {
            foreach (var l in doc.Lines)
            {
                if (l.ItemId == 0 || l.ChargeNo != null) continue;
                var item = gl.M.ItemById(l.ItemId);
                if (item == null) continue;
                if (gl.PriceFor(OrderSide.Purchase, item, doc.ContactId.Value, doc.Currency, Math.Abs(l.Qty), doc.Date) is not { } listed) continue;
                if (l.Price != listed)
                    throw new ValidationDomainException(
                        $"采购设置开了「严格采购定价校验」：{item.Name} 单价 {l.Price:0.####} 和价格表的 {listed:0.####}{(doc.Currency == "" ? "" : " " + doc.Currency)} 不同");
            }
        }

        // 冻结的维度 / 维度值: on every posting, also in a book with no dimension rules.
        if (blockedDims.Count > 0)
        {
            foreach (var l in doc.Lines)
            {
                foreach (var (dimCode, val) in new[] { ("DEPT", l.Dept ?? doc.Dept), ("PROJECT", l.Project ?? doc.Project) })
                {
                    if (string.IsNullOrWhiteSpace(val)) continue;
                    var v = val.Trim();
                    var hit = blockedDims.FirstOrDefault(b => b.Dim.Equals(dimCode, StringComparison.OrdinalIgnoreCase)
                        && (b.Value == null || b.Value.Equals(v, StringComparison.OrdinalIgnoreCase) || string.Equals(b.Name, v, StringComparison.OrdinalIgnoreCase)));
                    if (hit.Dim == null) continue;
                    throw new ValidationDomainException(hit.Value == null
                        ? $"维度「{hit.Dim}」已冻结，禁止过账使用"
                        : $"维度「{hit.Dim}」的维度值「{hit.Value}（{hit.Name}）」已冻结，禁止过账使用");
                }
            }
        }

        if (hasVariants)
        {
            foreach (var l in doc.Lines)
            {
                if (l.ItemId != 0 && !string.IsNullOrWhiteSpace(l.VariantCode))
                {
                    var item = gl.M.ItemById(l.ItemId);
                    if (item != null) ValidateVariant(bookId, item.No, l.VariantCode);
                }
            }
        }

        if (hasDimRules)
        {
            var contactCode = doc.ContactId != 0 ? gl.M.ContactById(doc.ContactId)?.Name : null;
            foreach (var l in doc.Lines)
            {
                var dept = l.Dept ?? doc.Dept;
                var proj = l.Project ?? doc.Project;
                var dims = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
                if (!string.IsNullOrWhiteSpace(dept)) dims["DEPT"] = dept;
                if (!string.IsNullOrWhiteSpace(proj)) dims["PROJECT"] = proj;
                var accCode = l.AccountId != 0 ? gl.M.Acc(l.AccountId)?.Code : null;
                var itemCode = l.ItemId != 0 ? gl.M.ItemById(l.ItemId)?.No : null;
                ValidateDimensions(bookId, dims, accCode, contactCode, itemCode, l.BankCode);
            }
        }
    }

    /// 超信用额度禁止过账 (Sales Setup): after a document has written its customer entries, a customer whose balance (LCY) now
    /// exceeds a credit limit above 0 refuses the posting, when the document raised that balance (invoices, debit notes).
    /// Payments, refunds and credit memos are never stopped.
    public void ValidateAfterEntries(int bookId, GlBook gl, GlDoc doc)
    {
        if (bookId <= 0) return;
        if (!_states.TryGetValue(BookId.From(bookId), out var state)) return;
        bool block;
        lock (state.Sync) block = state.SalesSetup.BlockOverCreditLimit;
        if (!block) return;

        var raised = gl.CvEntries
            .Where(e => e.DocId == doc.Id && e.Side == CvSide.Customer && e.DocType is CvDocType.Invoice or CvDocType.DebitNote)
            .GroupBy(e => e.ContactId);
        foreach (var g in raised)
        {
            var amount = g.Sum(e => e.AmountLcy);
            if (amount <= 0) continue;
            var c = gl.M.ContactById(g.Key);
            if (c == null) continue;
            var check = CreditCheck(gl, c, 0m, state);
            if (check.Over)
                throw new ValidationDomainException(
                    $"客户 {c.Name} 超出信用额度：额度 {check.CreditLimit:N2}，过账后余额 {check.Balance:N2}（本单 {amount:N2}）。销售设置开了「超信用额度禁止过账」");
        }
    }

    /// 信用额度检查 for a customer and an amount about to be invoiced (LCY): balance now + amount against the card's credit limit.
    /// Warn / Block say what Sales Setup does with it; a credit limit of 0 means no limit.
    public CreditCheckResult CreditCheck(int bookId, GlBook gl, Contact c, decimal amountLcy) =>
        CreditCheck(gl, c, amountLcy, GetOrSeedState(bookId));

    static CreditCheckResult CreditCheck(GlBook gl, Contact c, decimal amountLcy, BookBcConfigState state)
    {
        bool warn, block;
        lock (state.Sync) { warn = state.SalesSetup.CreditLimitWarning; block = state.SalesSetup.BlockOverCreditLimit; }
        var balance = gl.BalanceLcy(CvSide.Customer, c.Id);
        var total = balance + amountLcy;
        var over = c.CreditLimit > 0 && total > c.CreditLimit;
        return new CreditCheckResult(c.Name, c.CreditLimit, balance, amountLcy, total, over, over && warn, over && block);
    }

    // ============================================================
    // 1. G/L, Sales & Receivables, Purchases & Payables Setups
    // ============================================================

    public GlSetup GetGlSetup(int actorUserId, int bookId)
    {
        access.RequirePermission(actorUserId, bookId, Permissions.SettingsRead);
        var state = GetOrSeedState(bookId);
        var gl = books.GetLiveBook(bookId);

        DateTime liveFrom, liveTo;
        string liveCurrency;
        lock (gl)
        {
            liveFrom = gl.AllowFrom;
            liveTo = gl.AllowTo;
            liveCurrency = gl.M.Company.Currency;
        }

        lock (state.Sync)
        {
            state.GlSetup.AllowPostingFrom = liveFrom;
            state.GlSetup.AllowPostingTo = liveTo;
            if (string.IsNullOrWhiteSpace(state.GlSetup.LocalCurrencyCode) && !string.IsNullOrWhiteSpace(liveCurrency))
                state.GlSetup.LocalCurrencyCode = liveCurrency;
            return state.GlSetup.Clone();
        }
    }

    public GlSetup UpdateGlSetup(int actorUserId, int bookId, UpdateGlSetupReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.SettingsManage);
        var state = GetOrSeedState(bookId);
        var gl = books.GetLiveBook(bookId);

        if (req.InvoiceRoundingPrecision is { } prec && prec <= 0m)
            throw new ValidationDomainException("发票舍入精度（InvoiceRoundingPrecision）必须大于 0");

        GlSetup snapshot;
        lock (state.Sync)
        {
            var nextFrom = req.AllowPostingFrom?.Date ?? state.GlSetup.AllowPostingFrom;
            var nextTo = req.AllowPostingTo?.Date ?? state.GlSetup.AllowPostingTo;
            if (nextFrom.HasValue && nextTo.HasValue && nextFrom.Value > nextTo.Value)
                throw new ValidationDomainException(
                    $"允许过账起始日（{nextFrom.Value:yyyy-MM-dd}）不能晚于截止日（{nextTo.Value:yyyy-MM-dd}）");

            if (req.AllowPostingFrom.HasValue) state.GlSetup.AllowPostingFrom = req.AllowPostingFrom.Value.Date;
            if (req.AllowPostingTo.HasValue) state.GlSetup.AllowPostingTo = req.AllowPostingTo.Value.Date;
            if (req.RegisterTime.HasValue) state.GlSetup.RegisterTime = req.RegisterTime.Value;
            if (req.CheckGlAccountUsage.HasValue) state.GlSetup.CheckGlAccountUsage = req.CheckGlAccountUsage.Value;
            if (req.InvoiceRoundingPrecision.HasValue) state.GlSetup.InvoiceRoundingPrecision = req.InvoiceRoundingPrecision.Value;
            if (!string.IsNullOrWhiteSpace(req.LocalCurrencyCode))
                state.GlSetup.LocalCurrencyCode = req.LocalCurrencyCode.Trim().ToUpperInvariant();
            if (req.UnrealizedVatEnabled.HasValue) state.GlSetup.UnrealizedVatEnabled = req.UnrealizedVatEnabled.Value;
            if (req.VatRoundingType.HasValue) state.GlSetup.VatRoundingType = req.VatRoundingType.Value;
            state.GlSetup.UpdatedAtUtc = DateTime.UtcNow;

            snapshot = state.GlSetup.Clone();
        }

        // Sync posting window directly into live GlBook (gl.AllowFrom / gl.AllowTo)
        if (req.AllowPostingFrom.HasValue || req.AllowPostingTo.HasValue)
        {
            lock (gl)
            {
                GlOps.SetPeriod(gl, new PeriodReq(req.AllowPostingFrom?.Date, req.AllowPostingTo?.Date));
                gl.Save();
            }
        }

        access.Log(
            actor,
            bookId,
            "bc_config.gl_setup.updated",
            $"book:{bookId}",
            $"更新总账设置（允许过账：{snapshot.AllowPostingFrom:yyyy-MM-dd} ~ {snapshot.AllowPostingTo:yyyy-MM-dd}，舍入精度：{snapshot.InvoiceRoundingPrecision}，VAT舍入：{snapshot.VatRoundingType}）",
            true,
            ip);

        return snapshot;
    }

    public SalesReceivablesSetup GetSalesSetup(int actorUserId, int bookId)
    {
        access.RequirePermission(actorUserId, bookId, Permissions.SettingsRead);
        var state = GetOrSeedState(bookId);
        lock (state.Sync) return state.SalesSetup.Clone();
    }

    public SalesReceivablesSetup UpdateSalesSetup(int actorUserId, int bookId, UpdateSalesSetupReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.SettingsManage);
        var state = GetOrSeedState(bookId);

        SalesReceivablesSetup snapshot;
        lock (state.Sync)
        {
            if (req.ExactCostReversingMandatory.HasValue) state.SalesSetup.ExactCostReversingMandatory = req.ExactCostReversingMandatory.Value;
            if (req.CreditLimitWarning.HasValue) state.SalesSetup.CreditLimitWarning = req.CreditLimitWarning.Value;
            if (req.BlockOverCreditLimit.HasValue) state.SalesSetup.BlockOverCreditLimit = req.BlockOverCreditLimit.Value;
            if (req.InvoiceRounding.HasValue) state.SalesSetup.InvoiceRounding = req.InvoiceRounding.Value;
            if (req.DefaultShipmentOnInvoice.HasValue) state.SalesSetup.DefaultShipmentOnInvoice = req.DefaultShipmentOnInvoice.Value;
            if (req.AllowDirectCreditMemo.HasValue) state.SalesSetup.AllowDirectCreditMemo = req.AllowDirectCreditMemo.Value;
            if (req.AllowDirectDebitNote.HasValue) state.SalesSetup.AllowDirectDebitNote = req.AllowDirectDebitNote.Value;
            if (req.CopyCommentsToInvoice.HasValue) state.SalesSetup.CopyCommentsToInvoice = req.CopyCommentsToInvoice.Value;
            state.SalesSetup.UpdatedAtUtc = DateTime.UtcNow;
            snapshot = state.SalesSetup.Clone();
        }

        access.Log(
            actor,
            bookId,
            "bc_config.sales_setup.updated",
            $"book:{bookId}",
            $"更新销售与应收设置（精确成本冲销={snapshot.ExactCostReversingMandatory}，超信用冻结={snapshot.BlockOverCreditLimit}）",
            true,
            ip);

        return snapshot;
    }

    public PurchasesPayablesSetup GetPurchaseSetup(int actorUserId, int bookId)
    {
        access.RequirePermission(actorUserId, bookId, Permissions.SettingsRead);
        var state = GetOrSeedState(bookId);
        lock (state.Sync) return state.PurchaseSetup.Clone();
    }

    public PurchasesPayablesSetup UpdatePurchaseSetup(int actorUserId, int bookId, UpdatePurchaseSetupReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.SettingsManage);
        var state = GetOrSeedState(bookId);

        PurchasesPayablesSetup snapshot;
        lock (state.Sync)
        {
            if (req.ExactCostReversingMandatory.HasValue) state.PurchaseSetup.ExactCostReversingMandatory = req.ExactCostReversingMandatory.Value;
            if (req.ExtDocNoMandatory.HasValue) state.PurchaseSetup.ExtDocNoMandatory = req.ExtDocNoMandatory.Value;
            if (req.ReceiptOnInvoice.HasValue) state.PurchaseSetup.ReceiptOnInvoice = req.ReceiptOnInvoice.Value;
            if (req.AllowDirectCreditMemo.HasValue) state.PurchaseSetup.AllowDirectCreditMemo = req.AllowDirectCreditMemo.Value;
            if (req.AllowDirectDebitNote.HasValue) state.PurchaseSetup.AllowDirectDebitNote = req.AllowDirectDebitNote.Value;
            if (req.StrictPurchasePricing.HasValue) state.PurchaseSetup.StrictPurchasePricing = req.StrictPurchasePricing.Value;
            state.PurchaseSetup.UpdatedAtUtc = DateTime.UtcNow;
            snapshot = state.PurchaseSetup.Clone();
        }

        access.Log(
            actor,
            bookId,
            "bc_config.purchase_setup.updated",
            $"book:{bookId}",
            $"更新采购与应付设置（外部单号必填={snapshot.ExtDocNoMandatory}，严格采购价={snapshot.StrictPurchasePricing}）",
            true,
            ip);

        return snapshot;
    }

    // ============================================================
    // 2. User Posting Setups (BC Table 91)
    // ============================================================

    public IReadOnlyList<UserPostingSetup> ListUserSetups(int actorUserId, int bookId)
    {
        access.RequirePermission(actorUserId, bookId, Permissions.SettingsRead);
        var state = GetOrSeedState(bookId);
        lock (state.Sync)
        {
            return state.UserSetups.Values
                .OrderBy(u => u.UserId)
                .Select(u => u.Clone())
                .ToList();
        }
    }

    public UserPostingSetup UpsertUserSetup(int actorUserId, int bookId, UpsertUserPostingSetupReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.SettingsManage);

        if (req.UserId.IsNone)
            throw new ValidationDomainException("用户 ID 无效");

        var targetUser = access.FindUser(req.UserId.Value)
            ?? throw new NotFoundDomainException($"用户不存在：#{req.UserId.Value}");

        var from = req.AllowPostingFrom?.Date;
        var to = req.AllowPostingTo?.Date;
        if (from.HasValue && to.HasValue && from.Value > to.Value)
            throw new ValidationDomainException(
                $"用户 {targetUser.Username} 的允许过账起始日（{from.Value:yyyy-MM-dd}）不能晚于截止日（{to.Value:yyyy-MM-dd}）");

        var state = GetOrSeedState(bookId);
        UserPostingSetup saved;
        lock (state.Sync)
        {
            var entry = new UserPostingSetup
            {
                BookId = BookId.From(bookId),
                UserId = req.UserId,
                Username = targetUser.Username,
                AllowPostingFrom = from,
                AllowPostingTo = to,
                RegisterTime = req.RegisterTime,
                SalesRespCenter = req.SalesRespCenter?.Trim() ?? "",
                PurchaseRespCenter = req.PurchaseRespCenter?.Trim() ?? "",
                Notes = req.Notes?.Trim() ?? "",
                UpdatedAtUtc = DateTime.UtcNow
            };
            state.UserSetups[req.UserId] = entry;
            saved = entry.Clone();
        }

        access.Log(
            actor,
            bookId,
            "bc_config.user_setup.upserted",
            targetUser.Username,
            $"维护用户过账设置（{from?.ToString("yyyy-MM-dd") ?? "不限"} ~ {to?.ToString("yyyy-MM-dd") ?? "不限"}）",
            true,
            ip);

        return saved;
    }

    public void DeleteUserSetup(int actorUserId, int bookId, int targetUserId, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.SettingsManage);
        var state = GetOrSeedState(bookId);

        UserPostingSetup removed;
        lock (state.Sync)
        {
            var uid = UserId.From(targetUserId);
            if (!state.UserSetups.TryGetValue(uid, out var existing))
                throw new NotFoundDomainException($"账套 #{bookId} 不存在用户 #{targetUserId} 的过账窗口设置");
            removed = existing;
            state.UserSetups.Remove(uid);
        }

        access.Log(
            actor,
            bookId,
            "bc_config.user_setup.deleted",
            removed.Username,
            $"删除用户 #{targetUserId}（{removed.Username}）的过账窗口设置",
            true,
            ip);
    }

    // ============================================================
    // 3. Dimensions, Default Dimensions & Dimension Combinations
    // ============================================================

    public IReadOnlyList<DimensionDef> ListDimensions(int actorUserId, int bookId)
    {
        access.RequirePermission(actorUserId, bookId, Permissions.SettingsRead);
        var state = GetOrSeedState(bookId);
        lock (state.Sync)
        {
            return state.Dimensions.Values
                .OrderByDescending(d => d.IsGlobal1)
                .ThenByDescending(d => d.IsGlobal2)
                .ThenBy(d => d.Code, StringComparer.OrdinalIgnoreCase)
                .Select(d => d.Clone())
                .ToList();
        }
    }

    public DimensionDef UpsertDimension(int actorUserId, int bookId, UpsertDimensionReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.SettingsManage);

        var code = NormalizeCode(req.Code, "维度代码");
        var name = NormalizeRequired(req.Name, "维度名称");
        if (req.IsGlobal1 && req.IsGlobal2)
            throw new ValidationDomainException($"维度「{code}」不能同时设为全局维度 1 和全局维度 2");

        var state = GetOrSeedState(bookId);
        DimensionDef saved;
        lock (state.Sync)
        {
            if (req.IsGlobal1)
            {
                foreach (var other in state.Dimensions.Values)
                    if (!other.Code.Equals(code, StringComparison.OrdinalIgnoreCase))
                        other.IsGlobal1 = false;
            }
            if (req.IsGlobal2)
            {
                foreach (var other in state.Dimensions.Values)
                    if (!other.Code.Equals(code, StringComparison.OrdinalIgnoreCase))
                        other.IsGlobal2 = false;
            }

            if (!state.Dimensions.TryGetValue(code, out var dim))
            {
                dim = new DimensionDef
                {
                    BookId = BookId.From(bookId),
                    Code = code
                };
                state.Dimensions[code] = dim;
            }

            dim.Name = name;
            dim.CodeCaption = string.IsNullOrWhiteSpace(req.CodeCaption) ? $"{name}代码" : req.CodeCaption.Trim();
            dim.Blocked = req.Blocked;
            dim.IsGlobal1 = req.IsGlobal1;
            dim.IsGlobal2 = req.IsGlobal2;

            if (req.Values != null)
            {
                var nextValues = new List<DimensionValueDef>(req.Values.Count);
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var v in req.Values)
                {
                    var vCode = NormalizeCode(v.Code, "维度值代码");
                    if (!seen.Add(vCode))
                        throw new ValidationDomainException($"维度「{code}」中存在重复的维度值代码「{vCode}」");
                    var vName = string.IsNullOrWhiteSpace(v.Name) ? vCode : v.Name.Trim();
                    nextValues.Add(new DimensionValueDef
                    {
                        Code = vCode,
                        Name = vName,
                        ValueType = v.ValueType,
                        Blocked = v.Blocked
                    });
                }
                dim.Values = nextValues;
            }

            saved = dim.Clone();
        }

        access.Log(
            actor,
            bookId,
            "bc_config.dimension.upserted",
            code,
            $"维护维度 {code}（{name}，值数量={saved.Values.Count}，Global1={saved.IsGlobal1}，Global2={saved.IsGlobal2}）",
            true,
            ip);

        return saved;
    }

    public DimensionValueDef UpsertDimensionValue(
        int actorUserId,
        int bookId,
        string dimensionCode,
        UpsertDimensionValueReq req,
        string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.SettingsManage);

        var dimCode = NormalizeCode(dimensionCode, "维度代码");
        var valCode = NormalizeCode(req.Code, "维度值代码");
        var valName = string.IsNullOrWhiteSpace(req.Name) ? valCode : req.Name.Trim();

        var state = GetOrSeedState(bookId);
        DimensionValueDef saved;
        lock (state.Sync)
        {
            if (!state.Dimensions.TryGetValue(dimCode, out var dim))
                throw new NotFoundDomainException($"维度不存在：{dimCode}");

            var existing = dim.Values.FirstOrDefault(v => v.Code.Equals(valCode, StringComparison.OrdinalIgnoreCase));
            if (existing == null)
            {
                existing = new DimensionValueDef
                {
                    Code = valCode,
                    Name = valName,
                    ValueType = req.ValueType,
                    Blocked = req.Blocked
                };
                dim.Values.Add(existing);
            }
            else
            {
                existing.Name = valName;
                existing.ValueType = req.ValueType;
                existing.Blocked = req.Blocked;
            }

            saved = existing.Clone();
        }

        access.Log(
            actor,
            bookId,
            "bc_config.dimension_value.upserted",
            $"{dimCode}:{valCode}",
            $"维护维度值 {dimCode}={valCode}（{valName}，类型={saved.ValueType}，冻结={saved.Blocked}）",
            true,
            ip);

        return saved;
    }

    public IReadOnlyList<DefaultDimensionRule> ListDefaultDimensions(
        int actorUserId,
        int bookId,
        string? entityType = null,
        string? entityCode = null)
    {
        access.RequirePermission(actorUserId, bookId, Permissions.SettingsRead);
        var state = GetOrSeedState(bookId);

        DefaultDimEntityType? parsedType = null;
        if (!string.IsNullOrWhiteSpace(entityType))
        {
            if (!Enum.TryParse<DefaultDimEntityType>(entityType.Trim(), ignoreCase: true, out var t))
                throw new ValidationDomainException($"无效的默认维度实体类型：{entityType}（可选：Account / Item / Customer / Vendor / Bank）");
            parsedType = t;
        }

        var codeFilter = string.IsNullOrWhiteSpace(entityCode) ? null : entityCode.Trim();
        lock (state.Sync)
        {
            return state.DefaultDimensions
                .Where(r => (!parsedType.HasValue || r.EntityType == parsedType.Value)
                            && (codeFilter == null || r.EntityCode.Equals(codeFilter, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(r => r.EntityType)
                .ThenBy(r => r.EntityCode, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.DimensionCode, StringComparer.OrdinalIgnoreCase)
                .Select(r => r.Clone())
                .ToList();
        }
    }

    public DefaultDimensionRule UpsertDefaultDimension(
        int actorUserId,
        int bookId,
        UpsertDefaultDimensionReq req,
        string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.SettingsManage);

        var entityCode = NormalizeRequired(req.EntityCode, "实体代码");
        var dimCode = NormalizeCode(req.DimensionCode, "维度代码");
        var rawDimValue = string.IsNullOrWhiteSpace(req.DimensionValueCode) ? null : req.DimensionValueCode.Trim();

        if (req.ValuePosting == DimensionValuePosting.SameCode && rawDimValue == null)
            throw new ValidationDomainException("默认维度过账规则为 SameCode（代码相同）时，必须指定默认维度值代码");
        if (req.ValuePosting == DimensionValuePosting.NoCode && rawDimValue != null)
            throw new ValidationDomainException("默认维度过账规则为 NoCode（不能有代码）时，不可指定默认维度值代码");

        var state = GetOrSeedState(bookId);
        var gl = books.GetLiveBook(bookId);

        AccountId? accountId = null;
        ItemId? itemId = null;
        ContactId? contactId = null;
        BankAccountId? bankAccountId = null;

        lock (gl)
        {
            switch (req.EntityType)
            {
                case DefaultDimEntityType.Account:
                    var acc = gl.M.Accounts.FirstOrDefault(a => a.Code.Equals(entityCode, StringComparison.OrdinalIgnoreCase));
                    if (acc != null) accountId = AccountId.From(acc.Id);
                    break;
                case DefaultDimEntityType.Item:
                    var item = FindItemInBook(gl.M, entityCode);
                    if (item != null) itemId = ItemId.From(item.Id);
                    break;
                case DefaultDimEntityType.Customer:
                case DefaultDimEntityType.Vendor:
                    var contact = FindContactInBook(gl.M, entityCode);
                    if (contact != null) contactId = ContactId.From(contact.Id);
                    break;
                case DefaultDimEntityType.Bank:
                    var bank = gl.M.BankAccounts.FirstOrDefault(b => b.Code.Equals(entityCode, StringComparison.OrdinalIgnoreCase));
                    if (bank != null) bankAccountId = BankAccountId.From(bank.Id);
                    break;
            }
        }

        DefaultDimensionRule saved;
        lock (state.Sync)
        {
            if (!state.Dimensions.TryGetValue(dimCode, out var dim))
                throw new NotFoundDomainException($"维度不存在：{dimCode}");

            string? canonicalValCode = null;
            if (rawDimValue != null)
            {
                var foundVal = FindDimensionValue(dim, rawDimValue)
                    ?? throw new ValidationDomainException($"维度「{dimCode}」中不存在维度值「{rawDimValue}」");
                canonicalValCode = foundVal.Code;
            }

            DefaultDimensionRule? existing = null;
            if (req.Id is > 0)
            {
                existing = state.DefaultDimensions.FirstOrDefault(r => r.Id == req.Id.Value)
                    ?? throw new NotFoundDomainException($"默认维度规则不存在：#{req.Id.Value}");
            }
            else
            {
                existing = state.DefaultDimensions.FirstOrDefault(r =>
                    r.EntityType == req.EntityType
                    && r.EntityCode.Equals(entityCode, StringComparison.OrdinalIgnoreCase)
                    && r.DimensionCode.Equals(dimCode, StringComparison.OrdinalIgnoreCase));
            }

            if (existing == null)
            {
                existing = new DefaultDimensionRule
                {
                    Id = state.NextDefaultDimId++,
                    BookId = BookId.From(bookId)
                };
                state.DefaultDimensions.Add(existing);
            }

            existing.EntityType = req.EntityType;
            existing.EntityCode = entityCode;
            existing.AccountId = accountId;
            existing.ItemId = itemId;
            existing.ContactId = contactId;
            existing.BankAccountId = bankAccountId;
            existing.DimensionCode = dimCode;
            existing.DimensionValueCode = canonicalValCode;
            existing.ValuePosting = req.ValuePosting;

            saved = existing.Clone();
        }

        access.Log(
            actor,
            bookId,
            "bc_config.default_dimension.upserted",
            $"{saved.EntityType}:{saved.EntityCode}:{saved.DimensionCode}",
            $"维护默认维度规则 #{saved.Id}（值={saved.DimensionValueCode ?? "空"}，约束={saved.ValuePosting}）",
            true,
            ip);

        return saved;
    }

    public void DeleteDefaultDimension(int actorUserId, int bookId, int id, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.SettingsManage);
        var state = GetOrSeedState(bookId);

        DefaultDimensionRule removed;
        lock (state.Sync)
        {
            var idx = state.DefaultDimensions.FindIndex(r => r.Id == id);
            if (idx < 0)
                throw new NotFoundDomainException($"默认维度规则不存在：#{id}");
            removed = state.DefaultDimensions[idx];
            state.DefaultDimensions.RemoveAt(idx);
        }

        access.Log(
            actor,
            bookId,
            "bc_config.default_dimension.deleted",
            $"{removed.EntityType}:{removed.EntityCode}:{removed.DimensionCode}",
            $"删除默认维度规则 #{id}",
            true,
            ip);
    }

    public IReadOnlyList<DimensionCombinationRule> ListDimensionCombinations(int actorUserId, int bookId)
    {
        access.RequirePermission(actorUserId, bookId, Permissions.SettingsRead);
        var state = GetOrSeedState(bookId);
        lock (state.Sync)
        {
            return state.DimensionCombinations
                .OrderBy(r => r.Id)
                .Select(r => r.Clone())
                .ToList();
        }
    }

    public DimensionCombinationRule UpsertDimensionCombination(
        int actorUserId,
        int bookId,
        UpsertDimensionCombinationReq req,
        string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.SettingsManage);

        var dim1Code = NormalizeCode(req.Dimension1Code, "维度 1 代码");
        var dim2Code = NormalizeCode(req.Dimension2Code, "维度 2 代码");
        if (dim1Code.Equals(dim2Code, StringComparison.OrdinalIgnoreCase))
            throw new ValidationDomainException("维度组合规则中的两个维度代码不能相同");

        var state = GetOrSeedState(bookId);
        DimensionCombinationRule saved;
        lock (state.Sync)
        {
            if (!state.Dimensions.TryGetValue(dim1Code, out var dim1))
                throw new NotFoundDomainException($"维度不存在：{dim1Code}");
            if (!state.Dimensions.TryGetValue(dim2Code, out var dim2))
                throw new NotFoundDomainException($"维度不存在：{dim2Code}");

            var normalizedPairs = new List<DimValuePair>();
            if (req.RuleType == DimensionCombinationRuleType.Limited)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in req.BlockedPairs ?? [])
                {
                    var raw1 = NormalizeRequired(p.Dim1Value, $"{dim1Code} 维度值");
                    var raw2 = NormalizeRequired(p.Dim2Value, $"{dim2Code} 维度值");
                    var v1 = FindDimensionValue(dim1, raw1)?.Code ?? raw1;
                    var v2 = FindDimensionValue(dim2, raw2)?.Code ?? raw2;
                    var key = $"{v1}\u001f{v2}";
                    if (seen.Add(key))
                        normalizedPairs.Add(new DimValuePair { Dim1Value = v1, Dim2Value = v2 });
                }
            }

            DimensionCombinationRule? existing = null;
            if (req.Id is > 0)
            {
                existing = state.DimensionCombinations.FirstOrDefault(r => r.Id == req.Id.Value)
                    ?? throw new NotFoundDomainException($"维度组合规则不存在：#{req.Id.Value}");
            }
            else
            {
                existing = state.DimensionCombinations.FirstOrDefault(r =>
                    (r.Dimension1Code.Equals(dim1Code, StringComparison.OrdinalIgnoreCase)
                     && r.Dimension2Code.Equals(dim2Code, StringComparison.OrdinalIgnoreCase))
                    || (r.Dimension1Code.Equals(dim2Code, StringComparison.OrdinalIgnoreCase)
                        && r.Dimension2Code.Equals(dim1Code, StringComparison.OrdinalIgnoreCase)));
            }

            if (existing == null)
            {
                existing = new DimensionCombinationRule
                {
                    Id = state.NextCombinationId++,
                    BookId = BookId.From(bookId)
                };
                state.DimensionCombinations.Add(existing);
            }

            existing.Dimension1Code = dim1Code;
            existing.Dimension2Code = dim2Code;
            existing.RuleType = req.RuleType;
            existing.BlockedPairs = normalizedPairs;

            saved = existing.Clone();
        }

        access.Log(
            actor,
            bookId,
            "bc_config.dimension_combination.upserted",
            $"{saved.Dimension1Code}×{saved.Dimension2Code}",
            $"维护维度组合规则 #{saved.Id}（类型={saved.RuleType}，受限值对={saved.BlockedPairs.Count}）",
            true,
            ip);

        return saved;
    }

    public void DeleteDimensionCombination(int actorUserId, int bookId, int id, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.SettingsManage);
        var state = GetOrSeedState(bookId);

        DimensionCombinationRule removed;
        lock (state.Sync)
        {
            var idx = state.DimensionCombinations.FindIndex(r => r.Id == id);
            if (idx < 0)
                throw new NotFoundDomainException($"维度组合规则不存在：#{id}");
            removed = state.DimensionCombinations[idx];
            state.DimensionCombinations.RemoveAt(idx);
        }

        access.Log(
            actor,
            bookId,
            "bc_config.dimension_combination.deleted",
            $"{removed.Dimension1Code}×{removed.Dimension2Code}",
            $"删除维度组合规则 #{id}",
            true,
            ip);
    }

    /// Real runtime dimension validator: checks blocked dimensions/values, non-standard value types,
    /// DefaultDimensionRule constraints (CodeMandatory / SameCode / NoCode), and DimensionCombinationRule
    /// restrictions (Blocked / Limited value pairs), throwing ValidationDomainException with exact Chinese errors.
    public DimensionValidationResult ValidateDimensions(
        int bookId,
        IReadOnlyDictionary<string, string?> dimValues,
        string? accountCode = null,
        string? contactCode = null,
        string? itemCode = null,
        string? bankCode = null)
    {
        if (bookId <= 0)
            throw new ValidationDomainException("账套 ID 无效");
        ArgumentNullException.ThrowIfNull(dimValues);

        var state = GetOrSeedState(bookId);
        var gl = books.GetLiveBook(bookId);

        // Resolve optional master entity records so rules keyed by Code / No / Name / Id all match seamlessly
        Item? resolvedItem = null;
        Contact? resolvedContact = null;
        BankAccount? resolvedBank = null;
        Account? resolvedAccount = null;

        lock (gl)
        {
            if (!string.IsNullOrWhiteSpace(accountCode))
                resolvedAccount = gl.M.Accounts.FirstOrDefault(a => a.Code.Equals(accountCode.Trim(), StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(itemCode))
                resolvedItem = FindItemInBook(gl.M, itemCode.Trim());
            if (!string.IsNullOrWhiteSpace(contactCode))
                resolvedContact = FindContactInBook(gl.M, contactCode.Trim());
            if (!string.IsNullOrWhiteSpace(bankCode))
                resolvedBank = gl.M.BankAccounts.FirstOrDefault(b => b.Code.Equals(bankCode.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        lock (state.Sync)
        {
            var resolved = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            // Step 1: Validate every provided dimension code and value against master DimensionDef
            foreach (var (rawDimKey, rawVal) in dimValues)
            {
                var dimCode = rawDimKey?.Trim().ToUpperInvariant() ?? "";
                if (dimCode.Length == 0)
                    continue;

                if (!state.Dimensions.TryGetValue(dimCode, out var dim))
                    throw new ValidationDomainException($"维度「{dimCode}」未在账套中定义，禁止过账");

                var trimmedVal = rawVal?.Trim();
                if (string.IsNullOrEmpty(trimmedVal))
                    continue;

                if (dim.Blocked)
                    throw new ValidationDomainException($"维度「{dim.Code}（{dim.Name}）」已冻结，禁止过账使用");

                var valDef = FindDimensionValue(dim, trimmedVal)
                    ?? throw new ValidationDomainException($"维度「{dim.Code}（{dim.Name}）」不存在维度值「{trimmedVal}」");

                if (valDef.Blocked)
                    throw new ValidationDomainException($"维度「{dim.Code}」的维度值「{valDef.Code}（{valDef.Name}）」已冻结，禁止过账使用");

                if (valDef.ValueType != DimensionValueType.Standard)
                    throw new ValidationDomainException(
                        $"维度「{dim.Code}」的维度值「{valDef.Code}（{valDef.Name}）」类型为 {valDef.ValueType}（非 Standard 明细值），禁止直接过账");

                resolved[dim.Code] = valDef.Code;
            }

            // Step 2: Enforce DefaultDimensionRule policies for Account / Contact / Item / Bank
            var checkedRules = 0;
            foreach (var rule in state.DefaultDimensions)
            {
                if (!RuleAppliesToEntity(rule, accountCode, resolvedAccount, contactCode, resolvedContact, itemCode, resolvedItem, bankCode, resolvedBank))
                    continue;

                checkedRules++;
                var hasValue = resolved.TryGetValue(rule.DimensionCode, out var actualVal) && !string.IsNullOrEmpty(actualVal);
                var entityLabel = EntityTypeLabel(rule.EntityType);

                switch (rule.ValuePosting)
                {
                    case DimensionValuePosting.CodeMandatory:
                        if (!hasValue)
                            throw new ValidationDomainException(
                                $"{entityLabel}「{rule.EntityCode}」要求必须填写维度「{rule.DimensionCode}」的值（规则：CodeMandatory）");
                        break;

                    case DimensionValuePosting.SameCode:
                        if (!hasValue || !string.Equals(actualVal, rule.DimensionValueCode, StringComparison.OrdinalIgnoreCase))
                            throw new ValidationDomainException(
                                $"{entityLabel}「{rule.EntityCode}」要求维度「{rule.DimensionCode}」必须使用指定值「{rule.DimensionValueCode}」，当前为「{(hasValue ? actualVal : "空")}」（规则：SameCode）");
                        break;

                    case DimensionValuePosting.NoCode:
                        if (hasValue)
                            throw new ValidationDomainException(
                                $"{entityLabel}「{rule.EntityCode}」禁止填写维度「{rule.DimensionCode}」，当前填写了「{actualVal}」（规则：NoCode）");
                        break;
                }
            }

            // Step 3: Enforce DimensionCombinationRule policies (Blocked / Limited pairs)
            foreach (var combo in state.DimensionCombinations)
            {
                if (!resolved.TryGetValue(combo.Dimension1Code, out var val1) || !resolved.TryGetValue(combo.Dimension2Code, out var val2))
                    continue;

                checkedRules++;
                if (combo.RuleType == DimensionCombinationRuleType.Blocked)
                {
                    throw new ValidationDomainException(
                        $"维度组合被禁止：维度「{combo.Dimension1Code}」与维度「{combo.Dimension2Code}」不可同时使用（当前：{combo.Dimension1Code}={val1}，{combo.Dimension2Code}={val2}）");
                }

                if (combo.RuleType == DimensionCombinationRuleType.Limited)
                {
                    var blocked = combo.BlockedPairs.Any(p =>
                        p.Dim1Value.Equals(val1, StringComparison.OrdinalIgnoreCase)
                        && p.Dim2Value.Equals(val2, StringComparison.OrdinalIgnoreCase));

                    if (blocked)
                    {
                        throw new ValidationDomainException(
                            $"维度组合受限：禁止「{combo.Dimension1Code}={val1}」与「{combo.Dimension2Code}={val2}」同时过账");
                    }
                }
            }

            return new DimensionValidationResult(
                Valid: true,
                ResolvedDimensions: resolved,
                CheckedRuleCount: checkedRules,
                Message: $"维度校验通过（已核验 {resolved.Count} 个维度值、{checkedRules} 条规则）");
        }
    }

    // ============================================================
    // 4. Item Units of Measure (BC Table 5404)
    // ============================================================

    public IReadOnlyList<ItemUom> ListItemUoms(int actorUserId, int bookId, string? itemCode = null)
    {
        RequireSettingsOrInventoryRead(actorUserId, bookId);
        var state = GetOrSeedState(bookId);
        var normalizedFilter = ResolveCanonicalItemCodeOrRaw(bookId, itemCode);

        lock (state.Sync)
        {
            return state.ItemUoms
                .Where(u => normalizedFilter == null
                            || u.ItemCode.Equals(normalizedFilter, StringComparison.OrdinalIgnoreCase)
                            || (itemCode != null && u.ItemCode.Equals(itemCode.Trim(), StringComparison.OrdinalIgnoreCase)))
                .OrderBy(u => u.ItemCode, StringComparer.OrdinalIgnoreCase)
                .ThenByDescending(u => u.IsBase)
                .ThenBy(u => u.Code, StringComparer.OrdinalIgnoreCase)
                .Select(u => u.Clone())
                .ToList();
        }
    }

    public ItemUom UpsertItemUom(int actorUserId, int bookId, UpsertItemUomReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        RequireSettingsOrInventoryWrite(actorUserId, bookId);

        var rawItemCode = NormalizeRequired(req.ItemCode, "商品编码");
        var uomCode = NormalizeCode(req.Code, "计量单位代码");
        if (req.QtyPerUnitOfMeasure <= 0m)
            throw new ValidationDomainException("单位换算系数（QtyPerUnitOfMeasure）必须大于 0");
        if (req.IsBase && req.QtyPerUnitOfMeasure != 1m)
            throw new ValidationDomainException("基本计量单位（IsBase=true）的换算系数必须为 1");
        if (req.Length < 0m || req.Width < 0m || req.Height < 0m || req.Weight < 0m)
            throw new ValidationDomainException("计量单位的长、宽、高和重量不能为负数");

        var (itemId, canonicalItemCode) = ResolveItemIdentity(bookId, rawItemCode);
        var state = GetOrSeedState(bookId);

        ItemUom saved;
        lock (state.Sync)
        {
            ItemUom? existing = null;
            if (req.Id is > 0)
            {
                existing = state.ItemUoms.FirstOrDefault(u => u.Id == req.Id.Value)
                    ?? throw new NotFoundDomainException($"商品计量单位不存在：#{req.Id.Value}");
            }
            else
            {
                existing = state.ItemUoms.FirstOrDefault(u =>
                    u.ItemCode.Equals(canonicalItemCode, StringComparison.OrdinalIgnoreCase)
                    && u.Code.Equals(uomCode, StringComparison.OrdinalIgnoreCase));
            }

            if (req.IsBase)
            {
                foreach (var other in state.ItemUoms.Where(u => u.ItemCode.Equals(canonicalItemCode, StringComparison.OrdinalIgnoreCase)))
                    other.IsBase = false;
            }

            if (existing == null)
            {
                var hasAnyForItem = state.ItemUoms.Any(u => u.ItemCode.Equals(canonicalItemCode, StringComparison.OrdinalIgnoreCase));
                existing = new ItemUom
                {
                    Id = state.NextUomId++,
                    BookId = BookId.From(bookId),
                    IsBase = req.IsBase || (!hasAnyForItem && req.QtyPerUnitOfMeasure == 1m)
                };
                state.ItemUoms.Add(existing);
            }
            else
            {
                existing.IsBase = req.IsBase;
            }

            existing.ItemId = itemId;
            existing.ItemCode = canonicalItemCode;
            existing.Code = uomCode;
            existing.QtyPerUnitOfMeasure = req.QtyPerUnitOfMeasure;
            existing.Length = req.Length;
            existing.Width = req.Width;
            existing.Height = req.Height;
            existing.Weight = req.Weight;

            saved = existing.Clone();
        }

        access.Log(
            actor,
            bookId,
            "bc_config.item_uom.upserted",
            $"{saved.ItemCode}:{saved.Code}",
            $"维护商品计量单位 {saved.ItemCode} · {saved.Code}（换算={saved.QtyPerUnitOfMeasure}，基本单位={saved.IsBase}）",
            true,
            ip);

        return saved;
    }

    public void DeleteItemUom(int actorUserId, int bookId, int id, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        RequireSettingsOrInventoryWrite(actorUserId, bookId);
        var state = GetOrSeedState(bookId);

        ItemUom removed;
        lock (state.Sync)
        {
            var idx = state.ItemUoms.FindIndex(u => u.Id == id);
            if (idx < 0)
                throw new NotFoundDomainException($"商品计量单位不存在：#{id}");

            removed = state.ItemUoms[idx];
            if (removed.IsBase && state.ItemUoms.Count(u => u.ItemCode.Equals(removed.ItemCode, StringComparison.OrdinalIgnoreCase)) > 1)
                throw new ValidationDomainException($"商品「{removed.ItemCode}」的基本计量单位「{removed.Code}」在存在其他换算单位时不可直接删除");

            state.ItemUoms.RemoveAt(idx);
        }

        access.Log(
            actor,
            bookId,
            "bc_config.item_uom.deleted",
            $"{removed.ItemCode}:{removed.Code}",
            $"删除商品计量单位 #{id}（{removed.ItemCode} · {removed.Code}）",
            true,
            ip);
    }

    /// Converts a quantity in the specified item UOM into the item's base unit quantity.
    public decimal ConvertToBaseQty(int bookId, string itemCode, string uomCode, decimal qty) =>
        ConvertToBaseQtyCore(bookId, itemCode, uomCode, qty).BaseQty;

    /// RBAC-checked UOM conversion returning full conversion metadata for API callers.
    public UomConversionResult ConvertToBaseQtyDetailed(
        int actorUserId,
        int bookId,
        string itemCode,
        string uomCode,
        decimal qty)
    {
        RequireSettingsOrInventoryRead(actorUserId, bookId);
        return ConvertToBaseQtyCore(bookId, itemCode, uomCode, qty);
    }

    UomConversionResult ConvertToBaseQtyCore(int bookId, string itemCode, string uomCode, decimal qty)
    {
        if (bookId <= 0)
            throw new ValidationDomainException("账套 ID 无效");
        var rawItem = NormalizeRequired(itemCode, "商品编码");
        var rawUom = NormalizeCode(uomCode, "计量单位代码");

        var (itemId, canonicalItemCode, fallbackBaseUnit) = ResolveItemIdentityWithBaseUnit(bookId, rawItem);
        var state = GetOrSeedState(bookId);

        lock (state.Sync)
        {
            var itemUoms = state.ItemUoms
                .Where(u => u.ItemCode.Equals(canonicalItemCode, StringComparison.OrdinalIgnoreCase)
                            || u.ItemCode.Equals(rawItem, StringComparison.OrdinalIgnoreCase))
                .ToList();

            var baseUomCode = itemUoms.FirstOrDefault(u => u.IsBase)?.Code
                              ?? fallbackBaseUnit
                              ?? rawUom;

            var matched = itemUoms.FirstOrDefault(u => u.Code.Equals(rawUom, StringComparison.OrdinalIgnoreCase));
            if (matched != null)
            {
                return new UomConversionResult(
                    canonicalItemCode,
                    itemId,
                    matched.Code,
                    qty,
                    baseUomCode,
                    matched.QtyPerUnitOfMeasure,
                    qty * matched.QtyPerUnitOfMeasure);
            }

            if (!string.IsNullOrWhiteSpace(fallbackBaseUnit)
                && fallbackBaseUnit.Equals(rawUom, StringComparison.OrdinalIgnoreCase))
            {
                return new UomConversionResult(
                    canonicalItemCode,
                    itemId,
                    fallbackBaseUnit,
                    qty,
                    fallbackBaseUnit,
                    1m,
                    qty);
            }

            throw new ValidationDomainException($"商品「{canonicalItemCode}」未配置计量单位「{rawUom}」，无法换算为基本单位数量");
        }
    }

    // ============================================================
    // 5. Item Variants (BC Table 5401)
    // ============================================================

    public IReadOnlyList<ItemVariant> ListItemVariants(int actorUserId, int bookId, string? itemCode = null)
    {
        RequireSettingsOrInventoryRead(actorUserId, bookId);
        var state = GetOrSeedState(bookId);
        var normalizedFilter = ResolveCanonicalItemCodeOrRaw(bookId, itemCode);

        lock (state.Sync)
        {
            return state.ItemVariants
                .Where(v => normalizedFilter == null
                            || v.ItemCode.Equals(normalizedFilter, StringComparison.OrdinalIgnoreCase)
                            || (itemCode != null && v.ItemCode.Equals(itemCode.Trim(), StringComparison.OrdinalIgnoreCase)))
                .OrderBy(v => v.ItemCode, StringComparer.OrdinalIgnoreCase)
                .ThenBy(v => v.Code, StringComparer.OrdinalIgnoreCase)
                .Select(v => v.Clone())
                .ToList();
        }
    }

    public ItemVariant UpsertItemVariant(int actorUserId, int bookId, UpsertItemVariantReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        RequireSettingsOrInventoryWrite(actorUserId, bookId);

        var rawItemCode = NormalizeRequired(req.ItemCode, "商品编码");
        var variantCode = NormalizeCode(req.Code, "变体代码");
        var (itemId, canonicalItemCode) = ResolveItemIdentity(bookId, rawItemCode);
        var state = GetOrSeedState(bookId);

        ItemVariant saved;
        lock (state.Sync)
        {
            ItemVariant? existing = null;
            if (req.Id is > 0)
            {
                existing = state.ItemVariants.FirstOrDefault(v => v.Id == req.Id.Value)
                    ?? throw new NotFoundDomainException($"商品变体不存在：#{req.Id.Value}");
            }
            else
            {
                existing = state.ItemVariants.FirstOrDefault(v =>
                    v.ItemCode.Equals(canonicalItemCode, StringComparison.OrdinalIgnoreCase)
                    && v.Code.Equals(variantCode, StringComparison.OrdinalIgnoreCase));
            }

            if (existing == null)
            {
                existing = new ItemVariant
                {
                    Id = state.NextVariantId++,
                    BookId = BookId.From(bookId)
                };
                state.ItemVariants.Add(existing);
            }

            existing.ItemId = itemId;
            existing.ItemCode = canonicalItemCode;
            existing.Code = variantCode;
            existing.Description = string.IsNullOrWhiteSpace(req.Description) ? variantCode : req.Description.Trim();
            existing.Blocked = req.Blocked;

            saved = existing.Clone();
        }

        access.Log(
            actor,
            bookId,
            "bc_config.item_variant.upserted",
            $"{saved.ItemCode}:{saved.Code}",
            $"维护商品变体 {saved.ItemCode} · {saved.Code}（{saved.Description}，冻结={saved.Blocked}）",
            true,
            ip);

        return saved;
    }

    public void DeleteItemVariant(int actorUserId, int bookId, int id, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        RequireSettingsOrInventoryWrite(actorUserId, bookId);
        var state = GetOrSeedState(bookId);

        ItemVariant removed;
        lock (state.Sync)
        {
            var idx = state.ItemVariants.FindIndex(v => v.Id == id);
            if (idx < 0)
                throw new NotFoundDomainException($"商品变体不存在：#{id}");
            removed = state.ItemVariants[idx];
            state.ItemVariants.RemoveAt(idx);
        }

        access.Log(
            actor,
            bookId,
            "bc_config.item_variant.deleted",
            $"{removed.ItemCode}:{removed.Code}",
            $"删除商品变体 #{id}（{removed.ItemCode} · {removed.Code}）",
            true,
            ip);
    }

    /// Validates an optional item variant code at runtime; throws ValidationDomainException if unknown or blocked.
    public ItemVariant? ValidateVariant(int bookId, string itemCode, string? variantCode)
    {
        if (bookId <= 0)
            throw new ValidationDomainException("账套 ID 无效");
        var rawItem = NormalizeRequired(itemCode, "商品编码");
        if (string.IsNullOrWhiteSpace(variantCode))
            return null;

        var code = variantCode.Trim().ToUpperInvariant();
        var (_, canonicalItemCode) = ResolveItemIdentity(bookId, rawItem);
        var state = GetOrSeedState(bookId);

        lock (state.Sync)
        {
            var variant = state.ItemVariants.FirstOrDefault(v =>
                (v.ItemCode.Equals(canonicalItemCode, StringComparison.OrdinalIgnoreCase)
                 || v.ItemCode.Equals(rawItem, StringComparison.OrdinalIgnoreCase))
                && v.Code.Equals(code, StringComparison.OrdinalIgnoreCase));

            if (variant == null)
                throw new ValidationDomainException($"商品「{canonicalItemCode}」不存在变体代码「{code}」");
            if (variant.Blocked)
                throw new ValidationDomainException($"商品「{canonicalItemCode}」的变体「{variant.Code}（{variant.Description}）」已冻结，禁止过账使用");

            return variant.Clone();
        }
    }

    // ============================================================
    // 6. Role Centers & Live Workbench Cues
    // ============================================================

    public IReadOnlyList<RoleCenterProfile> ListRoleCenters(int actorUserId, int bookId)
    {
        access.RequirePermission(actorUserId, bookId, Permissions.BooksRead);
        var state = GetOrSeedState(bookId);
        lock (state.Sync)
        {
            return state.RoleCenters.Values
                .OrderBy(r => RoleCenterSortOrder(r.RoleCode))
                .Select(r => r.Clone())
                .ToList();
        }
    }

    /// Returns the live Role Center workbench for the specified user & book with real cue counts from GlBook & ApprovalService.
    public RoleCenterWorkbench GetRoleCenterForUser(int bookId, int userId, string? overrideRole = null)
    {
        var user = access.RequireActiveUser(userId);
        access.RequirePermission(userId, bookId, Permissions.BooksRead);

        var bookRec = books.FindRecord(bookId)
            ?? throw new NotFoundDomainException($"账套不存在：#{bookId}");

        var state = GetOrSeedState(bookId);
        var gl = books.GetLiveBook(bookId);
        var today = clock.TodayInBook(bookId);

        var mem = memberships.Find(userId, bookId);
        var assignedRoleDef = mem != null ? roles.FindById(mem.RoleId) : null;
        var assignedBookRole = assignedRoleDef?.Code ?? (user.IsSuperAdmin ? "superadmin" : "viewer");

        var targetRoleCode = ResolveRoleCenterCode(overrideRole, assignedBookRole, user.IsSuperAdmin);

        RoleCenterProfile profile;
        int userSetupCount;
        int dimensionCount;
        lock (state.Sync)
        {
            if (!state.RoleCenters.TryGetValue(targetRoleCode, out var template))
                throw new ValidationDomainException($"未知的角色中心：{targetRoleCode}");
            profile = template.Clone();
            userSetupCount = state.UserSetups.Count;
            dimensionCount = state.Dimensions.Count;
        }

        // Compute real live metrics from GlBook under book lock
        LiveBookMetrics metrics;
        lock (gl)
        {
            var openSalesOrders = gl.M.Orders.Count(o => o.Side == OrderSide.Sales && o.Status == OrderStatus.Open);
            var openSalesAmount = gl.M.Orders
                .Where(o => o.Side == OrderSide.Sales && o.Status == OrderStatus.Open)
                .SelectMany(o => o.Lines)
                .Sum(l => (l.Qty - l.QtyInvoiced) * l.Price);

            var openPurchaseOrders = gl.M.Orders.Count(o => o.Side == OrderSide.Purchase && o.Status == OrderStatus.Open);
            var openPurchaseAmount = gl.M.Orders
                .Where(o => o.Side == OrderSide.Purchase && o.Status == OrderStatus.Open)
                .SelectMany(o => o.Lines)
                .Sum(l => (l.Qty - l.QtyInvoiced) * l.Price);

            var rniLines = gl.M.Orders
                .Where(o => o.Side == OrderSide.Purchase)
                .SelectMany(o => o.Lines)
                .Where(l => l.QtyDelivered > l.QtyInvoiced)
                .ToList();
            var rniCount = rniLines.Count;
            var rniAmount = rniLines.Sum(l => (l.QtyDelivered - l.QtyInvoiced) * l.Price);

            var sniLines = gl.M.Orders
                .Where(o => o.Side == OrderSide.Sales)
                .SelectMany(o => o.Lines)
                .Where(l => l.QtyDelivered > l.QtyInvoiced)
                .ToList();
            var sniCount = sniLines.Count;
            var sniAmount = sniLines.Sum(l => (l.QtyDelivered - l.QtyInvoiced) * l.Price);

            var overdueAr = gl.CvEntries
                .Where(e => e.Side == CvSide.Customer && e.Open && !e.Reversed && e.RemainingLcy > 0m && e.DueDate < today)
                .ToList();
            var openArAmount = gl.CvEntries
                .Where(e => e.Side == CvSide.Customer && e.Open && !e.Reversed)
                .Sum(e => e.RemainingLcy);

            var overdueAp = gl.CvEntries
                .Where(e => e.Side == CvSide.Vendor && e.Open && !e.Reversed && e.RemainingLcy < 0m && e.DueDate < today)
                .ToList();
            var openApAmount = Math.Abs(gl.CvEntries
                .Where(e => e.Side == CvSide.Vendor && e.Open && !e.Reversed)
                .Sum(e => e.RemainingLcy));

            var unpostedDrafts = gl.Docs.Count(d => !d.Posted);
            var unpostedReturns = gl.Docs.Count(d =>
                !d.Posted && (d.Kind == GlKind.SalesCreditMemo || d.Kind == GlKind.PurchaseCreditMemo));
            var openVatReturns = gl.VatReturns.Count(r => r.Status != VatReturnStatus.Submitted);
            var unpostedBankRecs = gl.BankRecs.Count(r => !r.Posted);
            var cashBalance = gl.BankEntries.Where(e => !e.Reversed).Sum(e => e.AmountLcy);

            var toShipOrders = gl.M.Orders.Count(o =>
                o.Side == OrderSide.Sales && o.Status == OrderStatus.Open && o.Lines.Any(l => l.OutstandingQty > 0m));
            var toReceiveOrders = gl.M.Orders.Count(o =>
                o.Side == OrderSide.Purchase && o.Status == OrderStatus.Open && o.Lines.Any(l => l.OutstandingQty > 0m));
            var blockedItems = gl.M.Items.Count(i => i.Blocked || i.SalesBlocked || i.PurchaseBlocked);

            metrics = new LiveBookMetrics(
                OpenSalesOrders: openSalesOrders,
                OpenSalesAmount: openSalesAmount,
                OpenPurchaseOrders: openPurchaseOrders,
                OpenPurchaseAmount: openPurchaseAmount,
                RniCount: rniCount,
                RniAmount: rniAmount,
                SniCount: sniCount,
                SniAmount: sniAmount,
                OverdueArCount: overdueAr.Count,
                OverdueArAmount: overdueAr.Sum(e => e.RemainingLcy),
                OpenArAmount: openArAmount,
                OverdueApCount: overdueAp.Count,
                OverdueApAmount: Math.Abs(overdueAp.Sum(e => e.RemainingLcy)),
                OpenApAmount: openApAmount,
                UnpostedDrafts: unpostedDrafts,
                UnpostedReturns: unpostedReturns,
                OpenVatReturns: openVatReturns,
                UnpostedBankRecs: unpostedBankRecs,
                CashBalance: cashBalance,
                ToShipOrders: toShipOrders,
                ToReceiveOrders: toReceiveOrders,
                TotalItems: gl.M.Items.Count,
                BlockedItems: blockedItems,
                ClosedMonths: gl.ClosedMonths.Count,
                BookMembers: memberships.ListByBook(bookId).Count,
                UserPostingSetups: userSetupCount,
                DimensionsCount: dimensionCount,
                PendingApprovalsForMe: approvals.ListPendingForUser(userId, bookId).Count,
                AllPendingApprovals: approvals.ListRequests(bookId, ApprovalStatus.Pending).Count,
                OverdueApprovals: approvals.ListOverdue(bookId).Count);
        }

        // Hydrate live counts & amounts onto each cue tile
        foreach (var cue in profile.Cues)
            HydrateCue(cue, metrics);

        return new RoleCenterWorkbench(
            BookId: BookId.From(bookId),
            BookCode: bookRec.Code,
            BookName: bookRec.Name,
            UserId: UserId.From(user.Id),
            Username: user.Username,
            DisplayName: user.DisplayName,
            AssignedBookRole: assignedBookRole,
            AsOfDate: today,
            Profile: profile,
            AvailableRoles: RoleCenterCodes.All);
    }

    // ============================================================
    // Lazy Per-Book Seeding & Internal Helpers
    // ============================================================

    BookBcConfigState GetOrSeedState(int bookId)
    {
        if (bookId <= 0)
            throw new ValidationDomainException("账套 ID 无效");

        var key = BookId.From(bookId);
        return _states.GetOrAdd(key, _ => SeedBookState(bookId));
    }

    BookBcConfigState SeedBookState(int bookId)
    {
        var gl = books.GetLiveBook(bookId);
        var bid = BookId.From(bookId);

        DateTime allowFrom, allowTo;
        string currency;
        int decimals;
        bool hasUnrealizedVat;
        HashSet<string> existingDepts;
        HashSet<string> existingProjects;
        List<(int Id, string No, string Unit, decimal GrossWeight)> existingItems;

        lock (gl)
        {
            allowFrom = gl.AllowFrom;
            allowTo = gl.AllowTo;
            currency = string.IsNullOrWhiteSpace(gl.M.Company.Currency) ? "CNY" : gl.M.Company.Currency;
            decimals = gl.M.Company.AmountDecimals;
            hasUnrealizedVat = gl.M.Taxes.Any(t => t.Trigger != TaxTrigger.Invoice);

            existingDepts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            existingProjects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var e in gl.Entries)
            {
                if (!string.IsNullOrWhiteSpace(e.Dept)) existingDepts.Add(e.Dept.Trim());
                if (!string.IsNullOrWhiteSpace(e.Project)) existingProjects.Add(e.Project.Trim());
            }
            foreach (var ai in gl.Info.Values)
            {
                if (!string.IsNullOrWhiteSpace(ai.Dept)) existingDepts.Add(ai.Dept.Trim());
                if (!string.IsNullOrWhiteSpace(ai.Project)) existingProjects.Add(ai.Project.Trim());
            }
            foreach (var (d, p) in gl.ItemDims.Values)
            {
                if (!string.IsNullOrWhiteSpace(d)) existingDepts.Add(d.Trim());
                if (!string.IsNullOrWhiteSpace(p)) existingProjects.Add(p.Trim());
            }
            foreach (var (d, p) in gl.ContactDims.Values)
            {
                if (!string.IsNullOrWhiteSpace(d)) existingDepts.Add(d.Trim());
                if (!string.IsNullOrWhiteSpace(p)) existingProjects.Add(p.Trim());
            }

            existingItems = gl.M.Items
                .Select(i => (i.Id, string.IsNullOrWhiteSpace(i.No) ? i.Name : i.No, string.IsNullOrWhiteSpace(i.Unit) ? "PCS" : i.Unit.Trim(), i.GrossWeight))
                .ToList();
        }

        var roundingPrecision = decimals switch
        {
            0 => 1m,
            1 => 0.1m,
            3 => 0.001m,
            4 => 0.0001m,
            _ => 0.01m
        };

        var state = new BookBcConfigState
        {
            GlSetup = new GlSetup
            {
                BookId = bid,
                AllowPostingFrom = allowFrom,
                AllowPostingTo = allowTo,
                RegisterTime = false,
                CheckGlAccountUsage = true,
                InvoiceRoundingPrecision = roundingPrecision,
                LocalCurrencyCode = currency,
                UnrealizedVatEnabled = hasUnrealizedVat,
                VatRoundingType = VatRoundingType.Nearest,
                UpdatedAtUtc = DateTime.UtcNow
            },
            SalesSetup = new SalesReceivablesSetup
            {
                BookId = bid,
                ExactCostReversingMandatory = true,
                CreditLimitWarning = true,
                BlockOverCreditLimit = false,
                InvoiceRounding = true,
                DefaultShipmentOnInvoice = true,
                AllowDirectCreditMemo = true,
                AllowDirectDebitNote = true,
                CopyCommentsToInvoice = true,
                UpdatedAtUtc = DateTime.UtcNow
            },
            PurchaseSetup = new PurchasesPayablesSetup
            {
                BookId = bid,
                ExactCostReversingMandatory = true,
                ExtDocNoMandatory = true,
                ReceiptOnInvoice = true,
                AllowDirectCreditMemo = true,
                AllowDirectDebitNote = true,
                StrictPurchasePricing = false,
                UpdatedAtUtc = DateTime.UtcNow
            }
        };

        // Seed Global Dimension 1: DEPT (部门)
        var deptDim = new DimensionDef
        {
            BookId = bid,
            Code = "DEPT",
            Name = "部门",
            CodeCaption = "部门代码",
            IsGlobal1 = true,
            IsGlobal2 = false,
            Values =
            [
                new DimensionValueDef { Code = "SALES", Name = "销售部", ValueType = DimensionValueType.Standard },
                new DimensionValueDef { Code = "ADMIN", Name = "管理部", ValueType = DimensionValueType.Standard },
                new DimensionValueDef { Code = "FIN", Name = "财务部", ValueType = DimensionValueType.Standard },
                new DimensionValueDef { Code = "OPS", Name = "运营部", ValueType = DimensionValueType.Standard },
                new DimensionValueDef { Code = "PROD", Name = "生产部", ValueType = DimensionValueType.Standard }
            ]
        };
        foreach (var d in existingDepts)
        {
            if (FindDimensionValue(deptDim, d) == null)
                deptDim.Values.Add(new DimensionValueDef { Code = d.ToUpperInvariant(), Name = d, ValueType = DimensionValueType.Standard });
        }
        state.Dimensions[deptDim.Code] = deptDim;

        // Seed Global Dimension 2: PROJECT (项目)
        var projDim = new DimensionDef
        {
            BookId = bid,
            Code = "PROJECT",
            Name = "项目",
            CodeCaption = "项目代码",
            IsGlobal1 = false,
            IsGlobal2 = true,
            Values =
            [
                new DimensionValueDef { Code = "PRJ-CORE", Name = "核心产品研发", ValueType = DimensionValueType.Standard },
                new DimensionValueDef { Code = "PRJ-EXP", Name = "市场拓展项目", ValueType = DimensionValueType.Standard },
                new DimensionValueDef { Code = "PRJ-OPS", Name = "运营数字化项目", ValueType = DimensionValueType.Standard }
            ]
        };
        foreach (var p in existingProjects)
        {
            if (FindDimensionValue(projDim, p) == null)
                projDim.Values.Add(new DimensionValueDef { Code = p.ToUpperInvariant(), Name = p, ValueType = DimensionValueType.Standard });
        }
        state.Dimensions[projDim.Code] = projDim;

        // Seed base Item UOMs from existing master items
        foreach (var (id, itemNo, unit, weight) in existingItems)
        {
            state.ItemUoms.Add(new ItemUom
            {
                Id = state.NextUomId++,
                BookId = bid,
                ItemId = ItemId.From(id),
                ItemCode = itemNo,
                Code = unit.ToUpperInvariant(),
                QtyPerUnitOfMeasure = 1m,
                IsBase = true,
                Weight = weight
            });
        }

        // Seed the 6 built-in BC Role Centers
        foreach (var rc in CreateBuiltInRoleCenters())
            state.RoleCenters[rc.RoleCode] = rc;

        return state;
    }

    static List<RoleCenterProfile> CreateBuiltInRoleCenters() =>
    [
        new RoleCenterProfile
        {
            RoleCode = RoleCenterCodes.Admin,
            Title = "系统与账套管理中心",
            Subtitle = "全局配置、用户过账窗口、维度控制与审批治理",
            DefaultRoute = "/settings/bc-config",
            PinnedMenus = ["多账套管理", "BC 参数设置", "用户与权限", "维度管理", "审批流", "安全审计"],
            QuickActions =
            [
                new RoleQuickAction { Id = "gl-setup", Label = "总账与过账窗口设置", Route = "/settings/bc-config", Icon = "sliders", RequiredPermission = Permissions.SettingsManage },
                new RoleQuickAction { Id = "user-setups", Label = "用户过账窗口", Route = "/settings/bc-config?tab=users", Icon = "user-check", RequiredPermission = Permissions.SettingsManage },
                new RoleQuickAction { Id = "dimensions", Label = "维度与组合规则", Route = "/settings/bc-config?tab=dimensions", Icon = "grid", RequiredPermission = Permissions.SettingsManage },
                new RoleQuickAction { Id = "audit", Label = "安全与变更审计", Route = "/admin/audit", Icon = "shield", RequiredPermission = Permissions.AuditRead }
            ],
            Cues =
            [
                new RoleCueDef { Key = "book_members", Label = "账套成员", Route = "/admin/members", Tone = "info", Unit = "人" },
                new RoleCueDef { Key = "user_posting_setups", Label = "用户过账窗口", Route = "/settings/bc-config?tab=users", Tone = "default", Unit = "条" },
                new RoleCueDef { Key = "dimensions_count", Label = "启用维度", Route = "/settings/bc-config?tab=dimensions", Tone = "info", Unit = "个" },
                new RoleCueDef { Key = "all_pending_approvals", Label = "全账套待审批", Route = "/governance/approvals", Tone = "warning", Unit = "笔" },
                new RoleCueDef { Key = "overdue_approvals", Label = "超时审批", Route = "/governance/approvals?tab=overdue", Tone = "danger", Unit = "笔" },
                new RoleCueDef { Key = "closed_months", Label = "已关账月份", Route = "/gl/periods", Tone = "success", Unit = "月" }
            ]
        },
        new RoleCenterProfile
        {
            RoleCode = RoleCenterCodes.Accountant,
            Title = "会计主管工作台",
            Subtitle = "总账过账、往来核销、税务申报、银行对账与期末结账",
            DefaultRoute = "/gl/documents",
            PinnedMenus = ["科目表", "凭证与单据", "应收/应付", "银行对账", "增值税申报", "财务报表"],
            QuickActions =
            [
                new RoleQuickAction { Id = "new-journal", Label = "录入普通凭证", Route = "/gl/journal/new", Icon = "file-plus", RequiredPermission = Permissions.GlPost },
                new RoleQuickAction { Id = "bank-rec", Label = "银行余额调节表", Route = "/banking/reconciliation", Icon = "landmark", RequiredPermission = Permissions.BankReconcile },
                new RoleQuickAction { Id = "vat-return", Label = "增值税申报", Route = "/tax/returns", Icon = "receipt", RequiredPermission = Permissions.TaxReturn },
                new RoleQuickAction { Id = "adjust-cost", Label = "调整存货成本", Route = "/inventory/costing", Icon = "calculator", RequiredPermission = Permissions.InventoryCost }
            ],
            Cues =
            [
                new RoleCueDef { Key = "unposted_drafts", Label = "未过账草稿单据", Route = "/gl/documents?posted=false", Tone = "warning", Unit = "笔" },
                new RoleCueDef { Key = "pending_approvals_me", Label = "待我审批", Route = "/governance/approvals?tab=pending", Tone = "warning", Unit = "笔" },
                new RoleCueDef { Key = "open_vat_returns", Label = "待提交税务申报", Route = "/tax/returns", Tone = "info", Unit = "期" },
                new RoleCueDef { Key = "unposted_bank_recs", Label = "待过账银行对账", Route = "/banking/reconciliation", Tone = "info", Unit = "张" },
                new RoleCueDef { Key = "overdue_ar", Label = "逾期应收发票", Route = "/ar/ledger?overdue=true", Tone = "danger", Unit = "笔" },
                new RoleCueDef { Key = "overdue_ap", Label = "逾期应付账单", Route = "/ap/ledger?overdue=true", Tone = "danger", Unit = "笔" }
            ]
        },
        new RoleCenterProfile
        {
            RoleCode = RoleCenterCodes.SalesClerk,
            Title = "销售订单处理中心",
            Subtitle = "客户报价、销售订单发货、开票与逾期应收跟进",
            DefaultRoute = "/trade/sales-orders",
            PinnedMenus = ["销售订单", "客户档案", "销售开票", "发货待开票(SNI)", "应收账龄"],
            QuickActions =
            [
                new RoleQuickAction { Id = "new-so", Label = "新建销售订单", Route = "/trade/sales-orders/new", Icon = "shopping-cart", RequiredPermission = Permissions.TradeWrite },
                new RoleQuickAction { Id = "new-si", Label = "直接销售开票", Route = "/ar/invoices/new", Icon = "file-text", RequiredPermission = Permissions.ArWrite },
                new RoleQuickAction { Id = "new-cust", Label = "维护客户卡片", Route = "/ar/customers", Icon = "users", RequiredPermission = Permissions.ArWrite },
                new RoleQuickAction { Id = "price-quote", Label = "阶梯价询价", Route = "/trade/pricing", Icon = "tag", RequiredPermission = Permissions.TradeRead }
            ],
            Cues =
            [
                new RoleCueDef { Key = "open_sales_orders", Label = "未完成销售订单", Route = "/trade/sales-orders?status=open", Tone = "info", Unit = "单" },
                new RoleCueDef { Key = "sni_lines", Label = "已发货未开票 (SNI)", Route = "/trade/sales-orders?filter=sni", Tone = "warning", Unit = "行" },
                new RoleCueDef { Key = "overdue_ar", Label = "客户逾期应收", Route = "/ar/ledger?overdue=true", Tone = "danger", Unit = "笔" },
                new RoleCueDef { Key = "unposted_returns", Label = "未过账退货/贷项", Route = "/gl/documents?kind=credit-memo", Tone = "warning", Unit = "笔" },
                new RoleCueDef { Key = "pending_approvals_me", Label = "待我审批", Route = "/governance/approvals?tab=pending", Tone = "default", Unit = "笔" }
            ]
        },
        new RoleCenterProfile
        {
            RoleCode = RoleCenterCodes.PurchasingAgent,
            Title = "采购与应付工作台",
            Subtitle = "采购请购、采购订单收货、暂估核票(RNI)与供应商结算",
            DefaultRoute = "/trade/purchase-orders",
            PinnedMenus = ["采购订单", "采购请购", "供应商档案", "收货待开票(RNI)", "应付账龄"],
            QuickActions =
            [
                new RoleQuickAction { Id = "new-po", Label = "新建采购订单", Route = "/trade/purchase-orders/new", Icon = "shopping-bag", RequiredPermission = Permissions.TradeWrite },
                new RoleQuickAction { Id = "new-req", Label = "新建采购请购单", Route = "/trade/requisitions/new", Icon = "clipboard-list", RequiredPermission = Permissions.TradeWrite },
                new RoleQuickAction { Id = "new-pi", Label = "录入采购发票", Route = "/ap/invoices/new", Icon = "file-text", RequiredPermission = Permissions.ApWrite },
                new RoleQuickAction { Id = "vendors", Label = "供应商主数据", Route = "/ap/vendors", Icon = "truck", RequiredPermission = Permissions.ApRead }
            ],
            Cues =
            [
                new RoleCueDef { Key = "open_purchase_orders", Label = "未完成采购订单", Route = "/trade/purchase-orders?status=open", Tone = "info", Unit = "单" },
                new RoleCueDef { Key = "rni_lines", Label = "已收货未开票 (RNI)", Route = "/trade/purchase-orders?filter=rni", Tone = "warning", Unit = "行" },
                new RoleCueDef { Key = "overdue_ap", Label = "逾期应付账单", Route = "/ap/ledger?overdue=true", Tone = "danger", Unit = "笔" },
                new RoleCueDef { Key = "unposted_returns", Label = "未过账退货/贷项", Route = "/gl/documents?kind=credit-memo", Tone = "warning", Unit = "笔" },
                new RoleCueDef { Key = "pending_approvals_me", Label = "待我审批", Route = "/governance/approvals?tab=pending", Tone = "default", Unit = "笔" }
            ]
        },
        new RoleCenterProfile
        {
            RoleCode = RoleCenterCodes.WarehouseManager,
            Title = "仓储与物流主管工作台",
            Subtitle = "入库上架、拣货发货、库位调拨、多计量单位与变体管理",
            DefaultRoute = "/wms/activities",
            PinnedMenus = ["仓库作业(上架/拣货)", "调拨单", "库位库存", "商品与变体", "多计量单位"],
            QuickActions =
            [
                new RoleQuickAction { Id = "wms-act", Label = "仓库上架/拣货作业", Route = "/wms/activities", Icon = "package", RequiredPermission = Permissions.InventoryWrite },
                new RoleQuickAction { Id = "transfer", Label = "两步仓库调拨单", Route = "/wms/transfers", Icon = "repeat", RequiredPermission = Permissions.InventoryWrite },
                new RoleQuickAction { Id = "uoms", Label = "商品多计量单位", Route = "/settings/bc-config?tab=uoms", Icon = "ruler", RequiredPermission = Permissions.InventoryRead },
                new RoleQuickAction { Id = "variants", Label = "商品变体管理", Route = "/settings/bc-config?tab=variants", Icon = "layers", RequiredPermission = Permissions.InventoryRead }
            ],
            Cues =
            [
                new RoleCueDef { Key = "to_receive_orders", Label = "待收货采购单", Route = "/trade/purchase-orders?status=open", Tone = "info", Unit = "单" },
                new RoleCueDef { Key = "to_ship_orders", Label = "待发货销售单", Route = "/trade/sales-orders?status=open", Tone = "warning", Unit = "单" },
                new RoleCueDef { Key = "rni_lines", Label = "已收未票 (RNI)", Route = "/trade/purchase-orders?filter=rni", Tone = "default", Unit = "行" },
                new RoleCueDef { Key = "sni_lines", Label = "已发未票 (SNI)", Route = "/trade/sales-orders?filter=sni", Tone = "default", Unit = "行" },
                new RoleCueDef { Key = "total_items", Label = "商品档案总数", Route = "/inventory/items", Tone = "success", Unit = "种" },
                new RoleCueDef { Key = "blocked_items", Label = "冻结商品数", Route = "/inventory/items?blocked=true", Tone = "danger", Unit = "种" }
            ]
        },
        new RoleCenterProfile
        {
            RoleCode = RoleCenterCodes.CFO,
            Title = "CFO 财务洞察中心",
            Subtitle = "现金头寸、应收应付风险、大额审批与经营报表总览",
            DefaultRoute = "/reports/financial",
            PinnedMenus = ["财务报表", "资金现金流", "应收账龄", "应付账龄", "审批中心", "税务概览"],
            QuickActions =
            [
                new RoleQuickAction { Id = "fin-reports", Label = "利润表 / 资产负债表", Route = "/reports/financial", Icon = "bar-chart", RequiredPermission = Permissions.ReportsRead },
                new RoleQuickAction { Id = "approvals", Label = "审批待办中心", Route = "/governance/approvals?tab=pending", Icon = "check-circle", RequiredPermission = Permissions.BooksRead },
                new RoleQuickAction { Id = "cash", Label = "银行账户资金", Route = "/banking/accounts", Icon = "wallet", RequiredPermission = Permissions.BankRead },
                new RoleQuickAction { Id = "trial-balance", Label = "试算平衡表", Route = "/reports/trial-balance", Icon = "scale", RequiredPermission = Permissions.ReportsRead }
            ],
            Cues =
            [
                new RoleCueDef { Key = "cash_balance", Label = "银行资金余额", Route = "/banking/accounts", Tone = "success", Unit = "元" },
                new RoleCueDef { Key = "open_ar_balance", Label = "未结应收总额", Route = "/ar/ledger", Tone = "info", Unit = "元" },
                new RoleCueDef { Key = "open_ap_balance", Label = "未结应付总额", Route = "/ap/ledger", Tone = "warning", Unit = "元" },
                new RoleCueDef { Key = "overdue_ar", Label = "逾期应收风险", Route = "/ar/ledger?overdue=true", Tone = "danger", Unit = "笔" },
                new RoleCueDef { Key = "pending_approvals_me", Label = "待我批准单据", Route = "/governance/approvals?tab=pending", Tone = "warning", Unit = "笔" },
                new RoleCueDef { Key = "overdue_approvals", Label = "全账套超时审批", Route = "/governance/approvals?tab=overdue", Tone = "danger", Unit = "笔" }
            ]
        }
    ];

    static void HydrateCue(RoleCueDef cue, LiveBookMetrics m)
    {
        switch (cue.Key)
        {
            case "open_sales_orders":
                cue.Count = m.OpenSalesOrders;
                cue.Amount = m.OpenSalesAmount;
                cue.Description = $"未开票金额 {m.OpenSalesAmount:N2}";
                break;
            case "open_purchase_orders":
                cue.Count = m.OpenPurchaseOrders;
                cue.Amount = m.OpenPurchaseAmount;
                cue.Description = $"未开票金额 {m.OpenPurchaseAmount:N2}";
                break;
            case "rni_lines":
                cue.Count = m.RniCount;
                cue.Amount = m.RniAmount;
                cue.Description = $"暂估金额 {m.RniAmount:N2}";
                break;
            case "sni_lines":
                cue.Count = m.SniCount;
                cue.Amount = m.SniAmount;
                cue.Description = $"待开票金额 {m.SniAmount:N2}";
                break;
            case "overdue_ar":
                cue.Count = m.OverdueArCount;
                cue.Amount = m.OverdueArAmount;
                cue.Description = $"逾期本位币金额 {m.OverdueArAmount:N2}";
                break;
            case "overdue_ap":
                cue.Count = m.OverdueApCount;
                cue.Amount = m.OverdueApAmount;
                cue.Description = $"逾期本位币金额 {m.OverdueApAmount:N2}";
                break;
            case "open_ar_balance":
                cue.Count = m.OverdueArCount;
                cue.Amount = m.OpenArAmount;
                cue.Description = $"当前未结应收 {m.OpenArAmount:N2}（其中逾期 {m.OverdueArCount} 笔）";
                break;
            case "open_ap_balance":
                cue.Count = m.OverdueApCount;
                cue.Amount = m.OpenApAmount;
                cue.Description = $"当前未结应付 {m.OpenApAmount:N2}（其中逾期 {m.OverdueApCount} 笔）";
                break;
            case "cash_balance":
                cue.Count = 0;
                cue.Amount = m.CashBalance;
                cue.Description = $"各银行账户折合本位币余额 {m.CashBalance:N2}";
                break;
            case "unposted_drafts":
                cue.Count = m.UnpostedDrafts;
                cue.Description = "尚未过账的凭证与业务草稿";
                break;
            case "unposted_returns":
                cue.Count = m.UnpostedReturns;
                cue.Description = "尚未过账的销售/采购贷项退货单";
                break;
            case "open_vat_returns":
                cue.Count = m.OpenVatReturns;
                cue.Description = "处于未结或已发布状态的增值税申报表";
                break;
            case "unposted_bank_recs":
                cue.Count = m.UnpostedBankRecs;
                cue.Description = "尚未过账的银行余额调节表";
                break;
            case "pending_approvals_me":
                cue.Count = m.PendingApprovalsForMe;
                cue.Description = "需要当前用户处理的审批申请";
                break;
            case "all_pending_approvals":
                cue.Count = m.AllPendingApprovals;
                cue.Description = "账套内全部审批中申请";
                break;
            case "overdue_approvals":
                cue.Count = m.OverdueApprovals;
                cue.Description = "已超过 SLA 截止时间的待审批步骤";
                break;
            case "to_receive_orders":
                cue.Count = m.ToReceiveOrders;
                cue.Description = "存在未收货余额的采购订单";
                break;
            case "to_ship_orders":
                cue.Count = m.ToShipOrders;
                cue.Description = "存在未发货余额的销售订单";
                break;
            case "total_items":
                cue.Count = m.TotalItems;
                cue.Description = "账套商品主数据总数";
                break;
            case "blocked_items":
                cue.Count = m.BlockedItems;
                cue.Description = "全部冻结或禁止销售/采购的商品数";
                break;
            case "closed_months":
                cue.Count = m.ClosedMonths;
                cue.Description = "已执行关账锁定的会计月份";
                break;
            case "book_members":
                cue.Count = m.BookMembers;
                cue.Description = "拥有当前账套访问权限的成员";
                break;
            case "user_posting_setups":
                cue.Count = m.UserPostingSetups;
                cue.Description = "已配置独立过账时间窗口的用户数";
                break;
            case "dimensions_count":
                cue.Count = m.DimensionsCount;
                cue.Description = "已定义的核算维度数";
                break;
        }
    }

    static string ResolveRoleCenterCode(string? overrideRole, string assignedBookRole, bool isSuperAdmin)
    {
        if (!string.IsNullOrWhiteSpace(overrideRole))
        {
            var matched = MatchRoleCenterAlias(overrideRole.Trim());
            if (matched != null) return matched;
            throw new ValidationDomainException(
                $"无效的角色中心代码：{overrideRole}（可选：{string.Join(" / ", RoleCenterCodes.All)}）");
        }

        var fromAssigned = MatchRoleCenterAlias(assignedBookRole);
        if (fromAssigned != null) return fromAssigned;
        return isSuperAdmin ? RoleCenterCodes.Admin : RoleCenterCodes.Accountant;
    }

    static string? MatchRoleCenterAlias(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "admin" or "owner" or "superadmin" => RoleCenterCodes.Admin,
        "accountant" => RoleCenterCodes.Accountant,
        "salesclerk" or "sales" => RoleCenterCodes.SalesClerk,
        "purchasingagent" or "purchase" or "purchasing" => RoleCenterCodes.PurchasingAgent,
        "warehousemanager" or "warehouse" or "wms" => RoleCenterCodes.WarehouseManager,
        "cfo" or "viewer" or "executive" => RoleCenterCodes.CFO,
        _ => null
    };

    static int RoleCenterSortOrder(string code) => code switch
    {
        RoleCenterCodes.Admin => 1,
        RoleCenterCodes.Accountant => 2,
        RoleCenterCodes.SalesClerk => 3,
        RoleCenterCodes.PurchasingAgent => 4,
        RoleCenterCodes.WarehouseManager => 5,
        RoleCenterCodes.CFO => 6,
        _ => 99
    };

    void RequireSettingsOrInventoryRead(int userId, int bookId)
    {
        access.RequireActiveUser(userId);
        if (access.HasPermission(userId, bookId, Permissions.SettingsRead)
            || access.HasPermission(userId, bookId, Permissions.InventoryRead))
            return;
        access.RequirePermission(userId, bookId, Permissions.SettingsRead);
    }

    void RequireSettingsOrInventoryWrite(int userId, int bookId)
    {
        access.RequireActiveUser(userId);
        if (access.HasPermission(userId, bookId, Permissions.SettingsManage)
            || access.HasPermission(userId, bookId, Permissions.InventoryWrite))
            return;
        access.RequirePermission(userId, bookId, Permissions.SettingsManage);
    }

    string? ResolveCanonicalItemCodeOrRaw(int bookId, string? itemCode)
    {
        if (string.IsNullOrWhiteSpace(itemCode)) return null;
        var (_, canonical) = ResolveItemIdentity(bookId, itemCode.Trim());
        return canonical;
    }

    (ItemId ItemId, string CanonicalCode) ResolveItemIdentity(int bookId, string rawItemCode)
    {
        var (itemId, canonicalCode, _) = ResolveItemIdentityWithBaseUnit(bookId, rawItemCode);
        return (itemId, canonicalCode);
    }

    (ItemId ItemId, string CanonicalCode, string? BaseUnit) ResolveItemIdentityWithBaseUnit(int bookId, string rawItemCode)
    {
        var gl = books.GetLiveBook(bookId);
        lock (gl)
        {
            var found = FindItemInBook(gl.M, rawItemCode);
            if (found == null)
                return (ItemId.None, rawItemCode.Trim(), null);

            var canonical = string.IsNullOrWhiteSpace(found.No) ? found.Name : found.No;
            var baseUnit = string.IsNullOrWhiteSpace(found.Unit) ? null : found.Unit.Trim().ToUpperInvariant();
            return (ItemId.From(found.Id), canonical, baseUnit);
        }
    }

    static Item? FindItemInBook(BcMaster m, string key) =>
        m.Items.FirstOrDefault(i => i.No.Equals(key, StringComparison.OrdinalIgnoreCase))
        ?? m.Items.FirstOrDefault(i => i.Name.Equals(key, StringComparison.OrdinalIgnoreCase));

    static Contact? FindContactInBook(BcMaster m, string key) =>
        m.Contacts.FirstOrDefault(c => c.Code.Equals(key, StringComparison.OrdinalIgnoreCase))
        ?? m.Contacts.FirstOrDefault(c => c.Name.Equals(key, StringComparison.OrdinalIgnoreCase));

    static DimensionValueDef? FindDimensionValue(DimensionDef dim, string codeOrName) =>
        dim.Values.FirstOrDefault(v => v.Code.Equals(codeOrName, StringComparison.OrdinalIgnoreCase))
        ?? dim.Values.FirstOrDefault(v => v.Name.Equals(codeOrName, StringComparison.OrdinalIgnoreCase));

    static bool RuleAppliesToEntity(
        DefaultDimensionRule rule,
        string? accountCode,
        Account? resolvedAccount,
        string? contactCode,
        Contact? resolvedContact,
        string? itemCode,
        Item? resolvedItem,
        string? bankCode,
        BankAccount? resolvedBank) => rule.EntityType switch
    {
        DefaultDimEntityType.Account =>
            !string.IsNullOrWhiteSpace(accountCode)
            && (rule.EntityCode.Equals(accountCode.Trim(), StringComparison.OrdinalIgnoreCase)
                || (resolvedAccount != null
                    && (rule.AccountId == AccountId.From(resolvedAccount.Id)
                        || rule.EntityCode.Equals(resolvedAccount.Code, StringComparison.OrdinalIgnoreCase)))),

        DefaultDimEntityType.Item =>
            !string.IsNullOrWhiteSpace(itemCode)
            && (rule.EntityCode.Equals(itemCode.Trim(), StringComparison.OrdinalIgnoreCase)
                || (resolvedItem != null
                    && (rule.ItemId == ItemId.From(resolvedItem.Id)
                        || rule.EntityCode.Equals(resolvedItem.No, StringComparison.OrdinalIgnoreCase)
                        || rule.EntityCode.Equals(resolvedItem.Name, StringComparison.OrdinalIgnoreCase)))),

        DefaultDimEntityType.Customer =>
            !string.IsNullOrWhiteSpace(contactCode)
            && (resolvedContact == null || resolvedContact.IsCustomer)
            && (rule.EntityCode.Equals(contactCode.Trim(), StringComparison.OrdinalIgnoreCase)
                || (resolvedContact != null
                    && (rule.ContactId == ContactId.From(resolvedContact.Id)
                        || rule.EntityCode.Equals(resolvedContact.Code, StringComparison.OrdinalIgnoreCase)
                        || rule.EntityCode.Equals(resolvedContact.Name, StringComparison.OrdinalIgnoreCase)))),

        DefaultDimEntityType.Vendor =>
            !string.IsNullOrWhiteSpace(contactCode)
            && (resolvedContact == null || resolvedContact.IsVendor)
            && (rule.EntityCode.Equals(contactCode.Trim(), StringComparison.OrdinalIgnoreCase)
                || (resolvedContact != null
                    && (rule.ContactId == ContactId.From(resolvedContact.Id)
                        || rule.EntityCode.Equals(resolvedContact.Code, StringComparison.OrdinalIgnoreCase)
                        || rule.EntityCode.Equals(resolvedContact.Name, StringComparison.OrdinalIgnoreCase)))),

        DefaultDimEntityType.Bank =>
            !string.IsNullOrWhiteSpace(bankCode)
            && (rule.EntityCode.Equals(bankCode.Trim(), StringComparison.OrdinalIgnoreCase)
                || (resolvedBank != null
                    && (rule.BankAccountId == BankAccountId.From(resolvedBank.Id)
                        || rule.EntityCode.Equals(resolvedBank.Code, StringComparison.OrdinalIgnoreCase)))),

        _ => false
    };

    static string EntityTypeLabel(DefaultDimEntityType t) => t switch
    {
        DefaultDimEntityType.Account => "总账科目",
        DefaultDimEntityType.Item => "商品",
        DefaultDimEntityType.Customer => "客户",
        DefaultDimEntityType.Vendor => "供应商",
        DefaultDimEntityType.Bank => "银行账户",
        _ => "实体"
    };

    static string NormalizeRequired(string? value, string label)
    {
        var v = value?.Trim() ?? "";
        if (v.Length == 0)
            throw new ValidationDomainException($"{label}不能为空");
        return v;
    }

    static string NormalizeCode(string? value, string label) =>
        NormalizeRequired(value, label).ToUpperInvariant();

    sealed class BookBcConfigState
    {
        public object Sync { get; } = new();
        public GlSetup GlSetup { get; set; } = new();
        public SalesReceivablesSetup SalesSetup { get; set; } = new();
        public PurchasesPayablesSetup PurchaseSetup { get; set; } = new();
        public Dictionary<UserId, UserPostingSetup> UserSetups { get; } = [];
        public Dictionary<string, DimensionDef> Dimensions { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<DefaultDimensionRule> DefaultDimensions { get; } = [];
        public List<DimensionCombinationRule> DimensionCombinations { get; } = [];
        public List<ItemUom> ItemUoms { get; } = [];
        public List<ItemVariant> ItemVariants { get; } = [];
        public Dictionary<string, RoleCenterProfile> RoleCenters { get; } = new(StringComparer.OrdinalIgnoreCase);
        public int NextDefaultDimId { get; set; } = 1;
        public int NextCombinationId { get; set; } = 1;
        public int NextUomId { get; set; } = 1;
        public int NextVariantId { get; set; } = 1;
    }

    sealed record LiveBookMetrics(
        int OpenSalesOrders,
        decimal OpenSalesAmount,
        int OpenPurchaseOrders,
        decimal OpenPurchaseAmount,
        int RniCount,
        decimal RniAmount,
        int SniCount,
        decimal SniAmount,
        int OverdueArCount,
        decimal OverdueArAmount,
        decimal OpenArAmount,
        int OverdueApCount,
        decimal OverdueApAmount,
        decimal OpenApAmount,
        int UnpostedDrafts,
        int UnpostedReturns,
        int OpenVatReturns,
        int UnpostedBankRecs,
        decimal CashBalance,
        int ToShipOrders,
        int ToReceiveOrders,
        int TotalItems,
        int BlockedItems,
        int ClosedMonths,
        int BookMembers,
        int UserPostingSetups,
        int DimensionsCount,
        int PendingApprovalsForMe,
        int AllPendingApprovals,
        int OverdueApprovals);
}
