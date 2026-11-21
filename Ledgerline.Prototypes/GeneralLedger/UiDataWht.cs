namespace Ledgerline.Prototypes.GeneralLedger;

// 预扣税 (WHT) on the desktop: setup, the parties' and items' groups, the entries and the monthly report (backend: Wht.cs,
// WhtJournal.cs, Payments.cs). Setup follows Odoo (repartition lines with account and report tags), operations follow BC APAC
// (WHT bus. × WHT prod. posting group → WHT Posting Setup; WHT realized when the payment posts).
//
//   source / write wht-posting-setup          key { id = "<WHT bus>|<WHT prod>" }   the setup as an editable list (SetupTable)
//   source wht-posting-setup-card?id=         one row (record) and its repartition lines (lines)
//   write  wht-posting-setup-card  key { id }  the row's fields;  write wht-repartition-line key { lineNo }, params { id }
//   source / write wht-bus-posting-groups, wht-prod-posting-groups   key { id = code }
//   source / write wht-parties                key { id = contact id }   customers' and vendors' WHT bus. posting group
//   source wht-entries?from=&to=&doc=&invoice=&type=&contact=&returnForm=&whtBus=&whtProd=   预扣税分录, read-only
//   source wht-report?from=&to=&type=&returnForm=&contact=   the period's WHT by return form and payee, certificates
//   source wht-contacts, wht-return-forms     filter lookups;  setup-codes?table=wht-bus-posting-groups|wht-prod-posting-groups|wht-return-forms
// Writes, and the editable setup lists (source and write together): UiWriteWht.cs.
// Wrapped: vendor (+ whtBusPostingGroup, written through UiWriteVendorCard.Fields), customer (+ whtBus), journal-batch-lines and
// journal-lines (+ whtAmount / netAmount per payment line; the balance counts the WHT a line keeps back without a balancing account).
public static partial class UiData
{
    public static void RegisterWht()
    {
        Sources["wht-posting-setup-card"] = (gl, q) => WhtCardOut(gl, WhtSetupTable.Find(gl, Str(q, "id")));
        Sources["wht-entries"] = WhtEntryRows;
        Sources["wht-report"] = WhtReport;
        Sources["wht-contacts"] = (gl, q) => List(gl.M.Contacts.Where(c => c.WhtBus != "" || gl.WhtEntries.Any(w => w.ContactId == c.Id))
            .Select(c => R(("code", c.Name), ("label", $"{PartyNo(c)} {c.Name}{(c.WhtBus == "" ? "" : $"（{c.WhtBus}）")}"))), q, ["code", "label"]);
        Sources["wht-return-forms"] = (gl, q) => List(ReturnForms(gl).Select(f => R(("code", f), ("label", f))), q, ["code"]);
        var codes = Sources["setup-codes"];
        Sources["setup-codes"] = (gl, q) => WhtSetupCodes(gl, q) ?? codes(gl, q);

        // 供应商卡片 / 客户卡片: the WHT bus. posting group (BC APAC: on the Invoicing FastTab).
        var vendor = Sources["vendor"];
        Sources["vendor"] = (gl, q) =>
        {
            var r = vendor(gl, q);
            if (r is Row row && row.GetValueOrDefault("record") is Row rec && Str(q, "no") is { } no
                && gl.M.Contacts.FirstOrDefault(c => c.IsVendor && c.Vend.No == no) is { } c) rec["whtBusPostingGroup"] = c.WhtBus;
            return r;
        };
        var customer = Sources["customer"];
        Sources["customer"] = (gl, q) =>
        {
            var r = customer(gl, q);
            if (r is Row row && row.GetValueOrDefault("record") is Row rec && Str(q, "no") is { } no
                && gl.M.Contacts.FirstOrDefault(c => c.IsCustomer && c.Cust.No == no) is { } c) rec["whtBus"] = c.WhtBus;
            return r;
        };

        // 付款 / 收款日记账: the WHT each payment line withholds and what the bank pays.
        foreach (var name in new[] { "journal-batch-lines", "journal-lines" })
        {
            var inner = Sources[name];
            Sources[name] = (gl, q) => WithWht(gl, q, inner(gl, q));
        }
    }

    static string PartyNo(Contact c) => c.IsVendor ? c.Vend.No : c.Cust.No;

    static IEnumerable<string> ReturnForms(GlBook gl) =>
        gl.M.WhtSetups.Select(s => s.ReturnForm).Concat(gl.WhtEntries.Select(w => w.ReturnForm)).Where(f => f != "").Distinct().Order(StringComparer.Ordinal);

