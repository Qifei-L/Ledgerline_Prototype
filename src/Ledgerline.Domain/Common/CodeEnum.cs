using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ledgerline.Domain.Platform;

namespace Ledgerline.Domain.GeneralLedger;

/// 读的时候也认的别名（旧写法、中文写法），写出去只用代码。
[AttributeUsage(AttributeTargets.Field)]
public sealed class CodeAliasAttribute(params string[] aliases) : Attribute
{
    public IReadOnlyList<string> Aliases { get; } = aliases;
}

/// Aliases given as English display texts: the text itself and its Chinese text (<see cref="L.InChinese"/>) are accepted on input.
[AttributeUsage(AttributeTargets.Field)]
public sealed class CodeAliasTextAttribute(params string[] texts) : Attribute
{
    public IReadOnlyList<string> Texts { get; } = texts;
}

/// 带固定代码的枚举：代码就是 JSON、账本存档、API 里的那个字符串（如 "amount"、"gl:read"），程序里只用枚举。
/// 成员用 [JsonStringEnumMemberName("代码")] 标代码；没标代码的成员代码是空串，表示"没有"（只给 0 号成员用）。
public static class CodeEnum
{
    static class Table<T> where T : struct, Enum
    {
        public static readonly Dictionary<T, string> ToCode = new();
        public static readonly Dictionary<string, T> FromCode = new(StringComparer.OrdinalIgnoreCase);

        static Table()
        {
            foreach (var f in typeof(T).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                var value = (T)f.GetValue(null)!;
                var code = f.GetCustomAttribute<JsonStringEnumMemberNameAttribute>()?.Name ?? "";
                ToCode[value] = code;
                foreach (var name in (f.GetCustomAttribute<CodeAliasAttribute>()?.Aliases ?? []).Prepend(code))
                    if (!FromCode.TryAdd(name, value))
                        throw new InvalidOperationException(L.T("Code \"{1}\" of {0} is duplicated", typeof(T).Name, name));
                foreach (var text in f.GetCustomAttribute<CodeAliasTextAttribute>()?.Texts ?? [])
                    foreach (var name in new[] { text, L.InChinese(text) }.Distinct())
                        if (!FromCode.TryAdd(name, value) && !EqualityComparer<T>.Default.Equals(FromCode[name], value))
                            throw new InvalidOperationException(L.T("Code \"{1}\" of {0} is duplicated", typeof(T).Name, name));
            }
        }
    }

    /// 枚举值的代码。
    public static string Code<T>(this T value) where T : struct, Enum =>
        Table<T>.ToCode.TryGetValue(value, out var code) ? code : throw new InvalidOperationException(L.T("{0} has no value {1}", typeof(T).Name, value));

    /// 按代码找枚举值（不分大小写）；空串找到 0 号"没有"成员（如果有）。
    public static bool TryParse<T>(string? code, out T value) where T : struct, Enum =>
        Table<T>.FromCode.TryGetValue((code ?? "").Trim(), out value);

    /// 按代码找枚举值，找不到报校验错误。
    public static T Parse<T>(string? code) where T : struct, Enum =>
        TryParse<T>(code, out var value)
            ? value
            : throw new ValidationDomainException(L.T("Unknown {0} code: {1}; available: {2}", typeof(T).Name, code, string.Join(" / ", Table<T>.ToCode.Values.Where(c => c != ""))));

    /// 没给（null）就是 null，给了就按代码找。
    public static T? ParseOptional<T>(string? code) where T : struct, Enum => code == null ? null : Parse<T>(code);

    /// 全部有代码的值。
    public static IReadOnlyList<T> All<T>() where T : struct, Enum =>
        Table<T>.ToCode.Where(p => p.Value != "").Select(p => p.Key).ToList();
}

/// 带代码枚举的 JSON：读写都用代码（读也认别名）；null 读成 0 号成员；旧存档里的数字照样读。
public sealed class CodeEnumJsonConverter<T> : JsonConverter<T> where T : struct, Enum
{
    public override bool HandleNull => true;

    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return default;
        if (reader.TokenType == JsonTokenType.Number)
        {
            var n = reader.GetInt32();
            return Enum.IsDefined(typeof(T), n) ? (T)Enum.ToObject(typeof(T), n) : throw new JsonException(L.T("{0} has no value {1}", typeof(T).Name, n));
        }
        if (reader.TokenType != JsonTokenType.String) throw new JsonException(L.T("{0} must be given as a code string", typeof(T).Name));
        var code = reader.GetString();
        return CodeEnum.TryParse<T>(code, out var value) ? value : throw new JsonException(L.T("Unknown {0} code: {1}", typeof(T).Name, code));
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Code());
}
