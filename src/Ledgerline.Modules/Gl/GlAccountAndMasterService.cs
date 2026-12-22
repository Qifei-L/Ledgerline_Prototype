using System.Security.Cryptography;
using System.Text;
using Ledgerline.Modules.Foundation;
using Ledgerline.Core.Primitives;
using Ledgerline.Modules.Gl;
using Ledgerline.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Gl;

public sealed record CreateGlAccountRequest(
    string Code,
    string Name,
    AccountType AccountType,
    IncomeBalance IncomeBalance,
    AccountCategory Category,
    bool DirectPosting = true,
    bool Blocked = false,
    DebitCreditRestriction DebitCredit = DebitCreditRestriction.Both,
    SourceCurrencyPosting SourceCurrencyPosting = SourceCurrencyPosting.Any,
    string? SourceCurrencyCode = null,
    int Indentation = 0,
    string? Totaling = null);

public sealed record UpdateGlAccountRequest(
    string Name,
    AccountType AccountType,
    IncomeBalance IncomeBalance,
    AccountCategory Category,
    bool DirectPosting,
    bool Blocked,
    DebitCreditRestriction DebitCredit,
    SourceCurrencyPosting SourceCurrencyPosting,
    string? SourceCurrencyCode,
    int Indentation,
    string? Totaling,
    int ExpectedVersion,
    string? NewCode = null);

public sealed record SaveCurrencyRequest(
    string Code,
    string Name,
    string Symbol,
    decimal AmountRoundingPrecision = 0.01m,
    decimal UnitAmountRoundingPrecision = 0.0001m,
    int? RealizedGainsAccountId = null,
    int? RealizedLossesAccountId = null,
    int? UnrealizedGainsAccountId = null,
    int? UnrealizedLossesAccountId = null);

public sealed record SaveExchangeRateRequest(
    string CurrencyCode,
    DateOnly StartingDate,
    decimal CurrencyAmount,
    decimal RelationalAmount);

public sealed record SaveAccountDefaultDimensionRequest(
    int AccountId,
    string DimensionCode,
    string? DimensionValueCode,
    DefaultDimensionPosting ValuePosting);

