using System.Collections.Concurrent;
using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Approval;
using Ledgerline.Domain.BcConfig;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Abstractions.BookStore;
using Ledgerline.Domain.Abstractions.ManagementStore;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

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
    VatRoundingType? VatRoundingType = null,
    VatRoundingType? InvRoundingType = null);

public sealed record UpdateSalesSetupReq(
    bool? ExactCostReversingMandatory = null,
    bool? CreditLimitWarning = null,
    bool? BlockOverCreditLimit = null,
    bool? InvoiceRounding = null,
    bool? DefaultShipmentOnInvoice = null,
    bool? AllowDirectCreditMemo = null,
    bool? AllowDirectDebitNote = null,
    bool? CopyCommentsToInvoice = null,
    bool? OverdueWarning = null,
    bool? StockoutWarning = null,
    bool? ReturnReceiptOnCreditMemo = null,
    bool? ExtDocNoMandatory = null,
    bool? CheckPrepmtWhenPosting = null,
    DefaultQtyMode? DefaultQtyToShip = null);

public sealed record UpdatePurchaseSetupReq(
    bool? ExactCostReversingMandatory = null,
    bool? ExtDocNoMandatory = null,
    bool? ReceiptOnInvoice = null,
    bool? AllowDirectCreditMemo = null,
    bool? AllowDirectDebitNote = null,
    bool? StrictPurchasePricing = null,
    bool? InvoiceRounding = null,
    bool? ReturnShipmentOnCreditMemo = null,
    bool? CopyCommentsToInvoice = null,
    bool? CheckPrepmtWhenPosting = null,
    DefaultQtyMode? DefaultQtyToReceive = null);

public sealed record UpsertUserPostingSetupReq(
    UserId UserId,
    DateTime? AllowPostingFrom = null,
    DateTime? AllowPostingTo = null,
    bool RegisterTime = false,
    string? SalesRespCenter = null,
    string? PurchaseRespCenter = null,
    string? Notes = null);

/// One item of the dimension picker: Dimension = DEPT / PROJECT, the dimension value code and name.
public sealed record DimChoiceView(string Dimension, string Code, string Name);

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

