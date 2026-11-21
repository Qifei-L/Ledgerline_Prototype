namespace Ledgerline.Prototypes.GeneralLedger;

// Writes and runs of the 增值税 pages (sources: UiDataVat.cs). Every change to a VAT posting setup row is tried on a copy of the
// row first, so a refused change leaves nothing half done.
public static partial class UiData
{
    public static void RegisterVatWrites()
    {
        UiWrite.Writes["vat-posting-setup-card"] = VatCardWrite;
        UiWrite.Writes["vat-repartition-line"] = VatRepLineWrite;
        UiWrite.Runs["vat-setup-relayout"] = (gl, r) =>
        {
            var v = SetupVat(gl, r.Params.Str("id"));
            VatSetupTable.Relayout(gl, v);
            return new { message = $"已按计算类型（{v.CalcType.Text()}）重排 {VatSetupTable.Rec(v)} 的分配行", open = new { page = "setup.vat-posting-card", @params = new Dictionary<string, string> { ["id"] = $"{v.VatBus}|{v.VatProd}" } } };
        };
        UiWrite.Runs["vat-group-tax-add"] = (gl, r) => GroupRun(gl, r, "添加税", (c, _) =>
        {
            // A single-tax row becomes a group: its own tax is 税 1. The new tax goes first (PLT, duty, consumption tax come before VAT).
            if (!c.IsGroup)
                c.Taxes.Add(new GroupTax { Name = "增值税", TaxType = "VAT", Identifier = c.Identifier, Rate = c.Rate, Repartition = c.Repartition.Select(x => x.Clone()).ToList() });
            c.Repartition = [];
            c.Taxes.Insert(0, new GroupTax
            {
                Name = "新税", TaxType = "TAX", AffectsBase = true,
                Repartition = [new() { Use = TaxUse.Sale }, new() { Use = TaxUse.Purchase }]
            });
            return "已在税组最前面加一个税（0%）：填名称、税种、税率和分配行的科目";
        });
        UiWrite.Runs["vat-group-tax-up"] = (gl, r) => GroupRun(gl, r, "上移税", (c, no) =>
        {
            if (no < 2) throw new ArgumentException("选的是第一个税（或没选税），不能再上移");
            (c.Taxes[no - 2], c.Taxes[no - 1]) = (c.Taxes[no - 1], c.Taxes[no - 2]);
            return $"税 {no} 已上移";
        });
        UiWrite.Runs["vat-group-tax-delete"] = (gl, r) => GroupRun(gl, r, "删除税", (c, no) =>
        {
            var t = c.TaxAt(no) ?? throw new ArgumentException("先选一个税的行");
            c.Taxes.RemoveAt(no - 1);
            // One tax left: the row is a single tax again (its rate, identifier and lines).
            if (c.Taxes.Count == 1)
            {
                var last = c.Taxes[0];
                c.Rate = last.AmountType == TaxAmountType.Fixed ? 0 : last.Rate;
                c.Repartition = last.Repartition;
                if (c.Identifier == "") c.Identifier = last.Identifier;
                c.Taxes = [];
                return $"已删除 {t.Label}：只剩一个税，这一行回到单个税";
            }
            return $"已删除 {t.Label}";
        });
        var names = new StatementNameTable();
        UiWrite.Writes[names.Name] = (gl, r) => Write(names, gl, r);
        UiWrite.Writes["vat-statement-line"] = StatementLineWrite;
        UiWrite.Runs["vat-periods-create"] = (gl, r) =>
        {
            var year = r.Params.Str("year") is { Length: > 0 } y ? int.Parse(y)
                : gl.VatPeriods.Count == 0 ? (gl.M.Clock ?? DateTime.Today).Year : gl.VatPeriods.Max(p => p.Start).Year + 1;
            var made = gl.CreateVatPeriods(year);
            return new { message = made.Count == 0 ? $"{year} 年的申报期间都已经有了" : $"已建 {year} 年的 {made.Count} 个申报期间" };
        };
        UiWrite.Writes["vat-return"] = ReturnWrite;
        UiWrite.Runs["vat-return-create"] = (gl, r) =>
        {
            var per = r.Params.Str("period") is { Length: > 0 } p ? p : throw new UiFieldException("period", "先选一个申报期间");
            var ret = gl.CreateVatReturn(per, r.Params.Str("template") is { Length: > 0 } t ? t : null, r.Params.Str("name") is { Length: > 0 } n ? n : null);
            gl.M.Log("增值税申报", ret.No, "状态", null, ret.Status.Text(), "新增");
            return new { message = $"已为期间 {per} 建增值税申报 {ret.No}（报表 {ret.Template} / {ret.Statement}）", open = OpenReturn(ret) };
        };
        UiWrite.Runs["vat-settlement-post"] = (gl, r) =>
        {
            var from = Day(r.Params.Str("from")) ?? throw new UiFieldException("from", "要选期间（开始日期）");
            var to = Day(r.Params.Str("to")) ?? throw new UiFieldException("to", "要选期间（结束日期）");
            var res = gl.SettleVat(from, to, Day(r.Params.Str("postingDate")) ?? to, r.Params.Str("docNo") is { Length: > 0 } d ? d : null, true);
            return new { message = $"已过账增值税结算 {res.DocNo}：{(res.NetPayable >= 0 ? "应交" : "留抵")} {Math.Abs(res.NetPayable):N2}，结掉 {res.Lines.Sum(x => x.Count)} 条增值税分录" };
        };
        foreach (var (action, f, done) in new (string, Func<GlBook, string, VatReturn>, string)[]
        {
            ("suggest", (gl, no) => gl.SuggestReturnLines(no), "已按报表建议行"), ("release", (gl, no) => gl.ReleaseReturn(no), "已发布"),
            ("reopen", (gl, no) => gl.ReopenReturn(no), "已重新打开"), ("submit", (gl, no) => gl.SubmitReturn(no), "已标为提交（原型不连税务局）"),
            ("accept", (gl, no) => gl.AcceptReturn(no), "已标为税务局已接受"), ("close", (gl, no) => gl.CloseReturn(no), "已关闭申报和期间"),
        })
            UiWrite.Runs[$"vat-return-{action}"] = (gl, r) =>
            {
                var no = r.Params.Str("no") is { Length: > 0 } x ? x : throw new UiFieldException("no", "缺少申报编号（no）");
                var before = gl.Return(no).Status;
                var ret = f(gl, no);
                gl.M.Log("增值税申报", ret.No, action == "suggest" ? "建议行" : "状态", action == "suggest" ? null : before.Text(),
                    action == "suggest" ? $"{ret.Lines.Count} 栏" : ret.Status.Text());
                return new { message = $"{ret.No}：{done}", open = OpenReturn(ret) };
            };
    }

