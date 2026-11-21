namespace Ledgerline.Prototypes.GeneralLedger;

// 增值税 pages of the desktop beyond the setup list (UiWriteSetupPosting.cs); writes and runs: UiWriteVat.cs.
//
//   source vat-posting-setup-card?id=<VAT bus>|<VAT prod>   one VAT posting setup row (record) and its repartition lines (lines)
//   write  vat-posting-setup-card   key { id }              the row's fields (the same as the list's, plus price included,
//                                                           division, unrealized VAT and the tax-payment form)
//   write  vat-repartition-line     key { lineNo }, params { id }   insert / update / delete one repartition line
//   run    vat-setup-relayout       params { id }           lay the lines out again from BC's shorthand (explicit, asks first)
//   run    vat-group-tax-add / -up / -delete   params { id, taxNo }   税组（借自 Odoo）: add a tax, move one up, delete one. On a
//                                                           group row the card's lines are the taxes' repartition lines, in order
//                                                           (税 1's lines, then 税 2's ...); each line also shows its tax's fields
//                                                           (name, 税种, rate, 计算方式, 计入后续税的税基), editable there.
//
//   source vat-statement-templates, vat-statement-names     the lookups of the VAT statement page; vat-statement-names is also
//                                                           the editable list 增值税报表名称 (write key { id = "<template>|<name>" })
//   source vat-statement-lines?template=&name=&from=&to=&selection=   the lines with each line's amount for the period
//   write  vat-statement-line       key { lineNo }, params { template, name, from, to, selection }
//
//   source vat-return-periods       增值税申报期间 (VAT Return Periods) with their return;  run vat-periods-create { year? }
//   source vat-return-docs          增值税申报 (VAT Returns);  source vat-return?no=  one return (record) and its boxes (lines)
//   write  vat-return               key { no }: statementId ("<template>|<name>"), selection — while the return is open
//   run    vat-return-create { period }, vat-return-suggest / -release / -reopen / -submit / -accept / -close { no }
//   source vat-settlement?from=&to=  what Calc. and Post VAT Settlement would close;  run vat-settlement-post { from, to, postingDate, docNo }
//   source vat-returns              the VAT returns with their boxes (lines), for the AI 助手
//
// Setup follows Odoo, operations follow BC: BC's matrix (VAT bus × VAT prod) picks the row; the row's repartition lines (Odoo)
// decide where the tax goes. BC's 销项税科目 / 进项税科目 / 反向征收科目 / 不可抵扣 % are read off the lines and shown read-only:
// a field edit never lays the lines out again (only the explicit 「按计算类型重排分配行」 does). Every change is tried on a copy
// of the row first, so a refused change leaves nothing half done.
public static partial class UiData
{
    public static void RegisterVat()
    {
        Sources["vat-posting-setup-card"] = (gl, q) => VatCardOut(gl, SetupVat(gl, Str(q, "id")));
        var names = new StatementNameTable();
        Sources[names.Name] = (gl, q) => List(AllRows(names, gl, null), q, names.Search);
        Sources["vat-statement-templates"] = (gl, q) => List(gl.M.VatStatementTemplates.Select(t => R(("code", t.Code), ("label", t.Description == "" ? t.Code : t.Description))), q, ["code", "label"]);
        Sources["vat-statement-lines"] = (gl, q) => StatementLinesOut(gl, Str(q, "template"), Str(q, "name"), Str(q, "from"), Str(q, "to"), Str(q, "selection"));
        Sources["vat-return-periods"] = (gl, q) => List(gl.VatPeriods.OrderBy(p => p.Start).Select(p =>
        {
            var r = p.ReturnNo == null ? null : gl.VatReturns.FirstOrDefault(x => x.No == p.ReturnNo);
            return R(("no", p.No), ("startDate", D(p.Start)), ("endDate", D(p.End)), ("dueDate", D(p.Due)),
                ("status", p.Status == VatPeriodStatus.Closed ? "已关" : "开"), ("periodStatus", p.Status.Text()), ("returnNo", p.ReturnNo),
                ("returnStatus", r?.Status.Text()), ("hasReturn", r != null), ("noReturn", r == null), ("closed", p.Status == VatPeriodStatus.Closed),
                ("openEntries", gl.VatEntries.Count(v => !v.Closed && v.Type != VatEntryType.Settlement && v.VatDate >= p.Start && v.VatDate <= p.End)));
        }), q, ["no", "returnNo"]);
        Sources["vat-return-docs"] = (gl, q) => List(gl.VatReturns.OrderBy(r => r.Start).Select(r => ReturnRow(gl, r)), q, ["no", "periodNo", "statement"]);
        Sources["vat-return"] = (gl, q) => ReturnOut(gl, gl.Return(Str(q, "no") ?? throw new ArgumentException("缺少申报编号（no）")));
        Sources["vat-settlement"] = SettlementOut;
        Sources["vat-entries"] = VatEntryRows;
        Sources["vat-returns"] = (gl, q) => List(gl.VatReturns.Select(r => R(("no", r.No), ("period", r.PeriodNo), ("start", D(r.Start)), ("end", D(r.End)),
            ("statement", $"{r.Template} / {r.Statement}"), ("selection", r.Selection), ("status", r.Status.Text()),
            ("suggestedAt", r.SuggestedAt?.ToString("yyyy-MM-dd HH:mm")), ("releasedAt", r.ReleasedAt?.ToString("yyyy-MM-dd HH:mm")),
            ("submittedAt", r.SubmittedAt?.ToString("yyyy-MM-dd HH:mm")), ("currency", r.Currency == "" ? gl.Company.Currency : r.Currency), ("rate", r.Rate),
            ("rateDate", D(r.RateDate)), ("rateSource", r.RateSource == "" ? null : r.RateSource),
            ("lines", r.Lines.Select(l => R(("boxNo", l.BoxNo), ("rowNo", l.RowNo), ("description", l.Description), ("amount", l.Amount), ("amountLcy", l.AmountLcy))).ToList()))),
            q, ["no", "period", "statement"]);
    }

