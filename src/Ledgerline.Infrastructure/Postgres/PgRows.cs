using Npgsql;

namespace Ledgerline.Infrastructure.Postgres;

/// 对一张表的整行读写：读整张表、批量插入（COPY）、按主键批量更新和删除。行就是和列同序的 object?[]。
public static class PgRows
{
    /// date 列读回来是 DateOnly；程序里的日期（和 PgMap 生成的行）是 DateTime 零点：读行时就换成 DateTime，行比较才对得上。
    public static object Norm(object v) => v is DateOnly d ? d.ToDateTime(TimeOnly.MinValue) : v;

    public static string Q(string schema, string table) => "\"" + schema + "\".\"" + table + "\"";

    /// 读整张表，按给定列排序（列表顺序靠 pos 列）。
    public static List<object?[]> ReadAll(NpgsqlConnection conn, string schema, PgTableInfo t, string? orderBy, NpgsqlTransaction? tx = null)
    {
        var rows = new List<object?[]>();
        var sql = $"select {t.ColumnList} from {Q(schema, t.Name)}" + (orderBy == null ? "" : " order by " + orderBy);
        using var cmd = new NpgsqlCommand(sql, conn, tx);
        using var r = cmd.ExecuteReader();
        var n = t.Columns.Length;
        while (PgStats.Read(r))
        {
            var row = new object?[n];
            for (var i = 0; i < n; i++) row[i] = r.IsDBNull(i) ? null : r.GetValue(i);
            rows.Add(row);
        }
        return rows;
    }

    public static void Insert(NpgsqlConnection conn, string schema, PgTableInfo t, IReadOnlyList<object?[]> rows)
    {
        if (rows.Count == 0) return;
        using var w = conn.BeginBinaryImport($"copy {Q(schema, t.Name)} ({t.ColumnList}) from stdin (format binary)");
        foreach (var row in rows)
        {
            w.StartRow();
            for (var i = 0; i < t.Columns.Length; i++)
            {
                var col = t.Columns[i];
                var v = PgConv.ForWrite(row[i], col);
                if (v == null) w.WriteNull();
                else w.Write(v, col.ParamType);
            }
        }
        w.Complete();
    }

    /// 按主键更新其余列（一批一个往返）。
    public static void Update(NpgsqlConnection conn, NpgsqlTransaction? tx, string schema, PgTableInfo t, IReadOnlyList<object?[]> rows)
    {
        if (rows.Count == 0) return;
        var keyIdx = t.KeyIdx;
        var setIdx = Enumerable.Range(0, t.Columns.Length).Where(i => !keyIdx.Contains(i)).ToArray();
        if (setIdx.Length == 0) return;
        var sql = $"update {Q(schema, t.Name)} set " +
                  string.Join(", ", setIdx.Select((c, n) => $"\"{t.Columns[c].Name}\" = ${n + 1}")) +
                  " where " + string.Join(" and ", keyIdx.Select((c, n) => $"\"{t.Columns[c].Name}\" = ${setIdx.Length + n + 1}"));
        foreach (var chunk in rows.Chunk(500))
        {
            using var batch = new NpgsqlBatch(conn) { Transaction = tx };
            foreach (var row in chunk)
            {
                var cmd = new NpgsqlBatchCommand(sql);
                foreach (var c in setIdx.Concat(keyIdx))
                    cmd.Parameters.Add(Param(t.Columns[c], row[c]));
                batch.BatchCommands.Add(cmd);
            }
            batch.ExecuteNonQuery();
        }
    }

    /// 按主键删（给的是整行，只用主键列）。
    public static void Delete(NpgsqlConnection conn, NpgsqlTransaction? tx, string schema, PgTableInfo t, IReadOnlyList<object?[]> rows)
    {
        if (rows.Count == 0) return;
        var keyIdx = t.KeyIdx;
        var sql = $"delete from {Q(schema, t.Name)} where " + string.Join(" and ", keyIdx.Select((c, n) => $"\"{t.Columns[c].Name}\" = ${n + 1}"));
        foreach (var chunk in rows.Chunk(500))
        {
            using var batch = new NpgsqlBatch(conn) { Transaction = tx };
            foreach (var row in chunk)
            {
                var cmd = new NpgsqlBatchCommand(sql);
                foreach (var c in keyIdx) cmd.Parameters.Add(Param(t.Columns[c], row[c]));
                batch.BatchCommands.Add(cmd);
            }
            batch.ExecuteNonQuery();
        }
    }

    public static NpgsqlParameter Param(PgColumn col, object? value) =>
        new() { NpgsqlDbType = col.ParamType, Value = PgConv.ForWrite(value, col) ?? DBNull.Value };

    /// 两行的值是否一样（数组按元素比）。
    public static bool Same(object?[] a, object?[] b)
    {
        for (var i = 0; i < a.Length; i++)
        {
            var x = a[i];
            var y = b[i];
            if (ReferenceEquals(x, y)) continue;
            if (x == null || y == null) return false;
            if (x is Array xa)
            {
                if (y is not Array ya || xa.Length != ya.Length) return false;
                for (var k = 0; k < xa.Length; k++)
                    if (!Equals(xa.GetValue(k), ya.GetValue(k))) return false;
            }
            else if (!x.Equals(y)) return false;
        }
        return true;
    }
}

public static class PgRowDiff
{
    /// 两行不一样的列名（调试输出用）。
    public static string Cols(PgTableInfo t, object?[] a, object?[] b)
    {
        var res = new List<string>();
        for (var i = 0; i < a.Length; i++)
        {
            var one = new object?[] { a[i] };
            var two = new object?[] { b[i] };
            if (!PgRows.Same(one, two)) res.Add($"{t.Columns[i].Name}({a[i]?.GetType().Name}:{a[i]} -> {b[i]?.GetType().Name}:{b[i]})");
        }
        return string.Join(", ", res);
    }
}
