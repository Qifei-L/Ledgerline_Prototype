using Ledgerline.Prototypes.InventoryBuckets;

namespace Ledgerline.Prototypes.GeneralLedger;

// Requests use names, not ids: item name, account code, bucket name, location name.
public record ItemReq(string Name, string? Unit, string? Category, BucketNames? Buckets, string? Dept = null, string? Project = null);
public record BucketNames(string? Costing, string? Posting, string? Inventory, string? Tax);
public record ContactReq(string Name, string? PostingGroup, string? TaxGroup, string? Dept = null, string? Project = null);
public record LocationReq(string Name);
public record AccountReq(string Code, string Name, string? Type = null, string? Totaling = null, string? Dept = null, string? Project = null);
public record AllocReq(string Account, decimal Percent, string? Dept, string? Project);
public record DimDefaultReq(string Table, string Key, string? Dept, string? Project);
public record RecurringReq(string Name, string Account, string BalAccount, decimal Amount, string? Dept = null, string? Project = null, List<AllocReq>? Allocations = null);
public record RunRecurringReq(DateTime Date);
public record CloseYearReq(int Year, string? Account);
public record BudgetReq(string Account, string Month, decimal Amount);
public record BucketRowReq(string Key, string? Sales, string? Cogs, string? Purchase, string? Adjustment, string? Inventory, string? Tax);
public record BucketReq(string Kind, string Name, string? Method, string? Sales, string? Cogs, string? Purchase, string? Adjustment,
    string? Inventory, string? Tax, List<BucketRowReq>? Rows);
public record LineReq(string? Item, decimal Qty, decimal Price, string? Tax, string? Account, decimal Debit, decimal Credit, string? Memo,
    string? Dept = null, string? Project = null, List<AllocReq>? Allocations = null);
public record DocReq(string Type, DateTime Date, string? Contact, string? Location, string? ToLocation, List<LineReq> Lines,
    string? Dept = null, string? Project = null);
public record ReverseReq(DateTime? Date);
public record PeriodReq(DateTime? From, DateTime? To);
public record ResetReq(bool Empty);
public record SettingsReq(bool? ShowReversed);

/// Name-based operations on the G/L book, shared by the API and the demo seed. Errors throw ArgumentException.
public static class GlOps
{
    static T Find<T>(IEnumerable<T> list, Func<T, string> name, string key, string what) =>
        list.FirstOrDefault(x => name(x) == key) ?? list.FirstOrDefault(x => name(x).Contains(key))
        ?? throw new ArgumentException($"找不到{what}：{key}");

    public static BucketKind Kind(string s) => s switch
    {
        "costing" or "①" or "计价方法" => BucketKind.Costing,
        "posting" or "②" or "商品过账组" => BucketKind.ItemPosting,
        "inventory" or "③" or "存货过账组" => BucketKind.InventoryPosting,
        "tax" or "④" or "税组" => BucketKind.Tax,
        _ => throw new ArgumentException($"桶种类看不懂：{s}（costing / posting / inventory / tax）")
    };

    static int Acc(Book m, string? code) => code == null ? 0
        : m.Accounts.FirstOrDefault(a => a.Code == code)?.Id ?? throw new ArgumentException($"找不到科目：{code}");

    static int TaxCode(Book m, string? code) => code == null ? 0
        : m.TaxCodes.FirstOrDefault(t => t.Code == code)?.Id ?? throw new ArgumentException($"找不到税码：{code}");

    static NamedRow Group(List<NamedRow> list, Book m, string name)
    {
        var g = list.FirstOrDefault(x => x.Name == name);
        if (g == null) list.Add(g = new NamedRow { Id = m.NextId(), Name = name });
        return g;
    }

    // ---------- master data ----------
    public static Account AddAccount(Book m, AccountReq r)
    {
        if (m.Accounts.Any(a => a.Code == r.Code)) throw new ArgumentException($"科目 {r.Code} 已有");
        var a = new Account { Id = m.NextId(), Code = r.Code, Name = r.Name };
        m.Accounts.Add(a);
        return a;
    }