public sealed class GlAccountService(IBookContextFactory factory)
{
    public Task<List<GlAccount>> ListAccountsAsync(CallerContext caller, string? search = null, bool postingOnly = false, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.GlAccounts.AsQueryable();
            if (postingOnly) q = q.Where(x => x.AccountType == AccountType.Posting);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLowerInvariant();
                q = q.Where(x => x.Code.ToLower().Contains(term) || x.Name.ToLower().Contains(term));
            }
            return q.OrderBy(x => x.Code).ToListAsync(ct);
        }, ct);

    public Task<GlAccount> GetAccountAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.GlAccounts.FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundDomainException($"G/L Account #{id} was not found."), ct);

    public Task<GlAccount> CreateAccountAsync(CallerContext caller, CreateGlAccountRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "account_code");
        if (string.IsNullOrWhiteSpace(req.Name))
            throw new ValidationDomainException("Account name is required.");
        string? srcCcy = string.IsNullOrWhiteSpace(req.SourceCurrencyCode)
            ? null
            : CodeNormalizer.NormalizeCurrency(req.SourceCurrencyCode, "source_currency_code");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            if (await db.GlAccounts.AnyAsync(x => x.Code == code, ct))
                throw new ConflictDomainException($"G/L Account '{code}' already exists.");

            var acct = new GlAccount
            {
                Code = code,
                Name = req.Name.Trim(),
                AccountType = req.AccountType,
                IncomeBalance = req.IncomeBalance,
                Category = req.Category,
                DirectPosting = req.AccountType == AccountType.Posting && req.DirectPosting,
                Blocked = req.Blocked,
                DebitCredit = req.DebitCredit,
                SourceCurrencyPosting = req.SourceCurrencyPosting,
                SourceCurrencyCode = srcCcy,
                Indentation = Math.Clamp(req.Indentation, 0, 8),
                Totaling = string.IsNullOrWhiteSpace(req.Totaling) ? null : req.Totaling.Trim()
            };
            db.GlAccounts.Add(acct);
            FoundationService.RecordChange(db, "gl_account", code, "Insert", "name", "", acct.Name, caller.Email);
            return acct;
        }, ct);
    }

    public Task<GlAccount> UpdateAccountAsync(CallerContext caller, int id, UpdateGlAccountRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Name))
            throw new ValidationDomainException("Account name is required.");
        string? srcCcy = string.IsNullOrWhiteSpace(req.SourceCurrencyCode)
            ? null
            : CodeNormalizer.NormalizeCurrency(req.SourceCurrencyCode, "source_currency_code");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var acct = await db.GlAccounts.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"G/L Account #{id} was not found.");
            if (acct.Version != req.ExpectedVersion)
                throw new ConflictDomainException($"G/L Account '{acct.Code}' was modified by another user. Refresh and retry.");

            if (acct.AccountType == AccountType.Posting && req.AccountType != AccountType.Posting &&
                await db.GlEntries.AnyAsync(e => e.AccountId == id, ct))
                throw new ValidationDomainException($"Account '{acct.Code}' has posted entries and must remain a Posting account.");

            if (!string.IsNullOrWhiteSpace(req.NewCode))
            {
                var normalizedNewCode = CodeNormalizer.NormalizeCode(req.NewCode, "account_code");
                if (!string.Equals(normalizedNewCode, acct.Code, StringComparison.Ordinal))
                {
                    if (await db.GlEntries.AnyAsync(e => e.AccountId == id, ct))
                        throw new ConflictDomainException($"Account '{acct.Code}' has posted G/L entries; its account number cannot be changed.");
                    if (await db.GlAccounts.AnyAsync(x => x.Code == normalizedNewCode && x.Id != id, ct))
                        throw new ConflictDomainException($"G/L Account '{normalizedNewCode}' already exists.");
                    FoundationService.RecordDiff(db, "gl_account", acct.Code, "code", acct.Code, normalizedNewCode, caller.Email);
                    acct.Code = normalizedNewCode;
                }
            }

            FoundationService.RecordDiff(db, "gl_account", acct.Code, "name", acct.Name, req.Name.Trim(), caller.Email);
            FoundationService.RecordDiff(db, "gl_account", acct.Code, "direct_posting", acct.DirectPosting.ToString(), req.DirectPosting.ToString(), caller.Email);
            FoundationService.RecordDiff(db, "gl_account", acct.Code, "blocked", acct.Blocked.ToString(), req.Blocked.ToString(), caller.Email);

            acct.Name = req.Name.Trim();
            acct.AccountType = req.AccountType;
            acct.IncomeBalance = req.IncomeBalance;
            acct.Category = req.Category;
            acct.DirectPosting = req.AccountType == AccountType.Posting && req.DirectPosting;
            acct.Blocked = req.Blocked;
            acct.DebitCredit = req.DebitCredit;
            acct.SourceCurrencyPosting = req.SourceCurrencyPosting;
            acct.SourceCurrencyCode = srcCcy;
            acct.Indentation = Math.Clamp(req.Indentation, 0, 8);
            acct.Totaling = string.IsNullOrWhiteSpace(req.Totaling) ? null : req.Totaling.Trim();
            acct.Version += 1;
            acct.UpdatedAt = DateTime.UtcNow;
            return acct;
        }, ct);
    }

    public Task DeleteAccountAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var acct = await db.GlAccounts.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"G/L Account #{id} was not found.");
            if (await db.GlEntries.AnyAsync(e => e.AccountId == id, ct))
                throw new ConflictDomainException($"Account '{acct.Code}' has posted G/L entries and cannot be deleted. Block it instead.");
            var setup = await db.GlSetups.FirstOrDefaultAsync(s => s.Id == 1, ct);
            if (setup != null && (setup.RetainedEarningsAccountId == id || setup.AcyRoundingAccountId == id))
                throw new ConflictDomainException($"Account '{acct.Code}' is configured in G/L Setup and cannot be deleted.");

            db.GlAccounts.Remove(acct);
            FoundationService.RecordChange(db, "gl_account", acct.Code, "Delete", "code", acct.Code, "", caller.Email);
            return true;
        }, ct);
    }

    private static readonly HashSet<string> ControlAccountCodes = new(StringComparer.Ordinal)
    {
        "1010", "1100", "1200", "1210", "1220", "1300", "1500", "1510", "2000", "2100", "2110", "2120", "2130"
    };

    public Task<int> SeedStandardCoaAsync(CallerContext caller, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var starter = new (string Code, string Name, AccountType Type, IncomeBalance Ib, AccountCategory Cat, bool Direct)[]
            {
                ("1000", "Cash on Hand", AccountType.Posting, IncomeBalance.BalanceSheet, AccountCategory.Assets, true),
                ("1010", "Operating Bank Account", AccountType.Posting, IncomeBalance.BalanceSheet, AccountCategory.Assets, true),
                ("1100", "Accounts Receivable", AccountType.Posting, IncomeBalance.BalanceSheet, AccountCategory.Assets, false),
                ("1200", "Inventory", AccountType.Posting, IncomeBalance.BalanceSheet, AccountCategory.Assets, false),
                ("1300", "Input VAT Receivable", AccountType.Posting, IncomeBalance.BalanceSheet, AccountCategory.Assets, true),
                ("1500", "Office Equipment", AccountType.Posting, IncomeBalance.BalanceSheet, AccountCategory.Assets, true),
                ("1510", "Accumulated Depreciation", AccountType.Posting, IncomeBalance.BalanceSheet, AccountCategory.Assets, true),
                ("2000", "Accounts Payable", AccountType.Posting, IncomeBalance.BalanceSheet, AccountCategory.Liabilities, false),
                ("2100", "Output VAT Payable", AccountType.Posting, IncomeBalance.BalanceSheet, AccountCategory.Liabilities, true),
                ("2200", "Accrued Expenses", AccountType.Posting, IncomeBalance.BalanceSheet, AccountCategory.Liabilities, true),
                ("3000", "Share Capital", AccountType.Posting, IncomeBalance.BalanceSheet, AccountCategory.Equity, true),
                ("3100", "Retained Earnings", AccountType.Posting, IncomeBalance.BalanceSheet, AccountCategory.Equity, true),
                ("4000", "Sales Revenue", AccountType.Posting, IncomeBalance.IncomeStatement, AccountCategory.Income, true),
                ("4100", "Service Revenue", AccountType.Posting, IncomeBalance.IncomeStatement, AccountCategory.Income, true),
                ("4900", "FX Realized Gains", AccountType.Posting, IncomeBalance.IncomeStatement, AccountCategory.Income, true),
                ("5000", "Cost of Goods Sold", AccountType.Posting, IncomeBalance.IncomeStatement, AccountCategory.CostOfGoodsSold, true),
                ("6000", "Salaries & Wages", AccountType.Posting, IncomeBalance.IncomeStatement, AccountCategory.Expense, true),
                ("6100", "Office Rent Expense", AccountType.Posting, IncomeBalance.IncomeStatement, AccountCategory.Expense, true),
                ("6200", "Utilities & Telecom", AccountType.Posting, IncomeBalance.IncomeStatement, AccountCategory.Expense, true),
                ("6300", "Bank Charges", AccountType.Posting, IncomeBalance.IncomeStatement, AccountCategory.Expense, true),
                ("6900", "FX Realized Losses", AccountType.Posting, IncomeBalance.IncomeStatement, AccountCategory.Expense, true)
            };

            var added = 0;
            foreach (var s in starter)
            {
                if (await db.GlAccounts.AnyAsync(a => a.Code == s.Code, ct)) continue;
                db.GlAccounts.Add(new GlAccount
                {
                    Code = s.Code,
                    Name = s.Name,
                    AccountType = s.Type,
                    IncomeBalance = s.Ib,
                    Category = s.Cat,
                    DirectPosting = s.Direct && !ControlAccountCodes.Contains(s.Code)
                });
                added++;
            }
            await db.SaveChangesAsync(ct);

            var setup = await db.GlSetups.FirstOrDefaultAsync(x => x.Id == 1, ct);
            var re = await db.GlAccounts.FirstOrDefaultAsync(x => x.Code == "3100", ct);
            if (setup != null && setup.RetainedEarningsAccountId == null && re != null)
                setup.RetainedEarningsAccountId = re.Id;

            if (added > 0)
                FoundationService.RecordChange(db, "gl_account", "STARTER", "Insert", "count", "", added.ToString(), caller.Email);
            return added;
        }, ct);
    }
}