    // ---------- 增值税过账设置卡片 (VAT Posting Setup Card): the row and its repartition lines ----------

    static VatSetup SetupVat(GlBook gl, string? id) =>
        id is { Length: > 0 } && id.Contains('|') ? VatSetupTable.Find(gl, id) : throw new ArgumentException("这一行还没写进设置：先选好增值税产品过账组，再打开");

    static string RepWhere(GlBook gl, VatSetup v, TaxRep r)
    {
        var m = gl.M;
        var acc = r.AccountId == 0 ? "本行科目" : m.Code(r.AccountId);
        var what = r.Use == TaxUse.Sale ? (r.Percent < 0 ? $"冲减销项税 → {acc}" : $"销项税 → {acc}")
            : r.Percent < 0 ? $"应交税（反向征收）→ {acc}"
            : r.IsNonDeductible ? (r.AccountId == 0 ? "不可抵扣，计入本行成本" : $"不可抵扣 → {acc}")
            : $"可抵扣进项税 → {acc}";
        if (r.Unrealized && v.Unrealized != UnrealizedType.None)
            what += $"（先记 {m.Code(r.Use == TaxUse.Sale ? v.UnrealizedSalesAccountId : v.UnrealizedPurchAccountId) ?? "未实现科目"}，{v.Unrealized.Text()}）";
        return what;
    }

    static List<Row> RepRows(GlBook gl, VatSetup v, List<TaxRep>? reps = null) => (reps ?? v.Repartition).Select((r, i) => R(("lineNo", i + 1), ("use", r.Use.Text()), ("doc", r.Doc.Text()),
        ("percent", r.Percent), ("account", gl.M.Code(r.AccountId)), ("nonDeductible", r.IsNonDeductible ? "是" : "否"),
        ("unrealized", r.Unrealized ? "是" : "否"), ("tags", string.Join(", ", r.Tags)), ("where", RepWhere(gl, v, r)))).ToList();

    // ---------- 税组（借自 Odoo）: the taxes of a group row, in order, each with its repartition lines ----------

    /// The card's lines of a group row: each tax's repartition lines in order (a tax without lines shows one empty line).
    static List<(int Tax, int Rep)> GroupLayout(VatSetup v) => v.Taxes.SelectMany((t, i) =>
        t.Repartition.Count == 0 ? [(i, -1)] : t.Repartition.Select((_, j) => (i, j))).ToList();

