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

    static ApprovalRequirement NoPosting => L.Cached<ApprovalRequirement>(() => ApprovalRequirement.Exempt(L.T("Writes exchange rates only; nothing is posted")));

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

    /// 账套里存的汇率：来源给的是「1 本位币 = r 外币」，按两个金额原样存「r 外币 = 1 本位币」（如 4081 KHR = 1 USD），不舍入。
    static ExchRateReq BookRate(FetchedExchangeRate r) => ExchRateReq.Pair(r.Date.Date, r.Rate, 1m);

    /// 汇率存在哪个来源名下：来源名，带上是哪家公布的（如 Frankfurter（NBC））。
    static string ProviderLabel(IRateSourceProvider provider, FetchedExchangeRate r) =>
        r.Publisher == "" ? provider.Info.Name : L.T("{0} ({1})", provider.Info.Name, r.Publisher);

    public async Task<RateSyncResult> SyncIntoBookAsync(
        Caller c,
        string sourceCode,
        DateTime date,
        CancellationToken ct = default)
    {
        // 先过权限再去外部拉汇率：没权限的人不会触发外部请求（写入时入口还会再查一次）。
        _exec.Read(c, Permissions.SettingsManage, _ => 0);

        var rec = _books.FindRecord(c.BookId)
            ?? throw new NotFoundDomainException(L.T("Book does not exist: #{0}", c.BookId));

        var provider = ResolveProvider(sourceCode);
        var effectiveDate = date == default ? DateTime.UtcNow.Date : date.Date;
        var query = _exec.Read(c, Permissions.SettingsManage, gl => BookQuery(gl, effectiveDate, []));
        var fetched = await provider.FetchRatesAsync(query, ct);

        if (fetched.Count == 0)
            throw new ArgumentException(L.T("Rate source {0} returned no exchange rate data on {1:yyyy-MM-dd}", provider.Info.Code, effectiveDate));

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
        if (query.Currencies.Count == 0) throw new ArgumentException(L.T("The book has no foreign currency yet"));
        var fetched = await provider.FetchRatesAsync(query, ct);
        if (fetched.Count == 0) throw new RateFetchException(L.T("{0} has no exchange rates for these currencies on {1:yyyy-MM-dd} or the two weeks before: {2}", provider.Info.Name, date, string.Join(L.T(" · "), query.Currencies)));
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
                var row = FinanceOps.PutRates(gl.M, cur, [BookRate(r)], RateSource.Download, ProviderLabel(provider, r))
                    .First(x => x.StartingDate == rateDate);
                saved.Add(r.Publisher == "" ? L.T("{0} ({1:yyyy-MM-dd})", cur, rateDate) : L.T("{0} ({1} {2:yyyy-MM-dd})", cur, r.Publisher, rateDate));
                if (row.Hand != null) kept.Add(cur);
            }
            return new RatePullResult(provider.Info.Name, fetched.Max(r => r.Date).Date, saved, kept, missing);
        }, _ => provider.Info.Code);
    }

    /// 币种汇率页「按区间拉取」：补历史汇率（如账套 2024 年开账、2026 年才加平行币种，先把 2024 ~ 2026 每天的汇率补齐）。
    /// 从一个汇率源取 from ~ to 每个公布日的汇率，只写账套里已有的外币（含平行币种），每天存在来源给出的日期上；
    /// from 是周末、节假日时另存它之前最近的一个公布日。来源里没有的外币列在 Missing 里；一个都没取到就报错。
    /// only：只取这一个外币（币种卡片页上拉取）；空 = 账套全部外币。
    public async Task<RateRangePullResult> PullRangeIntoBookAsync(Caller c, string sourceCode, DateTime from, DateTime to, string? only = null,
        CancellationToken ct = default)
    {
        if (from.Date > to.Date) throw new ArgumentException(L.T("The start date cannot be later than the end date"));
        var provider = ResolveProvider(sourceCode);
        bool Want(GlBook gl, string x) => !x.Equals(gl.M.Company.Currency, StringComparison.OrdinalIgnoreCase)
            && (only == null || x.Equals(only, StringComparison.OrdinalIgnoreCase));
        var query = _exec.Read(c, Permissions.SettingsManage, gl => BookQuery(gl, to.Date,
            gl.M.Currencies.Select(x => x.Code).Where(x => Want(gl, x)).ToList()) with { From = from.Date });
        if (query.Currencies.Count == 0) throw new ArgumentException(L.T("The book has no foreign currency yet"));
        var fetched = await provider.FetchRatesAsync(query, ct);
        if (fetched.Count == 0) throw new RateFetchException(L.T("{0} has no exchange rates for these currencies from {1:yyyy-MM-dd} to {2:yyyy-MM-dd}: {3}", provider.Info.Name, from, to, string.Join(L.T(" · "), query.Currencies)));
        return _exec.Write(c, Permissions.SettingsManage, NoPosting, AuditAction.RatesSynced, gl =>
        {
            var lcy = gl.M.Company.Currency.Trim().ToUpperInvariant();
            var byQuote = fetched.Where(r => r.BaseCurrency.Equals(lcy, StringComparison.OrdinalIgnoreCase) && r.Rate > 0)
                .GroupBy(r => r.QuoteCurrency.Trim().ToUpperInvariant(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.OrderBy(r => r.Date).ToList(), StringComparer.OrdinalIgnoreCase);
            List<RateRangeSaved> saved = [];
            List<string> missing = [];
            var kept = 0;
            foreach (var cur in gl.M.Currencies.Select(x => x.Code).Where(x => Want(gl, x)).Order())
            {
                if (!byQuote.TryGetValue(cur, out var rs)) { missing.Add(cur); continue; }
                // 一个来源名下（如 Frankfurter（NBC））一批写进去。
                foreach (var g in rs.GroupBy(r => r.Publisher))
                {
                    var rows = FinanceOps.PutRates(gl.M, cur, g.Select(BookRate).ToList(),
                        RateSource.Download, ProviderLabel(provider, g.First()));
                    var dates = g.Select(r => r.Date.Date).ToHashSet();
                    kept += rows.Count(x => dates.Contains(x.StartingDate) && x.Hand != null);
                    saved.Add(new RateRangeSaved(cur, g.Key, dates.Count, dates.Min(), dates.Max()));
                }
            }
            return new RateRangePullResult(provider.Info.Name, from.Date, to.Date, saved, kept, missing);
        }, _ => provider.Info.Code);
    }

    /// 账套最早一笔总账分录的日期（「按区间拉取」默认从这天起，补齐开账以来的汇率）；还没有分录时为 null。
    public DateTime? FirstEntryDate(Caller c) =>
        _exec.Read(c, Permissions.SettingsManage, gl => gl.Entries.MinDate());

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

                var existingCur = gl.M.Currencies.FirstOrDefault(c => c.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
                var targetCode = existingCur?.Code ?? code;
                if (existingCur == null)
                {
                    FinanceOps.PutCurrency(gl.M, targetCode, new CurrencyReq(
                        Description: CurrencyName(targetCode),
                        Decimals: DefaultDecimals(targetCode)));
                    currenciesAdded++;
                }

                // The source gives 1 LCY = r.Rate units of it: kept as the two amounts r.Rate (currency) = 1 (LCY).
                FinanceOps.PutRates(gl.M, targetCode, [BookRate(r)], RateSource.Download, ProviderLabel(provider, r));
                ratesRecorded++;
                syncedCurrencies.Add(targetCode);
            }
        }

        return (bookCurrency, rateDate, currenciesAdded, ratesRecorded, syncedCurrencies);
    }

    IRateSourceProvider ResolveProvider(string sourceCode)
    {
        if (string.IsNullOrWhiteSpace(sourceCode))
            throw new ArgumentException(L.T("Specify a rate source (available: {0})", string.Join(" / ", _providers.Keys.OrderBy(k => k))));

        var key = sourceCode.Trim().ToUpperInvariant();
        if (!_providers.TryGetValue(key, out var provider))
            throw new NotFoundDomainException(L.T("Unknown rate source: {0} (available: {1})", sourceCode, string.Join(" / ", _providers.Keys.OrderBy(k => k))));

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
