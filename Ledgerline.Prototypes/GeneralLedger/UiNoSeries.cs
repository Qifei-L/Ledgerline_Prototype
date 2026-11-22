using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

/// 编号规则 pages (NoSeries.cs). Sources: no-series (编号规则, BC page 456 "No. Series", also the lookups), no-series-lines?code=
/// (BC page 457 "No. Series Lines"), no-series-setup (the setup fields that name a series), journal-batches?template= (BC page 251
/// "General Journal Batches": 编号规则, 过账编号规则). Writes: no-series, no-series-line, no-series-setup, journal-batch.
/// Run: journal-renumber (BC Renumber Document Numbers).
public static partial class UiData
{
    public static void RegisterNoSeries()
    {
        Sources["no-series"] = (gl, q) => List(gl.M.NoSeries.Select(s => SeriesRow(gl, s)), q, ["code", "description"]);
        Sources["no-series-lines"] = (gl, q) => SeriesLinesOut(gl, gl.M.Series(Str(q, "code") ?? throw new ArgumentException("请指定编号规则（code）")), null);
        Sources["no-series-setup"] = (gl, q) => List(NoSeriesSetup.Fields.Select(f => SetupRow(gl, f)), q, ["table", "title", "noSeries"]);
        Sources["journal-batches"] = (gl, q) => List(gl.Batches.Where(b => Str(q, "template") is not { } t || b.Template == t).Select(b => BatchRow(gl, b)), q, ["name"]);
        UiWrite.Writes["no-series"] = SeriesWrite;
        UiWrite.Writes["no-series-line"] = SeriesLineWrite;
        UiWrite.Writes["no-series-setup"] = SetupWrite;
        UiWrite.Writes["journal-batch"] = BatchWrite;
        UiWrite.Runs["journal-renumber"] = (gl, r) =>
        {
            var b = gl.Batch(r.Params.Str("batch") ?? throw new ArgumentException("请先选一个批名（batch）"), template: r.Params.Str("template"));
            var n = gl.RenumberJournalDocs(b);
            return new { message = n == 0 ? $"{b.Name} 的单据编号已经接着编号规则 {b.NoSeries}，没有改动。" : $"已重新编号 {b.Name} 的 {n} 行，从 {b.Lines.Select(l => l.DocNo).Min(StringComparer.Ordinal)} 起。" };
        };
    }

    /// BC SelectCurrentNoSeriesLine: the line in use on the work date (else the first line), for the list's line fields.
    static NoSeriesLine? CurrentLine(GlBook gl, NoSeriesDef s)
    {
        try { return gl.M.SeriesLine(s.Code, gl.WorkDate); }
        catch (ArgumentException) { return s.Lines.OrderBy(l => l.LineNo).FirstOrDefault(); }
    }

    static Row SeriesRow(GlBook gl, NoSeriesDef s)
    {
        var l = CurrentLine(gl, s);
        var next = gl.TryPeekNo(s.Code, gl.WorkDate);
        var warn = l is { EndingNo.Length: > 0, WarningNo.Length: > 0, LastNoUsed.Length: > 0 } && string.CompareOrdinal(l.LastNoUsed, l.WarningNo) >= 0;
        return R(("code", s.Code), ("description", s.Description), ("startingDate", D(l?.StartingDate)), ("startingNo", l?.StartingNo),
            ("endingNo", l?.EndingNo), ("lastDateUsed", D(l?.LastDateUsed)), ("lastNoUsed", l?.LastNoUsed), ("nextNo", next),
            ("status", next == null ? "用完 / 无可用行" : warn ? "快用完了" : "正常"),
            ("defaultNos", YesNoText(s.DefaultNos)), ("manualNos", YesNoText(s.ManualNos)), ("dateOrder", YesNoText(s.DateOrder)),
            ("linesCount", s.Lines.Count), ("usedBy", string.Join("；", SeriesUsers(gl, s.Code))),
            ("label", $"{s.Code} {s.Description}（下一个 {next ?? "无"}）"));
    }

    /// Where a series is named: setup fields, journal batches, items' serial / lot nos.
    static IEnumerable<string> SeriesUsers(GlBook gl, string code) =>
        NoSeriesSetup.Fields.Where(f => gl.M.NoSetup.GetValueOrDefault(f.Key) == code).Select(f => $"{f.Table}·{f.Title}")
            .Concat(gl.Batches.Where(b => b.NoSeries == code || b.PostingNoSeries == code).Select(b => $"日记账批 {b.Template}/{b.Name}"))
            .Concat(gl.M.Items.Where(i => i.SerialNos == code || i.LotNos == code).Select(i => $"商品 {i.No}"));