    static List<Row> GroupRows(GlBook gl, VatSetup v) => GroupLayout(v).Select((x, k) =>
    {
        var t = v.Taxes[x.Tax];
        var row = x.Rep < 0
            ? R(("lineNo", k + 1), ("where", "这个税还没有分配行：点「新建行」"))
            : RepRows(gl, v, t.Repartition)[x.Rep];
        row["lineNo"] = k + 1;
        row["id"] = $"{v.VatBus}|{v.VatProd}";
        row["taxNo"] = x.Tax + 1;
        row["taxName"] = t.Name; row["taxType"] = t.TaxType; row["taxIdentifier"] = t.Identifier;
        row["taxRate"] = t.AmountType == TaxAmountType.Fixed ? t.Rate : t.Rate * 100;
        row["taxCalc"] = t.AmountType.Text(); row["affectsBase"] = t.AffectsBase ? "是" : "否";
        return row;
    }).ToList();

    static Row VatCardOut(GlBook gl, VatSetup v)
    {
        var rec = VatSetupTable.RowOf(gl, v, gl.VatEntries.Count(e => e.VatBus == v.VatBus && e.VatProd == v.VatProd));
        var lines = v.IsGroup ? GroupRows(gl, v) : RepRows(gl, v);
        rec["isGroup"] = v.IsGroup; rec["notGroup"] = !v.IsGroup;
        rec["taxGroup"] = v.IsGroup ? string.Join(" → ", v.Taxes.Select(t => t.Label + (t.AffectsBase ? "（计入后续税基）" : ""))) : null;
        for (var i = 0; i < 6; i++) rec[$"tax{i + 1}"] = v.TaxAt(i + 1) is { } t ? TaxGroups.TaxText1(gl.M, t, i + 1) : null;
        return R(("record", rec), ("lines", lines), ("rows", lines), ("key", R(("id", rec["id"]))));
    }

    /// What the row's lines look like against what its calculation type expects (shown, not enforced: the lines are the truth).
    static string VatSetupCheck(VatSetup v)
    {
        if (v.IsGroup) return TaxGroups.Check(v);
        var notes = new List<string>();
        foreach (var use in new[] { TaxUse.Sale, TaxUse.Purchase })
        {
            var inv = v.Repartition.Where(r => r.Use == use && r.Doc == TaxDoc.Invoice).ToList();
            if (inv.Count == 0) { notes.Add($"没有{use.Text()}发票的分配行（{use.Text()}单据只记税基）"); continue; }
            foreach (var doc in new[] { TaxDoc.Invoice, TaxDoc.CreditMemo })
            {
                var g = v.Repartition.Where(r => r.Use == use && r.Doc == doc).ToList();
                if (g.Count == 0) continue;
                var plus = g.Where(r => r.Percent > 0).Sum(r => r.Percent);
                if (plus != 100) notes.Add($"{use.Text()}{doc.Text()}的正数行合计 {plus:0.##}%，不是 100%");
                var minus = g.Where(r => r.Percent < 0).Sum(r => r.Percent);
                if (use == TaxUse.Purchase && v.CalcType == VatCalcType.ReverseCharge && minus != -100)
                    notes.Add($"反向征收：采购{doc.Text()}要有合计 −100% 的应交税行（现在 {minus:0.##}%）");
                if (minus != 0 && !(use == TaxUse.Purchase && v.CalcType == VatCalcType.ReverseCharge))
                    notes.Add($"{use.Text()}{doc.Text()}有负数行（{minus:0.##}%），{v.CalcType.Text()}一般没有");
            }
        }
        if (v.Unrealized != UnrealizedType.None && !v.Repartition.Any(r => r.Unrealized)) notes.Add($"未实现增值税类型是「{v.Unrealized.Text()}」，但没有分配行标了「未实现」");
        if (v.Division && !v.PriceIncluded) notes.Add("倒算只在价格含税时（或日记账行）起作用");
        return string.Join("；", notes);
    }

    // ---------- 增值税报表 (VAT Statement): names, lines, the amounts for a period ----------

    /// The statement a page shows: the given one, else the first of the template, else the first of all.
    static VatStatementName Statement(GlBook gl, string? template, string? name)
    {
        var all = gl.M.VatStatementNames;
        if (name != null)
            return all.FirstOrDefault(n => n.Name == name && (template == null || n.Template == template))
                ?? throw new ArgumentException($"没有增值税报表 {template ?? "?"} / {name}（先在「增值税报表名称」里建）");
        return all.FirstOrDefault(n => template == null || n.Template == template)
            ?? throw new ArgumentException(template == null ? "还没有增值税报表：点「报表名称」新建一张" : $"模板 {template} 下还没有报表：点「报表名称」新建一张");
    }