    static object? WhtSetupCodes(GlBook gl, IQueryCollection q)
    {
        var m = gl.M;
        IEnumerable<(string Code, string Label)>? rows = Str(q, "table") switch
        {
            "wht-bus-posting-groups" => m.WhtBusGroups.Select(g => (g.Code, g.Description)),
            "wht-prod-posting-groups" => m.WhtProdGroups.Select(g => (g.Code, g.Description)),
            "wht-return-forms" => ReturnForms(gl).Select(f => (f, f)),
            _ => null
        };
        return rows == null ? null : List(rows.Select(x => R(("code", x.Code), ("label", x.Label == "" ? x.Code : $"{x.Code} {x.Label}"))), q, ["code", "label"]);
    }

    static string UseText(TaxUse u) => u == TaxUse.Purchase ? "采购（代扣）" : "销售（被代扣）";

    static List<Row> WhtRepRows(GlBook gl, WhtSetup w) => w.Repartition.Select((r, i) => R(("lineNo", i + 1), ("use", r.Use.Text()),
        ("percent", r.Percent), ("account", gl.M.Code(r.AccountId)), ("tags", string.Join(", ", r.Tags)),
        ("where", r.Use == TaxUse.Purchase ? $"付款时代扣 {r.Percent:0.##}% → 贷 {gl.M.Code(r.AccountId) ?? "（没有科目）"}（应交税务机关）"
            : $"收款时被客户代扣 {r.Percent:0.##}% → 借 {gl.M.Code(r.AccountId) ?? "（没有科目）"}（可抵所得税）"))).ToList();

    static Row WhtCardOut(GlBook gl, WhtSetup w)
    {
        var rec = WhtSetupTable.RowOf(gl, w);
        var lines = WhtRepRows(gl, w);
        return R(("record", rec), ("lines", lines), ("rows", lines), ("key", R(("id", rec["id"]))));
    }

    // ---------- 预扣税分录 (WHT Entries), read-only ----------

    static bool WhtTypeIs(WhtEntry w, string? type) => type switch
    {
        null => true,
        "purchase" or "采购" or "代扣" => w.Type == WhtEntryType.Purchase,
        "sale" or "销售" or "被代扣" => w.Type == WhtEntryType.Sale,
        _ => throw new ArgumentException($"类型看不懂：{type}（代扣 / 被代扣）")
    };

    static Contact? WhtContact(GlBook gl, string? s) => s == null ? null
        : gl.M.Contacts.FirstOrDefault(c => c.Name == s || (c.IsVendor && c.Vend.No == s) || (c.IsCustomer && c.Cust.No == s))
          ?? throw new ArgumentException($"找不到往来方：{s}");

    static IEnumerable<WhtEntry> WhtFiltered(GlBook gl, IQueryCollection q)
    {
        DateTime? from = Date(q, "from"), to = Date(q, "to");
        string? doc = Str(q, "doc"), inv = Str(q, "invoice"), type = Str(q, "type"), form = Str(q, "returnForm"), bus = Str(q, "whtBus"), prod = Str(q, "whtProd");
        var c = WhtContact(gl, Str(q, "contact"));
        return gl.WhtEntries.Where(w => (from == null || w.Date >= from) && (to == null || w.Date <= to)
            && (doc == null || w.DocNo.Equals(doc, StringComparison.OrdinalIgnoreCase) || w.InvoiceNo.Equals(doc, StringComparison.OrdinalIgnoreCase))
            && (inv == null || w.InvoiceNo.Equals(inv, StringComparison.OrdinalIgnoreCase))
            && WhtTypeIs(w, type) && (form == null || w.ReturnForm == form) && (bus == null || w.WhtBus == bus) && (prod == null || w.WhtProd == prod)
            && (c == null || w.ContactId == c.Id));
    }

    static object WhtEntryRows(GlBook gl, IQueryCollection q)
    {
        var m = gl.M;
        var rows = WhtFiltered(gl, q).OrderBy(w => w.No).Select(w =>
        {
            var c = m.ContactById(w.ContactId);
            var no = c == null ? null : w.Type == WhtEntryType.Sale ? c.Cust.No : c.Vend.No;
            return R(("entryNo", w.No), ("postingDate", D(w.Date)), ("documentNo", w.DocNo), ("invoiceNo", w.InvoiceNo), ("type", w.Type.Text()),
                ("contactNo", no), ("contactName", c?.Name), ("vatRegistrationNo", w.VatRegNo), ("whtBus", w.WhtBus), ("whtProd", w.WhtProd),
                ("revenueType", w.RevenueType), ("returnForm", w.ReturnForm), ("base", w.Base), ("percent", w.Percent), ("amount", w.Amount),
                ("account", m.Code(w.AccountId)), ("accountName", m.Acc(w.AccountId)?.Name), ("tags", string.Join(", ", w.Tags)),
                ("certificateNo", w.CertificateNo == "" ? null : w.CertificateNo), ("transactionNo", w.TransactionNo),
                ("journalLineNo", w.JournalLineNo == 0 ? null : w.JournalLineNo),
                ("docPage", DocPage(gl.Doc(w.DocNo))), ("invoicePage", DocPage(gl.Doc(w.InvoiceNo))));
        });
        return List(rows, q, ["documentNo", "invoiceNo", "contactName", "contactNo", "vatRegistrationNo", "certificateNo", "revenueType"], "base", "amount");
    }