    static Row SeriesLinesOut(GlBook gl, NoSeriesDef s, int? key)
    {
        var rows = s.Lines.OrderBy(l => l.StartingDate ?? DateTime.MinValue).ThenBy(l => l.LineNo).Select(l => R(("seriesCode", s.Code), ("lineNo", l.LineNo),
            ("startingDate", D(l.StartingDate)), ("startingNo", l.StartingNo), ("endingNo", l.EndingNo), ("warningNo", l.WarningNo),
            ("incrementBy", l.IncrementBy), ("lastNoUsed", l.LastNoUsed), ("lastDateUsed", D(l.LastDateUsed)), ("open", YesNoText(l.Open)))).ToList();
        return R(("total", rows.Count), ("rows", rows), ("totals", new Row()), ("record", R(("code", s.Code), ("description", s.Description))),
            ("key", key == null ? null : R(("lineNo", key))));
    }

    static Row SetupRow(GlBook gl, NoSeriesSetupField f)
    {
        var code = gl.M.NoSetup.GetValueOrDefault(f.Key) ?? "";
        return R(("key", f.Key), ("table", f.Table), ("title", f.Title), ("bcName", f.BcName), ("noSeries", code),
            ("description", gl.M.NoSeries.FirstOrDefault(s => s.Code == code)?.Description), ("nextNo", gl.TryPeekNo(code, gl.WorkDate)));
    }

    static Row BatchRow(GlBook gl, JournalBatch b) => R(("template", b.Template), ("name", b.Name), ("noSeries", b.NoSeries ?? ""),
        ("postingNoSeries", b.PostingNoSeries), ("lines", b.Lines.Count), ("nextNo", gl.TryPeekNo(b.NoSeries, gl.WorkDate)),
        ("label", $"{b.Lines.Count} 行未过账"));

    // ---------- writes ----------

    /// Each field's refusal belongs to that field.
    static void Fld(string k, Action set)
    {
        try { set(); }
        catch (ArgumentException e) when (e is not UiFieldException) { throw new UiFieldException(k, e.Message); }
    }

    static string? SeriesCodeOrBlank(GlBook gl, string? s) => string.IsNullOrEmpty(s) ? "" : gl.M.Series(s).Code;

    static bool YesNo(JsonObject? v, string k) => v.Bool(k) ?? throw new UiFieldException(k, "请选「是」或「否」");

    static object SeriesWrite(GlBook gl, WriteReq r)
    {
        var m = gl.M;
        var v = r.Values ?? new JsonObject();
        NoSeriesDef s;
        if (r.Op == "insert")
        {
            var code = v.Str("code") is { Length: > 0 } c ? c.ToUpperInvariant() : Enumerable.Range(1, 999).Select(i => $"NEW{i}").First(x => m.NoSeries.All(z => z.Code != x));
            if (m.NoSeries.Any(x => x.Code == code)) throw new UiFieldException("code", $"编号规则 {code} 已经存在");
            m.NoSeries.Add(s = new NoSeriesDef { Code = code });
            m.Log("编号规则", code, "代码", null, code, "新增");
            v.Remove("code");
        }
        else
        {
            s = m.Series(r.Key.Str("code") ?? "");
            if (r.Op == "delete")
            {
                if (SeriesUsers(gl, s.Code).ToList() is { Count: > 0 } users) throw new ArgumentException($"编号规则 {s.Code} 还在用（{string.Join("；", users)}），不能删除");
                m.NoSeries.Remove(s);
                m.Log("编号规则", s.Code, "代码", s.Code, null, "删除");
                return R(("rows", m.NoSeries.Select(x => SeriesRow(gl, x)).ToList()), ("record", null), ("deleted", s.Code));
            }
            if (r.Op != "update") throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        foreach (var k in v.Select(kv => kv.Key).ToList())
            Fld(k, () =>
            {
                switch (k)
                {
                    case "code":
                        var code = (v.Str(k) ?? "").ToUpperInvariant();
                        if (code == "") throw new ArgumentException("代码不能为空");
                        if (code == s.Code) return;
                        if (m.NoSeries.Any(x => x.Code == code)) throw new ArgumentException($"编号规则 {code} 已经存在");
                        // BC renames the code where it is used (table relations follow a rename).
                        foreach (var key in m.NoSetup.Where(kv => kv.Value == s.Code).Select(kv => kv.Key).ToList()) m.NoSetup[key] = code;
                        foreach (var b in gl.Batches) { if (b.NoSeries == s.Code) b.NoSeries = code; if (b.PostingNoSeries == s.Code) b.PostingNoSeries = code; }
                        foreach (var i in m.Items) { if (i.SerialNos == s.Code) i.SerialNos = code; if (i.LotNos == s.Code) i.LotNos = code; }
                        m.Log("编号规则", s.Code, "代码", s.Code, code);
                        s.Code = code;
                        break;
                    case "description": s.Description = v.Str(k) ?? ""; break;
                    // BC ValidateDefaultNos / ValidateManualNos: at least one of the two stays on.
                    case "defaultNos":
                        s.DefaultNos = YesNo(v, k);
                        if (!s.DefaultNos && !s.ManualNos) s.ManualNos = true;
                        break;
                    case "manualNos":
                        s.ManualNos = YesNo(v, k);
                        if (!s.ManualNos && !s.DefaultNos) s.DefaultNos = true;
                        break;
                    case "dateOrder": s.DateOrder = YesNo(v, k); break;
                    default: throw new ArgumentException($"这一栏不能在这里改：{k}（编号规则行在「行」里改）");
                }
            });
        return R(("rows", m.NoSeries.Select(x => SeriesRow(gl, x)).ToList()), ("record", SeriesRow(gl, s)), ("key", R(("code", s.Code))));
    }