/// Credit limit check: Balance + Amount = Total (LCY) against CreditLimit (0 = no limit); Warn / Block per Sales Setup;
/// Overdue = open invoices past due, OverdueWarn when the overdue balance warning is on.
public sealed record CreditCheckResult(
    string Customer,
    decimal CreditLimit,
    decimal Balance,
    decimal Amount,
    decimal Total,
    bool Over,
    bool Warn,
    bool Block,
    decimal Overdue,
    bool OverdueWarn);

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
/// Methods that read and write per caller all go through BookCommandExecutor (permissions, this book's lock, saving, audit).
/// The unified entry itself needs the pre-posting checks and the user posting period here, so the entry is fetched lazily (Lazy), so they do not wait for each other to be constructed.
public sealed class BcConfigService(
    MultiBookManager books,
    AccessControlService access,
    ApprovalService approvals,
    IMembershipStore memberships,
    IRoleStore roles,
    Lazy<BookCommandExecutor> lazyExec,
    IBcConfigStore? bcStore = null) : IUserPostingWindowProvider, IBookPrePostValidator
{
    /// Each book's setup (user posting window, dimensions and rules, units of measure, variants): a working copy in memory, written to the store immediately when changed.
    readonly ConcurrentDictionary<BookId, BookBcConfigState> _states = new();
    /// The setup store: in memory by default; in postgres mode it switches to tables of the book database (read back from the tables after a restart).
    readonly IBcConfigStore _bc = bcStore ?? throw new ArgumentNullException(nameof(bcStore));
    int _bcSubscribed;

    BookCommandExecutor exec => lazyExec.Value;

    static ApprovalRequirement NoPosting => L.Cached<ApprovalRequirement>(() => ApprovalRequirement.Exempt(L.T("Changes settings only; nothing is posted")));

    // ============================================================
    // IUserPostingWindowProvider
    // ============================================================

    /// Supplies per-user posting date windows to BookCommandExecutor without creating circular dependencies.
    public (DateTime? AllowFrom, DateTime? AllowTo)? GetWindow(int bookId, int userId)
    {
        if (bookId <= 0 || userId <= 0) return null;
        if (PeekState(bookId) is not { } state) return null;

        lock (state.Sync)
        {
            if (!state.UserSetups.TryGetValue(UserId.From(userId), out var setup))
                return null;
            if (setup.AllowPostingFrom == null && setup.AllowPostingTo == null)
                return null;
            return (setup.AllowPostingFrom, setup.AllowPostingTo);
        }
    }

    /// User setup - registration time for this user in this book.
    public bool RegisterTime(int bookId, int userId)
    {
        if (bookId <= 0 || userId <= 0) return false;
        if (PeekState(bookId) is not { } state) return false;
        lock (state.Sync) return state.UserSetups.TryGetValue(UserId.From(userId), out var s) && s.RegisterTime;
    }

    // ============================================================
    // IBookPrePostValidator
    // ============================================================

    /// Validates BC Purchase/Sales setup flags, Item Variants, and Dimension Combination / Default rules before any GlBook.Post writes entries.
    public void ValidateBeforePost(int bookId, GlBook gl, GlDoc doc)
    {
        if (bookId <= 0) return;
        if (PeekState(bookId) is not { } state) return;

        // The setup switches (G/L / Sales / Purchases / Inventory setup) are checked by GlBook itself; here only what this service keeps:
        // dimensions and their rules, and item variants.
        bool hasDimRules;
        bool hasVariants;
        List<(string Dim, string? Value, string? Name)> blockedDims;
        lock (state.Sync)
        {
            hasDimRules = state.DimensionCombinations.Count > 0 || state.DefaultDimensions.Count > 0;
            hasVariants = state.ItemVariants.Count > 0;
            // Value null = the whole dimension is blocked; a value matches by code or by name (as FindDimensionValue does).
            blockedDims = state.Dimensions.Values.Where(x => x.Blocked).Select(x => (x.Code, (string?)null, (string?)null))
                .Concat(state.Dimensions.Values.SelectMany(x => x.Values.Where(v => v.Blocked).Select(v => (x.Code, (string?)v.Code, (string?)v.Name))))
                .ToList();
        }

        // Variant required (Inventory setup): a stock line of an item that has variants names one.
        if (hasVariants && gl.M.InvSetup.VariantMandatoryIfExists)
        {
            foreach (var l in doc.Lines)
            {
                if (l.ItemId == 0 || l.ChargeNo != null || !string.IsNullOrWhiteSpace(l.VariantCode)) continue;
                var item = gl.M.ItemById(l.ItemId);
                if (item == null || item.Type != ItemType.Inventory) continue;
                bool has;
                lock (state.Sync) has = state.ItemVariants.Any(v => !v.Blocked && (v.ItemId.Value == item.Id || v.ItemCode.Equals(item.No, StringComparison.OrdinalIgnoreCase)));
                if (has) throw new ValidationDomainException(L.T("Inventory setup has \"Variant required when item has variants\" on: {0} has variants; select one before posting", item.Name));
            }
        }

        // Blocked dimensions / dimension values: on every posting, also in a book with no dimension rules.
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
                        ? L.T("Dimension \"{0}\" is blocked and cannot be used in posting", hit.Dim)
                        : L.T("Dimension value \"{1} ({2})\" of dimension \"{0}\" is blocked and cannot be used in posting", hit.Dim, hit.Value, hit.Name));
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
                    if (item != null) ValidateVariant(gl, bookId, item.No, l.VariantCode);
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
                ValidateDimensions(gl, bookId, dims, accCode, contactCode, itemCode, l.BankCode);
            }
        }
    }

    /// Credit limit check for a customer and an amount about to be invoiced (LCY): balance now + amount against the card's credit limit,
    /// and the overdue balance on the date. Warn / Block / OverdueWarn say what Sales Setup does with it; a credit limit of 0 means no limit.
    public static CreditCheckResult CreditCheck(GlBook gl, Contact c, decimal amountLcy, DateTime asOf)
    {
        var s = gl.M.SalesSetup;
        var balance = gl.BalanceLcy(CvSide.Customer, c.Id);
        var total = balance + amountLcy;
        var over = c.CreditLimit > 0 && total > c.CreditLimit;
        var overdue = gl.OverdueLcy(c.Id, asOf);
        return new CreditCheckResult(c.Name, c.CreditLimit, balance, amountLcy, total, over, over && s.CreditLimitWarning, over && s.BlockOverCreditLimit,
            overdue, overdue > 0 && s.OverdueWarning);
    }

    // ============================================================
    // 1. G/L, Sales & Receivables, Purchases & Payables Setups
    // ============================================================

    /// One setting changed on a setup page: set it and write the book's change log (only when it really changes).
    static void Put<T>(BcMaster m, string table, string field, T? value, Func<T> get, Action<T> set) where T : struct
    {
        if (value is not { } v || EqualityComparer<T>.Default.Equals(get(), v)) return;
        m.Log(table, table, field, Show(get()), Show(v));
        set(v);
    }

    static string Show<T>(T v) => v switch
    {
        bool b => b ? L.T("Yes") : L.T("No"),
        VatRoundingType t => t.Text(),
        DefaultQtyMode q => q == DefaultQtyMode.Blank ? L.T("Blank") : L.T("Remaining quantity"),
        _ => v?.ToString() ?? ""
    };

    /// G/L setup as the page shows it: the book's GlSetup, with the posting window and the LCY read from where they live.
    static GlSetup GlSetupOf(GlBook gl, int bookId)
    {
        var s = gl.M.GlSetup.Clone();
        s.BookId = BookId.From(bookId);
        s.AllowPostingFrom = gl.AllowFrom;
        s.AllowPostingTo = gl.AllowTo;
        s.LocalCurrencyCode = gl.M.Company.Currency;
        return s;
    }

    public GlSetup GetGlSetup(Caller caller) =>
        exec.Read(caller, Permissions.SettingsRead, gl => GlSetupOf(gl, caller.BookId));

    public GlSetup UpdateGlSetup(Caller caller, UpdateGlSetupReq req) =>
        exec.Write(caller, Permissions.SettingsManage, NoPosting, AuditAction.BcConfigGlSetupUpdated, gl =>
    {
        if (req.InvoiceRoundingPrecision is { } prec && prec <= 0m)
            throw new ValidationDomainException(L.T("The invoice rounding precision (InvoiceRoundingPrecision) must be greater than 0"));

        {
            var m = gl.M;
            var s = m.GlSetup;
            var T = L.T("General ledger setup");
            var nextFrom = req.AllowPostingFrom?.Date ?? gl.AllowFrom;
            var nextTo = req.AllowPostingTo?.Date ?? gl.AllowTo;
            if (nextFrom > nextTo)
                throw new ValidationDomainException(L.T("The allowed posting start date ({0:yyyy-MM-dd}) cannot be later than the end date ({1:yyyy-MM-dd})", nextFrom, nextTo));

            // The local currency is the company information's currency: it can change only while the book has no entries.
            if (!string.IsNullOrWhiteSpace(req.LocalCurrencyCode))
            {
                var lcy = req.LocalCurrencyCode.Trim().ToUpperInvariant();
                if (lcy != m.Company.Currency)
                {
                    if (gl.Entries.Count > 0)
                        throw new ValidationDomainException(L.T("The book already has entries; the local currency {0} cannot be changed to {1}", m.Company.Currency, lcy));
                    m.Log(L.T("Company information"), L.T("Company information"), L.T("Local currency"), m.Company.Currency, lcy);
                    m.Company.Currency = lcy;
                }
            }

            Put(m, T, L.T("Registration time"), req.RegisterTime, () => s.RegisterTime, v => s.RegisterTime = v);
            Put(m, T, L.T("Check account usage"), req.CheckGlAccountUsage, () => s.CheckGlAccountUsage, v => s.CheckGlAccountUsage = v);
            Put(m, T, L.T("Invoice rounding precision"), req.InvoiceRoundingPrecision, () => s.InvoiceRoundingPrecision, v => s.InvoiceRoundingPrecision = v);
            Put(m, T, L.T("Invoice rounding method"), req.InvRoundingType, () => s.InvRoundingType, v => s.InvRoundingType = v);
            Put(m, T, L.T("Allow unrealized VAT"), req.UnrealizedVatEnabled, () => s.UnrealizedVatEnabled, v => s.UnrealizedVatEnabled = v);
            Put(m, T, L.T("VAT rounding method"), req.VatRoundingType, () => s.VatRoundingType, v => s.VatRoundingType = v);
            s.UpdatedAtUtc = DateTime.UtcNow;
            if (req.AllowPostingFrom.HasValue || req.AllowPostingTo.HasValue)
                GlOps.SetPeriod(gl, new PeriodReq(req.AllowPostingFrom?.Date, req.AllowPostingTo?.Date));
            return GlSetupOf(gl, caller.BookId);
        }
    }, s => L.T("Allowed posting {0:yyyy-MM-dd} ~ {1:yyyy-MM-dd}, rounding precision {2}, VAT rounding {3}", s.AllowPostingFrom, s.AllowPostingTo, s.InvoiceRoundingPrecision, s.VatRoundingType));

    public SalesReceivablesSetup GetSalesSetup(Caller caller) =>
        exec.Read(caller, Permissions.SettingsRead, gl =>
        {
            var s = gl.M.SalesSetup.Clone();
            s.BookId = BookId.From(caller.BookId);
            return s;
        });

    public SalesReceivablesSetup UpdateSalesSetup(Caller caller, UpdateSalesSetupReq req) =>
        exec.Write(caller, Permissions.SettingsManage, NoPosting, AuditAction.BcConfigSalesSetupUpdated, gl =>
    {
        {
            var m = gl.M;
            var s = m.SalesSetup;
            var T = L.T("Sales & receivables setup");
            Put(m, T, L.T("Force exact cost reversal"), req.ExactCostReversingMandatory, () => s.ExactCostReversingMandatory, v => s.ExactCostReversingMandatory = v);
            Put(m, T, L.T("Credit limit warning"), req.CreditLimitWarning, () => s.CreditLimitWarning, v => s.CreditLimitWarning = v);
            Put(m, T, L.T("Block posting over credit limit"), req.BlockOverCreditLimit, () => s.BlockOverCreditLimit, v => s.BlockOverCreditLimit = v);
            Put(m, T, L.T("Invoice rounding"), req.InvoiceRounding, () => s.InvoiceRounding, v => s.InvoiceRounding = v);
            Put(m, T, L.T("Ship automatically when invoicing"), req.DefaultShipmentOnInvoice, () => s.DefaultShipmentOnInvoice, v => s.DefaultShipmentOnInvoice = v);
            Put(m, T, L.T("Allow standalone credit memos"), req.AllowDirectCreditMemo, () => s.AllowDirectCreditMemo, v => s.AllowDirectCreditMemo = v);
            Put(m, T, L.T("Allow standalone debit memos"), req.AllowDirectDebitNote, () => s.AllowDirectDebitNote, v => s.AllowDirectDebitNote = v);
            Put(m, T, L.T("Carry order notes to the invoice"), req.CopyCommentsToInvoice, () => s.CopyCommentsToInvoice, v => s.CopyCommentsToInvoice = v);
            Put(m, T, L.T("Overdue balance warning"), req.OverdueWarning, () => s.OverdueWarning, v => s.OverdueWarning = v);
            Put(m, T, L.T("Out-of-stock warning"), req.StockoutWarning, () => s.StockoutWarning, v => s.StockoutWarning = v);
            Put(m, T, L.T("Receive returns automatically on credit memos"), req.ReturnReceiptOnCreditMemo, () => s.ReturnReceiptOnCreditMemo, v => s.ReturnReceiptOnCreditMemo = v);
            Put(m, T, L.T("External document no. required"), req.ExtDocNoMandatory, () => s.ExtDocNoMandatory, v => s.ExtDocNoMandatory = v);
            Put(m, T, L.T("Check prepayment when posting"), req.CheckPrepmtWhenPosting, () => s.CheckPrepmtWhenPosting, v => s.CheckPrepmtWhenPosting = v);
            Put(m, T, L.T("Default shipment quantity"), req.DefaultQtyToShip, () => s.DefaultQtyToShip, v => s.DefaultQtyToShip = v);
            s.UpdatedAtUtc = DateTime.UtcNow;
            var snapshot = s.Clone();
            snapshot.BookId = BookId.From(caller.BookId);
            return snapshot;
        }
    }, s => L.T("Force exact cost reversal={0}, block posting over credit limit={1}", s.ExactCostReversingMandatory, s.BlockOverCreditLimit));

    public PurchasesPayablesSetup GetPurchaseSetup(Caller caller) =>
        exec.Read(caller, Permissions.SettingsRead, gl =>
        {
            var s = gl.M.PurchaseSetup.Clone();
            s.BookId = BookId.From(caller.BookId);
            return s;
        });

    public PurchasesPayablesSetup UpdatePurchaseSetup(Caller caller, UpdatePurchaseSetupReq req) =>
        exec.Write(caller, Permissions.SettingsManage, NoPosting, AuditAction.BcConfigPurchaseSetupUpdated, gl =>
    {
        {
            var m = gl.M;
            var s = m.PurchaseSetup;
            var T = L.T("Purchases & payables setup");
            Put(m, T, L.T("Force exact cost reversal"), req.ExactCostReversingMandatory, () => s.ExactCostReversingMandatory, v => s.ExactCostReversingMandatory = v);
            Put(m, T, L.T("External document no. required"), req.ExtDocNoMandatory, () => s.ExtDocNoMandatory, v => s.ExtDocNoMandatory = v);
            Put(m, T, L.T("Receive automatically when invoicing"), req.ReceiptOnInvoice, () => s.ReceiptOnInvoice, v => s.ReceiptOnInvoice = v);
            Put(m, T, L.T("Allow standalone credit memos"), req.AllowDirectCreditMemo, () => s.AllowDirectCreditMemo, v => s.AllowDirectCreditMemo = v);
            Put(m, T, L.T("Allow standalone debit memos"), req.AllowDirectDebitNote, () => s.AllowDirectDebitNote, v => s.AllowDirectDebitNote = v);
            Put(m, T, L.T("Strict purchase price check"), req.StrictPurchasePricing, () => s.StrictPurchasePricing, v => s.StrictPurchasePricing = v);
            Put(m, T, L.T("Invoice rounding"), req.InvoiceRounding, () => s.InvoiceRounding, v => s.InvoiceRounding = v);
            Put(m, T, L.T("Ship returns automatically on credit memos"), req.ReturnShipmentOnCreditMemo, () => s.ReturnShipmentOnCreditMemo, v => s.ReturnShipmentOnCreditMemo = v);
            Put(m, T, L.T("Carry order notes to the invoice"), req.CopyCommentsToInvoice, () => s.CopyCommentsToInvoice, v => s.CopyCommentsToInvoice = v);
            Put(m, T, L.T("Check prepayment when posting"), req.CheckPrepmtWhenPosting, () => s.CheckPrepmtWhenPosting, v => s.CheckPrepmtWhenPosting = v);
            Put(m, T, L.T("Default receipt quantity"), req.DefaultQtyToReceive, () => s.DefaultQtyToReceive, v => s.DefaultQtyToReceive = v);
            s.UpdatedAtUtc = DateTime.UtcNow;
            var snapshot = s.Clone();
            snapshot.BookId = BookId.From(caller.BookId);
            return snapshot;
        }
    }, s => L.T("External document no. required={0}, strict purchase price check={1}", s.ExtDocNoMandatory, s.StrictPurchasePricing));

    // ============================================================
    // 2. User Posting Setups (BC Table 91)
    // ============================================================

    public IReadOnlyList<UserPostingSetup> ListUserSetups(Caller caller) =>
        exec.Read(caller, Permissions.SettingsRead, gl =>
        {
            var state = GetOrSeedState(caller.BookId);
            lock (state.Sync)
            {
                return (IReadOnlyList<UserPostingSetup>)state.UserSetups.Values
                    .OrderBy(u => u.UserId)
                    .Select(u => u.Clone())
                    .ToList();
            }
        });

    public UserPostingSetup UpsertUserSetup(Caller caller, UpsertUserPostingSetupReq req) =>
        exec.Write(caller, Permissions.SettingsManage, NoPosting, AuditAction.BcConfigUserSetupUpserted, gl =>
    {
        var bookId = caller.BookId;
        if (req.UserId.IsNone)
            throw new ValidationDomainException(L.T("Invalid user ID"));

        var targetUser = access.FindUser(req.UserId.Value)
            ?? throw new NotFoundDomainException(L.T("User does not exist: #{0}", req.UserId.Value));

        var from = req.AllowPostingFrom?.Date;
        var to = req.AllowPostingTo?.Date;
        if (from.HasValue && to.HasValue && from.Value > to.Value)
            throw new ValidationDomainException(
                L.T("The allowed posting start date ({1:yyyy-MM-dd}) of user {0} cannot be later than the end date ({2:yyyy-MM-dd})", targetUser.Username, from.Value, to.Value));

        var state = GetOrSeedState(bookId);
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
            _bc.PutUserSetup(bookId, entry);
            return entry.Clone();
        }
    }, s => L.T("{0}: {1} ~ {2}", s.Username, s.AllowPostingFrom?.ToString("yyyy-MM-dd") ?? L.T("Unlimited"), s.AllowPostingTo?.ToString("yyyy-MM-dd") ?? L.T("Unlimited")));

    public void DeleteUserSetup(Caller caller, int targetUserId) =>
        exec.Write(caller, Permissions.SettingsManage, NoPosting, AuditAction.BcConfigUserSetupDeleted, gl =>
    {
        var bookId = caller.BookId;
        var state = GetOrSeedState(bookId);
        lock (state.Sync)
        {
            var uid = UserId.From(targetUserId);
            if (!state.UserSetups.TryGetValue(uid, out var existing))
                throw new NotFoundDomainException(L.T("Book #{0} has no posting window setting for user #{1}", bookId, targetUserId));
            state.UserSetups.Remove(uid);
            _bc.RemoveUserSetup(bookId, uid);
            return existing;
        }
    }, removed => L.T("User #{0} ({1})", targetUserId, removed.Username));

    // ============================================================
    // 3. Dimensions, Default Dimensions & Dimension Combinations
    // ============================================================

    public IReadOnlyList<DimensionDef> ListDimensions(Caller caller) =>
        exec.Read(caller, Permissions.SettingsRead, gl =>
        {
            var state = GetOrSeedState(caller.BookId);
            lock (state.Sync)
            {
                return (IReadOnlyList<DimensionDef>)state.Dimensions.Values
                    .OrderByDescending(d => d.IsGlobal1)
                    .ThenByDescending(d => d.IsGlobal2)
                    .ThenBy(d => d.Code, StringComparer.OrdinalIgnoreCase)
                    .Select(d => d.Clone())
                    .ToList();
            }
        });

    /// Selectable values of department / project (for the dimension picker on document pages, read-only in the UI): the unblocked dimension values (code, name) under the two dimensions DEPT and PROJECT.
    public IReadOnlyList<DimChoiceView> DimensionChoices(Caller caller) =>
        exec.Read(caller, Permissions.BooksRead, gl =>
        {
            var state = GetOrSeedState(caller.BookId);
            lock (state.Sync)
            {
                return (IReadOnlyList<DimChoiceView>)state.Dimensions.Values
                    .Where(d => !d.Blocked && (d.Code.Equals("DEPT", StringComparison.OrdinalIgnoreCase) || d.Code.Equals("PROJECT", StringComparison.OrdinalIgnoreCase)))
                    .SelectMany(d => d.Values.Where(v => !v.Blocked && v.ValueType == DimensionValueType.Standard).Select(v => new DimChoiceView(d.Code.ToUpperInvariant(), v.Code, v.Name)))
                    .ToList();
            }
        });

    public DimensionDef UpsertDimension(Caller caller, UpsertDimensionReq req) =>
        exec.Write(caller, Permissions.SettingsManage, NoPosting, AuditAction.BcConfigDimensionUpserted, gl =>
    {
        var bookId = caller.BookId;
        var code = NormalizeCode(req.Code, L.T("Dimension code"));
        var name = NormalizeRequired(req.Name, L.T("Dimension name"));
        if (req.IsGlobal1 && req.IsGlobal2)
            throw new ValidationDomainException(L.T("Dimension \"{0}\" cannot be both global dimension 1 and global dimension 2", code));

        var state = GetOrSeedState(bookId);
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
            dim.CodeCaption = string.IsNullOrWhiteSpace(req.CodeCaption) ? L.T("{0} code", name) : req.CodeCaption.Trim();
            dim.Blocked = req.Blocked;
            dim.IsGlobal1 = req.IsGlobal1;
            dim.IsGlobal2 = req.IsGlobal2;

            if (req.Values != null)
            {
                var nextValues = new List<DimensionValueDef>(req.Values.Count);
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var v in req.Values)
                {
                    var vCode = NormalizeCode(v.Code, L.T("Dimension value code"));
                    if (!seen.Add(vCode))
                        throw new ValidationDomainException(L.T("Dimension \"{0}\" has a duplicate dimension value code \"{1}\"", code, vCode));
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

            _bc.ReplaceDimensions(bookId, state.Dimensions.Values.ToList());
            return dim.Clone();
        }
    }, d => L.T("{0} ({1}, values={2}, Global1={3}, Global2={4})", d.Code, d.Name, d.Values.Count, d.IsGlobal1, d.IsGlobal2));

    public DimensionValueDef UpsertDimensionValue(Caller caller, string dimensionCode, UpsertDimensionValueReq req) =>
        exec.Write(caller, Permissions.SettingsManage, NoPosting, AuditAction.BcConfigDimensionValueUpserted, gl =>
    {
        var dimCode = NormalizeCode(dimensionCode, L.T("Dimension code"));
        var valCode = NormalizeCode(req.Code, L.T("Dimension value code"));
        var valName = string.IsNullOrWhiteSpace(req.Name) ? valCode : req.Name.Trim();

        var state = GetOrSeedState(caller.BookId);
        lock (state.Sync)
        {
            if (!state.Dimensions.TryGetValue(dimCode, out var dim))
                throw new NotFoundDomainException(L.T("Dimension does not exist: {0}", dimCode));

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

            _bc.ReplaceDimensions(caller.BookId, state.Dimensions.Values.ToList());
            return (Dim: dimCode, Value: existing.Clone());
        }
    }, r => L.T("{0}={1} ({2}, type={3}, blocked={4})", r.Dim, r.Value.Code, r.Value.Name, r.Value.ValueType, r.Value.Blocked)).Value;

    public IReadOnlyList<DefaultDimensionRule> ListDefaultDimensions(Caller caller, string? entityType = null, string? entityCode = null) =>
        exec.Read(caller, Permissions.SettingsRead, gl =>
    {
        var state = GetOrSeedState(caller.BookId);

        DefaultDimEntityType? parsedType = null;
        if (!string.IsNullOrWhiteSpace(entityType))
        {
            if (!Enum.TryParse<DefaultDimEntityType>(entityType.Trim(), ignoreCase: true, out var t))
                throw new ValidationDomainException(L.T("Invalid default dimension entity type: {0} (available: Account / Item / Customer / Vendor / Bank)", entityType));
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
    });

    public DefaultDimensionRule UpsertDefaultDimension(Caller caller, UpsertDefaultDimensionReq req) =>
        exec.Write(caller, Permissions.SettingsManage, NoPosting, AuditAction.BcConfigDefaultDimensionUpserted, gl =>
    {
        gl.M.RequireModuleFeature(ModuleFeature.DimensionRules);
        var bookId = caller.BookId;

        var entityCode = NormalizeRequired(req.EntityCode, L.T("Entity code"));
        var dimCode = NormalizeCode(req.DimensionCode, L.T("Dimension code"));
        var rawDimValue = string.IsNullOrWhiteSpace(req.DimensionValueCode) ? null : req.DimensionValueCode.Trim();

        if (req.ValuePosting == DimensionValuePosting.SameCode && rawDimValue == null)
            throw new ValidationDomainException(L.T("When the default dimension posting rule is SameCode, a default dimension value code must be given"));
        if (req.ValuePosting == DimensionValuePosting.NoCode && rawDimValue != null)
            throw new ValidationDomainException(L.T("When the default dimension posting rule is NoCode, no default dimension value code may be given"));

        var state = GetOrSeedState(bookId);

        AccountId? accountId = null;
        ItemId? itemId = null;
        ContactId? contactId = null;
        BankAccountId? bankAccountId = null;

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

        lock (state.Sync)
        {
            if (!state.Dimensions.TryGetValue(dimCode, out var dim))
                throw new NotFoundDomainException(L.T("Dimension does not exist: {0}", dimCode));

            string? canonicalValCode = null;
            if (rawDimValue != null)
            {
                var foundVal = FindDimensionValue(dim, rawDimValue)
                    ?? throw new ValidationDomainException(L.T("Dimension \"{0}\" has no dimension value \"{1}\"", dimCode, rawDimValue));
                canonicalValCode = foundVal.Code;
            }

            DefaultDimensionRule? existing = null;
            if (req.Id is > 0)
            {
                existing = state.DefaultDimensions.FirstOrDefault(r => r.Id == req.Id.Value)
                    ?? throw new NotFoundDomainException(L.T("Default dimension rule does not exist: #{0}", req.Id.Value));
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

            _bc.PutDefaultDimension(bookId, existing, state.NextDefaultDimId);
            return existing.Clone();
        }
    }, r => L.T("#{0} {1}:{2}:{3} (value={4}, constraint={5})", r.Id, r.EntityType, r.EntityCode, r.DimensionCode, r.DimensionValueCode ?? L.T("Empty"), r.ValuePosting));

    public void DeleteDefaultDimension(Caller caller, int id) =>
        exec.Write(caller, Permissions.SettingsManage, NoPosting, AuditAction.BcConfigDefaultDimensionDeleted, gl =>
    {
        var state = GetOrSeedState(caller.BookId);
        lock (state.Sync)
        {
            var idx = state.DefaultDimensions.FindIndex(r => r.Id == id);
            if (idx < 0)
                throw new NotFoundDomainException(L.T("Default dimension rule does not exist: #{0}", id));
            var removed = state.DefaultDimensions[idx];
            state.DefaultDimensions.RemoveAt(idx);
            _bc.RemoveDefaultDimension(caller.BookId, id);
            return removed;
        }
    }, r => $"#{r.Id} {r.EntityType}:{r.EntityCode}:{r.DimensionCode}");

    public IReadOnlyList<DimensionCombinationRule> ListDimensionCombinations(Caller caller) =>
        exec.Read(caller, Permissions.SettingsRead, gl =>
        {
            var state = GetOrSeedState(caller.BookId);
            lock (state.Sync)
            {
                return state.DimensionCombinations
                    .OrderBy(r => r.Id)
                    .Select(r => r.Clone())
                    .ToList();
            }
        });

    public DimensionCombinationRule UpsertDimensionCombination(Caller caller, UpsertDimensionCombinationReq req) =>
        exec.Write(caller, Permissions.SettingsManage, NoPosting, AuditAction.BcConfigDimensionCombinationUpserted, gl =>
    {
        gl.M.RequireModuleFeature(ModuleFeature.DimensionRules);
        var bookId = caller.BookId;

        var dim1Code = NormalizeCode(req.Dimension1Code, L.T("Dimension 1 code"));
        var dim2Code = NormalizeCode(req.Dimension2Code, L.T("Dimension 2 code"));
        if (dim1Code.Equals(dim2Code, StringComparison.OrdinalIgnoreCase))
            throw new ValidationDomainException(L.T("The two dimension codes of a dimension combination rule cannot be the same"));

        var state = GetOrSeedState(bookId);
        lock (state.Sync)
        {
            if (!state.Dimensions.TryGetValue(dim1Code, out var dim1))
                throw new NotFoundDomainException(L.T("Dimension does not exist: {0}", dim1Code));
            if (!state.Dimensions.TryGetValue(dim2Code, out var dim2))
                throw new NotFoundDomainException(L.T("Dimension does not exist: {0}", dim2Code));

            var normalizedPairs = new List<DimValuePair>();
            if (req.RuleType == DimensionCombinationRuleType.Limited)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in req.BlockedPairs ?? [])
                {
                    var raw1 = NormalizeRequired(p.Dim1Value, L.T("{0} dimension values", dim1Code));
                    var raw2 = NormalizeRequired(p.Dim2Value, L.T("{0} dimension values", dim2Code));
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
                    ?? throw new NotFoundDomainException(L.T("Dimension combination rule does not exist: #{0}", req.Id.Value));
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

            _bc.PutCombination(bookId, existing, state.NextCombinationId);
            return existing.Clone();
        }
    }, r => L.T("#{0} {1}×{2} (type={3}, restricted value pairs={4})", r.Id, r.Dimension1Code, r.Dimension2Code, r.RuleType, r.BlockedPairs.Count));

    public void DeleteDimensionCombination(Caller caller, int id) =>
        exec.Write(caller, Permissions.SettingsManage, NoPosting, AuditAction.BcConfigDimensionCombinationDeleted, gl =>
    {
        var state = GetOrSeedState(caller.BookId);
        lock (state.Sync)
        {
            var idx = state.DimensionCombinations.FindIndex(r => r.Id == id);
            if (idx < 0)
                throw new NotFoundDomainException(L.T("Dimension combination rule does not exist: #{0}", id));
            var removed = state.DimensionCombinations[idx];
            state.DimensionCombinations.RemoveAt(idx);
            _bc.RemoveCombination(caller.BookId, id);
            return removed;
        }
    }, r => $"#{r.Id} {r.Dimension1Code}×{r.Dimension2Code}");

    /// Dimension validation (try whether a set of dimension values can be posted).
    public DimensionValidationResult ValidateDimensions(Caller caller, ValidateDimensionsReq req) =>
        exec.Read(caller, Permissions.BooksRead, gl => ValidateDimensions(
            gl,
            caller.BookId,
            req.DimensionValues ?? new Dictionary<string, string?>(),
            req.AccountCode,
            req.ContactCode,
            req.ItemCode,
            req.BankCode));

    /// Real runtime dimension validator: checks blocked dimensions/values, non-standard value types,
    /// DefaultDimensionRule constraints (CodeMandatory / SameCode / NoCode), and DimensionCombinationRule
    /// restrictions (Blocked / Limited value pairs), throwing ValidationDomainException with exact Chinese errors.
    /// The caller holds the book (inside the unified entry, or the pre-posting hook).
    DimensionValidationResult ValidateDimensions(
        GlBook gl,
        int bookId,
        IReadOnlyDictionary<string, string?> dimValues,
        string? accountCode = null,
        string? contactCode = null,
        string? itemCode = null,
        string? bankCode = null)
    {
        if (bookId <= 0)
            throw new ValidationDomainException(L.T("Invalid book ID"));
        ArgumentNullException.ThrowIfNull(dimValues);

        var state = GetOrSeedState(bookId);

        // Resolve optional master entity records so rules keyed by Code / No / Name / Id all match seamlessly
        Item? resolvedItem = null;
        Contact? resolvedContact = null;
        BankAccount? resolvedBank = null;
        Account? resolvedAccount = null;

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
                    throw new ValidationDomainException(L.T("Dimension \"{0}\" is not defined in the book; posting is not allowed", dimCode));

                var trimmedVal = rawVal?.Trim();
                if (string.IsNullOrEmpty(trimmedVal))
                    continue;

                if (dim.Blocked)
                    throw new ValidationDomainException(L.T("Dimension \"{0} ({1})\" is blocked and cannot be used in posting", dim.Code, dim.Name));

                var valDef = FindDimensionValue(dim, trimmedVal)
                    ?? throw new ValidationDomainException(L.T("Dimension \"{0} ({1})\" has no dimension value \"{2}\"", dim.Code, dim.Name, trimmedVal));

                if (valDef.Blocked)
                    throw new ValidationDomainException(L.T("Dimension value \"{1} ({2})\" of dimension \"{0}\" is blocked and cannot be used in posting", dim.Code, valDef.Code, valDef.Name));

                if (valDef.ValueType != DimensionValueType.Standard)
                    throw new ValidationDomainException(
                        L.T("Dimension value \"{1} ({2})\" of dimension \"{0}\" has type {3} (not a Standard detail value); direct posting is not allowed", dim.Code, valDef.Code, valDef.Name, valDef.ValueType));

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
                                L.T("{0} \"{1}\" requires a value for dimension \"{2}\" (rule: CodeMandatory)", entityLabel, rule.EntityCode, rule.DimensionCode));
                        break;

                    case DimensionValuePosting.SameCode:
                        if (!hasValue || !string.Equals(actualVal, rule.DimensionValueCode, StringComparison.OrdinalIgnoreCase))
                            throw new ValidationDomainException(
                                L.T("{0} \"{1}\" requires dimension \"{2}\" to use the specified value \"{3}\", currently \"{4}\" (rule: SameCode)", entityLabel, rule.EntityCode, rule.DimensionCode, rule.DimensionValueCode, (hasValue ? actualVal : L.T("Empty"))));
                        break;

                    case DimensionValuePosting.NoCode:
                        if (hasValue)
                            throw new ValidationDomainException(
                                L.T("{0} \"{1}\" does not allow dimension \"{2}\" to be filled in; currently \"{3}\" (rule: NoCode)", entityLabel, rule.EntityCode, rule.DimensionCode, actualVal));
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
                        L.T("Dimension combination is blocked: dimension \"{0}\" and dimension \"{1}\" cannot be used together (current: {2}={3}, {4}={5})", combo.Dimension1Code, combo.Dimension2Code, combo.Dimension1Code, val1, combo.Dimension2Code, val2));
                }

                if (combo.RuleType == DimensionCombinationRuleType.Limited)
                {
                    var blocked = combo.BlockedPairs.Any(p =>
                        p.Dim1Value.Equals(val1, StringComparison.OrdinalIgnoreCase)
                        && p.Dim2Value.Equals(val2, StringComparison.OrdinalIgnoreCase));

                    if (blocked)
                    {
                        throw new ValidationDomainException(
                            L.T("Dimension combination is restricted: \"{0}={1}\" and \"{2}={3}\" cannot be posted together", combo.Dimension1Code, val1, combo.Dimension2Code, val2));
                    }
                }
            }

            return new DimensionValidationResult(
                Valid: true,
                ResolvedDimensions: resolved,
                CheckedRuleCount: checkedRules,
                Message: L.T("Dimension validation passed ({0} dimension values and {1} rules checked)", resolved.Count, checkedRules));
        }
    }

    // ============================================================
    // 4. Item Units of Measure (BC Table 5404)
    // ============================================================

    /// What this service holds that still uses an inventory feature (variants, multiple units of measure), for turning it off.
    public List<string> InvFeatureUse(int bookId, InvFeature f)
    {
        var state = GetOrSeedState(bookId);
        lock (state.Sync)
        {
            var rows = f switch
            {
                InvFeature.Variants => state.ItemVariants.Select(v => L.T("Variant {1} of item {0}", v.ItemCode, v.Code)).ToList(),
                InvFeature.MultiUom => state.ItemUoms.Where(u => !u.IsBase).Select(u => L.T("Unit of measure {1} of item {0}", u.ItemCode, u.Code)).ToList(),
                _ => []
            };
            return rows.Count > 5 ? [.. rows.Take(5), L.T(" and {0} others", rows.Count)] : rows;
        }
    }

    /// What this service holds that still uses a module feature (dimension rules: default-dimension and combination rules).
    public List<string> ModuleFeatureUse(int bookId, ModuleFeature f)
    {
        if (f != ModuleFeature.DimensionRules) return [];
        var state = GetOrSeedState(bookId);
        lock (state.Sync)
            return FeatureSwitches.Few(state.DefaultDimensions.Select(d => L.T("Default dimension rule {0} · {1}", d.EntityCode, d.DimensionCode))
                .Concat(state.DimensionCombinations.Select(c => L.T("Dimension combination rule {0} × {1}", c.Dimension1Code, c.Dimension2Code))));
    }

    public IReadOnlyList<ItemUom> ListItemUoms(Caller caller, string? itemCode = null) =>
        exec.Read(caller, SettingsOrInventoryRead(caller), gl =>
        {
            var state = GetOrSeedState(caller.BookId);
            var normalizedFilter = ResolveCanonicalItemCodeOrRaw(gl, itemCode);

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
        });

    public ItemUom UpsertItemUom(Caller caller, UpsertItemUomReq req) =>
        exec.Write(caller, SettingsOrInventoryWrite(caller), NoPosting, AuditAction.BcConfigItemUomUpserted, gl =>
    {
        var bookId = caller.BookId;
        var rawItemCode = NormalizeRequired(req.ItemCode, L.T("Item code"));
        var uomCode = NormalizeCode(req.Code, L.T("Unit of measure code"));
        if (req.QtyPerUnitOfMeasure <= 0m)
            throw new ValidationDomainException(L.T("The conversion factor (QtyPerUnitOfMeasure) must be greater than 0"));
        if (req.IsBase && req.QtyPerUnitOfMeasure != 1m)
            throw new ValidationDomainException(L.T("The conversion factor of the base unit of measure (IsBase=true) must be 1"));
        if (req.Length < 0m || req.Width < 0m || req.Height < 0m || req.Weight < 0m)
            throw new ValidationDomainException(L.T("Length, width, height and weight of a unit of measure cannot be negative"));

        // Multiple units of measure off: only the item's base unit.
        if (!req.IsBase) gl.M.RequireInvFeature(InvFeature.MultiUom);
        var (itemId, canonicalItemCode) = ResolveItemIdentity(gl, rawItemCode);
        var state = GetOrSeedState(bookId);

        lock (state.Sync)
        {
            ItemUom? existing = null;
            if (req.Id is > 0)
            {
                existing = state.ItemUoms.FirstOrDefault(u => u.Id == req.Id.Value)
                    ?? throw new NotFoundDomainException(L.T("Item unit of measure does not exist: #{0}", req.Id.Value));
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

            // When the base unit is changed, several other rows of the same item change too; write them together.
            var touched = state.ItemUoms
                .Where(u => ReferenceEquals(u, existing) || u.ItemCode.Equals(canonicalItemCode, StringComparison.OrdinalIgnoreCase))
                .ToList();
            _bc.PutItemUoms(bookId, touched, state.NextUomId);
            return existing.Clone();
        }
    }, u => L.T("{0}:{1} (conversion={2}, base unit={3})", u.ItemCode, u.Code, u.QtyPerUnitOfMeasure, u.IsBase));

    public void DeleteItemUom(Caller caller, int id) =>
        exec.Write(caller, SettingsOrInventoryWrite(caller), NoPosting, AuditAction.BcConfigItemUomDeleted, gl =>
    {
        var state = GetOrSeedState(caller.BookId);
        lock (state.Sync)
        {
            var idx = state.ItemUoms.FindIndex(u => u.Id == id);
            if (idx < 0)
                throw new NotFoundDomainException(L.T("Item unit of measure does not exist: #{0}", id));

            var removed = state.ItemUoms[idx];
            if (removed.IsBase && state.ItemUoms.Count(u => u.ItemCode.Equals(removed.ItemCode, StringComparison.OrdinalIgnoreCase)) > 1)
                throw new ValidationDomainException(L.T("The base unit of measure \"{1}\" of item \"{0}\" cannot be deleted directly while other conversion units exist", removed.ItemCode, removed.Code));

            state.ItemUoms.RemoveAt(idx);
            _bc.RemoveItemUom(caller.BookId, id);
            return removed;
        }
    }, u => $"#{u.Id} {u.ItemCode}:{u.Code}");

    /// RBAC-checked UOM conversion returning full conversion metadata for API callers.
    public UomConversionResult ConvertToBaseQtyDetailed(Caller caller, string itemCode, string uomCode, decimal qty) =>
        exec.Read(caller, SettingsOrInventoryRead(caller), gl => ConvertToBaseQtyCore(gl, caller.BookId, itemCode, uomCode, qty));

    UomConversionResult ConvertToBaseQtyCore(GlBook gl, int bookId, string itemCode, string uomCode, decimal qty)
    {
        if (bookId <= 0)
            throw new ValidationDomainException(L.T("Invalid book ID"));
        var rawItem = NormalizeRequired(itemCode, L.T("Item code"));
        var rawUom = NormalizeCode(uomCode, L.T("Unit of measure code"));

        var (itemId, canonicalItemCode, fallbackBaseUnit) = ResolveItemIdentityWithBaseUnit(gl, rawItem);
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

            throw new ValidationDomainException(L.T("Item \"{0}\" has no unit of measure \"{1}\" set up; it cannot be converted to the base unit quantity", canonicalItemCode, rawUom));
        }
    }

    // ============================================================
    // 5. Item Variants (BC Table 5401)
    // ============================================================

    public IReadOnlyList<ItemVariant> ListItemVariants(Caller caller, string? itemCode = null) =>
        exec.Read(caller, SettingsOrInventoryRead(caller), gl =>
        {
            var state = GetOrSeedState(caller.BookId);
            var normalizedFilter = ResolveCanonicalItemCodeOrRaw(gl, itemCode);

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
        });

    public ItemVariant UpsertItemVariant(Caller caller, UpsertItemVariantReq req) =>
        exec.Write(caller, SettingsOrInventoryWrite(caller), NoPosting, AuditAction.BcConfigItemVariantUpserted, gl =>
    {
        gl.M.RequireInvFeature(InvFeature.Variants);
        var bookId = caller.BookId;

        var rawItemCode = NormalizeRequired(req.ItemCode, L.T("Item code"));
        var variantCode = NormalizeCode(req.Code, L.T("Variant code"));
        var (itemId, canonicalItemCode) = ResolveItemIdentity(gl, rawItemCode);
        var state = GetOrSeedState(bookId);

        lock (state.Sync)
        {
            ItemVariant? existing = null;
            if (req.Id is > 0)
            {
                existing = state.ItemVariants.FirstOrDefault(v => v.Id == req.Id.Value)
                    ?? throw new NotFoundDomainException(L.T("Item variant does not exist: #{0}", req.Id.Value));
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

            _bc.PutItemVariant(bookId, existing, state.NextVariantId);
            return existing.Clone();
        }
    }, v => L.T("{0}:{1} ({2}, blocked={3})", v.ItemCode, v.Code, v.Description, v.Blocked));

    public void DeleteItemVariant(Caller caller, int id) =>
        exec.Write(caller, SettingsOrInventoryWrite(caller), NoPosting, AuditAction.BcConfigItemVariantDeleted, gl =>
    {
        var state = GetOrSeedState(caller.BookId);
        lock (state.Sync)
        {
            var idx = state.ItemVariants.FindIndex(v => v.Id == id);
            if (idx < 0)
                throw new NotFoundDomainException(L.T("Item variant does not exist: #{0}", id));
            var removed = state.ItemVariants[idx];
            state.ItemVariants.RemoveAt(idx);
            _bc.RemoveItemVariant(caller.BookId, id);
            return removed;
        }
    }, v => $"#{v.Id} {v.ItemCode}:{v.Code}");

    /// Validates an optional item variant code at runtime (the pre-posting hook, which holds the book);
    /// throws ValidationDomainException if unknown or blocked.
    ItemVariant? ValidateVariant(GlBook gl, int bookId, string itemCode, string? variantCode)
    {
        if (bookId <= 0)
            throw new ValidationDomainException(L.T("Invalid book ID"));
        var rawItem = NormalizeRequired(itemCode, L.T("Item code"));
        if (string.IsNullOrWhiteSpace(variantCode))
            return null;

        var code = variantCode.Trim().ToUpperInvariant();
        var (_, canonicalItemCode) = ResolveItemIdentity(gl, rawItem);
        var state = GetOrSeedState(bookId);

        lock (state.Sync)
        {
            var variant = state.ItemVariants.FirstOrDefault(v =>
                (v.ItemCode.Equals(canonicalItemCode, StringComparison.OrdinalIgnoreCase)
                 || v.ItemCode.Equals(rawItem, StringComparison.OrdinalIgnoreCase))
                && v.Code.Equals(code, StringComparison.OrdinalIgnoreCase));

            if (variant == null)
                throw new ValidationDomainException(L.T("Item \"{0}\" has no variant code \"{1}\"", canonicalItemCode, code));
            if (variant.Blocked)
                throw new ValidationDomainException(L.T("Variant \"{1} ({2})\" of item \"{0}\" is blocked and cannot be used in posting", canonicalItemCode, variant.Code, variant.Description));

            return variant.Clone();
        }
    }

    // ============================================================
    // 6. Role Centers & Live Workbench Cues
    // ============================================================

    public IReadOnlyList<RoleCenterProfile> ListRoleCenters(Caller caller) =>
        exec.Read(caller, Permissions.BooksRead, gl =>
        {
            var state = GetOrSeedState(caller.BookId);
            lock (state.Sync)
            {
                return state.RoleCenters.Values
                    .OrderBy(r => RoleCenterSortOrder(r.RoleCode))
                    .Select(r => r.Clone())
                    .ToList();
            }
        });

    /// Returns the live Role Center workbench for the caller in this book with real cue counts from GlBook & ApprovalService.
    public RoleCenterWorkbench GetRoleCenterForUser(Caller caller, string? overrideRole = null) =>
        exec.Read(caller, Permissions.BooksRead, gl =>
    {
        var bookId = caller.BookId;
        var userId = caller.UserId;
        var user = access.RequireActiveUser(userId);

        var bookRec = books.FindRecord(bookId)
            ?? throw new NotFoundDomainException(L.T("Book does not exist: #{0}", bookId));

        var state = GetOrSeedState(bookId);
        var today = exec.TodayInBook(bookId);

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
                throw new ValidationDomainException(L.T("Unknown role center: {0}", targetRoleCode));
            profile = template.Clone();
            userSetupCount = state.UserSetups.Count;
            dimensionCount = state.Dimensions.Count;
        }

        // Compute real live metrics from GlBook (the unified entry holds the book)
        LiveBookMetrics metrics;
        {
            var openSalesOrders = gl.M.Orders.OpenOfSide(OrderSide.Sales).Count;
            var openSalesAmount = gl.M.Orders.OpenOfSide(OrderSide.Sales)
                .SelectMany(o => o.Lines)
                .Sum(l => (l.Qty - l.QtyInvoiced) * l.Price);

            var openPurchaseOrders = gl.M.Orders.OpenOfSide(OrderSide.Purchase).Count;
            var openPurchaseAmount = gl.M.Orders.OpenOfSide(OrderSide.Purchase)
                .SelectMany(o => o.Lines)
                .Sum(l => (l.Qty - l.QtyInvoiced) * l.Price);

            var rniLines = gl.M.Orders.WithDeliveredNotInvoiced(OrderSide.Purchase)
                .SelectMany(o => o.Lines)
                .Where(l => l.QtyDelivered > l.QtyInvoiced)
                .ToList();
            var rniCount = rniLines.Count;
            var rniAmount = rniLines.Sum(l => (l.QtyDelivered - l.QtyInvoiced) * l.Price);

            var sniLines = gl.M.Orders.WithDeliveredNotInvoiced(OrderSide.Sales)
                .SelectMany(o => o.Lines)
                .Where(l => l.QtyDelivered > l.QtyInvoiced)
                .ToList();
            var sniCount = sniLines.Count;
            var sniAmount = sniLines.Sum(l => (l.QtyDelivered - l.QtyInvoiced) * l.Price);

            var ar = gl.CvEntries.OpenStats(CvSide.Customer, today);
            var ap = gl.CvEntries.OpenStats(CvSide.Vendor, today);
            var openArAmount = ar.OpenAmount;
            var openApAmount = Math.Abs(ap.OpenAmount);

            var unpostedDrafts = gl.Docs.CountUnposted();
            var unpostedReturns = gl.Docs.CountUnpostedOfKinds(GlKind.SalesCreditMemo, GlKind.PurchaseCreditMemo);
            var openVatReturns = gl.VatReturns.NotSubmitted().Count();
            var unpostedBankRecs = gl.BankRecs.CountUnposted();
            var cashBalance = gl.BankEntries.CashBalanceLcy();

            var toShipOrders = gl.M.Orders.OpenOfSide(OrderSide.Sales).Count(o => o.Lines.Any(l => l.OutstandingQty > 0m));
            var toReceiveOrders = gl.M.Orders.OpenOfSide(OrderSide.Purchase).Count(o => o.Lines.Any(l => l.OutstandingQty > 0m));
            var blockedItems = gl.M.Items.CountBlocked();

            metrics = new LiveBookMetrics(
                OpenSalesOrders: openSalesOrders,
                OpenSalesAmount: openSalesAmount,
                OpenPurchaseOrders: openPurchaseOrders,
                OpenPurchaseAmount: openPurchaseAmount,
                RniCount: rniCount,
                RniAmount: rniAmount,
                SniCount: sniCount,
                SniAmount: sniAmount,
                OverdueArCount: ar.OverdueCount,
                OverdueArAmount: ar.OverdueAmount,
                OpenArAmount: openArAmount,
                OverdueApCount: ap.OverdueCount,
                OverdueApAmount: Math.Abs(ap.OverdueAmount),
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
    });

    // ============================================================
    // Lazy Per-Book Seeding & Internal Helpers
    // ============================================================

    BookBcConfigState GetOrSeedState(int bookId)
    {
        if (bookId <= 0)
            throw new ValidationDomainException(L.T("Invalid book ID"));

        var key = BookId.From(bookId);
        if (_states.TryGetValue(key, out var cached)) return cached;

        // As with the original GetOrAdd, seeding is not done under the lock: when two threads seed at the same time, Initialize only accepts the first, and the working copy keeps only the one put in first (both seeds have the same content).
        if (PeekState(bookId) is { } loaded) return loaded;
        var seeded = SeedBookState(bookId);
        _bc.Initialize(bookId, ToData(seeded));
        return CacheState(key, seeded);
    }

    /// This book's setup, look only and do not seed: use the working copy if it has it, otherwise read from the store (and put what was read into the working copy); not in the store either = not initialized yet, return null.
    BookBcConfigState? PeekState(int bookId)
    {
        var key = BookId.From(bookId);
        if (_states.TryGetValue(key, out var cached)) return cached;
        return _bc.Load(bookId) is { } data ? CacheState(key, FromData(data)) : null;
    }

    BookBcConfigState CacheState(BookId key, BookBcConfigState state)
    {
        // When a book's data is replaced as a whole (copy, reset, restore, delete), drop this book's working copy and read it again from the store next time.
        if (Interlocked.Exchange(ref _bcSubscribed, 1) == 0)
            _bc.BookDataReplaced += id => _states.TryRemove(BookId.From(id), out _);
        return _states.GetOrAdd(key, state);
    }

    static BookBcConfigState FromData(BcConfigData data)
    {
        var state = new BookBcConfigState
        {
            NextDefaultDimId = data.NextDefaultDimId,
            NextCombinationId = data.NextCombinationId,
            NextUomId = data.NextUomId,
            NextVariantId = data.NextVariantId
        };
        foreach (var u in data.UserSetups) state.UserSetups[u.UserId] = u;
        foreach (var d in data.Dimensions) state.Dimensions[d.Code] = d;
        state.DefaultDimensions.AddRange(data.DefaultDimensions);
        state.DimensionCombinations.AddRange(data.DimensionCombinations);
        state.ItemUoms.AddRange(data.ItemUoms);
        state.ItemVariants.AddRange(data.ItemVariants);
        // The role center is a template in code and is not stored.
        foreach (var rc in CreateBuiltInRoleCenters())
            state.RoleCenters[rc.RoleCode] = rc;
        return state;
    }

    static BcConfigData ToData(BookBcConfigState state) => new()
    {
        UserSetups = state.UserSetups.Values.ToList(),
        Dimensions = state.Dimensions.Values.ToList(),
        DefaultDimensions = [.. state.DefaultDimensions],
        DimensionCombinations = [.. state.DimensionCombinations],
        ItemUoms = [.. state.ItemUoms],
        ItemVariants = [.. state.ItemVariants],
        NextDefaultDimId = state.NextDefaultDimId,
        NextCombinationId = state.NextCombinationId,
        NextUomId = state.NextUomId,
        NextVariantId = state.NextVariantId
    };

    BookBcConfigState SeedBookState(int bookId)
    {
        var bid = BookId.From(bookId);

        HashSet<string> existingDepts = null!;
        HashSet<string> existingProjects = null!;
        List<(int Id, string No, string Unit, decimal GrossWeight)> existingItems = null!;

        books.Read(bookId, gl =>
        {
            existingDepts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            existingProjects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var d in gl.Entries.DistinctDepts()) if (!string.IsNullOrWhiteSpace(d)) existingDepts.Add(d.Trim());
            foreach (var p in gl.Entries.DistinctProjects()) if (!string.IsNullOrWhiteSpace(p)) existingProjects.Add(p.Trim());
            foreach (var ai in gl.Info.Values)
            {
                if (!string.IsNullOrWhiteSpace(ai.Dept)) existingDepts.Add(ai.Dept.Trim());
                if (!string.IsNullOrWhiteSpace(ai.Project)) existingProjects.Add(ai.Project.Trim());
            }
            foreach (var (d, p) in gl.ItemDims.ScanAll().Select(kv => kv.Value))
            {
                if (!string.IsNullOrWhiteSpace(d)) existingDepts.Add(d.Trim());
                if (!string.IsNullOrWhiteSpace(p)) existingProjects.Add(p.Trim());
            }
            foreach (var (d, p) in gl.ContactDims.ScanAll().Select(kv => kv.Value))
            {
                if (!string.IsNullOrWhiteSpace(d)) existingDepts.Add(d.Trim());
                if (!string.IsNullOrWhiteSpace(p)) existingProjects.Add(p.Trim());
            }

            existingItems = gl.M.Items.ScanAll()
                .Select(i => (i.Id, string.IsNullOrWhiteSpace(i.No) ? i.Name : i.No, string.IsNullOrWhiteSpace(i.Unit) ? "PCS" : i.Unit.Trim(), i.GrossWeight))
                .ToList();
            return 0;
        });

        // G/L / Sales / Purchases setup live in the book itself (BcMaster), written by the template when the book is made.
        var state = new BookBcConfigState();

        // Seed Global Dimension 1: DEPT (Department)
        var deptDim = new DimensionDef
        {
            BookId = bid,
            Code = "DEPT",
            Name = L.T("Department"),
            CodeCaption = L.T("Department code"),
            IsGlobal1 = true,
            IsGlobal2 = false,
            Values =
            [
                new DimensionValueDef { Code = "SALES", Name = L.T("Sales department"), ValueType = DimensionValueType.Standard },
                new DimensionValueDef { Code = "ADMIN", Name = L.T("Administration department"), ValueType = DimensionValueType.Standard },
                new DimensionValueDef { Code = "FIN", Name = L.T("Finance department"), ValueType = DimensionValueType.Standard },
                new DimensionValueDef { Code = "OPS", Name = L.T("Operations department"), ValueType = DimensionValueType.Standard },
                new DimensionValueDef { Code = "PROD", Name = L.T("Production department"), ValueType = DimensionValueType.Standard }
            ]
        };
        foreach (var d in existingDepts)
        {
            if (FindDimensionValue(deptDim, d) == null)
                deptDim.Values.Add(new DimensionValueDef { Code = d.ToUpperInvariant(), Name = d, ValueType = DimensionValueType.Standard });
        }
        state.Dimensions[deptDim.Code] = deptDim;

        // Seed Global Dimension 2: PROJECT (Project)
        var projDim = new DimensionDef
        {
            BookId = bid,
            Code = "PROJECT",
            Name = L.T("Project"),
            CodeCaption = L.T("Project code"),
            IsGlobal1 = false,
            IsGlobal2 = true,
            Values =
            [
                new DimensionValueDef { Code = "PRJ-CORE", Name = L.T("Core product development"), ValueType = DimensionValueType.Standard },
                new DimensionValueDef { Code = "PRJ-EXP", Name = L.T("Market expansion project"), ValueType = DimensionValueType.Standard },
                new DimensionValueDef { Code = "PRJ-OPS", Name = L.T("Operations digitalization project"), ValueType = DimensionValueType.Standard }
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
            Title = L.T("System and book administration center"),
            Subtitle = L.T("Global configuration, user posting windows, dimension control and approval governance"),
            DefaultRoute = "/settings/bc-config",
            PinnedMenus = [L.T("Multi-book management"), L.T("BC parameter settings"), L.T("Users and permissions"), L.T("Dimension management"), L.T("Approval workflows"), L.T("Security audit")],
            QuickActions =
            [
                new RoleQuickAction { Id = "gl-setup", Label = L.T("General ledger and posting window setup"), Route = "/settings/bc-config", Icon = "sliders", RequiredPermission = Permissions.SettingsManage },
                new RoleQuickAction { Id = "user-setups", Label = L.T("User posting windows"), Route = "/settings/bc-config?tab=users", Icon = "user-check", RequiredPermission = Permissions.SettingsManage },
                new RoleQuickAction { Id = "dimensions", Label = L.T("Dimensions and combination rules"), Route = "/settings/bc-config?tab=dimensions", Icon = "grid", RequiredPermission = Permissions.SettingsManage },
                new RoleQuickAction { Id = "audit", Label = L.T("Security and change audit"), Route = "/admin/audit", Icon = "shield", RequiredPermission = Permissions.AuditRead }
            ],
            Cues =
            [
                new RoleCueDef { Key = "book_members", Label = L.T("Book members"), Route = "/admin/members", Tone = "info", Unit = L.T("people") },
                new RoleCueDef { Key = "user_posting_setups", Label = L.T("User posting windows"), Route = "/settings/bc-config?tab=users", Tone = "default", Unit = L.T("records") },
                new RoleCueDef { Key = "dimensions_count", Label = L.T("Active dimensions"), Route = "/settings/bc-config?tab=dimensions", Tone = "info", Unit = L.T("items") },
                new RoleCueDef { Key = "all_pending_approvals", Label = L.T("Pending approvals in all books"), Route = "/governance/approvals", Tone = "warning", Unit = L.T("transactions") },
                new RoleCueDef { Key = "overdue_approvals", Label = L.T("Overdue approvals"), Route = "/governance/approvals?tab=overdue", Tone = "danger", Unit = L.T("transactions") },
                new RoleCueDef { Key = "closed_months", Label = L.T("Closed months"), Route = "/gl/periods", Tone = "success", Unit = L.T("months") }
            ]
        },
        new RoleCenterProfile
        {
            RoleCode = RoleCenterCodes.Accountant,
            Title = L.T("Accounting manager workbench"),
            Subtitle = L.T("G/L posting, application of customer/vendor entries, tax returns, bank reconciliation and period close"),
            DefaultRoute = "/gl/documents",
            PinnedMenus = [L.T("Chart of accounts"), L.T("Vouchers and documents"), L.T("Receivables / payables"), L.T("Bank reconciliation"), L.T("VAT return"), L.T("Financial reports")],
            QuickActions =
            [
                new RoleQuickAction { Id = "new-journal", Label = L.T("Enter ordinary voucher"), Route = "/gl/journal/new", Icon = "file-plus", RequiredPermission = Permissions.GlPost },
                new RoleQuickAction { Id = "bank-rec", Label = L.T("Bank reconciliation statement"), Route = "/banking/reconciliation", Icon = "landmark", RequiredPermission = Permissions.BankReconcile },
                new RoleQuickAction { Id = "vat-return", Label = L.T("VAT return"), Route = "/tax/returns", Icon = "receipt", RequiredPermission = Permissions.TaxReturn },
                new RoleQuickAction { Id = "adjust-cost", Label = L.T("Adjust inventory cost"), Route = "/inventory/costing", Icon = "calculator", RequiredPermission = Permissions.InventoryCost }
            ],
            Cues =
            [
                new RoleCueDef { Key = "unposted_drafts", Label = L.T("Unposted draft documents"), Route = "/gl/documents?posted=false", Tone = "warning", Unit = L.T("transactions") },
                new RoleCueDef { Key = "pending_approvals_me", Label = L.T("Awaiting my approval"), Route = "/governance/approvals?tab=pending", Tone = "warning", Unit = L.T("transactions") },
                new RoleCueDef { Key = "open_vat_returns", Label = L.T("Tax returns to submit"), Route = "/tax/returns", Tone = "info", Unit = L.T("periods") },
                new RoleCueDef { Key = "unposted_bank_recs", Label = L.T("Bank reconciliations to post"), Route = "/banking/reconciliation", Tone = "info", Unit = L.T("documents") },
                new RoleCueDef { Key = "overdue_ar", Label = L.T("Overdue receivable invoices"), Route = "/ar/ledger?overdue=true", Tone = "danger", Unit = L.T("transactions") },
                new RoleCueDef { Key = "overdue_ap", Label = L.T("Overdue payable bills"), Route = "/ap/ledger?overdue=true", Tone = "danger", Unit = L.T("transactions") }
            ]
        },
        new RoleCenterProfile
        {
            RoleCode = RoleCenterCodes.SalesClerk,
            Title = L.T("Sales order processing center"),
            Subtitle = L.T("Customer quotes, sales order shipping, invoicing and overdue receivable follow-up"),
            DefaultRoute = "/trade/sales-orders",
            PinnedMenus = [L.T("Sales order"), L.T("Customer records"), L.T("Sales invoicing"), L.T("Shipped, not invoiced (SNI)"), L.T("Receivables aging")],
            QuickActions =
            [
                new RoleQuickAction { Id = "new-so", Label = L.T("New sales order"), Route = "/trade/sales-orders/new", Icon = "shopping-cart", RequiredPermission = Permissions.TradeWrite },
                new RoleQuickAction { Id = "new-si", Label = L.T("Direct sales invoicing"), Route = "/ar/invoices/new", Icon = "file-text", RequiredPermission = Permissions.ArWrite },
                new RoleQuickAction { Id = "new-cust", Label = L.T("Maintain customer cards"), Route = "/ar/customers", Icon = "users", RequiredPermission = Permissions.ArWrite },
                new RoleQuickAction { Id = "price-quote", Label = L.T("Tiered price inquiry"), Route = "/trade/pricing", Icon = "tag", RequiredPermission = Permissions.TradeRead }
            ],
            Cues =
            [
                new RoleCueDef { Key = "open_sales_orders", Label = L.T("Open sales orders"), Route = "/trade/sales-orders?status=open", Tone = "info", Unit = L.T("orders") },
                new RoleCueDef { Key = "sni_lines", Label = L.T("Shipped not invoiced (SNI)"), Route = "/trade/sales-orders?filter=sni", Tone = "warning", Unit = L.T("Lines") },
                new RoleCueDef { Key = "overdue_ar", Label = L.T("Customer overdue receivables"), Route = "/ar/ledger?overdue=true", Tone = "danger", Unit = L.T("transactions") },
                new RoleCueDef { Key = "unposted_returns", Label = L.T("Unposted returns/credit memos"), Route = "/gl/documents?kind=credit-memo", Tone = "warning", Unit = L.T("transactions") },
                new RoleCueDef { Key = "pending_approvals_me", Label = L.T("Awaiting my approval"), Route = "/governance/approvals?tab=pending", Tone = "default", Unit = L.T("transactions") }
            ]
        },
        new RoleCenterProfile
        {
            RoleCode = RoleCenterCodes.PurchasingAgent,
            Title = L.T("Purchasing and payables workbench"),
            Subtitle = L.T("Purchase requisitions, purchase order receipts, provisional invoice matching (RNI) and vendor settlement"),
            DefaultRoute = "/trade/purchase-orders",
            PinnedMenus = [L.T("Purchase order"), L.T("Purchase requisition"), L.T("Vendor records"), L.T("Received, not invoiced (RNI)"), L.T("Payables aging")],
            QuickActions =
            [
                new RoleQuickAction { Id = "new-po", Label = L.T("New purchase order"), Route = "/trade/purchase-orders/new", Icon = "shopping-bag", RequiredPermission = Permissions.TradeWrite },
                new RoleQuickAction { Id = "new-req", Label = L.T("New purchase requisition"), Route = "/trade/requisitions/new", Icon = "clipboard-list", RequiredPermission = Permissions.TradeWrite },
                new RoleQuickAction { Id = "new-pi", Label = L.T("Enter purchase invoice"), Route = "/ap/invoices/new", Icon = "file-text", RequiredPermission = Permissions.ApWrite },
                new RoleQuickAction { Id = "vendors", Label = L.T("Vendor master data"), Route = "/ap/vendors", Icon = "truck", RequiredPermission = Permissions.ApRead }
            ],
            Cues =
            [
                new RoleCueDef { Key = "open_purchase_orders", Label = L.T("Open purchase orders"), Route = "/trade/purchase-orders?status=open", Tone = "info", Unit = L.T("orders") },
                new RoleCueDef { Key = "rni_lines", Label = L.T("Received not invoiced (RNI)"), Route = "/trade/purchase-orders?filter=rni", Tone = "warning", Unit = L.T("Lines") },
                new RoleCueDef { Key = "overdue_ap", Label = L.T("Overdue payable bills"), Route = "/ap/ledger?overdue=true", Tone = "danger", Unit = L.T("transactions") },
                new RoleCueDef { Key = "unposted_returns", Label = L.T("Unposted returns/credit memos"), Route = "/gl/documents?kind=credit-memo", Tone = "warning", Unit = L.T("transactions") },
                new RoleCueDef { Key = "pending_approvals_me", Label = L.T("Awaiting my approval"), Route = "/governance/approvals?tab=pending", Tone = "default", Unit = L.T("transactions") }
            ]
        },
        new RoleCenterProfile
        {
            RoleCode = RoleCenterCodes.WarehouseManager,
            Title = L.T("Warehouse and logistics manager workbench"),
            Subtitle = L.T("Put-away, pick and ship, bin transfers, multiple units of measure and variant management"),
            DefaultRoute = "/wms/activities",
            PinnedMenus = [L.T("Warehouse operations (put-away/pick)"), L.T("Transfer order"), L.T("Bin stock"), L.T("Items and variants"), L.T("Multiple units of measure")],
            QuickActions =
            [
                new RoleQuickAction { Id = "wms-act", Label = L.T("Warehouse put-away/pick operations"), Route = "/wms/activities", Icon = "package", RequiredPermission = Permissions.InventoryWrite },
                new RoleQuickAction { Id = "transfer", Label = L.T("Two-step warehouse transfer order"), Route = "/wms/transfers", Icon = "repeat", RequiredPermission = Permissions.InventoryWrite },
                new RoleQuickAction { Id = "uoms", Label = L.T("Item units of measure"), Route = "/settings/bc-config?tab=uoms", Icon = "ruler", RequiredPermission = Permissions.InventoryRead },
                new RoleQuickAction { Id = "variants", Label = L.T("Item variant management"), Route = "/settings/bc-config?tab=variants", Icon = "layers", RequiredPermission = Permissions.InventoryRead }
            ],
            Cues =
            [
                new RoleCueDef { Key = "to_receive_orders", Label = L.T("Purchase orders awaiting receipt"), Route = "/trade/purchase-orders?status=open", Tone = "info", Unit = L.T("orders") },
                new RoleCueDef { Key = "to_ship_orders", Label = L.T("Sales orders awaiting shipment"), Route = "/trade/sales-orders?status=open", Tone = "warning", Unit = L.T("orders") },
                new RoleCueDef { Key = "rni_lines", Label = L.T("Received, not invoiced"), Route = "/trade/purchase-orders?filter=rni", Tone = "default", Unit = L.T("Lines") },
                new RoleCueDef { Key = "sni_lines", Label = L.T("Shipped, not invoiced"), Route = "/trade/sales-orders?filter=sni", Tone = "default", Unit = L.T("Lines") },
                new RoleCueDef { Key = "total_items", Label = L.T("Total item records"), Route = "/inventory/items", Tone = "success", Unit = L.T("kinds") },
                new RoleCueDef { Key = "blocked_items", Label = L.T("Blocked items"), Route = "/inventory/items?blocked=true", Tone = "danger", Unit = L.T("kinds") }
            ]
        },
        new RoleCenterProfile
        {
            RoleCode = RoleCenterCodes.CFO,
            Title = L.T("CFO financial insights center"),
            Subtitle = L.T("Cash position, receivable/payable risk, large approvals and operating report overview"),
            DefaultRoute = "/reports/financial",
            PinnedMenus = [L.T("Financial reports"), L.T("Funds and cash flow"), L.T("Receivables aging"), L.T("Payables aging"), L.T("Approval center"), L.T("Tax overview")],
            QuickActions =
            [
                new RoleQuickAction { Id = "fin-reports", Label = L.T("Income statement / balance sheet"), Route = "/reports/financial", Icon = "bar-chart", RequiredPermission = Permissions.ReportsRead },
                new RoleQuickAction { Id = "approvals", Label = L.T("Approval to-do center"), Route = "/governance/approvals?tab=pending", Icon = "check-circle", RequiredPermission = Permissions.BooksRead },
                new RoleQuickAction { Id = "cash", Label = L.T("Bank account funds"), Route = "/banking/accounts", Icon = "wallet", RequiredPermission = Permissions.BankRead },
                new RoleQuickAction { Id = "trial-balance", Label = L.T("Trial balance"), Route = "/reports/trial-balance", Icon = "scale", RequiredPermission = Permissions.ReportsRead }
            ],
            Cues =
            [
                new RoleCueDef { Key = "cash_balance", Label = L.T("Bank fund balance"), Route = "/banking/accounts", Tone = "success", Unit = L.T("CNY") },
                new RoleCueDef { Key = "open_ar_balance", Label = L.T("Total open receivables"), Route = "/ar/ledger", Tone = "info", Unit = L.T("CNY") },
                new RoleCueDef { Key = "open_ap_balance", Label = L.T("Total open payables"), Route = "/ap/ledger", Tone = "warning", Unit = L.T("CNY") },
                new RoleCueDef { Key = "overdue_ar", Label = L.T("Overdue receivable risk"), Route = "/ar/ledger?overdue=true", Tone = "danger", Unit = L.T("transactions") },
                new RoleCueDef { Key = "pending_approvals_me", Label = L.T("Documents awaiting my approval"), Route = "/governance/approvals?tab=pending", Tone = "warning", Unit = L.T("transactions") },
                new RoleCueDef { Key = "overdue_approvals", Label = L.T("Overdue approvals in all books"), Route = "/governance/approvals?tab=overdue", Tone = "danger", Unit = L.T("transactions") }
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
                cue.Description = L.T("Uninvoiced amount {0:N2}", m.OpenSalesAmount);
                break;
            case "open_purchase_orders":
                cue.Count = m.OpenPurchaseOrders;
                cue.Amount = m.OpenPurchaseAmount;
                cue.Description = L.T("Uninvoiced amount {0:N2}", m.OpenPurchaseAmount);
                break;
            case "rni_lines":
                cue.Count = m.RniCount;
                cue.Amount = m.RniAmount;
                cue.Description = L.T("Provisional amount {0:N2}", m.RniAmount);
                break;
            case "sni_lines":
                cue.Count = m.SniCount;
                cue.Amount = m.SniAmount;
                cue.Description = L.T("Amount to invoice {0:N2}", m.SniAmount);
                break;
            case "overdue_ar":
                cue.Count = m.OverdueArCount;
                cue.Amount = m.OverdueArAmount;
                cue.Description = L.T("Overdue amount in local currency {0:N2}", m.OverdueArAmount);
                break;
            case "overdue_ap":
                cue.Count = m.OverdueApCount;
                cue.Amount = m.OverdueApAmount;
                cue.Description = L.T("Overdue amount in local currency {0:N2}", m.OverdueApAmount);
                break;
            case "open_ar_balance":
                cue.Count = m.OverdueArCount;
                cue.Amount = m.OpenArAmount;
                cue.Description = L.T("Currently open receivables {0:N2} (of which {1} overdue)", m.OpenArAmount, m.OverdueArCount);
                break;
            case "open_ap_balance":
                cue.Count = m.OverdueApCount;
                cue.Amount = m.OpenApAmount;
                cue.Description = L.T("Currently open payables {0:N2} (of which {1} overdue)", m.OpenApAmount, m.OverdueApCount);
                break;
            case "cash_balance":
                cue.Count = 0;
                cue.Amount = m.CashBalance;
                cue.Description = L.T("Bank account balances converted to local currency {0:N2}", m.CashBalance);
                break;
            case "unposted_drafts":
                cue.Count = m.UnpostedDrafts;
                cue.Description = L.T("Vouchers and business drafts not yet posted");
                break;
            case "unposted_returns":
                cue.Count = m.UnpostedReturns;
                cue.Description = L.T("Sales/purchase credit and return documents not yet posted");
                break;
            case "open_vat_returns":
                cue.Count = m.OpenVatReturns;
                cue.Description = L.T("VAT returns that are open or released");
                break;
            case "unposted_bank_recs":
                cue.Count = m.UnpostedBankRecs;
                cue.Description = L.T("Bank reconciliation statements not yet posted");
                break;
            case "pending_approvals_me":
                cue.Count = m.PendingApprovalsForMe;
                cue.Description = L.T("Approval requests that need the current user");
                break;
            case "all_pending_approvals":
                cue.Count = m.AllPendingApprovals;
                cue.Description = L.T("All approval requests in progress in the book");
                break;
            case "overdue_approvals":
                cue.Count = m.OverdueApprovals;
                cue.Description = L.T("Approval steps past their SLA deadline");
                break;
            case "to_receive_orders":
                cue.Count = m.ToReceiveOrders;
                cue.Description = L.T("Purchase orders with a quantity still to receive");
                break;
            case "to_ship_orders":
                cue.Count = m.ToShipOrders;
                cue.Description = L.T("Sales orders with a quantity still to ship");
                break;
            case "total_items":
                cue.Count = m.TotalItems;
                cue.Description = L.T("Total item master records in the book");
                break;
            case "blocked_items":
                cue.Count = m.BlockedItems;
                cue.Description = L.T("Items that are blocked or blocked for sales/purchases");
                break;
            case "closed_months":
                cue.Count = m.ClosedMonths;
                cue.Description = L.T("Accounting months locked by period close");
                break;
            case "book_members":
                cue.Count = m.BookMembers;
                cue.Description = L.T("Members with access to the current book");
                break;
            case "user_posting_setups":
                cue.Count = m.UserPostingSetups;
                cue.Description = L.T("Users with their own posting time window configured");
                break;
            case "dimensions_count":
                cue.Count = m.DimensionsCount;
                cue.Description = L.T("Number of dimensions defined");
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
                L.T("Invalid role center code: {0} (available: {1})", overrideRole, string.Join(" / ", RoleCenterCodes.All)));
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

    /// Units of measure, variants: either "Setup view" or "Inventory view" can read them. What is given to the unified entry is whichever the caller has; when the caller has neither, the error is for "Setup view", as before.
    string SettingsOrInventoryRead(Caller c) =>
        !access.HasPermission(c.UserId, c.BookId, Permissions.SettingsRead)
        && access.HasPermission(c.UserId, c.BookId, Permissions.InventoryRead)
            ? Permissions.InventoryRead
            : Permissions.SettingsRead;

    /// Units of measure, variants: either "Setup manage" or "Inventory edit" can change them; when the caller has neither, the error is for "Setup manage".
    string SettingsOrInventoryWrite(Caller c) =>
        !access.HasPermission(c.UserId, c.BookId, Permissions.SettingsManage)
        && access.HasPermission(c.UserId, c.BookId, Permissions.InventoryWrite)
            ? Permissions.InventoryWrite
            : Permissions.SettingsManage;

    static string? ResolveCanonicalItemCodeOrRaw(GlBook gl, string? itemCode)
    {
        if (string.IsNullOrWhiteSpace(itemCode)) return null;
        var (_, canonical) = ResolveItemIdentity(gl, itemCode.Trim());
        return canonical;
    }

    static (ItemId ItemId, string CanonicalCode) ResolveItemIdentity(GlBook gl, string rawItemCode)
    {
        var (itemId, canonicalCode, _) = ResolveItemIdentityWithBaseUnit(gl, rawItemCode);
        return (itemId, canonicalCode);
    }

    static (ItemId ItemId, string CanonicalCode, string? BaseUnit) ResolveItemIdentityWithBaseUnit(GlBook gl, string rawItemCode)
    {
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
        m.Items.ByNoIgnoreCase(key)
        ?? m.Items.ByNameIgnoreCase(key);

    static Contact? FindContactInBook(BcMaster m, string key) =>
        m.Contacts.ByCodeIgnoreCase(key)
        ?? m.Contacts.ByNameIgnoreCase(key);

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
        DefaultDimEntityType.Account => L.T("G/L account"),
        DefaultDimEntityType.Item => L.T("Item"),
        DefaultDimEntityType.Customer => L.T("Customer"),
        DefaultDimEntityType.Vendor => L.T("Vendor"),
        DefaultDimEntityType.Bank => L.T("Bank account"),
        _ => L.T("Entity")
    };

    static string NormalizeRequired(string? value, string label)
    {
        var v = value?.Trim() ?? "";
        if (v.Length == 0)
            throw new ValidationDomainException(L.T("{0} cannot be empty", label));
        return v;
    }

    static string NormalizeCode(string? value, string label) =>
        NormalizeRequired(value, label).ToUpperInvariant();

    sealed class BookBcConfigState
    {
        public object Sync { get; } = new();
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
