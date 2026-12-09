using Ledgerline.Application.Governance;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Application.Platform;

/// Coordinates registered central-bank exchange-rate providers (NBC, ECB, BOT, PBOC) and syncs rates into live GlBooks.
public sealed class RateSourceService
{
    readonly IReadOnlyDictionary<string, IRateSourceProvider> _providers;
    readonly MultiBookManager _books;
    readonly BookCommandExecutor _exec;

    static readonly ApprovalRequirement NoPosting = ApprovalRequirement.Exempt("只写汇率，不过账");

    public RateSourceService(
        IEnumerable<IRateSourceProvider> providers,
        MultiBookManager books,
        BookCommandExecutor exec)
    {
        _providers = providers.ToDictionary(p => p.Info.Code.Trim().ToUpperInvariant(), p => p, StringComparer.OrdinalIgnoreCase);
        _books = books;
        _exec = exec;
    }

    public IReadOnlyList<RateSourceInfo> ListSources() =>
        _providers.Values
            .Select(p => p.Info)
            .OrderBy(i => SourceOrder(i.Code))
            .ThenBy(i => i.Code, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public async Task<IReadOnlyList<FetchedExchangeRate>> FetchAsync(
        string sourceCode,
        DateTime date,
        CancellationToken ct = default)
    {
        var provider = ResolveProvider(sourceCode);
        var effectiveDate = date == default ? DateTime.UtcNow.Date : date.Date;
        return await provider.FetchRatesAsync(effectiveDate, ct);
    }

    public async Task<RateSyncResult> SyncIntoBookAsync(
        Caller c,
        string sourceCode,
        DateTime date,
        CancellationToken ct = default)
    {
        // 先过权限再去外部拉汇率：没权限的人不会触发外部请求（写入时入口还会再查一次）。
        _exec.Read(c, Permissions.SettingsManage, _ => 0);

        var rec = _books.FindRecord(c.BookId)
            ?? throw new NotFoundDomainException($"账套不存在：#{c.BookId}");

        var provider = ResolveProvider(sourceCode);
        var effectiveDate = date == default ? DateTime.UtcNow.Date : date.Date;
        var fetched = await provider.FetchRatesAsync(effectiveDate, ct);

        if (fetched.Count == 0)
            throw new ArgumentException($"汇率源 {provider.Info.Code} 在 {effectiveDate:yyyy-MM-dd} 未返回任何汇率数据");

        var (bookCurrency, rateDate, currenciesAdded, ratesRecorded, syncedCurrencies) = _exec.Write(
            c, Permissions.SettingsManage, NoPosting, AuditAction.RatesSynced,
            gl => WriteRates(gl, provider, fetched),
            _ => provider.Info.Code);

        return new RateSyncResult(
            rec.Id,
            rec.Code,
            bookCurrency,
            provider.Info.Code,
            rateDate,
            currenciesAdded,
            ratesRecorded,
            syncedCurrencies,
            DateTime.UtcNow);
    }

    static (string BookCurrency, DateTime RateDate, int CurrenciesAdded, int RatesRecorded, List<string> Synced) WriteRates(
        GlBook gl, IRateSourceProvider provider, IReadOnlyList<FetchedExchangeRate> fetched)
    {
        var syncedCurrencies = new List<string>();
        int currenciesAdded = 0;
        int ratesRecorded = 0;
        string bookCurrency;
        DateTime rateDate;

        {
            bookCurrency = gl.M.Company.Currency.Trim().ToUpperInvariant();
            rateDate = fetched.Max(r => r.Date).Date;

            var baseCurrency = provider.Info.BaseCurrency.Trim().ToUpperInvariant();
            var unitsPerBase = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
            {
                [baseCurrency] = 1m
            };

            foreach (var r in fetched)
            {
                if (r.Rate <= 0) continue;
                var quote = r.QuoteCurrency.Trim().ToUpperInvariant();
                if (string.IsNullOrEmpty(quote)) continue;

                // Normalize rates to the provider's base currency
                if (r.BaseCurrency.Equals(baseCurrency, StringComparison.OrdinalIgnoreCase))
                    unitsPerBase[quote] = r.Rate;
            }

            if (!unitsPerBase.TryGetValue(bookCurrency, out var lcyPerBase) || lcyPerBase <= 0)
                throw new ArgumentException($"汇率源 {provider.Info.Code} 未包含账套本位币 {bookCurrency}，无法换算交叉汇率");

            foreach (var (code, curPerBase) in unitsPerBase.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
            {
                if (code.Equals(bookCurrency, StringComparison.OrdinalIgnoreCase) || curPerBase <= 0)
                    continue;

                // GlBook convention: 1 unit of foreign currency = Rate units of LCY
                // Since 1 Base = lcyPerBase LCY and 1 Base = curPerBase Foreign => 1 Foreign = (lcyPerBase / curPerBase) LCY
                var rawLcyRate = lcyPerBase / curPerBase;
                var rateToLcy = RoundExchangeRate(rawLcyRate);
                if (rateToLcy <= 0) continue;

                var existingCur = gl.M.Currencies.FirstOrDefault(c => c.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
                var targetCode = existingCur?.Code ?? code;
                if (existingCur == null)
                {
                    FinanceOps.PutCurrency(gl.M, targetCode, new CurrencyReq(
                        Description: CurrencyName(targetCode),
                        Decimals: DefaultDecimals(targetCode)));
                    currenciesAdded++;
                }

                FinanceOps.PutRates(gl.M, targetCode, [new ExchRateReq(rateDate, rateToLcy, rateToLcy)], RateSource.Download);
                ratesRecorded++;
                syncedCurrencies.Add(targetCode);
            }
        }

        return (bookCurrency, rateDate, currenciesAdded, ratesRecorded, syncedCurrencies);
    }

    IRateSourceProvider ResolveProvider(string sourceCode)
    {
        if (string.IsNullOrWhiteSpace(sourceCode))
            throw new ArgumentException("请指定汇率源编码（如 NBC / ECB / BOT / PBOC）");

        var key = sourceCode.Trim().ToUpperInvariant();
        if (!_providers.TryGetValue(key, out var provider))
            throw new NotFoundDomainException($"未知汇率源：{sourceCode}（可用：{string.Join(" / ", _providers.Keys.OrderBy(k => k))}）");

        return provider;
    }

    static decimal RoundExchangeRate(decimal raw)
    {
        var r6 = Math.Round(raw, 6, MidpointRounding.AwayFromZero);
        if (r6 > 0) return r6;
        return Math.Round(raw, 8, MidpointRounding.AwayFromZero);
    }

    static int SourceOrder(string code) => code.ToUpperInvariant() switch
    {
        "NBC" => 1,
        "ECB" => 2,
        "BOT" => 3,
        "PBOC" => 4,
        _ => 99
    };

    static int DefaultDecimals(string code) => code.ToUpperInvariant() switch
    {
        "JPY" or "KRW" or "VND" or "KHR" or "IDR" => 0,
        _ => 2
    };

    static string CurrencyName(string code) => code.ToUpperInvariant() switch
    {
        "USD" => "US Dollar",
        "EUR" => "Euro",
        "CNY" => "Chinese Yuan Renminbi",
        "KHR" => "Cambodian Riel",
        "THB" => "Thai Baht",
        "VND" => "Vietnamese Dong",
        "GBP" => "British Pound Sterling",
        "JPY" => "Japanese Yen",
        "SGD" => "Singapore Dollar",
        "HKD" => "Hong Kong Dollar",
        "AUD" => "Australian Dollar",
        "MYR" => "Malaysian Ringgit",
        "CAD" => "Canadian Dollar",
        "CHF" => "Swiss Franc",
        "KRW" => "South Korean Won",
        "IDR" => "Indonesian Rupiah",
        _ => code.ToUpperInvariant()
    };
}