public sealed class CurrencyService(IBookContextFactory factory)
{
    public Task<List<Currency>> ListCurrenciesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.Currencies.OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<Currency> UpsertCurrencyAsync(CallerContext caller, SaveCurrencyRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCurrency(req.Code);
        _ = new RoundingPrecision(req.AmountRoundingPrecision);
        _ = new RoundingPrecision(req.UnitAmountRoundingPrecision);

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var setup = await db.GlSetups.FirstOrDefaultAsync(x => x.Id == 1, ct);
            if (setup != null && setup.LcyCode == code)
                throw new ValidationDomainException($"'{code}' is the book's base currency (LCY) and does not belong in the foreign currencies table.");

            var existing = await db.Currencies.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (existing == null)
            {
                var c = new Currency
                {
                    Code = code,
                    Name = string.IsNullOrWhiteSpace(req.Name) ? code : req.Name.Trim(),
                    Symbol = req.Symbol.Trim(),
                    AmountRoundingPrecision = req.AmountRoundingPrecision,
                    UnitAmountRoundingPrecision = req.UnitAmountRoundingPrecision,
                    RealizedGainsAccountId = req.RealizedGainsAccountId,
                    RealizedLossesAccountId = req.RealizedLossesAccountId,
                    UnrealizedGainsAccountId = req.UnrealizedGainsAccountId,
                    UnrealizedLossesAccountId = req.UnrealizedLossesAccountId
                };
                db.Currencies.Add(c);
                FoundationService.RecordChange(db, "currency", code, "Insert", "code", "", code, caller.Email);
                return c;
            }

            existing.Name = string.IsNullOrWhiteSpace(req.Name) ? code : req.Name.Trim();
            existing.Symbol = req.Symbol.Trim();
            existing.AmountRoundingPrecision = req.AmountRoundingPrecision;
            existing.UnitAmountRoundingPrecision = req.UnitAmountRoundingPrecision;
            existing.RealizedGainsAccountId = req.RealizedGainsAccountId;
            existing.RealizedLossesAccountId = req.RealizedLossesAccountId;
            existing.UnrealizedGainsAccountId = req.UnrealizedGainsAccountId;
            existing.UnrealizedLossesAccountId = req.UnrealizedLossesAccountId;
            existing.Version += 1;
            FoundationService.RecordChange(db, "currency", code, "Modify", "name", "", existing.Name, caller.Email);
            return existing;
        }, ct);
    }

    public Task<List<ExchangeRate>> ListExchangeRatesAsync(CallerContext caller, string? currencyCode = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.ExchangeRates.AsQueryable();
            if (!string.IsNullOrWhiteSpace(currencyCode))
            {
                var c = CodeNormalizer.NormalizeCurrency(currencyCode);
                q = q.Where(x => x.CurrencyCode == c);
            }
            return q.OrderBy(x => x.CurrencyCode).ThenByDescending(x => x.StartingDate).ToListAsync(ct);
        }, ct);

    public Task<ExchangeRate> UpsertExchangeRateAsync(CallerContext caller, SaveExchangeRateRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCurrency(req.CurrencyCode);
        if (req.CurrencyAmount <= 0m || req.RelationalAmount <= 0m)
            throw new ValidationDomainException("Currency amount and relational amount must both be > 0.");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            if (!await db.Currencies.AnyAsync(c => c.Code == code, ct))
                throw new NotFoundDomainException($"Currency '{code}' does not exist.");

            var existing = await db.ExchangeRates.FirstOrDefaultAsync(x => x.CurrencyCode == code && x.StartingDate == req.StartingDate, ct);
            if (existing == null)
            {
                var rate = new ExchangeRate
                {
                    CurrencyCode = code,
                    StartingDate = req.StartingDate,
                    CurrencyAmount = req.CurrencyAmount,
                    RelationalAmount = req.RelationalAmount
                };
                db.ExchangeRates.Add(rate);
                FoundationService.RecordChange(db, "exchange_rate", $"{code}@{req.StartingDate:yyyy-MM-dd}", "Insert", "rate", "", $"{req.CurrencyAmount}:{req.RelationalAmount}", caller.Email);
                return rate;
            }

            existing.CurrencyAmount = req.CurrencyAmount;
            existing.RelationalAmount = req.RelationalAmount;
            FoundationService.RecordChange(db, "exchange_rate", $"{code}@{req.StartingDate:yyyy-MM-dd}", "Modify", "rate", "", $"{req.CurrencyAmount}:{req.RelationalAmount}", caller.Email);
            return existing;
        }, ct);
    }

    public static async Task<decimal> ConvertToLcyAsync(BookDbContext db, string currencyCode, decimal foreignAmount, DateOnly postingDate, RoundingPrecision lcyPrecision, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCurrency(currencyCode);
        var rate = await db.ExchangeRates.AsNoTracking()
            .Where(x => x.CurrencyCode == code && x.StartingDate <= postingDate)
            .OrderByDescending(x => x.StartingDate)
            .FirstOrDefaultAsync(ct)
            ?? throw new ValidationDomainException($"No exchange rate found for currency '{code}' on or before {postingDate:yyyy-MM-dd}.");
        var raw = foreignAmount * rate.RelationalAmount / rate.CurrencyAmount;
        return lcyPrecision.Round(raw);
    }

    public static async Task<decimal> ConvertLcyToAcyAsync(BookDbContext db, string acyCode, decimal lcyAmount, DateOnly postingDate, RoundingPrecision acyPrecision, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCurrency(acyCode);
        var rate = await db.ExchangeRates.AsNoTracking()
            .Where(x => x.CurrencyCode == code && x.StartingDate <= postingDate)
            .OrderByDescending(x => x.StartingDate)
            .FirstOrDefaultAsync(ct)
            ?? throw new ValidationDomainException($"No exchange rate found for parallel reporting currency '{code}' on or before {postingDate:yyyy-MM-dd}.");
        var raw = lcyAmount * rate.CurrencyAmount / rate.RelationalAmount;
        return acyPrecision.Round(raw);
    }
}