    public static NamedRow AddLocation(Book m, LocationReq r)
    {
        if (m.Locations.Any(l => l.Name == r.Name)) throw new ArgumentException($"仓库 {r.Name} 已有");
        var l = new NamedRow { Id = m.NextId(), Name = r.Name };
        m.Locations.Add(l);
        return l;
    }

    /// Posting / tax groups are created on first use.
    public static Contact AddContact(Book m, ContactReq r)
    {
        if (m.Contacts.Any(c => c.Name == r.Name)) throw new ArgumentException($"往来方 {r.Name} 已有");
        var c = new Contact
        {
            Id = m.NextId(), Name = r.Name, IsCustomer = true, IsSupplier = true,
            BusinessPostingGroupId = r.PostingGroup == null ? 0 : Group(m.BusinessPostingGroups, m, r.PostingGroup).Id,
            BusinessTaxGroupId = r.TaxGroup == null ? 0 : Group(m.BusinessTaxGroups, m, r.TaxGroup).Id
        };
        m.Contacts.Add(c);
        return c;
    }

    /// Creates the bucket, or replaces its settings when the name exists (affects new postings only).
    public static Bucket PutBucket(Book m, BucketReq r)
    {
        var k = Kind(r.Kind);
        var b = m.Buckets.FirstOrDefault(x => x.Kind == k && x.Name == r.Name);
        if (b == null) m.Buckets.Add(b = new Bucket { Id = m.NextId(), Kind = k, Name = r.Name });
        if (r.Method != null) b.Method = r.Method is "fifo" or "先进先出" ? CostingMethod.Fifo : CostingMethod.MovingAverage;
        if (r.Sales != null) b.SalesAccountId = Acc(m, r.Sales);
        if (r.Cogs != null) b.CogsAccountId = Acc(m, r.Cogs);
        if (r.Purchase != null) b.PurchaseAccountId = Acc(m, r.Purchase);
        if (r.Adjustment != null) b.AdjustmentAccountId = Acc(m, r.Adjustment);
        if (r.Inventory != null) b.InventoryAccountId = Acc(m, r.Inventory);
        if (r.Tax != null) b.TaxCodeId = TaxCode(m, r.Tax);
        if (r.Rows != null)
        {
            b.Rows.Clear();
            foreach (var row in r.Rows)
            {
                var key = k switch
                {
                    BucketKind.ItemPosting => Group(m.BusinessPostingGroups, m, row.Key).Id,
                    BucketKind.Tax => Group(m.BusinessTaxGroups, m, row.Key).Id,
                    BucketKind.InventoryPosting => Find(m.Locations, l => l.Name, row.Key, "仓库").Id,
                    _ => throw new ArgumentException("计价方法桶没有行")
                };
                b.Rows.Add(new BucketRow
                {
                    KeyId = key, SalesAccountId = Acc(m, row.Sales), CogsAccountId = Acc(m, row.Cogs),
                    PurchaseAccountId = Acc(m, row.Purchase), AdjustmentAccountId = Acc(m, row.Adjustment),
                    InventoryAccountId = Acc(m, row.Inventory), TaxCodeId = TaxCode(m, row.Tax)
                });
            }
        }
        return b;
    }

    /// New item: category (created under the root if new), buckets pre-filled from the rules, then any named ones.
    public static Item AddItem(Book m, ItemReq r)
    {
        if (m.Items.Any(i => i.Name == r.Name)) throw new ArgumentException($"商品 {r.Name} 已有");
        var item = new Item { Id = m.NextId(), Name = r.Name, Unit = r.Unit ?? "件" };
        var root = m.Root(m.CategoryGroupId);
        var node = r.Category == null ? root
            : m.Nodes.FirstOrDefault(n => n.GroupId == root.GroupId && n.Name == r.Category) ?? m.AddNode(root.Id, r.Category);
        item.SingleTags[m.CategoryGroupId] = node.Id;
        m.Prefill(item, Enum.GetValues<BucketKind>());
        SetBuckets(m, item, r.Buckets);
        m.Items.Add(item);
        return item;
    }

