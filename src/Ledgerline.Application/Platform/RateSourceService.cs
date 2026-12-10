using Ledgerline.Application.Governance;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Application.Platform;

/// The rate source service: lists the registered rate sources (IRateSourceProvider) and converts the rates pulled into local currency and writes them into the book.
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

    /// Get one day's rates without looking at the book: in euros, all the currencies the source has.
    public async Task<IReadOnlyList<FetchedExchangeRate>> FetchAsync(
        string sourceCode,
        DateTime date,
        CancellationToken ct = default)
    {
        var provider = ResolveProvider(sourceCode);
        var effectiveDate = date == default ? DateTime.UtcNow.Date : date.Date;
        return await provider.FetchRatesAsync(new RateQuery(effectiveDate, "EUR", []), ct);
    }

    /// The rates the book needs: in local currency; currencies empty = all the source has; the country and the existing currencies (foreign, parallel) are passed, and the source decides whose figures to take from them.
    static RateQuery BookQuery(GlBook gl, DateTime date, IReadOnlyList<string> currencies) =>
        new(date, gl.M.Company.Currency.Trim().ToUpperInvariant(), currencies, gl.M.Company.Country,
            gl.M.Currencies.Select(x => x.Code).Concat(gl.M.ParallelCurrencies.Select(p => p.Currency)).Distinct().ToList());

    /// The rates stored in the book: the source gives "1 local currency = r foreign", and it is stored as given as two amounts "r foreign = 1 local currency" (such as 4081 KHR = 1 USD), without rounding.
    static ExchRateReq BookRate(FetchedExchangeRate r) => ExchRateReq.Pair(r.Date.Date, r.Rate, 1m);

    /// Under which source a rate is stored: the source name, with who published it (such as Frankfurter (NBC)).
    static string ProviderLabel(IRateSourceProvider provider, FetchedExchangeRate r) =>
        r.Publisher == "" ? provider.Info.Name : L.T("{0} ({1})", provider.Info.Name, r.Publisher);

    public async Task<RateSyncResult> SyncIntoBookAsync(
        Caller c,
        string sourceCode,
        DateTime date,
        CancellationToken ct = default)
    {
        // Check permission before pulling rates from outside: a person without permission does not trigger an external request (the entry checks once more at write time).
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

    /// "Pull rates" on the currency rates page: take the rates of this day from one rate source and write only the foreign currencies the book already has (no new currencies); each currency is stored on the date the source gives
    /// (this day or the nearest earlier day). Foreign currencies the source does not have are listed in Missing and the others are written as usual; if none was fetched it is an error.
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

    /// "Pull by range" on the currency rates page: fill in historical rates (such as a book opened in 2024 and a parallel currency only added in 2026: first fill in the rates for each day from 2024 to 2026).
    /// Take the rates of every published day from from to to from one rate source, write only the foreign currencies the book already has (including parallel currencies), each day stored on the date the source gives;
    /// when from is a weekend or holiday, the nearest earlier published day is stored too. Foreign currencies the source does not have are listed in Missing; if none was fetched it is an error.
    /// only: pull only this one foreign currency (pulling on the currency card page); empty = all the book's foreign currencies.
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
                // Write a batch under one source name (such as Frankfurter (NBC)).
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

    /// The date of the book's earliest G/L entry ("Pull by range" starts from this day by default, to fill in the rates since the book was opened); null when there are no entries yet.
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
