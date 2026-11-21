using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

// 增值税 pages of the desktop beyond the setup list (UiSetupPages.cs):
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
//
// Setup follows Odoo, operations follow BC: BC's matrix (VAT bus × VAT prod) picks the row; the row's repartition lines (Odoo)
// decide where the tax goes. BC's 销项税科目 / 进项税科目 / 反向征收科目 / 不可抵扣 % are read off the lines and shown read-only:
// a field edit never lays the lines out again (only the explicit 「按计算类型重排分配行」 does). Every change is tried on a copy
// of the row first, so a refused change leaves nothing half done.
public static partial class UiData
{
    static void RegisterVatPages()
    {
        Sources["vat-posting-setup-card"] = (gl, q) => VatCardOut(gl, SetupVat(gl, Str(q, "id")));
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
        Sources[names.Name] = (gl, q) => List(AllRows(names, gl, null), q, names.Search);
        UiWrite.Writes[names.Name] = (gl, r) => Write(names, gl, r);
        Sources["vat-statement-templates"] = (gl, q) => List(gl.M.VatStatementTemplates.Select(t => R(("code", t.Code), ("label", t.Description == "" ? t.Code : t.Description))), q, ["code", "label"]);
        Sources["vat-statement-lines"] = (gl, q) => StatementLinesOut(gl, Str(q, "template"), Str(q, "name"), Str(q, "from"), Str(q, "to"), Str(q, "selection"));
        UiWrite.Writes["vat-statement-line"] = StatementLineWrite;
        RegisterVatReturns();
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

    static void RegisterVatReturns()
    {
        Sources["vat-return-periods"] = (gl, q) => List(gl.VatPeriods.OrderBy(p => p.Start).Select(p =>
        {
            var r = p.ReturnNo == null ? null : gl.VatReturns.FirstOrDefault(x => x.No == p.ReturnNo);
            return R(("no", p.No), ("startDate", D(p.Start)), ("endDate", D(p.End)), ("dueDate", D(p.Due)),
                ("status", p.Status == VatPeriodStatus.Closed ? "已关" : "开"), ("periodStatus", p.Status.Text()), ("returnNo", p.ReturnNo),
                ("returnStatus", r?.Status.Text()), ("hasReturn", r != null), ("noReturn", r == null), ("closed", p.Status == VatPeriodStatus.Closed),
                ("openEntries", gl.VatEntries.Count(v => !v.Closed && v.Type != VatEntryType.Settlement && v.VatDate >= p.Start && v.VatDate <= p.End)));
        }), q, ["no", "returnNo"]);
        UiWrite.Runs["vat-periods-create"] = (gl, r) =>
        {
            var year = r.Params.Str("year") is { Length: > 0 } y ? int.Parse(y)
                : gl.VatPeriods.Count == 0 ? (gl.M.Clock ?? DateTime.Today).Year : gl.VatPeriods.Max(p => p.Start).Year + 1;
            var made = gl.CreateVatPeriods(year);
            return new { message = made.Count == 0 ? $"{year} 年的申报期间都已经有了" : $"已建 {year} 年的 {made.Count} 个申报期间" };
        };
        Sources["vat-return-docs"] = (gl, q) => List(gl.VatReturns.OrderBy(r => r.Start).Select(r => ReturnRow(gl, r)), q, ["no", "periodNo", "statement"]);
        Sources["vat-return"] = (gl, q) => ReturnOut(gl, gl.Return(Str(q, "no") ?? throw new ArgumentException("缺少申报编号（no）")));
        UiWrite.Writes["vat-return"] = ReturnWrite;
        UiWrite.Runs["vat-return-create"] = (gl, r) =>
        {
            var per = r.Params.Str("period") is { Length: > 0 } p ? p : throw new UiFieldException("period", "先选一个申报期间");
            var ret = gl.CreateVatReturn(per, r.Params.Str("template") is { Length: > 0 } t ? t : null, r.Params.Str("name") is { Length: > 0 } n ? n : null);
            gl.M.Log("增值税申报", ret.No, "状态", null, ret.Status.Text(), "新增");
            return new { message = $"已为期间 {per} 建增值税申报 {ret.No}（报表 {ret.Template} / {ret.Statement}）", open = OpenReturn(ret) };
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
        Sources["vat-settlement"] = SettlementOut;
        UiWrite.Runs["vat-settlement-post"] = (gl, r) =>
        {
            var from = Day(r.Params.Str("from")) ?? throw new UiFieldException("from", "要选期间（开始日期）");
            var to = Day(r.Params.Str("to")) ?? throw new UiFieldException("to", "要选期间（结束日期）");
            var res = gl.SettleVat(from, to, Day(r.Params.Str("postingDate")) ?? to, r.Params.Str("docNo") is { Length: > 0 } d ? d : null, true);
            return new { message = $"已过账增值税结算 {res.DocNo}：{(res.NetPayable >= 0 ? "应交" : "留抵")} {Math.Abs(res.NetPayable):N2}，结掉 {res.Lines.Sum(x => x.Count)} 条增值税分录" };
        };
    }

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

    static object ReturnWrite(GlBook gl, WriteReq w)
    {
        if (w.Op != "update") throw new UiFieldException("op", "增值税申报从申报期间新建；这里只改报表和包括的分录");
        var r = gl.Return(w.Key.Str("no"));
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
}
