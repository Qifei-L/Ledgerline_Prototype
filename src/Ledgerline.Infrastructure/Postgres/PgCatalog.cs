using Npgsql;
using NpgsqlTypes;

namespace Ledgerline.Infrastructure.Postgres;

/// One column: name, PostgreSQL type (from the table creation script, not written out again in the program).
public sealed class PgColumn
{
    public required string Name { get; init; }
    public required NpgsqlDbType DbType { get; init; }
    public bool IsArray { get; init; }
    public bool IsJson => DbType == NpgsqlDbType.Jsonb;
    /// The full type used for parameters / COPY (array columns carry the Array flag).
    public NpgsqlDbType ParamType => IsArray ? NpgsqlDbType.Array | DbType : DbType;
}

/// The structure of one table: column order and primary key columns, read from the database catalog.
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

    /// The primary key joined into a string, used as a dictionary key for difference comparison.
    public string KeyOf(object?[] row) => Join(KeyIdx.Select(i => row[i]));

    /// A group of values joined into a key string (used by child tables to find the parent row by "parent table primary key", in the same format as KeyOf).
    public static string Join(IEnumerable<object?> parts) =>
        string.Join('\u001f', parts.Select(p => Convert.ToString(p, System.Globalization.CultureInfo.InvariantCulture) ?? ""));
}

/// The structure of all tables in a schema (the tables of all book schemas are exactly the same, read only once).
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

    /// The type name of information_schema (or the udt name of an array element) -> Npgsql type.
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
