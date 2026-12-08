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

/// One published exchange rate: 1 unit of BaseCurrency = Rate units of QuoteCurrency on Date.
public sealed record FetchedExchangeRate(
    string SourceCode,
    DateTime Date,
    string BaseCurrency,
    string QuoteCurrency,
    decimal Rate,
    DateTime FetchedAtUtc);

/// Abstraction for an exchange-rate source provider (e.g., NBC, ECB, BOT, PBOC).
public interface IRateSourceProvider
{
    RateSourceInfo Info { get; }
    Task<IReadOnlyList<FetchedExchangeRate>> FetchRatesAsync(DateTime date, CancellationToken ct = default);
}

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
