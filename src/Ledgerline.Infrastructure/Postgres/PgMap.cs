using System.Collections;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ledgerline.Domain.GeneralLedger;
using NpgsqlTypes;

namespace Ledgerline.Infrastructure.Postgres;

/// Conversion between property values and database values: enums store the code (the name when there is no code), typed numbers store an integer, simple value lists store an array, free structures store jsonb.
static class PgConv
{
    public static readonly JsonSerializerOptions Json = new()
    {
        IncludeFields = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    static readonly Dictionary<Type, (Func<object?, object?> To, Func<object?, object?> From)> EnumCache = new();

    public static (Func<object?, object?> To, Func<object?, object?> From) For(Type clr, PgColumn col)
    {
        var core = Nullable.GetUnderlyingType(clr) ?? clr;

        if (col.IsJson)
        {
            if (core == typeof(string))
                return (v => v, v => v);
            return (v => v == null ? null : JsonSerializer.Serialize(v, clr, Json),
                    v => v == null ? null : JsonSerializer.Deserialize((string)v, clr, Json));
        }

        if (col.IsArray) return ForArray(clr);
        return ForScalar(core);
    }

    static (Func<object?, object?>, Func<object?, object?>) ForScalar(Type core)
    {
        if (core.IsEnum) return ForEnum(core);
        if (typeof(ITypedIntId).IsAssignableFrom(core) && core.IsValueType)
        {
            var ctor = core.GetConstructor([typeof(int)])!;
            var p = Expression.Parameter(typeof(int));
            var make = Expression.Lambda<Func<int, object>>(Expression.Convert(Expression.New(ctor, p), typeof(object)), p).Compile();
            return (v => v == null ? null : ((ITypedIntId)v).Value, v => v == null ? null : make(Convert.ToInt32(v)));
        }
        // A date column is read back as DateOnly; dates in the program are always DateTime (midnight).
        if (core == typeof(DateTime)) return (v => v, v => v is DateOnly d ? d.ToDateTime(TimeOnly.MinValue) : v);
        return (v => v, v => v == null || v.GetType() == core ? v : Convert.ChangeType(v, core));
    }

    static (Func<object?, object?>, Func<object?, object?>) ForEnum(Type e)
    {
        lock (EnumCache)
        {
            if (EnumCache.TryGetValue(e, out var hit)) return hit;
            var conv = e.GetCustomAttribute<JsonConverterAttribute>()?.ConverterType;
            var byCode = conv is { IsGenericType: true } && conv.GetGenericTypeDefinition() == typeof(CodeEnumJsonConverter<>);
            (Func<object?, object?>, Func<object?, object?>) pair;
            if (byCode)
            {
                var o = Expression.Parameter(typeof(object));
                var s = Expression.Parameter(typeof(string));
                var codeM = typeof(CodeEnum).GetMethod(nameof(CodeEnum.Code))!.MakeGenericMethod(e);
                var parseM = typeof(CodeEnum).GetMethod(nameof(CodeEnum.Parse))!.MakeGenericMethod(e);
                var toCode = Expression.Lambda<Func<object, string>>(Expression.Call(codeM, Expression.Convert(o, e)), o).Compile();
                var fromCode = Expression.Lambda<Func<string, object>>(Expression.Convert(Expression.Call(parseM, s), typeof(object)), s).Compile();
                pair = (v => v == null ? null : toCode(v), v => v == null ? null : fromCode((string)v));
            }
            else
            {
                pair = (v => v?.ToString(), v => v == null ? null : Enum.Parse(e, (string)v, true));
            }
            EnumCache[e] = pair;
            return pair;
        }
    }

    static (Func<object?, object?>, Func<object?, object?>) ForArray(Type clr)
    {
        var core = Nullable.GetUnderlyingType(clr) ?? clr;
        Type elem;
        if (core.IsArray) elem = core.GetElementType()!;
        else if (core.IsGenericType && core.GetGenericArguments().Length == 1) elem = core.GetGenericArguments()[0];
        else throw new NotSupportedException(L.T("Array columns do not support the property type {0}", clr));

        var (elemTo, elemFrom) = ForScalar(elem);
        var dbElem = elem.IsEnum ? typeof(string) : typeof(ITypedIntId).IsAssignableFrom(elem) ? typeof(int) : elem;

        object? To(object? v)
        {
            if (v == null) return null;
            var items = ((IEnumerable)v).Cast<object?>().ToList();
            var arr = Array.CreateInstance(dbElem, items.Count);
            for (var i = 0; i < items.Count; i++) arr.SetValue(elemTo(items[i]), i);
            return arr;
        }

        object? From(object? v)
        {
            if (v == null) return null;
            var arr = (Array)v;
            if (core.IsArray)
            {
                var res = Array.CreateInstance(elem, arr.Length);
                for (var i = 0; i < arr.Length; i++) res.SetValue(elemFrom(arr.GetValue(i)), i);
                return res;
            }
            if (core == typeof(HashSet<string>))
            {
                var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var x in arr) set.Add((string)x!);
                return set;
            }
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(elem))!;
            foreach (var x in arr) list.Add(elemFrom(x));
            return list;
        }

