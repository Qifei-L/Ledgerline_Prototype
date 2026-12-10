using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ledgerline.Domain.Tables;

/// 随机编号、可删除的表（草稿单、订单、主数据……）：没有「行号 = 位置」，靠 Id / No 找行。
/// 业务代码只用各表自己开出的查询形状；整表枚举只走 ScanAll()。
public interface IRowTable<T> where T : class
{
    int Count { get; }
    void Add(T row);
    bool Remove(T row);
    /// 整表扫描。调用处要在进度文件里记为「剩余整表扫描」。
    IEnumerable<T> ScanAll();
    /// 整表替换（载入快照、重置账本用）。
    void ReplaceAll(IEnumerable<T> rows);
}

/// 反射式整本账簿检查（科目 / 商品用在哪里）要把每张表当作行的序列读：非泛型的整表扫描入口。
public interface IRowScan
{
    IEnumerable<object> ScanRows();
}

/// 数据库实现的行表：用别的（内存）表的行整个换掉自己的内容（重置账本时 M 换新，数据库表对象保留并清成起始数据的行）。
public interface IRowReplace
{
    void ReplaceRows(IEnumerable<object> rows);
}

/// 内存实现的公共部分。
public abstract class MemRowTable<T> : IRowTable<T>, IRowScan where T : class
{
    protected readonly List<T> Rows = new();
    public int Count => Rows.Count;
    public void Add(T row) => Rows.Add(row);
    public bool Remove(T row) => Rows.Remove(row);
    public IEnumerable<T> ScanAll() => Rows;
    public IEnumerable<object> ScanRows() => Rows;
    public void ReplaceAll(IEnumerable<T> rows) { Rows.Clear(); Rows.AddRange(rows); }

    /// 草稿编号：前缀-序号 里最大序号 + 1（内存实现扫全表；数据库实现取 max + 1，在账簿锁内）。
    protected int NextSeqCore(Func<T, string> no, string prefix, bool ignoreCase)
    {
        var p = prefix + "-";
        return Rows.Select(no).Where(x => ignoreCase ? x.StartsWith(p, StringComparison.OrdinalIgnoreCase) : x.StartsWith(p))
            .Select(x => int.TryParse(x[p.Length..], out var n) ? n : 0).DefaultIfEmpty(0).Max() + 1;
    }
}

/// 表对象在 M（BcMaster）里随 JSON 序列化：写成和原来 List 完全相同的数组，读回时建内存实现。
/// 用在 BcMaster 上的表属性：[JsonConverter(typeof(RowTableJson))]。
public sealed class RowTableJson : JsonConverterFactory
{
    public override bool CanConvert(Type t) => ElementOf(t) != null;

    static Type? ElementOf(Type t) =>
        t.GetInterfaces().Concat([t]).Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IRowTable<>))
            .Select(i => i.GetGenericArguments()[0]).FirstOrDefault();

    public override JsonConverter CreateConverter(Type t, JsonSerializerOptions options)
    {
        var elem = ElementOf(t)!;
        var impl = t.IsInterface || t.IsAbstract
            ? typeof(RowTableJson).Assembly.GetTypes().Single(x => x is { IsClass: true, IsAbstract: false } && t.IsAssignableFrom(x))
            : t;
        return (JsonConverter)Activator.CreateInstance(typeof(Conv<,>).MakeGenericType(t, elem), impl)!;
    }

    sealed class Conv<TTable, T>(Type impl) : JsonConverter<TTable> where TTable : class, IRowTable<T> where T : class
    {
        public override TTable? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var list = JsonSerializer.Deserialize<List<T>>(ref reader, options) ?? new List<T>();
            var table = (TTable)Activator.CreateInstance(impl)!;
            table.ReplaceAll(list);
            return table;
        }
        public override void Write(Utf8JsonWriter writer, TTable value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value.ScanAll().ToList(), options);
    }
}
