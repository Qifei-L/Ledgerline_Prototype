using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ledgerline.Application.Platform;

/// 把账本里的可变对象（付款条件、保存的分析、汇兑调整记录等）在加锁时抄一份交出去：
/// 类型不变、JSON 不变，但和账本里的原对象断开，锁外改不到账本。
public static class Snapshot
{
    static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate
    };

    public static T Copy<T>(T value) =>
        JsonSerializer.Deserialize<T>(JsonSerializer.SerializeToUtf8Bytes(value, Options), Options)!;

    public static List<T> CopyAll<T>(IEnumerable<T> values) => values.Select(Copy).ToList();
}