        return (To, From);
    }

    /// Before writing to the database, set the Kind of a DateTime right according to the column type (timestamptz needs UTC, date/timestamp need no Kind).
    public static object? ForWrite(object? v, PgColumn col)
    {
        if (v == null) return null;
        if (v is DateTime d)
            return col.DbType == NpgsqlDbType.TimestampTz
                ? (d.Kind == DateTimeKind.Utc ? d : d.Kind == DateTimeKind.Local ? d.ToUniversalTime() : DateTime.SpecifyKind(d, DateTimeKind.Utc))
                : DateTime.SpecifyKind(d, DateTimeKind.Unspecified);
        return v;
    }
}

/// Map the public read-write properties of a class (a data class in Domain) to the columns of a table: the column name with underscores removed, case-insensitive, equals the property name.
/// Columns the table has but the properties do not (pos, parent table primary key, id and the like) are "extra columns", filled in by the caller.
public sealed class PgMap<T> where T : class
{
    // If there is a parameterless constructor it is used; a positional record (record BudgetEntry(int AccountId, ...)) has none, so an empty object is built and then each property is assigned.
    static readonly Func<T> Create = typeof(T).GetConstructor(Type.EmptyTypes) != null
        ? Expression.Lambda<Func<T>>(Expression.New(typeof(T))).Compile()
        : () => (T)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(T));

    sealed class Bind
    {
        public required string Prop;
        public required Func<T, object?> Get;
        public required Action<T, object?> Set;
        public required Func<object?, object?> To;
        public required Func<object?, object?> From;
    }

    public PgTableInfo Table { get; }
    readonly Bind?[] _bind;

    /// only: map only these properties (used when one row is put together from several objects); skip: these properties are not stored;
    /// honorJsonIgnore: properties marked [JsonIgnore] in the ledger snapshot are not stored (the token hash of the management database must be stored, so pass false).
    public PgMap(PgTableInfo table, string[]? only = null, string[]? skip = null, bool honorJsonIgnore = true)
    {
        Table = table;
        _bind = new Bind?[table.Columns.Length];
        var missing = new List<string>();
        foreach (var p in typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (p.GetIndexParameters().Length > 0 || !p.CanRead || p.SetMethod is not { IsPublic: true }) continue;
            if (honorJsonIgnore && p.GetCustomAttribute<JsonIgnoreAttribute>() != null) continue;
            if (only != null && !only.Contains(p.Name)) continue;
            if (skip != null && skip.Contains(p.Name)) continue;

            var flat = p.Name.ToLowerInvariant();
            var idx = Array.FindIndex(table.Columns, c => c.Name.Replace("_", "") == flat);
            if (idx < 0) { missing.Add(p.Name); continue; }

            var col = table.Columns[idx];
            var (to, from) = PgConv.For(p.PropertyType, col);
            _bind[idx] = new Bind { Prop = p.Name, Get = Getter(p), Set = Setter(p), To = to, From = from };
        }
        if (missing.Count > 0)
            throw new InvalidOperationException(L.T("Table {0} lacks the columns for these properties of {1}: {2}", table.Name, typeof(T).Name, string.Join(L.T(" · "), missing)));
    }

    static Func<T, object?> Getter(PropertyInfo p)
    {
        var o = Expression.Parameter(typeof(T));
        return Expression.Lambda<Func<T, object?>>(Expression.Convert(Expression.Property(o, p), typeof(object)), o).Compile();
    }

    static Action<T, object?> Setter(PropertyInfo p)
    {
        var o = Expression.Parameter(typeof(T));
        var v = Expression.Parameter(typeof(object));
        return Expression.Lambda<Action<T, object?>>(
            Expression.Assign(Expression.Property(o, p), Expression.Convert(v, p.PropertyType)), o, v).Compile();
    }

    /// Turn a property value into the value of this column in the database (for query parameters: enums store the code / name etc.).
    public object? ToDb(string column, object? value)
    {
        var i = Table.Index(column);
        var b = _bind[i] ?? throw new InvalidOperationException(L.T("Column {1} of table {0} has no matching property", Table.Name, column));
        return PgConv.ForWrite(b.To(value), Table.Columns[i]);
    }

    /// Fill the object's properties into the corresponding columns of the row (other columns are left alone).
    public void FillRow(T obj, object?[] row)
    {
        for (var i = 0; i < _bind.Length; i++)
            if (_bind[i] is { } b) row[i] = b.To(b.Get(obj));
    }

    public object?[] ToRow(T obj)
    {
        var row = Table.NewRow();
        FillRow(obj, row);
        return row;
    }

    /// Write the values in the row back to the object's properties.
    public void Apply(object?[] row, T obj)
    {
        for (var i = 0; i < _bind.Length; i++)
        {
            if (_bind[i] is not { } b) continue;
            try { b.Set(obj, b.From(row[i])); }
            catch (Exception e) when (e is InvalidCastException or FormatException or NullReferenceException or ArgumentException)
            {
                throw new InvalidOperationException(L.T("The value {2} of column {1} in table {0} does not fit in {3}.{4}: {5}", Table.Name, Table.Columns[i].Name, row[i]?.GetType().Name ?? "null", typeof(T).Name, b.Prop, e.Message), e);
            }
        }
    }

    public T FromRow(object?[] row)
    {
        var obj = Create();
        Apply(row, obj);
        return obj;
    }
}