    /// Change an item's buckets: affects new postings only; nothing posted moves.
    public static void SetBuckets(Book m, Item item, BucketNames? n)
    {
        if (n == null) return;
        void Set(BucketKind k, string? name)
        {
            if (name != null) item.Buckets[k] = Find(m.Buckets.Where(b => b.Kind == k), b => b.Name, name, $"{k.Text()}桶").Id;
        }
        Set(BucketKind.Costing, n.Costing);
        Set(BucketKind.ItemPosting, n.Posting);
        Set(BucketKind.InventoryPosting, n.Inventory);
        Set(BucketKind.Tax, n.Tax);
    }

    public static Item FindItem(Book m, string name) => Find(m.Items, i => i.Name, name, "商品");
    public static T Named<T>(IEnumerable<T> list, Func<T, string> name, string key, string what) => Find(list, name, key, what);

    // ---------- documents ----------
    public static GlDoc Post(GlBook gl, DocReq r)
    {
        var m = gl.M;
        var kind = r.Type switch
        {
            "purchase" => GlKind.PurchaseInvoice, "sale" => GlKind.SalesInvoice, "adjustment" => GlKind.Adjustment,
            "transfer" => GlKind.Transfer, "manual" => GlKind.Journal,
            _ => throw new ArgumentException($"单据类型看不懂：{r.Type}（purchase / sale / adjustment / transfer / manual）")
        };
        var d = gl.NewDoc(kind, r.Date);
        d.Dept = r.Dept; d.Project = r.Project;
        if (r.Location != null) d.LocationId = Find(m.Locations, l => l.Name, r.Location, "仓库").Id;
        if (r.ToLocation != null) d.ToLocationId = Find(m.Locations, l => l.Name, r.ToLocation, "仓库").Id;
        if (kind is GlKind.PurchaseInvoice or GlKind.SalesInvoice)
            d.ContactId = Find(m.Contacts, c => c.Name, r.Contact ?? throw new ArgumentException("往来方必填"), "往来方").Id;
        if (kind == GlKind.Transfer && (d.ToLocationId == 0 || d.ToLocationId == d.LocationId)) throw new ArgumentException("调入仓库必填，且不能和调出相同");
        foreach (var l in r.Lines)
        {
            if (kind == GlKind.Journal)
            {
                var acc = Acc(m, l.Account ?? throw new ArgumentException("凭证行要有科目"));
                if (gl.InfoOf(acc).Type != AccType.Posting) throw new ArgumentException($"{l.Account} 不是过账科目");
                if (l.Allocations is { Count: > 0 } al)
                {
                    // Allocation: one line becomes a line per share (account and dimensions from the share).
                    var sign = l.Debit != 0 ? 1 : -1;
                    foreach (var (a, amt) in GlBook.Allocate(l.Debit != 0 ? l.Debit : l.Credit, al.Select(x => new Alloc(x.Account, x.Percent, x.Dept, x.Project)).ToList()))
                        d.Lines.Add(new GlLine
                        {
                            AccountId = Acc(m, a.Account), Debit = sign > 0 ? amt : 0, Credit = sign < 0 ? amt : 0,
                            Memo = $"{l.Memo}（分摊 {a.Percent}%）", Dept = a.Dept, Project = a.Project
                        });
                    d.Origin = "分摊";
                    continue;
                }
                d.Lines.Add(new GlLine { AccountId = acc, Debit = l.Debit, Credit = l.Credit, Memo = l.Memo ?? "", Dept = l.Dept, Project = l.Project });
                continue;
            }
            var item = FindItem(m, l.Item ?? throw new ArgumentException("行要有商品"));
            if (kind != GlKind.Adjustment && l.Qty <= 0) throw new ArgumentException("数量要大于 0");
            d.Lines.Add(new GlLine
            {
                ItemId = item.Id, Qty = l.Qty, Price = l.Price, Dept = l.Dept, Project = l.Project,
                TaxCodeId = l.Tax != null ? TaxCode(m, l.Tax) : m.DefaultTaxCode(item, m.ContactById(d.ContactId))
            });
        }
        return Posted(gl, d);
    }