    /// A 税组 action on a copy of the row (refused → nothing changes), then on the row, logged; the card opens again.
    static object GroupRun(GlBook gl, RunReq r, string what, Func<VatSetup, int, string> change)
    {
        var v = SetupVat(gl, r.Params.Str("id"));
        var no = int.TryParse(r.Params.Str("taxNo"), out var n) ? n : 0;
        var c = CloneVat(v);
        var msg = change(c, no);
        TaxGroups.Sync(c);
        ValidateVat(c);
        var before = v.IsGroup ? TaxGroups.Text(gl.M, v) : GlOps.RepText(gl.M, v.Repartition);
        v.Taxes = c.Taxes; v.Repartition = c.Repartition; v.Rate = c.Rate;
        gl.M.Log("增值税过账设置", VatSetupTable.Rec(v), $"税组（{what}）", before, v.IsGroup ? TaxGroups.Text(gl.M, v) : GlOps.RepText(gl.M, v.Repartition));
        return new { message = $"{VatSetupTable.Rec(v)}：{msg}", open = new { page = "setup.vat-posting-card", @params = new Dictionary<string, string> { ["id"] = $"{v.VatBus}|{v.VatProd}" } } };
    }

    static VatSetup CloneVat(VatSetup v) => new()
    {
        Id = v.Id, VatBus = v.VatBus, VatProd = v.VatProd, Identifier = v.Identifier, Rate = v.Rate, CalcType = v.CalcType, PriceIncluded = v.PriceIncluded,
        Division = v.Division, Unrealized = v.Unrealized, UnrealizedSalesAccountId = v.UnrealizedSalesAccountId, UnrealizedPurchAccountId = v.UnrealizedPurchAccountId,
        TaxPaymentForm = v.TaxPaymentForm, Clause = v.Clause, Blocked = v.Blocked,
        Repartition = v.Repartition.Select(r => r.Clone()).ToList(), Taxes = v.Taxes.Select(t => t.Clone()).ToList()
    };

