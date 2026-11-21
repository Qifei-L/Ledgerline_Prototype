using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

// The editable-list pattern of the 设置 pages (SetupTable): keyed rows; 「新建」 (insert without values) adds a blank line that lives
// only in the list until its deciding field is filled (产品组, 代码, 编号, 开始日期; BC inserts the record when you leave the new
// line); the values typed before that wait on the line and are written with it. An insert may also carry all values at once.
// update writes one field, delete removes the row; a refusal belongs to its field. A posting group must exist (BC: table relation).
// The tables: UiWriteSetupPosting.cs, UiWriteSetupFinance.cs, UiWriteSetupInventory.cs, UiWriteSetupGl.cs, UiWriteWht.cs, UiDataVat.cs.
public static partial class UiData
{
    /// A setup table the desktop edits as a list.
    abstract class SetupTable
    {
        public abstract string Name { get; }
        /// Fields that make the id (written by Add, a change is a rename).
        public abstract string[] Keys { get; }
        /// The field whose entry turns a new line into a record.
        public abstract string Deciding { get; }
        /// The order other fields of a new line are written in (fields not listed go last).
        public virtual string[] Order => [];
        /// A filter the rows depend on and a new line takes (exchange rates: currency).
        public virtual string? ParamKey => null;
        public virtual string[] Search => Keys;
        public virtual bool Ready(GlBook gl, Dictionary<string, string> v, string? param) => v.GetValueOrDefault(Deciding) is { Length: > 0 };
        public abstract IEnumerable<Row> Rows(GlBook gl, string? param);
        public abstract string Add(GlBook gl, Dictionary<string, string> v, string? param);
        public abstract string Update(GlBook gl, string id, string field, string value);
        public abstract void Delete(GlBook gl, string id);
        /// A row that may be deleted although it is in use (BC: posting groups, item charges and lookup codes): the warning the
        /// user confirms first; null = delete without asking. Setup rows in use refuse in Delete instead.
        public virtual string? DeleteWarning(GlBook gl, string id) => null;
        /// Undo an Add whose other fields were refused (no checks, no log).
        public abstract void Remove(GlBook gl, string id);
    }

    record PendingLine(string Id, string? Param, Dictionary<string, string> Values);

    static readonly Dictionary<string, List<PendingLine>> Pending = new();
    static int _pendingSeq;

    /// An editable setup list is a source and a write of the same name (the rows plus the pending new lines).
    static void RegisterTables(params SetupTable[] tables)
    {
        foreach (var t in tables)
        {
            Sources[t.Name] = (gl, q) => List(AllRows(t, gl, t.ParamKey == null ? null : Str(q, t.ParamKey)), q, t.Search);
            UiWrite.Writes[t.Name] = (gl, r) => Write(t, gl, r);
        }
    }

    static List<PendingLine> PendingOf(string name) => Pending.TryGetValue(name, out var l) ? l : Pending[name] = [];

    static List<Row> AllRows(SetupTable t, GlBook gl, string? param)
    {
        var rows = t.Rows(gl, param).ToList();
        foreach (var p in PendingOf(t.Name).Where(p => param == null || p.Param == param))
        {
            var r = R(("id", p.Id), ("pending", "新行"));
            if (t.ParamKey != null) r[t.ParamKey] = p.Param;
            foreach (var (k, v) in p.Values) r[k] = v;
            rows.Add(r);
        }
        return rows;
    }

    /// A refusal while setting a field belongs to that field (the desktop marks it).
    static T OnField<T>(string k, Func<T> f)
    {
        try { return f(); }
        catch (ArgumentException e) when (e is not UiFieldException) { throw new UiFieldException(k, e.Message); }
    }

    static Dictionary<string, string> Values(JsonObject? o) =>
        o == null ? [] : o.Select(kv => kv.Key).ToDictionary(k => k, k => o.Str(k) ?? "");

    static string Create(SetupTable t, GlBook gl, Dictionary<string, string> v, string? param)
    {
        var id = OnField(t.Deciding, () => t.Add(gl, v, param));
        try
        {
            foreach (var k in v.Keys.Where(k => !t.Keys.Contains(k) && k is not ("id" or "pending") && k != t.ParamKey)
                         .OrderBy(k => Array.IndexOf(t.Order, k) is var i && i < 0 ? int.MaxValue : i))
                id = OnField(k, () => t.Update(gl, id, k, v[k]));
        }
        catch { t.Remove(gl, id); throw; }
        return id;
    }