    /// A number field of a line (BC UpdateNoSeriesLine): blank, or with a number so that it can be counted up.
    static string NoField(JsonObject v, string k)
    {
        var s = (v.Str(k) ?? "").ToUpperInvariant();
        if (s != "" && !s.Any(char.IsDigit)) throw new ArgumentException($"「{s}」里要有数字，才能接着分配下一个编号（BC：The value in the field must have a number）");
        return s;
    }

    static object SeriesLineWrite(GlBook gl, WriteReq r)
    {
        var s = gl.M.Series(r.Params.Str("code") ?? r.Key.Str("seriesCode") ?? throw new ArgumentException("请指定编号规则（code）"));
        var v = r.Values ?? new JsonObject();
        NoSeriesLine l;
        switch (r.Op)
        {
            case "insert":
                l = new NoSeriesLine { LineNo = s.Lines.Select(x => x.LineNo).DefaultIfEmpty(0).Max() + 10000 };
                s.Lines.Add(l);
                break;
            case "update":
            case "delete":
                var no = r.Key.Int("lineNo") ?? throw new ArgumentException("请指定行号（lineNo）");
                l = s.Lines.FirstOrDefault(x => x.LineNo == no) ?? throw new ArgumentException($"编号规则 {s.Code} 没有行 {no}");
                if (r.Op == "delete") { s.Lines.Remove(l); return SeriesLinesOut(gl, s, null); }
                break;
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        // On a copy, field by field as BC validates them; a refused value changes nothing.
        var c = new NoSeriesLine
        {
            LineNo = l.LineNo, StartingDate = l.StartingDate, StartingNo = l.StartingNo, EndingNo = l.EndingNo, WarningNo = l.WarningNo,
            IncrementBy = l.IncrementBy, LastNoUsed = l.LastNoUsed, LastDateUsed = l.LastDateUsed, Open = l.Open
        };
        try
        {
            foreach (var k in v.Select(kv => kv.Key).OrderBy(k => k == "warningNo" ? 1 : 0).ToList())
                Fld(k, () =>
                {
                    switch (k)
                    {
                        case "startingDate": c.StartingDate = v.Date(k); break;
                        case "startingNo": c.StartingNo = NoField(v, k); break;
                        case "endingNo":
                            c.EndingNo = NoField(v, k);
                            if (c.EndingNo == "") c.WarningNo = "";
                            break;
                        case "warningNo":
                            c.WarningNo = NoField(v, k);
                            if (c.WarningNo != "" && c.EndingNo == "") throw new ArgumentException("先填结束编号，才能填警告编号（BC：Ending No. must have a value）");
                            break;
                        case "incrementBy":
                            var n = v.Int(k) ?? 1;
                            if (n < 1) throw new ArgumentException("增量至少为 1");
                            c.IncrementBy = n;
                            break;
                        case "lastNoUsed": c.LastNoUsed = NoField(v, k); break;
                        case "lastDateUsed": c.LastDateUsed = v.Date(k); break;
                        case "lineNo" or "seriesCode" or "open": break;
                        default: throw new ArgumentException($"编号规则行没有这一栏：{k}");
                    }
                });
        }
        catch (ArgumentException) { if (r.Op == "insert") s.Lines.Remove(l); throw; }
        c.Open = BcMaster.CalcOpen(c);
        (l.StartingDate, l.StartingNo, l.EndingNo, l.WarningNo, l.IncrementBy, l.LastNoUsed, l.LastDateUsed, l.Open) =
            (c.StartingDate, c.StartingNo, c.EndingNo, c.WarningNo, c.IncrementBy, c.LastNoUsed, c.LastDateUsed, c.Open);
        return SeriesLinesOut(gl, s, l.LineNo);
    }