    static string LineTypeKey(VatStmtLineType t) => t.Text();
    static VatStmtLineType ParseLineType(string s) => s switch
    {
        "科目汇总" or "account" => VatStmtLineType.AccountTotaling, "增值税分录汇总" or "vat-entry" => VatStmtLineType.VatEntryTotaling,
        "行合计" or "row" => VatStmtLineType.RowTotaling, "说明" or "description" or "" => VatStmtLineType.Description,
        "标签汇总" or "tag" => VatStmtLineType.TagTotaling, "公式" or "formula" => VatStmtLineType.Formula, "上期结转" or "carry-forward" => VatStmtLineType.CarryForward,
        _ => throw new ArgumentException($"类型看不懂：{s}（标签汇总 / 增值税分录汇总 / 科目汇总 / 行合计 / 公式 / 上期结转 / 说明）")
    };
    static VatAmountType ParseAmountType(string s) => s switch
    {
        "" or "税额" or "amount" => VatAmountType.Amount, "税基" or "base" => VatAmountType.Base, "不可抵扣税额" or "non-deductible" => VatAmountType.NonDeductible,
        _ => throw new ArgumentException($"金额类型看不懂：{s}（税基 / 税额 / 不可抵扣税额）")
    };

    /// What a line still needs (shown on the line; the amount is blank until it adds up).
    static string LineCheck(GlBook gl, List<VatStatementLine> lines, VatStatementLine l)
    {
        string Missing(IEnumerable<string> rows) => string.Join("、", rows.Where(x => !lines.Any(y => y != l && y.RowNo == x)).Select(x => $"[{x}]"));
        switch (l.Type)
        {
            case VatStmtLineType.TagTotaling when l.Tags.Trim() == "": return "要填标签（如 4|5）";
            case VatStmtLineType.AccountTotaling when l.AccountTotaling.Trim() == "": return "要填科目汇总（如 222101..222104）";
            case VatStmtLineType.RowTotaling when l.RowTotaling.Trim() == "": return "要填行合计（如 10|20 或 10..40）";
            case VatStmtLineType.RowTotaling when !lines.Any(x => x != l && x.RowNo != "" && GlBook.RowMatch(x.RowNo, l.RowTotaling)): return "行合计没有对上任何行号";
            case VatStmtLineType.Formula when l.Formula.Trim() == "": return "要填公式（如 [10] - [20]）";
            case VatStmtLineType.Formula:
                var miss = Missing(System.Text.RegularExpressions.Regex.Matches(l.Formula, @"\[([^\]]+)\]").Select(x => x.Groups[1].Value.Trim()));
                return miss == "" ? "" : $"公式引用了没有的行 {miss}";
            case VatStmtLineType.CarryForward when l.CarryBox.Trim() == "": return "要填结转哪一栏（栏号）";
        }
        if (l.RowNo != "" && lines.Count(x => x.RowNo == l.RowNo) > 1) return $"行号 {l.RowNo} 重复";
        return "";
    }

    static Row StatementLineRow(GlBook gl, VatStatementLine l, decimal? amount, string check) => R(("lineNo", l.LineNo), ("rowNo", l.RowNo),
        ("description", l.Description), ("type", LineTypeKey(l.Type)), ("tags", l.Tags), ("postingType", l.PostingType?.Text() ?? ""),
        ("vatBus", l.VatBus), ("vatProd", l.VatProd), ("accountTotaling", l.AccountTotaling), ("rowTotaling", l.RowTotaling), ("formula", l.Formula),
        ("carryBox", l.CarryBox), ("amountType", l.AmountType.Text()), ("calcOppositeSign", l.CalcOpposite ? "是" : "否"), ("print", l.Print ? "是" : "否"),
        ("boxNo", l.BoxNo), ("amount", amount), ("check", check), ("bold", l.Type is VatStmtLineType.Description or VatStmtLineType.RowTotaling or VatStmtLineType.Formula),
        ("drill", l.Type is VatStmtLineType.TagTotaling or VatStmtLineType.VatEntryTotaling or VatStmtLineType.RowTotaling or VatStmtLineType.Formula));

    static DateTime? Day(string? s) => string.IsNullOrWhiteSpace(s) ? null : DateTime.TryParse(s, out var d) ? d : throw new ArgumentException($"日期看不懂：{s}");

