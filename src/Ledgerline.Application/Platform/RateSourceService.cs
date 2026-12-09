using Ledgerline.Application.Governance;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Application.Platform;

/// 汇率源服务：列出注册的汇率源（IRateSourceProvider），把拉到的汇率换算成本位币写进账套。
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

    /// 不看账套取一天的汇率：按欧元，来源有的币种全部。
    public async Task<IReadOnlyList<FetchedExchangeRate>> FetchAsync(
        string sourceCode,
        DateTime date,
        CancellationToken ct = default)
    {
        var provider = ResolveProvider(sourceCode);
        var effectiveDate = date == default ? DateTime.UtcNow.Date : date.Date;
        return await provider.FetchRatesAsync(new RateQuery(effectiveDate, "EUR", []), ct);
    }

    /// 账套要的汇率：按本位币；currencies 空 = 来源有的全部；带上国家和已有的币种（外币、平行币种），来源据此决定取哪家的数。
    static RateQuery BookQuery(GlBook gl, DateTime date, IReadOnlyList<string> currencies) =>
        new(date, gl.M.Company.Currency.Trim().ToUpperInvariant(), currencies, gl.M.Company.Country,
            gl.M.Currencies.Select(x => x.Code).Concat(gl.M.ParallelCurrencies.Select(p => p.Currency)).Distinct().ToList());

    /// 账套里存的汇率（1 外币 = ? 本位币）：来源给的是「1 本位币 = r 外币」，存 1 / r，不舍入（如 1 KHR = 1/4081 USD），
    /// 换算回去还是来源的数。
    static decimal BookRate(FetchedExchangeRate r) => 1m / r.Rate;

    /// 汇率存在哪个来源名下：来源名，带上是哪家公布的（如 Frankfurter（NBC））。
    static string ProviderLabel(IRateSourceProvider provider, FetchedExchangeRate r) =>
        r.Publisher == "" ? provider.Info.Name : $"{provider.Info.Name}（{r.Publisher}）";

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
        var query = _exec.Read(c, Permissions.SettingsManage, gl => BookQuery(gl, effectiveDate, []));
        var fetched = await provider.FetchRatesAsync(query, ct);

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

    /// 币种汇率页「拉取汇率」：从一个汇率源取这一天的汇率，只写账套里已有的外币（不新增币种），每个币种存在来源给出的日期上
    /// （这天或之前最近的一天）。来源里没有的外币列在 Missing 里，其他照常写；一个都没取到就报错。
    public async Task<RatePullResult> PullIntoBookAsync(Caller c, string sourceCode, DateTime date, CancellationToken ct = default)
    {
        var provider = ResolveProvider(sourceCode);
        var query = _exec.Read(c, Permissions.SettingsManage, gl => BookQuery(gl, date.Date,
            gl.M.Currencies.Select(x => x.Code).Where(x => !x.Equals(gl.M.Company.Currency, StringComparison.OrdinalIgnoreCase)).ToList()));
        if (query.Currencies.Count == 0) throw new ArgumentException("账套里还没有外币");
        var fetched = await provider.FetchRatesAsync(query, ct);
        if (fetched.Count == 0) throw new RateFetchException($"{provider.Info.Name} 在 {date:yyyy-MM-dd} 及之前两周没有这些币种的汇率：{string.Join("、", query.Currencies)}");
        return _exec.Write(c, Permissions.SettingsManage, NoPosting, AuditAction.RatesSynced, gl =>
        {
            var lcy = gl.M.Company.Currency.Trim().ToUpperInvariant();
            var byQuote = fetched.Where(r => r.BaseCurrency.Equals(lcy, StringComparison.OrdinalIgnoreCase))
                .ToDictionary(r => r.QuoteCurrency.Trim().ToUpperInvariant(), StringComparer.OrdinalIgnoreCase);
            List<string> saved = [], kept = [], missing = [];
            foreach (var cur in gl.M.Currencies.Select(x => x.Code).Where(x => !x.Equals(lcy, StringComparison.OrdinalIgnoreCase)).Order())
            {
                if (!byQuote.TryGetValue(cur, out var r) || r.Rate <= 0) { missing.Add(cur); continue; }
                var rateDate = r.Date.Date;
                var rate = BookRate(r);
                var row = FinanceOps.PutRates(gl.M, cur, [new ExchRateReq(rateDate, rate, rate)], RateSource.Download, ProviderLabel(provider, r))
                    .First(x => x.StartingDate == rateDate);
                saved.Add(r.Publisher == "" ? $"{cur}（{rateDate:yyyy-MM-dd}）" : $"{cur}（{r.Publisher} {rateDate:yyyy-MM-dd}）");
                if (row.Hand != null) kept.Add(cur);
            }
            return new RatePullResult(provider.Info.Name, fetched.Max(r => r.Date).Date, saved, kept, missing);
        }, _ => provider.Info.Code);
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

            foreach (var r in fetched.OrderBy(r => r.QuoteCurrency, StringComparer.OrdinalIgnoreCase))
            {
                var code = r.QuoteCurrency.Trim().ToUpperInvariant();
                if (code.Equals(bookCurrency, StringComparison.OrdinalIgnoreCase) || r.Rate <= 0
                    || !r.BaseCurrency.Equals(bookCurrency, StringComparison.OrdinalIgnoreCase))
                    continue;

                // GlBook convention: 1 unit of foreign currency = Rate units of LCY; the source gives 1 LCY = r.Rate units of it.
                var rateToLcy = BookRate(r);

                var existingCur = gl.M.Currencies.FirstOrDefault(c => c.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
                var targetCode = existingCur?.Code ?? code;
                if (existingCur == null)
                {
                    FinanceOps.PutCurrency(gl.M, targetCode, new CurrencyReq(
                        Description: CurrencyName(targetCode),
                        Decimals: DefaultDecimals(targetCode)));
                    currenciesAdded++;
                }

                FinanceOps.PutRates(gl.M, targetCode, [new ExchRateReq(r.Date.Date, rateToLcy, rateToLcy)], RateSource.Download, ProviderLabel(provider, r));
                ratesRecorded++;
                syncedCurrencies.Add(targetCode);
            }
        }

        return (bookCurrency, rateDate, currenciesAdded, ratesRecorded, syncedCurrencies);
    }

    IRateSourceProvider ResolveProvider(string sourceCode)
    {
        if (string.IsNullOrWhiteSpace(sourceCode))
            throw new ArgumentException($"请指定汇率源（可用：{string.Join(" / ", _providers.Keys.OrderBy(k => k))}）");

        var key = sourceCode.Trim().ToUpperInvariant();
        if (!_providers.TryGetValue(key, out var provider))
            throw new NotFoundDomainException($"未知汇率源：{sourceCode}（可用：{string.Join(" / ", _providers.Keys.OrderBy(k => k))}）");

        return provider;
    }

    static int SourceOrder(string code) => code.ToUpperInvariant() switch
    {
        "FRANKFURTER" => 1,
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
