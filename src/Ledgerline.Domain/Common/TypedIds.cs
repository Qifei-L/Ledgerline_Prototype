using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ledgerline.Prototypes.GeneralLedger;

/// Marker interface for strongly-typed integer identifiers that serialize as plain JSON integers.
public interface ITypedIntId
{
    int Value { get; }
}

[JsonConverter(typeof(TypedIntIdJsonConverterFactory))]
public readonly record struct AccountId(int Value) : ITypedIntId, IComparable<AccountId>
{
    public static readonly AccountId None = new(0);
    public bool IsNone => Value <= 0;
    public int CompareTo(AccountId other) => Value.CompareTo(other.Value);
    public override string ToString() => Value.ToString();
    public static AccountId From(int value) => new(value);
    public static implicit operator int(AccountId id) => id.Value;
}

[JsonConverter(typeof(TypedIntIdJsonConverterFactory))]
public readonly record struct ItemId(int Value) : ITypedIntId, IComparable<ItemId>
{
    public static readonly ItemId None = new(0);
    public bool IsNone => Value <= 0;
    public int CompareTo(ItemId other) => Value.CompareTo(other.Value);
    public override string ToString() => Value.ToString();
    public static ItemId From(int value) => new(value);
    public static implicit operator int(ItemId id) => id.Value;
}

[JsonConverter(typeof(TypedIntIdJsonConverterFactory))]
public readonly record struct ContactId(int Value) : ITypedIntId, IComparable<ContactId>
{
    public static readonly ContactId None = new(0);
    public bool IsNone => Value <= 0;
    public int CompareTo(ContactId other) => Value.CompareTo(other.Value);
    public override string ToString() => Value.ToString();
    public static ContactId From(int value) => new(value);
    public static implicit operator int(ContactId id) => id.Value;
}

[JsonConverter(typeof(TypedIntIdJsonConverterFactory))]
public readonly record struct LocationId(int Value) : ITypedIntId, IComparable<LocationId>
{
    public static readonly LocationId None = new(0);
    public bool IsNone => Value <= 0;
    public int CompareTo(LocationId other) => Value.CompareTo(other.Value);
    public override string ToString() => Value.ToString();
    public static LocationId From(int value) => new(value);
    public static implicit operator int(LocationId id) => id.Value;
}

[JsonConverter(typeof(TypedIntIdJsonConverterFactory))]
public readonly record struct TaxId(int Value) : ITypedIntId, IComparable<TaxId>
{
    public static readonly TaxId None = new(0);
    public bool IsNone => Value <= 0;
    public int CompareTo(TaxId other) => Value.CompareTo(other.Value);
    public override string ToString() => Value.ToString();
    public static TaxId From(int value) => new(value);
    public static implicit operator int(TaxId id) => id.Value;
}

[JsonConverter(typeof(TypedIntIdJsonConverterFactory))]
public readonly record struct FiscalPositionId(int Value) : ITypedIntId, IComparable<FiscalPositionId>
{
    public static readonly FiscalPositionId None = new(0);
    public bool IsNone => Value <= 0;
    public int CompareTo(FiscalPositionId other) => Value.CompareTo(other.Value);
    public override string ToString() => Value.ToString();
    public static FiscalPositionId From(int value) => new(value);
    public static implicit operator int(FiscalPositionId id) => id.Value;
}

[JsonConverter(typeof(TypedIntIdJsonConverterFactory))]
public readonly record struct BankAccountId(int Value) : ITypedIntId, IComparable<BankAccountId>
{
    public static readonly BankAccountId None = new(0);
    public bool IsNone => Value <= 0;
    public int CompareTo(BankAccountId other) => Value.CompareTo(other.Value);
    public override string ToString() => Value.ToString();
    public static BankAccountId From(int value) => new(value);
    public static implicit operator int(BankAccountId id) => id.Value;
}

[JsonConverter(typeof(TypedIntIdJsonConverterFactory))]
public readonly record struct DocId(int Value) : ITypedIntId, IComparable<DocId>
{
    public static readonly DocId None = new(0);
    public bool IsNone => Value <= 0;
    public int CompareTo(DocId other) => Value.CompareTo(other.Value);
    public override string ToString() => Value.ToString();
    public static DocId From(int value) => new(value);
    public static implicit operator int(DocId id) => id.Value;
}

[JsonConverter(typeof(TypedIntIdJsonConverterFactory))]
public readonly record struct IleNo(int Value) : ITypedIntId, IComparable<IleNo>
{
    public static readonly IleNo None = new(0);
    public bool IsNone => Value <= 0;
    public int CompareTo(IleNo other) => Value.CompareTo(other.Value);
    public override string ToString() => Value.ToString();
    public static IleNo From(int value) => new(value);
    public static implicit operator int(IleNo id) => id.Value;
}

[JsonConverter(typeof(TypedIntIdJsonConverterFactory))]
public readonly record struct OrderId(int Value) : ITypedIntId, IComparable<OrderId>
{
    public static readonly OrderId None = new(0);
    public bool IsNone => Value <= 0;
    public int CompareTo(OrderId other) => Value.CompareTo(other.Value);
    public override string ToString() => Value.ToString();
    public static OrderId From(int value) => new(value);
    public static implicit operator int(OrderId id) => id.Value;
}

[JsonConverter(typeof(TypedIntIdJsonConverterFactory))]
public readonly record struct AssetId(int Value) : ITypedIntId, IComparable<AssetId>
{
    public static readonly AssetId None = new(0);
    public bool IsNone => Value <= 0;
    public int CompareTo(AssetId other) => Value.CompareTo(other.Value);
    public override string ToString() => Value.ToString();
    public static AssetId From(int value) => new(value);
    public static implicit operator int(AssetId id) => id.Value;
}

[JsonConverter(typeof(TypedIntIdJsonConverterFactory))]
public readonly record struct BookId(int Value) : ITypedIntId, IComparable<BookId>
{
    public static readonly BookId None = new(0);
    public bool IsNone => Value <= 0;
    public int CompareTo(BookId other) => Value.CompareTo(other.Value);
    public override string ToString() => Value.ToString();
    public static BookId From(int value) => new(value);
    public static implicit operator int(BookId id) => id.Value;
}

[JsonConverter(typeof(TypedIntIdJsonConverterFactory))]
public readonly record struct UserId(int Value) : ITypedIntId, IComparable<UserId>
{
    public static readonly UserId None = new(0);
    public bool IsNone => Value <= 0;
    public int CompareTo(UserId other) => Value.CompareTo(other.Value);
    public override string ToString() => Value.ToString();
    public static UserId From(int value) => new(value);
    public static implicit operator int(UserId id) => id.Value;
}

/// Serializes any ITypedIntId struct as a plain JSON integer so snapshots and wire payloads remain backward-compatible.
public sealed class TypedIntIdJsonConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) =>
        typeToConvert.IsValueType && typeof(ITypedIntId).IsAssignableFrom(typeToConvert);

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
    {
        var converterType = typeof(TypedIntIdJsonConverter<>).MakeGenericType(typeToConvert);
        return (JsonConverter)Activator.CreateInstance(converterType)!;
    }

    sealed class TypedIntIdJsonConverter<T> : JsonConverter<T> where T : struct, ITypedIntId
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var value = reader.TokenType == JsonTokenType.String && int.TryParse(reader.GetString(), out var parsed)
                ? parsed
                : reader.GetInt32();
            return (T)Activator.CreateInstance(typeof(T), value)!;
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(value.Value);
    }
}