    /// The lines with their amounts for the period (GlBook.CalcStatement, the code the VAT return uses). A statement that does not add
    /// up yet (a formula on a missing row, a loop) shows its lines without amounts and says why.
    static Row StatementLinesOut(GlBook gl, string? template, string? name, string? from, string? to, string? selection)
    {
        if (gl.M.VatStatementNames.Count == 0) return R(("rows", new List<Row>()), ("total", 0), ("record", null));
        var n = Statement(gl, template, name);
        var lines = gl.StatementLines(n.Template, n.Name);
        DateTime f = Day(from) ?? DateTime.MinValue, t = Day(to) ?? DateTime.MaxValue.Date;
        Dictionary<int, decimal?> amounts = [];
        var problem = "";
        if (lines.Count > 0)
            try { amounts = gl.CalcStatement(n.Template, n.Name, f, t, selection ?? "all").ToDictionary(x => x.Line.LineNo, x => x.Amount); }
            catch (Exception e) when (e is ArgumentException or FormatException or OverflowException) { problem = e.Message; }
        var checks = lines.ToDictionary(l => l.LineNo, l => LineCheck(gl, lines, l));
        // A failure no line explains (a loop, a bad number) shows on the formula and row lines.
        var spread = problem != "" && checks.Values.All(c => c == "");
        var rows = lines.Select(l =>
        {
            var check = checks[l.LineNo];
            if (spread && l.Type is VatStmtLineType.Formula or VatStmtLineType.RowTotaling) check = problem;
            var row = StatementLineRow(gl, l, amounts.GetValueOrDefault(l.LineNo), check);
            row["stmtTemplate"] = n.Template; row["stmtName"] = n.Name;
            return row;
        }).ToList();
        var rec = R(("template", n.Template), ("name", n.Name), ("description", n.Description), ("problem", problem));
        return R(("rows", rows), ("total", rows.Count), ("record", rec));
    }

    /// 增值税报表名称 (VAT Statement Names), with their template: a new template is made when a name first uses it.
    sealed class StatementNameTable : SetupTable
    {
        public override string Name => "vat-statement-names";
        public override string[] Keys => ["template", "name"];
        public override string Deciding => "name";
        public override string[] Search => ["template", "name", "description"];

        static VatStatementName Find(GlBook gl, string id)
        {
            var (t, n) = Split2(id);
            return gl.M.VatStatementNames.FirstOrDefault(x => x.Template == t && x.Name == n) ?? throw new ArgumentException($"没有增值税报表 {t} / {n}");
        }

        static int Returns(GlBook gl, VatStatementName n) => gl.VatReturns.Count(r => r.Template == n.Template && r.Statement == n.Name);

        public override IEnumerable<Row> Rows(GlBook gl, string? param) => gl.M.VatStatementNames.Select(n => R(("id", $"{n.Template}|{n.Name}"),
            ("template", n.Template), ("name", n.Name), ("description", n.Description), ("label", $"{n.Template} · {(n.Description == "" ? n.Name : n.Description)}"),
            ("linesCount", gl.M.VatStatementLines.Count(l => l.Template == n.Template && l.Statement == n.Name)), ("returns", Returns(gl, n))));

        static string Code(string s, string what) => s.Trim() is { Length: > 0 } c ? c : throw new ArgumentException($"{what}不能为空");

        public override string Add(GlBook gl, Dictionary<string, string> v, string? param)
        {
            var m = gl.M;
            var t = Code(v.GetValueOrDefault("template") is { Length: > 0 } x ? x : "VAT", "模板");
            var n = Code(v.GetValueOrDefault("name") ?? "", "名称");
            if (m.VatStatementNames.Any(x => x.Template == t && x.Name == n)) throw new ArgumentException($"已经有增值税报表 {t} / {n}");
            if (m.VatStatementTemplates.All(x => x.Code != t)) m.VatStatementTemplates.Add(new GroupCode { Code = t, Description = t == "VAT" ? "增值税报表" : t });
            m.VatStatementNames.Add(new VatStatementName { Template = t, Name = n });
            m.Log("增值税报表", $"{t} / {n}", "名称", null, n, "新增");
            return $"{t}|{n}";
        }

