namespace Ledgerline.Domain.Platform;

/// Metadata about an available UI/domain localization bundle.
public sealed record LocaleInfo(string Code, string Name, int KeyCount);

/// Provides multi-language dictionaries and key translation backed by bundled JSON locale packs.
public interface ILocalizationService
{
    IReadOnlyList<LocaleInfo> ListLocales();
    IReadOnlyDictionary<string, string> GetBundle(string locale);
    string Translate(string locale, string key, string? fallback = null);
}

/// Metadata describing an official or public exchange-rate feed provider.
public sealed record RateSourceInfo(
    string Code,
    string Name,
    string BaseCurrency,
    string Country,
    bool LiveHttpSupported,
    string Description);

/// One published exchange rate: 1 unit of BaseCurrency = Rate units of QuoteCurrency on Date. Publisher: who published it
/// within the source (Frankfurter: NBC, ECB, ...); blank when the source has only one.
public sealed record FetchedExchangeRate(
    string SourceCode,
    DateTime Date,
    string BaseCurrency,
    string QuoteCurrency,
    decimal Rate,
    DateTime FetchedAtUtc,
    string Publisher = "");

/// Which rates are wanted: which day, the base currency (rates are given as "1 base currency = ? of a currency", and in the book it is the local currency), the currencies wanted (empty = all the source has),
/// the book's country and the currencies it already has (foreign, parallel): the source decides whose figures to take from them.
/// From set = a range of dates (From ~ Date) with the rate of every publication day (used to fill in historical rates), not just one for the day Date (or the nearest day before it).
public sealed record RateQuery(DateTime Date, string BaseCurrency, IReadOnlyList<string> Currencies, string Country = "",
    IReadOnlyList<string>? BookCurrencies = null, DateTime? From = null);

/// Rate source: an online rate interface. Adding a source = writing an implementation class + one registration line in Infrastructure.
/// FetchRatesAsync returns rates based on query.BaseCurrency (1 base currency = Rate quote currency), one per currency, and Date is the date the source actually gave
/// (the requested date or the nearest day before it: there are no figures on weekends and holidays). If it can't be fetched it throws RateFetchException, and never makes up figures.
public interface IRateSourceProvider
{
    RateSourceInfo Info { get; }
    Task<IReadOnlyList<FetchedExchangeRate>> FetchRatesAsync(RateQuery query, CancellationToken ct = default);
}

/// Fetching rates failed (can't connect, the source reports an error, no data for this day): the message is shown to the accountant directly.
public sealed class RateFetchException(string message) : Exception(message);

/// The result of "Fetch rates" on the currency rates page: the source used, the date the source gave, the currencies whose downloaded value was updated, those among them that have a manual value on that day (the manual value is still used), the currencies the source does not have,
public sealed record RatePullResult(string Source, DateTime RateDate, IReadOnlyList<string> Saved, IReadOnlyList<string> KeptManual, IReadOnlyList<string> Missing);

/// The result of "Fetch by range" on the currency rates page: the source used, the range, how many days were stored for each currency (from which day to which day), the number of days among them that have a manual value (the manual value is still used),
/// the currencies the source does not have.
public sealed record RateRangePullResult(string Source, DateTime From, DateTime To, IReadOnlyList<RateRangeSaved> Saved, int KeptManual,
    IReadOnlyList<string> Missing);
public sealed record RateRangeSaved(string Currency, string Publisher, int Days, DateTime First, DateTime Last);

/// Result of syncing exchange rates from a rate source into a live accounting book.
public sealed record RateSyncResult(
    int BookId,
    string BookCode,
    string BookCurrency,
    string SourceCode,
    DateTime Date,
    int CurrenciesAdded,
    int RatesRecorded,
    IReadOnlyList<string> SyncedCurrencies,
    DateTime SyncedAtUtc);

/// Summary metadata for a JSON accounting starter pack.
public sealed record StarterPackSummary(
    string Code,
    string Name,
    string Country,
    string Currency,
    int AccountCount,
    int TaxCount,
    string Description);

/// Full starter pack payload combining parsed summary metadata with the original JSON specification.
public sealed record StarterPackDetail(StarterPackSummary Summary, string RawJson);

/// Result of applying a starter pack's missing chart-of-accounts entries to a live accounting book.
public sealed record StarterPackApplyResult(
    int BookId,
    string BookCode,
    string PackCode,
    string PackName,
    int AccountsAdded,
    int AccountsSkipped,
    IReadOnlyList<string> AddedAccountCodes,
    DateTime AppliedAtUtc);