    /// The rules a row must keep (the same as GlOps.PutVatSetup's), checked on the changed copy.
    static void ValidateVat(VatSetup c)
    {
        if (c.IsGroup)
        {
            // 税组: each tax's lines; the unrealized accounts below look at every tax's lines.
            TaxGroups.Validate(c);
            var all = c.Taxes.SelectMany(t => t.Repartition).ToList();
            if (c.Unrealized != UnrealizedType.None && all.Any(x => x.Unrealized && x.Use == TaxUse.Purchase) && c.UnrealizedPurchAccountId == 0)
                throw new ArgumentException("有采购分配行标了未实现：先填采购未实现增值税科目");
            if (c.Unrealized != UnrealizedType.None && all.Any(x => x.Unrealized && x.Use == TaxUse.Sale) && c.UnrealizedSalesAccountId == 0)
                throw new ArgumentException("有销售分配行标了未实现：先填销售未实现增值税科目");
            if (c.Unrealized == UnrealizedType.TaxPayment && c.TaxPaymentForm == "") throw new ArgumentException("缴税时实现：先填缴税单据（如 PP36）");
            return;
        }
        if (c.Rate < 0 || c.Rate > 1) throw new ArgumentException("增值税 % 要在 0 ~ 100");
        for (var i = 0; i < c.Repartition.Count; i++)
        {
            var x = c.Repartition[i];
            var n = $"分配行 {i + 1}（{x.Use.Text()}{x.Doc.Text()}）";
            if (x.Percent < -100 || x.Percent > 100) throw new ArgumentException($"{n}：税额 % 要在 −100 ~ 100");
            if (x.Use == TaxUse.Sale && x.AccountId == 0 && c.Rate != 0)
                throw new ArgumentException($"{n}：销售的分配行要有科目（税率不为 0；空科目 = 计入本行，只有采购能这样）");
            if (x.Use == TaxUse.Sale && x.NonDeductible) throw new ArgumentException($"{n}：只有采购的分配行能不可抵扣");
            if (x.Unrealized && c.Unrealized == UnrealizedType.None) throw new ArgumentException($"{n} 标了未实现：先把未实现增值税类型改成「收付款时实现」或「缴税时实现」");
        }
        if (c.Unrealized != UnrealizedType.None && c.Repartition.Any(x => x.Unrealized && x.Use == TaxUse.Purchase) && c.UnrealizedPurchAccountId == 0)
            throw new ArgumentException("有采购分配行标了未实现：先填采购未实现增值税科目");
        if (c.Unrealized != UnrealizedType.None && c.Repartition.Any(x => x.Unrealized && x.Use == TaxUse.Sale) && c.UnrealizedSalesAccountId == 0)
            throw new ArgumentException("有销售分配行标了未实现：先填销售未实现增值税科目");
        if (c.Unrealized == UnrealizedType.TaxPayment && c.TaxPaymentForm == "") throw new ArgumentException("缴税时实现：先填缴税单据（如 PP36）");
    }

    /// Change a row: on a copy first (refused → nothing changes), then on the row, and log it.
    static void ChangeVatSetup(GlBook gl, VatSetup v, string field, string? old, string? nu, Action<VatSetup> apply)
    {
        var c = CloneVat(v);
        apply(c);
        TaxGroups.Sync(c);
        ValidateVat(c);
        apply(v);
        TaxGroups.Sync(v);
        gl.M.Log("增值税过账设置", VatSetupTable.Rec(v), field, old == "" ? null : old, nu == "" ? null : nu);
    }

    static object VatCardWrite(GlBook gl, WriteReq r)
    {
        if (r.Op != "update") throw new UiFieldException("op", "增值税过账设置在列表里新建和删除；这里只改字段");
        var id = r.Key.Str("id") ?? throw new UiFieldException("id", "缺少要修改的行（key.id）");
        var t = new VatSetupTable();
        var v = Values(r.Values);
        foreach (var k in v.Keys.OrderBy(k => Array.IndexOf(t.Order, k) is var i && i < 0 ? int.MaxValue : i))
        {
            var cur = id;
            id = OnField(k, () => t.Update(gl, cur, k, v[k]));
        }
        return VatCardOut(gl, SetupVat(gl, id));
    }