        public override string Update(GlBook gl, string id, string field, string value)
        {
            var m = gl.M;
            var s = Find(gl, id);
            switch (field)
            {
                case "description":
                    m.Log("增值税报表", $"{s.Template} / {s.Name}", "说明", s.Description == "" ? null : s.Description, value == "" ? null : value);
                    s.Description = value;
                    return id;
                case "template" or "name":
                {
                    var t = field == "template" ? Code(value, "模板") : s.Template;
                    var n = field == "name" ? Code(value, "名称") : s.Name;
                    if (t == s.Template && n == s.Name) return id;
                    if (m.VatStatementNames.Any(x => x != s && x.Template == t && x.Name == n)) throw new ArgumentException($"已经有增值税报表 {t} / {n}");
                    if (Returns(gl, s) is > 0 and var k) throw new ArgumentException($"{s.Template} / {s.Name} 已有 {k} 张增值税申报，不能改名");
                    if (m.VatStatementTemplates.All(x => x.Code != t)) m.VatStatementTemplates.Add(new GroupCode { Code = t, Description = t });
                    foreach (var l in m.VatStatementLines.Where(l => l.Template == s.Template && l.Statement == s.Name)) { l.Template = t; l.Statement = n; }
                    m.Log("增值税报表", $"{s.Template} / {s.Name}", "名称", $"{s.Template} / {s.Name}", $"{t} / {n}");
                    s.Template = t; s.Name = n;
                    return $"{t}|{n}";
                }
                default: throw new ArgumentException($"增值税报表名称上没有这个字段：{field}");
            }
        }

        public override void Delete(GlBook gl, string id)
        {
            var s = Find(gl, id);
            if (Returns(gl, s) is > 0 and var k) throw new ArgumentException($"不能删除 {s.Template} / {s.Name}：已有 {k} 张增值税申报用它");
            gl.M.VatStatementLines.RemoveAll(l => l.Template == s.Template && l.Statement == s.Name);
            gl.M.VatStatementNames.Remove(s);
            gl.M.Log("增值税报表", $"{s.Template} / {s.Name}", "名称", s.Name, null, "删除");
        }

        public override void Remove(GlBook gl, string id) => gl.M.VatStatementNames.Remove(Find(gl, id));
    }

    // ---------- 增值税申报期间 / 增值税申报 (VAT Return Periods / VAT Returns) and 计算并过账增值税结算 ----------

    static object OpenReturn(VatReturn r) => new { page = "tax.vat-return", @params = new Dictionary<string, string> { ["no"] = r.No } };

    static Row ReturnRow(GlBook gl, VatReturn r) => R(("no", r.No), ("periodNo", r.PeriodNo), ("startDate", D(r.Start)), ("endDate", D(r.End)),
        ("statementId", $"{r.Template}|{r.Statement}"), ("statement", $"{r.Template} / {r.Statement}"), ("template", r.Template), ("name", r.Statement),
        ("selection", r.Selection), ("status", r.Status.Text()), ("dueDate", D(gl.VatPeriods.FirstOrDefault(p => p.No == r.PeriodNo)?.Due)),
        ("suggestedAt", r.SuggestedAt?.ToString("yyyy-MM-dd HH:mm")), ("releasedAt", r.ReleasedAt?.ToString("yyyy-MM-dd HH:mm")),
        ("submittedAt", r.SubmittedAt?.ToString("yyyy-MM-dd HH:mm")), ("currency", r.Currency == "" ? gl.Company.Currency : r.Currency), ("rate", r.Rate),
        ("boxCount", r.Lines.Count), ("isOpen", r.Status == VatReturnStatus.Open), ("isReleased", r.Status == VatReturnStatus.Released),
        ("isSubmitted", r.Status == VatReturnStatus.Submitted), ("canClose", r.Status is VatReturnStatus.Submitted or VatReturnStatus.Accepted));

    static Row ReturnOut(GlBook gl, VatReturn r)
    {
        var lines = r.Lines.Select((l, i) => R(("lineNo", i + 1), ("boxNo", l.BoxNo), ("rowNo", l.RowNo), ("description", l.Description),
            ("amount", l.Amount), ("amountLcy", l.AmountLcy))).ToList();
        return R(("record", ReturnRow(gl, r)), ("lines", lines), ("rows", lines));
    }