    // ---------- 预扣税报表 (the month's WHT return by form and payee) ----------

    /// One heading row per return form (its totals), then one row per payee: revenue types, rates, payments, certificate numbers,
    /// base and WHT. Default: what we withheld (代扣), the part we file; 被代扣 shows what customers withheld from us.
    static object WhtReport(GlBook gl, IQueryCollection q)
    {
        var m = gl.M;
        var from = Date(q, "from");
        var to = Date(q, "to");
        var rows = new List<Row>();
        var entries = WhtFiltered(gl, q).ToList();
        string Fd(DateTime? d) => d == null ? "" : D(d.Value);
        // Filing: the month after the period, on the company's tax due day (KH 20th): shown, not enforced.
        var due = to is { } t ? new DateTime(t.Year, t.Month, 1).AddMonths(1).AddDays(Math.Max(1, gl.Company.VatDueDay) - 1) : (DateTime?)null;
        foreach (var f in entries.GroupBy(w => (w.Type, w.ReturnForm)).OrderBy(g => g.Key.Type).ThenBy(g => g.Key.ReturnForm, StringComparer.Ordinal))
        {
            var setups = m.WhtSetups.Where(s => s.ReturnForm == f.Key.ReturnForm && s.Percent != 0).ToList();
            var payees = f.GroupBy(w => w.ContactId).ToList();
            rows.Add(R(("heading", true), ("returnForm", f.Key.ReturnForm), ("type", f.Key.Type.Text()),
                ("name", $"{f.Key.ReturnForm}{(f.Key.Type == WhtEntryType.Sale ? "（客户代扣我们的，抵所得税）" : setups.Count == 0 ? "" : "：" + string.Join("、", setups.Select(s => s.RevenueType == "" ? s.Code : s.RevenueType).Distinct()))}"),
                ("payees", payees.Count), ("payments", f.Select(w => w.DocNo).Distinct().Count()),
                ("certificates", f.Select(w => w.CertificateNo).Where(c => c != "").Distinct().Count() is var n and > 0 ? $"{n} 张" : null),
                ("base", f.Sum(w => w.Base)), ("amount", f.Sum(w => w.Amount)), ("from", Fd(from)), ("to", Fd(to)),
                ("dueDate", f.Key.Type == WhtEntryType.Purchase && due != null ? D(due.Value) : null)));
            foreach (var p in payees.OrderBy(g => m.ContactById(g.Key) is { } c ? PartyNo(c) : "", StringComparer.Ordinal))
            {
                var c = m.ContactById(p.Key);
                var certs = p.Select(w => w.CertificateNo).Where(x => x != "").Distinct().ToList();
                rows.Add(R(("heading", false), ("indent", 1), ("returnForm", f.Key.ReturnForm), ("type", f.Key.Type.Text()),
                    ("contactNo", c == null ? null : f.Key.Type == WhtEntryType.Sale ? c.Cust.No : c.Vend.No), ("contact", c?.Name), ("name", c?.Name),
                    ("vatRegistrationNo", p.Select(w => w.VatRegNo).FirstOrDefault(x => x != "")), ("country", c?.Country),
                    ("revenueType", string.Join("、", p.Select(w => w.RevenueType).Distinct())),
                    ("percent", string.Join("、", p.Select(w => w.Percent).Distinct().Select(x => $"{x:0.##}%"))),
                    ("payments", p.Select(w => w.DocNo).Distinct().Count()), ("firstDate", D(p.Min(w => w.Date))), ("lastDate", D(p.Max(w => w.Date))),
                    ("certificates", certs.Count == 0 ? null : certs.Count <= 3 ? string.Join("、", certs) : $"{certs[0]} … {certs[^1]}（{certs.Count} 张）"),
                    ("base", p.Sum(w => w.Base)), ("amount", p.Sum(w => w.Amount)), ("from", Fd(from)), ("to", Fd(to))));
            }
        }
        var withheld = entries.Where(w => w.Type == WhtEntryType.Purchase).ToList();
        var summary = entries.Count == 0 ? "这个期间没有预扣税分录"
            : $"代扣 {withheld.Select(w => w.ContactId).Distinct().Count()} 个收款人、{withheld.Select(w => w.DocNo).Distinct().Count()} 笔付款，税额合计 {withheld.Sum(w => w.Amount):N2}"
              + (entries.Any(w => w.Type == WhtEntryType.Sale) ? $"；被客户代扣 {entries.Where(w => w.Type == WhtEntryType.Sale).Sum(w => w.Amount):N2}" : "")
              + (due == null ? "" : $"；申报和缴纳截止 {D(due.Value)}");
        return R(("total", rows.Count), ("rows", rows),
            ("totals", R(("base", withheld.Sum(w => w.Base)), ("amount", withheld.Sum(w => w.Amount)))),
            ("record", R(("summary", summary), ("dueDate", due == null ? null : D(due.Value)), ("currency", gl.Company.Currency))));
    }