    static object SetupWrite(GlBook gl, WriteReq r)
    {
        var f = NoSeriesSetup.Field(r.Key.Str("key") ?? throw new ArgumentException("请指定设置字段（key）"));
        if (r.Op != "update") throw new UiFieldException("op", "编号设置只能修改");
        if (r.Values.Has("noSeries"))
            Fld("noSeries", () =>
            {
                var code = SeriesCodeOrBlank(gl, r.Values.Str("noSeries"))!;
                gl.M.Log(f.Table, f.Title, "编号规则", gl.M.NoSetup.GetValueOrDefault(f.Key), code == "" ? null : code);
                gl.M.NoSetup[f.Key] = code;
            });
        var rows = NoSeriesSetup.Fields.Select(x => SetupRow(gl, x)).ToList();
        return R(("rows", rows), ("record", rows.First(x => (string?)x["key"] == f.Key)), ("key", R(("key", f.Key))));
    }

    static object BatchWrite(GlBook gl, WriteReq r)
    {
        var template = r.Params.Str("template") is { Length: > 0 } t ? t : GlBook.JournalTemplate;
        var v = r.Values ?? new JsonObject();
        JournalBatch b;
        switch (r.Op)
        {
            case "insert":
                var name = v.Str("name") is { Length: > 0 } n ? n : Enumerable.Range(1, 999).Select(i => $"批{i}").First(x => gl.Batches.All(z => z.Name != x));
                if (gl.Batches.Any(x => x.Name == name)) throw new UiFieldException("name", $"日记账批 {name} 已经存在");
                b = gl.Batch(name, create: true, template: template);
                v.Remove("name");
                break;
            case "update":
            case "delete":
                b = gl.Batch(r.Key.Str("name") ?? throw new ArgumentException("请指定批名（name）"), template: template);
                if (r.Op == "delete") { gl.Batches.Remove(b); return BatchesOut(gl, template, null); }
                break;
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        foreach (var k in v.Select(kv => kv.Key).ToList())
            Fld(k, () =>
            {
                switch (k)
                {
                    case "name":
                        var name = v.Str(k) ?? "";
                        if (name == "") throw new ArgumentException("批名不能为空");
                        if (name != b.Name && gl.Batches.Any(x => x.Name == name)) throw new ArgumentException($"日记账批 {name} 已经存在");
                        b.Name = name;
                        break;
                    case "noSeries":
                        var ns = SeriesCodeOrBlank(gl, v.Str(k))!;
                        if (ns != "" && ns == b.PostingNoSeries) throw new ArgumentException($"编号规则不能和过账编号规则 {ns} 相同（BC：Posting No. Series must not be {ns}）");
                        b.NoSeries = ns;
                        break;
                    case "postingNoSeries":
                        var ps = SeriesCodeOrBlank(gl, v.Str(k))!;
                        if (ps != "" && ps == b.NoSeries) throw new ArgumentException($"过账编号规则不能和编号规则 {ps} 相同（BC：Posting No. Series must not be {ps}）");
                        b.PostingNoSeries = ps;
                        break;
                    case "template" or "lines" or "nextNo" or "label": break;
                    default: throw new ArgumentException($"日记账批没有这一栏：{k}");
                }
            });
        return BatchesOut(gl, template, b.Name);
    }

    static Row BatchesOut(GlBook gl, string template, string? name)
    {
        var rows = gl.Batches.Where(b => b.Template == template).Select(b => BatchRow(gl, b)).ToList();
        return R(("total", rows.Count), ("rows", rows), ("record", rows.FirstOrDefault(x => (string?)x["name"] == name)),
            ("key", name == null ? null : R(("template", template), ("name", name))));
    }
}
