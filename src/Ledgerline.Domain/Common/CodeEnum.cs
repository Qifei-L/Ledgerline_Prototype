using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ledgerline.Domain.Platform;

namespace Ledgerline.Domain.GeneralLedger;

/// Aliases also recognized when reading (old spellings, Chinese spellings); only the code is written out.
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

/// Enums with fixed codes: the code is the string in JSON, in the ledger archive and in the API (such as "amount", "gl:read"), and the program only uses the enum.
/// Members are marked with their code by [JsonStringEnumMemberName("code")]; a member without a code has an empty-string code, meaning "none" (only for member 0).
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

    /// The code of an enum value.
    public static string Code<T>(this T value) where T : struct, Enum =>
        Table<T>.ToCode.TryGetValue(value, out var code) ? code : throw new InvalidOperationException(L.T("{0} has no value {1}", typeof(T).Name, value));

    /// Find an enum value by code (case-insensitive); the empty string finds member 0, the "none" member (if there is one).
    public static bool TryParse<T>(string? code, out T value) where T : struct, Enum =>
        Table<T>.FromCode.TryGetValue((code ?? "").Trim(), out value);

    /// Find an enum value by code, and report a validation error if it is not found.
    public static T Parse<T>(string? code) where T : struct, Enum =>
        TryParse<T>(code, out var value)
            ? value
            : throw new ValidationDomainException(L.T("Unknown {0} code: {1}; available: {2}", typeof(T).Name, code, string.Join(" / ", Table<T>.ToCode.Values.Where(c => c != ""))));

    /// If not given (null) it is null; if given it is looked up by code.
    public static T? ParseOptional<T>(string? code) where T : struct, Enum => code == null ? null : Parse<T>(code);

    /// All the values that have a code.
    public static IReadOnlyList<T> All<T>() where T : struct, Enum =>
        Table<T>.ToCode.Where(p => p.Value != "").Select(p => p.Key).ToList();
}

/// JSON of enums with codes: reading and writing both use the code (reading also accepts aliases); null is read as member 0; numbers in old archives are still read.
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