    // ---------- 付款日记账: the WHT a line withholds ----------

    static object WithWht(GlBook gl, IQueryCollection q, object inner)
    {
        if (inner is not Row r || r.GetValueOrDefault("rows") is not List<Row> rows) return inner;
        var template = Str(q, "template");
        var b = Str(q, "batch") is { } name ? gl.Batches.FirstOrDefault(x => x.Name == name && x.Template == template) : gl.Batches.FirstOrDefault(x => x.Template == template);
        if (b == null) return inner;
        var byNo = b.Lines.ToDictionary(l => l.LineNo);
        decimal kept = 0;
        foreach (var row in rows)
        {
            if (row.GetValueOrDefault("lineNo") is not int n || !byNo.TryGetValue(n, out var l)) continue;
            try
            {
                var shares = gl.WhtOfJournalLine(l);
                if (shares.Count == 0) { row["whtAmount"] = null; continue; }
                var wht = shares.Sum(x => x.Part.Amount);
                row["whtAmount"] = wht;
                row["netAmount"] = Math.Abs(l.Amount) - wht;
                row["whtSetup"] = string.Join("、", shares.Select(x => $"{x.Invoice.No}: {x.Setup.Code} {x.Setup.ReturnForm}").Distinct());
                if (!l.HasBal) kept += shares[0].Sale ? -wht : wht;
            }
            catch (ArgumentException e) { row["whtSetup"] = e.Message; }
            if (row.GetValueOrDefault("balance") is decimal bal) row["balance"] = bal - kept;
        }
        if (kept != 0 && r.GetValueOrDefault("record") is Row rec)
        {
            if (rec.GetValueOrDefault("balance") is decimal x) rec["balance"] = x - kept;
            if (rec.GetValueOrDefault("totalBalance") is decimal y) rec["totalBalance"] = y - kept;
        }
        return r;
    }

    // ---------- 预览过账: the WHT entries a posting would write ----------

    public static object[] WhtPreviewColumns =>
    [
        new { key = "date", title = "过账日期", kind = "date" }, new { key = "doc", title = "单据编号", kind = "code" },
        new { key = "invoice", title = "发票编号", kind = "code" }, new { key = "type", title = "类型", kind = "status" },
        new { key = "contact", title = "往来方", kind = "text" }, new { key = "setup", title = "预扣税过账设置", kind = "code" },
        new { key = "returnForm", title = "申报表", kind = "code" }, new { key = "base", title = "基数", kind = "money" },
        new { key = "amount", title = "预扣税额", kind = "money" }, new { key = "account", title = "科目", kind = "code" },
        new { key = "certificateNo", title = "凭证号", kind = "code" }
    ];

    public static IEnumerable<Dictionary<string, object?>> WhtPreviewRows(GlBook gl, List<WhtEntry> entries) => entries.Select(w => new Dictionary<string, object?>
    {
        ["date"] = D(w.Date), ["doc"] = w.DocNo, ["invoice"] = w.InvoiceNo, ["type"] = w.Type.Text(), ["contact"] = gl.M.ContactById(w.ContactId)?.Name,
        ["setup"] = $"{w.WhtBus} × {w.WhtProd} {w.Percent:0.##}%", ["returnForm"] = w.ReturnForm, ["base"] = w.Base, ["amount"] = w.Amount,
        ["account"] = gl.M.Code(w.AccountId), ["certificateNo"] = w.CertificateNo
    });
}
