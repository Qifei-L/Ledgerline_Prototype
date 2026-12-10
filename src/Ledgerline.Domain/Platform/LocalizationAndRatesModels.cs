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

/// 要哪些汇率：哪一天、基准币（汇率按「1 基准币 = ? 某币」给，账套里是本位币）、要的币种（空 = 来源有的全部）、
/// 账套的国家和它已有的币种（外币、平行币种）：来源据此决定取哪家的数。
/// From 有值 = 要一段日期（From ~ Date）里每个公布日的汇率（补历史汇率用），不是只要 Date 那天（或之前最近一天）的一条。
public sealed record RateQuery(DateTime Date, string BaseCurrency, IReadOnlyList<string> Currencies, string Country = "",
    IReadOnlyList<string>? BookCurrencies = null, DateTime? From = null);

/// 汇率源：一个网上的汇率接口。加一个来源 = 写一个实现类 + 在 Infrastructure 注册一行。
/// FetchRatesAsync 返回以 query.BaseCurrency 为基准的汇率（1 基准币 = Rate 报价币），每个币种一条，Date 是来源实际给出的日期
/// （请求日期当天或之前最近的一天：周末、节假日没有数）。拉不到就抛 RateFetchException，绝不编数。
public interface IRateSourceProvider
{
    RateSourceInfo Info { get; }
    Task<IReadOnlyList<FetchedExchangeRate>> FetchRatesAsync(RateQuery query, CancellationToken ct = default);
}

/// 拉汇率失败（连不上、来源报错、这天没有数据）：消息直接给会计看。
public sealed class RateFetchException(string message) : Exception(message);

/// 币种汇率页「拉取汇率」的结果：用的来源、来源给出的日期、更新了自动下载值的币种、其中那天有手工值（照用手工值）的币种、来源里没有的币种。
public sealed record RatePullResult(string Source, DateTime RateDate, IReadOnlyList<string> Saved, IReadOnlyList<string> KeptManual, IReadOnlyList<string> Missing);

/// 币种汇率页「按区间拉取」的结果：用的来源、区间、每个币种存了几天（从哪天到哪天）、那些天里有手工值（照用手工值）的天数、
/// 来源里没有的币种。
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