    /// Credit memo for an invoice, reversal for a manual journal, an adjustment or a transfer.
    public static GlDoc Reverse(GlBook gl, string no, ReverseReq? r)
    {
        var orig = gl.Doc(no) ?? throw new ArgumentException($"找不到单据：{no}");
        if (orig.AppliesToDocId != 0) throw new ArgumentException($"{no} 本身是冲销单");
        if (gl.CorrectedBy(orig) is { } by) throw new ArgumentException($"{no} 已经被 {by.No} 冲过");
        return Posted(gl, gl.Correction(orig, r?.Date ?? orig.Date));
    }

    static GlDoc Posted(GlBook gl, GlDoc d)
    {
        if (gl.Post(d) is { } err) { gl.Docs.Remove(d); throw new ArgumentException(err); }
        return d;
    }

    // ---------- G/L features ----------
    public static Account AddGlAccount(GlBook gl, AccountReq r)
    {
        var a = AddAccount(gl.M, r);
        var i = gl.InfoOf(a.Id);
        i.Type = r.Type switch
        {
            null or "posting" or "过账" => AccType.Posting, "heading" or "标题" => AccType.Heading,
            "begin-total" or "合计起" => AccType.BeginTotal, "end-total" or "合计止" => AccType.EndTotal, "total" or "合计" => AccType.Total,
            _ => throw new ArgumentException($"科目类型看不懂：{r.Type}")
        };
        i.Totaling = r.Totaling ?? "";
        i.Dept = r.Dept; i.Project = r.Project;
        return a;
    }

    public static string SetDefaultDims(GlBook gl, DimDefaultReq r)
    {
        var m = gl.M;
        switch (r.Table)
        {
            case "account":
                var i = gl.InfoOf(Acc(m, r.Key)); i.Dept = r.Dept; i.Project = r.Project; break;
            case "item":
                gl.ItemDims[FindItem(m, r.Key).Id] = (r.Dept, r.Project); break;
            case "contact":
                gl.ContactDims[Find(m.Contacts, c => c.Name, r.Key, "往来方").Id] = (r.Dept, r.Project); break;
            default: throw new ArgumentException("table 用 account / item / contact");
        }
        return $"{r.Key}：部门 {r.Dept ?? "-"}，项目 {r.Project ?? "-"}";
    }

    public static Recurring AddRecurring(GlBook gl, RecurringReq r)
    {
        var m = gl.M;
        var rec = new Recurring
        {
            Id = gl.RecurringLines.Count + 1, Name = r.Name, AccountId = Acc(m, r.Account), BalAccountId = Acc(m, r.BalAccount),
            Amount = r.Amount, Dept = r.Dept, Project = r.Project,
            Allocations = (r.Allocations ?? []).Select(a => { Acc(m, a.Account); return new Alloc(a.Account, a.Percent, a.Dept, a.Project); }).ToList()
        };
        if (rec.Allocations.Count > 0 && rec.Allocations.Sum(a => a.Percent) != 100) throw new ArgumentException("分摊比例合计要等于 100");
        gl.RecurringLines.Add(rec);
        return rec;
    }

    public static void SetBudget(GlBook gl, BudgetReq r) =>
        gl.SetBudget(Acc(gl.M, r.Account), DateTime.Parse(r.Month + "-01"), r.Amount);

    public static void SetPeriod(GlBook gl, PeriodReq r)
    {
        if (r.From is { } f) gl.AllowFrom = f;
        if (r.To is { } t) gl.AllowTo = t;
    }
}
