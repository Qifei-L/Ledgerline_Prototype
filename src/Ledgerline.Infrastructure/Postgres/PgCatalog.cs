using Npgsql;
using NpgsqlTypes;

namespace Ledgerline.Infrastructure.Postgres;

/// 一列：名字、PostgreSQL 类型（来自建表脚本，程序里不再重复写一遍）。
public sealed class PgColumn
{
    public required string Name { get; init; }
    public required NpgsqlDbType DbType { get; init; }
    public bool IsArray { get; init; }
    public bool IsJson => DbType == NpgsqlDbType.Jsonb;
    /// 参数/COPY 用的完整类型（数组列带 Array 标志）。
    public NpgsqlDbType ParamType => IsArray ? NpgsqlDbType.Array | DbType : DbType;
}

/// 一张表的结构：列顺序和主键列，从数据库目录读出来。
public sealed class PgTableInfo
{
    public required string Name { get; init; }
    public required PgColumn[] Columns { get; init; }
    public required string[] KeyColumns { get; init; }

    readonly Dictionary<string, int> _index = new(StringComparer.OrdinalIgnoreCase);
    int[]? _keyIdx;

    public int Index(string column) => TryIndex(column) ?? throw new InvalidOperationException(L.T("Table {0} has no column {1}", Name, column));

    public int? TryIndex(string column)
    {
        if (_index.Count == 0)
            lock (_index)
                if (_index.Count == 0)
                    for (var i = 0; i < Columns.Length; i++) _index[Columns[i].Name] = i;
        return _index.TryGetValue(column, out var i2) ? i2 : null;
    }

    public int[] KeyIdx => _keyIdx ??= KeyColumns.Select(Index).ToArray();

    public string ColumnList => string.Join(", ", Columns.Select(c => "\"" + c.Name + "\""));

    public object?[] NewRow() => new object?[Columns.Length];

    /// 主键拼成字符串，做差异比较时当字典键用。
    public string KeyOf(object?[] row) => Join(KeyIdx.Select(i => row[i]));

    /// 一组值拼成键字符串（子表用它按"父表主键"找父行，格式和 KeyOf 一致）。
    public static string Join(IEnumerable<object?> parts) =>
        string.Join('\u001f', parts.Select(p => Convert.ToString(p, System.Globalization.CultureInfo.InvariantCulture) ?? ""));
}

/// 一个 schema 里全部表的结构（所有账套 schema 的表完全一样，只读一次）。
public sealed class PgCatalog(IReadOnlyDictionary<string, PgTableInfo> tables)
{
    public IReadOnlyDictionary<string, PgTableInfo> Tables { get; } = tables;
    public PgTableInfo this[string table] => Tables.TryGetValue(table, out var t) ? t : throw new InvalidOperationException(L.T("The table script has no table {0}", table));

    public static PgCatalog Load(NpgsqlConnection conn, string schema)
    {
        var cols = new Dictionary<string, List<PgColumn>>(StringComparer.OrdinalIgnoreCase);
        using (var cmd = new NpgsqlCommand(
            "select table_name, column_name, data_type, udt_name from information_schema.columns where table_schema = @s order by table_name, ordinal_position", conn))
        {
            cmd.Parameters.AddWithValue("s", schema);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var t = r.GetString(0);
                if (!cols.TryGetValue(t, out var list)) cols[t] = list = new();
                var dataType = r.GetString(2);
                var udt = r.GetString(3);
                var isArray = dataType == "ARRAY";
                list.Add(new PgColumn { Name = r.GetString(1), DbType = TypeOf(isArray ? udt.TrimStart('_') : dataType), IsArray = isArray });
            }
        }

        var keys = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        using (var cmd = new NpgsqlCommand(
            @"select tc.table_name, kcu.column_name from information_schema.table_constraints tc
              join information_schema.key_column_usage kcu on kcu.constraint_name = tc.constraint_name and kcu.table_schema = tc.table_schema
              where tc.table_schema = @s and tc.constraint_type = 'PRIMARY KEY' order by tc.table_name, kcu.ordinal_position", conn))
        {
            cmd.Parameters.AddWithValue("s", schema);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var t = r.GetString(0);
                if (!keys.TryGetValue(t, out var list)) keys[t] = list = new();
                list.Add(r.GetString(1));
            }
        }

        var tables = cols.ToDictionary(kv => kv.Key, kv => new PgTableInfo
        {
            Name = kv.Key,
            Columns = kv.Value.ToArray(),
            KeyColumns = keys.TryGetValue(kv.Key, out var k) ? k.ToArray() : []
        }, StringComparer.OrdinalIgnoreCase);
        return new PgCatalog(tables);
    }

    /// information_schema 的类型名（或数组元素的 udt 名）→ Npgsql 类型。
    static NpgsqlDbType TypeOf(string name) => name switch
    {
        "integer" or "int4" => NpgsqlDbType.Integer,
        "bigint" or "int8" => NpgsqlDbType.Bigint,
        "smallint" or "int2" => NpgsqlDbType.Smallint,
        "boolean" or "bool" => NpgsqlDbType.Boolean,
        "text" or "character varying" or "varchar" => NpgsqlDbType.Text,
        "numeric" => NpgsqlDbType.Numeric,
        "double precision" or "float8" => NpgsqlDbType.Double,
        "date" => NpgsqlDbType.Date,
        "timestamp without time zone" or "timestamp" => NpgsqlDbType.Timestamp,
        "timestamp with time zone" or "timestamptz" => NpgsqlDbType.TimestampTz,
        "bytea" => NpgsqlDbType.Bytea,
        "uuid" => NpgsqlDbType.Uuid,
        "jsonb" => NpgsqlDbType.Jsonb,
        _ => throw new NotSupportedException(L.T("The table script uses a column type that is not supported yet: {0}", name))
    };
}