    static object Write(SetupTable t, GlBook gl, WriteReq r)
    {
        var param = t.ParamKey == null ? null : r.Params.Str(t.ParamKey) is { Length: > 0 } ps ? ps : null;
        var pending = PendingOf(t.Name);
        string? id;
        switch (r.Op)
        {
            case "insert":
            {
                if (t.ParamKey != null && param == null) throw new UiFieldException(t.ParamKey, "先在上面选一个，再新建");
                var v = Values(r.Values);
                if (t.Ready(gl, v, param)) id = Create(t, gl, v, param);
                else pending.Add(new PendingLine(id = $"new-{++_pendingSeq}", param, v));
                break;
            }
            case "update":
            {
                id = r.Key.Str("id") ?? throw new UiFieldException("id", "缺少要修改的行（key.id）");
                var v = Values(r.Values);
                if (pending.FirstOrDefault(p => p.Id == id) is { } p)
                {
                    foreach (var (k, x) in v) p.Values[k] = x;
                    if (t.Ready(gl, p.Values, p.Param)) { id = Create(t, gl, p.Values, p.Param); pending.Remove(p); }
                }
                else
                    foreach (var (k, x) in v) { var cur = id; id = OnField(k, () => t.Update(gl, cur, k, x)); }
                break;
            }
            case "delete":
            {
                id = r.Key.Str("id") ?? throw new UiFieldException("id", "缺少要删除的行（key.id）");
                if (pending.FirstOrDefault(p => p.Id == id) is { } p) pending.Remove(p);
                else
                {
                    if (r.Values.Bool("confirmed") != true && t.DeleteWarning(gl, id) is { } warning) throw new UiConfirmException(warning);
                    t.Delete(gl, id);
                }
                id = null;
                break;
            }
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        var rows = AllRows(t, gl, param);
        return R(("rows", rows), ("total", rows.Count), ("record", rows.FirstOrDefault(x => (string?)x["id"] == id)),
            ("key", id == null ? null : R(("id", id))));
    }

    // ---------- shared checks ----------

    static (string A, string B) Split2(string id) => id.Split('|', 2) is { Length: 2 } p ? (p[0], p[1]) : throw new ArgumentException($"行看不懂：{id}");

    /// An account a setup field points to: blank = none; else it must exist and be a posting account (BC: CheckGLAcc).
    static int PostingAcc(GlBook gl, string code)
    {
        if (code == "") return 0;
        var a = gl.M.Accounts.FirstOrDefault(x => x.Code == code) ?? throw new ArgumentException($"找不到科目：{code}");
        if (gl.InfoOf(a.Id).Type != AccType.Posting) throw new ArgumentException($"{a.Code} {a.Name} 不是过账科目");
        return a.Id;
    }

    /// A posting group the row refers to: blank, or one that exists (the desktop does not create groups on first use).
    static string ExistingGroup(List<GroupCode> list, string code, string what) =>
        code == "" || list.Any(g => g.Code == code) ? code : throw new ArgumentException($"没有这个{what}：{code}（先在 设置 › 过账设置 › {what} 里建）");

    static decimal Num(string s) => decimal.TryParse(s, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d
        : throw new ArgumentException($"数字看不懂：{s}");

    static bool YesNo(string s) => s switch
    {
        "是" or "true" or "1" => true, "否" or "false" or "0" or "" => false, _ => throw new ArgumentException($"请选 是 / 否：{s}")
    };

    static string Blank(string s) => s == "" ? "（空）" : s;

    /// An account field of a setup row: (field key, 中文名, get, set).
    record AccField<T>(string Key, string Title, Func<T, int> Get, Action<T, int> Set);

    static void SetAcc<T>(GlBook gl, T row, AccField<T> f, string value, string table, string rec)
    {
        var id = PostingAcc(gl, value);
        var old = f.Get(row);
        f.Set(row, id);
        gl.M.Log(table, rec, f.Title, gl.M.Code(old), gl.M.Code(id));
    }
}