public sealed class DimensionService(IBookContextFactory factory)
{
    public Task<List<Dimension>> ListDimensionsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.Dimensions.Include(d => d.Values.OrderBy(v => v.Code)).OrderBy(d => d.Code).ToListAsync(ct), ct);

    public Task<Dimension> UpsertDimensionAsync(CallerContext caller, string codeRaw, string name, bool blocked, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(codeRaw, "dimension_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var existing = await db.Dimensions.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (existing == null)
            {
                var d = new Dimension { Code = code, Name = string.IsNullOrWhiteSpace(name) ? code : name.Trim(), Blocked = blocked };
                db.Dimensions.Add(d);
                FoundationService.RecordChange(db, "dimension", code, "Insert", "name", "", d.Name, caller.Email);
                return d;
            }
            existing.Name = string.IsNullOrWhiteSpace(name) ? code : name.Trim();
            existing.Blocked = blocked;
            existing.Version += 1;
            FoundationService.RecordChange(db, "dimension", code, "Modify", "name", "", existing.Name, caller.Email);
            return existing;
        }, ct);
    }

    public Task<DimensionValue> UpsertDimensionValueAsync(CallerContext caller, string dimCodeRaw, string valCodeRaw, string name, bool blocked, CancellationToken ct = default)
    {
        var dimCode = CodeNormalizer.NormalizeCode(dimCodeRaw, "dimension_code");
        var valCode = CodeNormalizer.NormalizeCode(valCodeRaw, "dimension_value_code");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var dim = await db.Dimensions.FirstOrDefaultAsync(x => x.Code == dimCode, ct)
                ?? throw new NotFoundDomainException($"Dimension '{dimCode}' was not found.");
            var existing = await db.DimensionValues.FirstOrDefaultAsync(x => x.DimensionId == dim.Id && x.Code == valCode, ct);
            if (existing == null)
            {
                var v = new DimensionValue
                {
                    DimensionId = dim.Id,
                    Code = valCode,
                    Name = string.IsNullOrWhiteSpace(name) ? valCode : name.Trim(),
                    Blocked = blocked
                };
                db.DimensionValues.Add(v);
                FoundationService.RecordChange(db, "dimension_value", $"{dimCode}:{valCode}", "Insert", "name", "", v.Name, caller.Email);
                return v;
            }
            existing.Name = string.IsNullOrWhiteSpace(name) ? valCode : name.Trim();
            existing.Blocked = blocked;
            existing.Version += 1;
            return existing;
        }, ct);
    }

    public Task<List<AccountDefaultDimension>> ListAccountDefaultDimensionsAsync(CallerContext caller, int? accountId = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.AccountDefaultDimensions.AsQueryable();
            if (accountId.HasValue) q = q.Where(x => x.AccountId == accountId.Value);
            return q.OrderBy(x => x.AccountId).ThenBy(x => x.DimensionCode).ToListAsync(ct);
        }, ct);

    public Task<AccountDefaultDimension> UpsertAccountDefaultDimensionAsync(CallerContext caller, SaveAccountDefaultDimensionRequest req, CancellationToken ct = default)
    {
        var dimCode = CodeNormalizer.NormalizeCode(req.DimensionCode, "dimension_code");
        string? valCode = string.IsNullOrWhiteSpace(req.DimensionValueCode)
            ? null
            : CodeNormalizer.NormalizeCode(req.DimensionValueCode, "dimension_value_code");
        if (req.ValuePosting == DefaultDimensionPosting.SameCode && valCode == null)
            throw new ValidationDomainException("SameCode posting rule requires a Dimension Value Code.");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            if (!await db.GlAccounts.AnyAsync(a => a.Id == req.AccountId, ct))
                throw new NotFoundDomainException($"G/L Account #{req.AccountId} not found.");
            var dim = await db.Dimensions.Include(d => d.Values).FirstOrDefaultAsync(d => d.Code == dimCode, ct)
                ?? throw new NotFoundDomainException($"Dimension '{dimCode}' not found.");
            if (valCode != null && !dim.Values.Any(v => v.Code == valCode))
                throw new ValidationDomainException($"Dimension value '{valCode}' does not exist in dimension '{dimCode}'.");

            var existing = await db.AccountDefaultDimensions.FirstOrDefaultAsync(x => x.AccountId == req.AccountId && x.DimensionCode == dimCode, ct);
            if (existing == null)
            {
                var rule = new AccountDefaultDimension
                {
                    AccountId = req.AccountId,
                    DimensionCode = dimCode,
                    DimensionValueCode = valCode,
                    ValuePosting = req.ValuePosting
                };
                db.AccountDefaultDimensions.Add(rule);
                return rule;
            }
            existing.DimensionValueCode = valCode;
            existing.ValuePosting = req.ValuePosting;
            return existing;
        }, ct);
    }

    public Task DeleteAccountDefaultDimensionAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var existing = await db.AccountDefaultDimensions.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Default dimension rule #{id} not found.");
            db.AccountDefaultDimensions.Remove(existing);
            return true;
        }, ct);
    }

    public static async Task<int?> ResolveOrCreateDimensionSetAsync(BookDbContext db, IDictionary<string, string>? pairs, CancellationToken ct = default)
    {
        if (pairs == null || pairs.Count == 0) return null;

        var normalized = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (k, v) in pairs)
        {
            if (string.IsNullOrWhiteSpace(k) || string.IsNullOrWhiteSpace(v)) continue;
            var dc = CodeNormalizer.NormalizeCode(k, "dimension_code");
            var vc = CodeNormalizer.NormalizeCode(v, "dimension_value_code");
            normalized[dc] = vc;
        }
        if (normalized.Count == 0) return null;

        foreach (var (dc, vc) in normalized)
        {
            var dim = await db.Dimensions.Include(d => d.Values).AsNoTracking().FirstOrDefaultAsync(d => d.Code == dc, ct)
                ?? throw new ValidationDomainException($"Dimension '{dc}' does not exist.");
            if (dim.Blocked)
                throw new ValidationDomainException($"Dimension '{dc}' is blocked.");
            var val = dim.Values.FirstOrDefault(x => x.Code == vc)
                ?? throw new ValidationDomainException($"Dimension value '{vc}' does not exist in dimension '{dc}'.");
            if (val.Blocked)
                throw new ValidationDomainException($"Dimension value '{dc}={vc}' is blocked.");
        }

        var canonical = string.Join(";", normalized.Select(kv => $"{kv.Key}={kv.Value}"));
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();

        var existing = await db.DimensionSets.AsNoTracking().FirstOrDefaultAsync(s => s.SignatureHash == hash, ct);
        if (existing != null) return existing.Id;

        var set = new DimensionSet
        {
            SignatureHash = hash,
            Entries = normalized.Select(kv => new DimensionSetEntry
            {
                DimensionCode = kv.Key,
                DimensionValueCode = kv.Value
            }).ToList()
        };
        db.DimensionSets.Add(set);
        await db.SaveChangesAsync(ct);
        return set.Id;
    }

    public static async Task ValidateAccountDimensionsAsync(BookDbContext db, GlAccount account, int? dimensionSetId, bool systemCreated, CancellationToken ct = default)
    {
        if (systemCreated) return;

        var rules = await db.AccountDefaultDimensions.AsNoTracking()
            .Where(r => r.AccountId == account.Id)
            .ToListAsync(ct);
        if (rules.Count == 0) return;

        var present = new Dictionary<string, string>(StringComparer.Ordinal);
        if (dimensionSetId.HasValue)
        {
            var entries = await db.DimensionSetEntries.AsNoTracking()
                .Where(e => e.DimensionSetId == dimensionSetId.Value)
                .ToListAsync(ct);
            foreach (var e in entries)
                present[e.DimensionCode] = e.DimensionValueCode;
        }

        foreach (var r in rules)
        {
            var has = present.TryGetValue(r.DimensionCode, out var actual);
            switch (r.ValuePosting)
            {
                case DefaultDimensionPosting.CodeMandatory:
                    if (!has)
                        throw new ValidationDomainException($"Account '{account.Code}' requires dimension '{r.DimensionCode}'.");
                    break;
                case DefaultDimensionPosting.SameCode:
                    if (!has || !string.Equals(actual, r.DimensionValueCode, StringComparison.Ordinal))
                        throw new ValidationDomainException($"Account '{account.Code}' requires dimension '{r.DimensionCode}' = '{r.DimensionValueCode}'.");
                    break;
                case DefaultDimensionPosting.NoCode:
                    if (has)
                        throw new ValidationDomainException($"Account '{account.Code}' does not allow dimension '{r.DimensionCode}'.");
                    break;
            }
        }
    }
}