    static List<string> ParseTags(string s) =>
        s.Split([',', '，', ';', '；', '|', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();

    static object VatRepLineWrite(GlBook gl, WriteReq r)
    {
        var m = gl.M;
        var v = SetupVat(gl, r.Params.Str("id"));
        if (v.IsGroup) return GroupLineWrite(gl, v, r);
        var c = CloneVat(v);
        int? at = r.Key.Int("lineNo") is { } k && k >= 1 && k <= c.Repartition.Count ? k - 1 : null;
        int index;
        switch (r.Op)
        {
            case "insert":
            {
                // Like the line it is inserted before (else the last line): same use, document and account; the % that is left.
                var like = at is { } a ? c.Repartition[a] : c.Repartition.LastOrDefault();
                var rep = new TaxRep { Use = like?.Use ?? TaxUse.Purchase, Doc = like?.Doc ?? TaxDoc.Invoice, AccountId = like?.AccountId ?? 0, Percent = 0 };
                rep.Percent = Math.Max(0, 100 - c.Repartition.Where(x => x.Use == rep.Use && x.Doc == rep.Doc && x.Percent > 0).Sum(x => x.Percent));
                index = at ?? c.Repartition.Count;
                c.Repartition.Insert(index, rep);
                break;
            }
            case "update" or "delete":
                index = at ?? throw new UiFieldException("lineNo", $"{VatSetupTable.Rec(v)} 没有第 {r.Key.Int("lineNo")} 行分配行（请刷新）");
                if (r.Op == "delete") c.Repartition.RemoveAt(index);
                break;
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        if (r.Op != "delete")
        {
            var rep = c.Repartition[index];
            foreach (var (f, x) in Values(r.Values))
                OnField(f, () =>
                {
                    switch (f)
                    {
                        case "use": rep.Use = TaxText.ParseUse(x); break;
                        case "doc": rep.Doc = TaxText.ParseDoc(x); break;
                        case "percent": rep.Percent = x == "" ? 0 : Num(x); break;
                        case "account": rep.AccountId = PostingAcc(gl, x); break;
                        case "nonDeductible": rep.NonDeductible = YesNo(x); break;
                        case "unrealized": rep.Unrealized = YesNo(x); break;
                        case "tags": rep.Tags = ParseTags(x); break;
                        default: throw new ArgumentException($"分配行上没有这个字段：{f}");
                    }
                    if (f == "account" && rep.AccountId == 0 && rep.Use == TaxUse.Purchase) rep.NonDeductible = false;
                    return 0;
                });
        }
        OnField(r.Op == "update" ? Values(r.Values).Keys.FirstOrDefault() ?? "percent" : "lineNo", () => { ValidateVat(c); return 0; });
        var before = GlOps.RepText(m, v.Repartition);
        v.Repartition = c.Repartition;
        m.Log("增值税过账设置", VatSetupTable.Rec(v), "分配行", before == "" ? null : before, GlOps.RepText(m, v.Repartition));
        var o = VatCardOut(gl, v);
        o["key"] = r.Op == "delete" ? null : R(("lineNo", index + 1));
        return o;
    }

    /// A line of a group row: its tax's fields (taxName, taxType, taxIdentifier, taxRate, taxCalc, affectsBase) or one of its
    /// repartition lines (insert before it in the same tax / update / delete), on a copy first.
    static object GroupLineWrite(GlBook gl, VatSetup v, WriteReq r)
    {
        var m = gl.M;
        var c = CloneVat(v);
        var layout = GroupLayout(c);
        (int Tax, int Rep)? at = r.Key.Int("lineNo") is { } k && k >= 1 && k <= layout.Count ? layout[k - 1] : null;
        int ti, ri;
        switch (r.Op)
        {
            case "insert":
            {
                // In the tax of the line it is inserted before (else the last tax); like that line; the % that is left.
                ti = at?.Tax ?? c.Taxes.Count - 1;
                var reps = c.Taxes[ti].Repartition;
                ri = at is { Rep: >= 0 } a ? a.Rep : reps.Count;
                var like = ri < reps.Count ? reps[ri] : reps.LastOrDefault();
                var rep = new TaxRep { Use = like?.Use ?? TaxUse.Purchase, Doc = like?.Doc ?? TaxDoc.Invoice, AccountId = like?.AccountId ?? 0 };
                rep.Percent = Math.Max(0, 100 - reps.Where(x => x.Use == rep.Use && x.Doc == rep.Doc && x.Percent > 0).Sum(x => x.Percent));
                reps.Insert(ri, rep);
                break;
            }
            case "update" or "delete":
                (ti, ri) = at ?? throw new UiFieldException("lineNo", $"{VatSetupTable.Rec(v)} 没有第 {r.Key.Int("lineNo")} 行（请刷新）");
                if (r.Op == "delete")
                {
                    if (ri < 0) throw new UiFieldException("lineNo", "这个税没有分配行可删；要删掉这个税用「删除税」");
                    c.Taxes[ti].Repartition.RemoveAt(ri);
                }
                break;
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        if (r.Op != "delete")
        {
            var t = c.Taxes[ti];
            foreach (var (f, x) in Values(r.Values))
                OnField(f, () =>
                {
                    switch (f)
                    {
                        case "taxName": t.Name = x.Trim(); return 0;
                        case "taxType": t.TaxType = x.Trim().ToUpperInvariant(); return 0;
                        case "taxIdentifier": t.Identifier = x.Trim(); return 0;
                        case "taxRate": { var p = x == "" ? 0 : Num(x); t.Rate = t.AmountType == TaxAmountType.Fixed ? p : p / 100; return 0; }
                        case "taxCalc":
                        {
                            var nu = TaxText.ParseAmountType(x);
                            // The number shown stays: 5 (%) becomes 5 per unit and back.
                            if ((nu == TaxAmountType.Fixed) != (t.AmountType == TaxAmountType.Fixed)) t.Rate = nu == TaxAmountType.Fixed ? t.Rate * 100 : t.Rate / 100;
                            t.AmountType = nu;
                            return 0;
                        }
                        case "affectsBase": t.AffectsBase = YesNo(x); return 0;
                    }
                    // A repartition field on a tax that has no lines yet starts its first line.
                    if (ri < 0) { t.Repartition.Add(new TaxRep { Use = TaxUse.Sale }); ri = 0; }
                    var rep = t.Repartition[ri];
                    switch (f)
                    {
                        case "use": rep.Use = TaxText.ParseUse(x); break;
                        case "doc": rep.Doc = TaxText.ParseDoc(x); break;
                        case "percent": rep.Percent = x == "" ? 0 : Num(x); break;
                        case "account": rep.AccountId = PostingAcc(gl, x); break;
                        case "nonDeductible": rep.NonDeductible = YesNo(x); break;
                        case "unrealized": rep.Unrealized = YesNo(x); break;
                        case "tags": rep.Tags = ParseTags(x); break;
                        default: throw new ArgumentException($"税组的行上没有这个字段：{f}");
                    }
                    if (f == "account" && rep.AccountId == 0 && rep.Use == TaxUse.Purchase) rep.NonDeductible = false;
                    return 0;
                });
        }
        TaxGroups.Sync(c);
        OnField(r.Op == "update" ? Values(r.Values).Keys.FirstOrDefault() ?? "percent" : "lineNo", () => { ValidateVat(c); return 0; });
        var before = TaxGroups.Text(m, v);
        v.Taxes = c.Taxes; v.Rate = c.Rate;
        m.Log("增值税过账设置", VatSetupTable.Rec(v), "税组", before, TaxGroups.Text(m, v));
        var o = VatCardOut(gl, v);
        // The line written: the inserted one is where it went in the new layout.
        var index = GroupLayout(v).FindIndex(x => x.Tax == ti && x.Rep == Math.Max(ri, 0));
        o["key"] = r.Op == "delete" || index < 0 ? null : R(("lineNo", index + 1));
        return o;
    }

    static object StatementLineWrite(GlBook gl, WriteReq r)
    {
        var m = gl.M;
        var n = Statement(gl, r.Params.Str("template") is { Length: > 0 } t ? t : null, r.Params.Str("name") is { Length: > 0 } nm ? nm : null);
        var rec = $"{n.Template} / {n.Name}";
        var lines = gl.StatementLines(n.Template, n.Name);
        VatStatementLine Find() => lines.FirstOrDefault(x => x.LineNo == r.Key.Int("lineNo")) ?? throw new UiFieldException("lineNo", $"{rec} 没有这一行（请刷新）");
        VatStatementLine l;
        switch (r.Op)
        {
            case "insert":
            {
                // Before the given line (BC: line nos. halfway between), else at the end; renumber when there is no room.
                var before = r.Key.Int("lineNo") is { } k ? lines.FirstOrDefault(x => x.LineNo == k) : null;
                int no;
                if (before == null) no = (lines.LastOrDefault()?.LineNo ?? 0) + 10000;
                else
                {
                    var prev = lines.LastOrDefault(x => x.LineNo < before.LineNo)?.LineNo ?? 0;
                    if (before.LineNo - prev < 2)
                    {
                        for (var i = 0; i < lines.Count; i++) lines[i].LineNo = (i + 1) * 10000;
                        prev = lines.LastOrDefault(x => x.LineNo < before.LineNo)?.LineNo ?? 0;
                    }
                    no = (prev + before.LineNo) / 2;
                }
                l = new VatStatementLine { Template = n.Template, Statement = n.Name, LineNo = no, Type = VatStmtLineType.TagTotaling };
                m.VatStatementLines.Add(l);
                m.Log("增值税报表", rec, "行", null, $"行 {no}", "新增");
                break;
            }
            case "update": l = Find(); break;
            case "delete":
                l = Find();
                m.VatStatementLines.Remove(l);
                m.Log("增值税报表", rec, "行", $"{l.RowNo} {l.Description}".Trim(), null, "删除");
                return StatementLinesOut(gl, n.Template, n.Name, r.Params.Str("from"), r.Params.Str("to"), r.Params.Str("selection"));
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        foreach (var (f, x) in Values(r.Values))
            OnField(f, () =>
            {
                var old = StatementLineRow(gl, l, null, "").GetValueOrDefault(f)?.ToString();
                switch (f)
                {
                    case "rowNo": l.RowNo = x.Trim(); break;
                    case "description": l.Description = x; break;
                    case "type": l.Type = ParseLineType(x); break;
                    case "tags": l.Tags = string.Join("|", x.Split(['|', ',', '，', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)); break;
                    case "postingType": l.PostingType = VatText.ParsePostingType(x); break;
                    case "vatBus": l.VatBus = ExistingGroup(m.VatBusGroups, x, "增值税业务过账组"); break;
                    case "vatProd": l.VatProd = ExistingGroup(m.VatProdGroups, x, "增值税产品过账组"); break;
                    case "accountTotaling": l.AccountTotaling = x.Trim(); break;
                    case "rowTotaling": l.RowTotaling = x.Trim(); break;
                    case "formula":
                        // The syntax now (rows count as 0); missing rows show on the line until they exist.
                        try { new FormulaEval(x, _ => 0).Run(); }
                        catch (FormatException) { throw new ArgumentException($"公式 {x} 里的数字看不懂"); }
                        l.Formula = x.Trim();
                        break;
                    case "carryBox": l.CarryBox = x.Trim(); break;
                    case "amountType": l.AmountType = ParseAmountType(x); break;
                    case "calcOppositeSign": l.CalcOpposite = YesNo(x); break;
                    case "print": l.Print = x == "" || YesNo(x); break;
                    case "boxNo": l.BoxNo = x.Trim(); break;
                    default: throw new ArgumentException($"报表行上没有这个字段：{f}");
                }
                m.Log("增值税报表", $"{rec} 行 {l.LineNo}", f, old == "" ? null : old, StatementLineRow(gl, l, null, "").GetValueOrDefault(f)?.ToString());
                return 0;
            });
        var o = StatementLinesOut(gl, n.Template, n.Name, r.Params.Str("from"), r.Params.Str("to"), r.Params.Str("selection"));
        o["key"] = R(("lineNo", l.LineNo));
        return o;
    }

    static object ReturnWrite(GlBook gl, WriteReq w)
    {
        if (w.Op != "update") throw new UiFieldException("op", "增值税申报从申报期间新建；这里只改报表和包括的分录");
        var r = gl.Return(w.Key.Str("no") ?? "");
        foreach (var (k, x) in Values(w.Values))
            OnField(k, () =>
            {
                if (r.Status != VatReturnStatus.Open) throw new ArgumentException($"{r.No} 状态是{r.Status.Text()}：先重新打开");
                switch (k)
                {
                    case "statementId":
                    {
                        var (t, n) = Split2(x);
                        var s = Statement(gl, t, n);
                        gl.M.Log("增值税申报", r.No, "报表", $"{r.Template} / {r.Statement}", $"{s.Template} / {s.Name}");
                        r.Template = s.Template; r.Statement = s.Name;
                        break;
                    }
                    case "selection":
                        if (x is not ("all" or "open" or "closed")) throw new ArgumentException("包括增值税分录：all / open / closed");
                        gl.M.Log("增值税申报", r.No, "包括增值税分录", r.Selection, x);
                        r.Selection = x;
                        break;
                    default: throw new ArgumentException($"增值税申报上没有这个字段：{k}");
                }
                // The boxes belong to the old choice: suggest again.
                r.Lines.Clear(); r.SuggestedAt = null;
                return 0;
            });
        return ReturnOut(gl, r);
    }
}