    /// 计算并过账增值税结算 (Calc. and Post VAT Settlement), the test report: what the settlement would close, by VAT account and group.
    static object SettlementOut(GlBook gl, IQueryCollection q)
    {
        var from = Day(Str(q, "from")) ?? throw new ArgumentException("要选期间");
        var to = Day(Str(q, "to")) ?? throw new ArgumentException("要选期间");
        var res = gl.SettleVat(from, to, to, Str(q, "docNo"), false);
        var rows = res.Lines.Select(x => R(("account", gl.M.Code(x.AccountId)), ("accountName", gl.M.Acc(x.AccountId)?.Name), ("vatBus", x.VatBus), ("vatProd", x.VatProd),
            ("type", x.Type.Text()), ("calcType", x.Calc.Text()), ("base", x.Base), ("amount", x.Amount), ("entries", x.Count), ("bold", false))).ToList();
        var sa = gl.M.Vat.SettlementAccountId;
        rows.Add(R(("account", gl.M.Code(sa)), ("accountName", sa == 0 ? "（总账设置里没有填增值税结算科目）" : $"{gl.M.Acc(sa)?.Name}：{(res.NetPayable >= 0 ? "应交" : "留抵")}"),
            ("type", "结算"), ("amount", res.Lines.Sum(x => x.Amount)), ("entries", res.Lines.Sum(x => x.Count)), ("bold", true)));
        var o = List(rows, q, ["account", "vatBus", "vatProd"], "base");
        o["record"] = R(("docNo", res.DocNo), ("netPayable", res.NetPayable));
        return o;
    }

    // ---------- 增值税分录 (VAT Entries), read-only ----------

    static object VatEntryRows(GlBook gl, IQueryCollection q)
    {
        var m = gl.M;
        DateTime? from = Date(q, "from"), to = Date(q, "to");
        string? doc = Str(q, "doc"), type = Str(q, "type"), bus = Str(q, "vatBus"), prod = Str(q, "vatProd"), closed = Str(q, "closed");
        // From a VAT statement line (增值税报表 › 分录): the entries behind it (GlBook.DrillStatement), by VAT date.
        HashSet<int>? behind = Str(q, "stmtLine") is { } sl && int.TryParse(sl, out var lineNo)
            ? gl.DrillStatement(Str(q, "stmtTemplate") ?? "", Str(q, "stmtName") ?? "", lineNo, from ?? DateTime.MinValue, to ?? DateTime.MaxValue.Date,
                Str(q, "selection") ?? "all").Select(v => v.No).ToHashSet()
            : null;
        if (behind != null) from = to = null;
        var rows = gl.VatEntries.Where(v => behind == null || behind.Contains(v.No)).Where(v => (from == null || v.PostingDate >= from) && (to == null || v.PostingDate <= to)
                && (doc == null || v.DocNo.Equals(doc, StringComparison.OrdinalIgnoreCase))
                && (type == null || v.Type.Text() == type || v.Type.ToString().Equals(type, StringComparison.OrdinalIgnoreCase))
                && (bus == null || v.VatBus == bus) && (prod == null || v.VatProd == prod)
                && (closed == null || (closed is "true" or "closed") == v.Closed))
            .OrderBy(v => v.No)
            .Select(v =>
            {
                var c = m.ContactById(v.ContactId);
                var no = c == null ? null : v.Type == VatEntryType.Sale ? c.Cust.No : c.IsVendor ? c.Vend.No : c.Cust.No;
                return R(("entryNo", v.No), ("postingDate", D(v.PostingDate)), ("vatDate", D(v.VatDate)), ("documentType", v.DocType), ("documentNo", v.DocNo),
                    ("type", v.Type.Text()), ("vatBus", v.VatBus), ("vatProd", v.VatProd), ("vatIdentifier", v.Identifier), ("calcType", v.CalcType.Text()),
                    ("taxType", v.TaxNo == 0 ? null : $"{v.TaxType} {v.TaxName}".Trim()), ("base", v.Base), ("amount", v.Amount), ("nonDeductibleAmount", v.NonDeductible), ("billToPayToNo", no), ("billToPayToName", c?.Name),
                    ("vatRegistrationNo", v.VatRegNo), ("account", m.Code(v.AccountId)), ("tags", string.Join(",", v.Tags)),
                    ("closed", v.Closed ? "是" : "否"), ("closedByEntryNo", v.ClosedByNo == 0 ? null : v.ClosedByNo),
                    ("reversed", v.Reversed ? "是" : "否"), ("reversalOf", v.ReversalOfNo == 0 ? null : v.ReversalOfNo), ("transactionNo", v.TransactionNo),
                    ("docPage", DocPage(gl.Doc(v.DocNo))), ("isReversed", v.Reversed));
            });
        return List(rows, q, ["documentNo", "billToPayToName", "vatIdentifier", "vatRegistrationNo"], "base", "amount", "nonDeductibleAmount");
    }
}
