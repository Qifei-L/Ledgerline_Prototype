namespace Ledgerline.Prototypes.GeneralLedger;

/// Append-only general ledger (BC style). Posted documents and entries are never changed;
/// corrections and cost adjustments are new documents and new entries.
public partial class GlBook
{
    /// Business Central master data and posting setup. Read at posting time; changes affect new postings only.
    public BcMaster M { get; private set; } = null!;
    public List<GlDoc> Docs { get; } = new();
    public List<GlEntry> Entries { get; } = new();
    public List<GlRegister> Registers { get; } = new();
    public List<Ile> Iles { get; } = new();
    public List<ValueEntry> Values { get; } = new();
    public DateTime AllowFrom { get; set; }
    public DateTime AllowTo { get; set; }
    readonly IBookStore _store;
    readonly ICompanyCatalog _companies;
    int _id = 1;
    readonly Dictionary<GlKind, int> _seq = new();
    /// Each item's ledger entries in (date, entry no.) order, kept sorted on insert.
    readonly Dictionary<int, List<Ile>> _byItem = new();

    public GlBook(IBookStore? store = null, ICompanyCatalog? companies = null)
    {
        _store = store ?? new InMemoryBookStore();
        _companies = companies ?? new BasicCompanyCatalog();
        // Persisted book if there is one, otherwise the starter book (which is then saved).
        if (!_store.TryLoad(this)) { Reset(false); _store.Save(this); }
    }

    public IReadOnlyList<CompanyDef> Companies => _companies.All;
    public void Save() => _store.Save(this);
    public bool CompanyExists(string code) => _store.Exists(code);

    public GlDoc? Doc(string no) => Docs.FirstOrDefault(d => d.No.Equals(no, StringComparison.OrdinalIgnoreCase));
    public GlDoc? Doc(int id) => Docs.FirstOrDefault(d => d.Id == id);
    public bool InRange(DateTime d) => d >= AllowFrom && d <= AllowTo;

    string NextNo(GlKind k)
    {
        var n = _seq[k] = _seq.GetValueOrDefault(k) + 1;
        return $"{k.Prefix()}-{n:000}";
    }

    /// After loading: next document id, number series per kind, and the per-item entry index.
    void RestoreCounters()
    {
        _id = Docs.Select(d => d.Id).DefaultIfEmpty(0).Max() + 1;
        _lastTxn = Entries.Select(e => e.TransactionNo).DefaultIfEmpty(0).Max();
        _seq.Clear();
        _version++;
        M.EnsureIds();
        // Backfill BankAccountId on older ledger/rec records if loaded from legacy data.
        foreach (var e in BankEntries) if (e.BankAccountId == 0 && e.Bank != "") e.BankAccountId = M.BankAccounts.FirstOrDefault(b => b.Code == e.Bank)?.Id ?? 0;
        foreach (var r in BankRecs) if (r.BankAccountId == 0 && r.Bank != "") r.BankAccountId = M.BankAccounts.FirstOrDefault(b => b.Code == r.Bank)?.Id ?? 0;
        // Older books: give items without a number one, in creation order.
        for (var i = 0; i < M.Items.Count; i++) if (M.Items[i].No == "") M.Items[i].No = (10001 + i).ToString();
        foreach (var d in Docs)
            if (int.TryParse(d.No.Split('-').Last(), out var n) && n > _seq.GetValueOrDefault(d.Kind)) _seq[d.Kind] = n;
        _byItem.Clear();
        foreach (var e in Iles) Index(e);
        RecalcRemaining();
    }

    void Index(Ile e)
    {
        if (!_byItem.TryGetValue(e.ItemId, out var list)) _byItem[e.ItemId] = list = new();
        var i = list.Count;
        while (i > 0 && (list[i - 1].Date > e.Date)) i--;
        list.Insert(i, e);
    }

    public GlDoc NewDoc(GlKind k, DateTime date) =>
        new() { Id = _id++, Kind = k, No = NextNo(k), Date = date, LocationId = M.Locations.FirstOrDefault()?.Id ?? 0 };

    // ---------- posting ----------
    GlRegister? _reg;

    void Gl(GlDoc d, DateTime date, Cell acc, decimal dmc, string memo, int loc = 0, int item = 0, GlLine? line = null)
    {
        if (dmc == 0) return;
        var (dept, proj) = Dims(d, line, item, acc.Id);
        var (debit, credit) = Sides(dmc, d.Correction);
        Entries.Add(new GlEntry
        {
            No = Entries.Count + 1, Date = date, DocId = d.Id, DocNo = d.No, AccountId = acc.Id,
            Debit = debit, Credit = credit, ContactId = d.ContactId, LocationId = loc,
            Memo = memo, Source = acc.Source, RegisterNo = _reg!.No, TransactionNo = _txn, Dept = dept, Project = proj,
            SourceCode = _reg!.SourceCode, ReasonCode = line?.ReasonCode ?? d.ReasonCode, Correction = d.Correction
        });
        BankFromGl(Entries[^1], d, dmc);
    }

    /// Debit/credit for an amount (+ debit, − credit). A correction (red ink) keeps the amount on the side
    /// the original entry was on, negative: debit −500 instead of credit 500.
    public static (decimal Debit, decimal Credit) Sides(decimal dmc, bool correction) => correction
        ? (dmc < 0 ? dmc : 0, dmc > 0 ? -dmc : 0)
        : (dmc > 0 ? dmc : 0, dmc < 0 ? -dmc : 0);

    int _txn, _lastTxn;
    void NewTransaction() => _txn = ++_lastTxn;

    GlRegister Open(string what, string sourceCode)
    {
        NewTransaction();
        return _reg = new GlRegister { No = Registers.Count + 1, What = what, From = Entries.Count + 1, SourceCode = sourceCode };
    }

    static string SourceCodeOf(GlDoc d) => d.Kind switch
    {
        GlKind.SalesInvoice or GlKind.SalesCreditMemo => "SALES",
        GlKind.PurchaseInvoice or GlKind.PurchaseCreditMemo or GlKind.PurchaseReceipt => "PURCHASES",
        GlKind.Adjustment => "INVTADJ",
        GlKind.Transfer => "TRANSFER",
        _ => d.Origin.StartsWith("收款") ? "RECEIPT"
           : d.Origin.StartsWith("付款") ? "PAYMENT"
           : d.Origin.StartsWith("费用账单") ? "PURCHASES"
           : "VOUCHER"
    };
    void Close() { _reg!.To = Entries.Count; Registers.Add(_reg); }


    /// Post a draft. Returns an error, or null.
    public string? Post(GlDoc d)
    {
        if (d.Posted) return $"{d.No} 已过账，不能再改";
        if (!InRange(d.Date)) return $"{d.Date:yyyy-MM-dd} 不在允许过账期间 {AllowFrom:yyyy-MM-dd} ~ {AllowTo:yyyy-MM-dd}";
        if (d.Lines.Count == 0) return "没有行";
        if (d.Kind == GlKind.Journal && d.Lines.Sum(l => l.Debit - l.Credit) != 0) return "凭证借贷不平";
        var orig = d.AppliesToDocId == 0 ? null : Doc(d.AppliesToDocId);
        if (d.AppliesToDocId != 0 && (orig == null || !orig.Posted)) return "原单据不存在或没过账";

        var mark = MarkNow();
        _depth++;
        try { return PostCore(d, orig); }
        catch (ArgumentException e)
        {
            // Nothing half-posted stays behind: cut every list back to where it was and undo what changed in place.
            Rollback(mark, false);
            Docs.Remove(d);
            d.Posted = false;
            return e.Message;
        }
        finally { _hook = null; _bankCtx = null; _depth--; if (_depth == 0) _undo.Clear(); }
    }

    /// Blocked items can't be bought or sold (BC's 冻结 / 销售冻结 / 采购冻结).
    static void CheckBlocked(Item item, GlKind kind)
    {
        if (item.Blocked) throw new ArgumentException($"商品 {item.Name} 已冻结");
        if (item.SalesBlocked && kind is GlKind.SalesInvoice or GlKind.SalesCreditMemo) throw new ArgumentException($"商品 {item.Name} 已冻结销售");
        if (item.PurchaseBlocked && kind is GlKind.PurchaseInvoice or GlKind.PurchaseCreditMemo) throw new ArgumentException($"商品 {item.Name} 已冻结采购");
    }

    string? PostCore(GlDoc d, GlDoc? orig)
    {
        if (d.VatDate != null && d.VatDate != d.Date && !M.Vat.UseVatDate) throw new ArgumentException("总账设置没有开「使用增值税日期」，增值税日期只能等于过账日期");
        if (d.Lines.Any(l => l.TaxIds.Count > 0)) CheckVatPeriod(d.VatDate ?? d.Date);
        if (!Docs.Contains(d)) Docs.Add(d);
        var reg = Open($"过账 {d.No}", SourceCodeOf(d));
        d.RegisterNo = reg.No;
        var contact = M.ContactById(d.ContactId);
        var newIles = new List<Ile>();
        decimal gross = 0, grossF = 0;
        if (d.Kind != GlKind.Journal && d.Currency != "") d.Rate = RateAt(d.Currency, d.Date);
        var fcy = d.Kind != GlKind.Journal && d.Currency != "";
        // Charge (Item) lines and lines invoicing a posted receipt: their value entries are appended after the new item ledger entries.
        var charges = new List<(GlLine Line, ItemCharge Charge, decimal Total)>();
        var invoiced = new List<(GlLine Line, decimal Actual)>();

        foreach (var l in d.Lines)
        {
            if (d.Kind == GlKind.Journal)
            {
                if (l.VatPostingType is { } pt && l.TaxIds.Count > 0)
                {
                    var lineTaxes = l.TaxIds.Select(id => M.Tax(id) ?? throw new ArgumentException($"找不到税种 #{id}")).ToList();
                    var dmc = l.Debit - l.Credit;
                    var use = pt == VatEntryType.Sale ? TaxUse.Sale : TaxUse.Purchase;
                    var vres = TaxEngine.ComputeAll(lineTaxes, use, TaxDoc.Invoice, Math.Abs(dmc), 1, amountIncludesTax: true, fullTaxBase: l.VatBaseOnLine);
                    var g = Math.Sign(dmc);
                    var glDrafts = new List<(Cell Acc, decimal Amount, string Memo)>();
                    var vatDrafts = new List<VatDraft>();
                    foreach (var vc in vres.Calcs) Distribute(vc.Tax, vc, g, l.AccountId, l.Memo, glDrafts, vatDrafts);
                    if (!vres.FullTax)
                    {
                        Gl(d, d.Date, new Cell(l.AccountId, d.Origin == "" ? "手工凭证" : d.Origin), g * (vres.NetAmount + vres.IntoLine), l.Memo, 0, 0, l);
                        var ge = Entries[^1];
                        ge.GenPostingType = pt; ge.TaxCode = string.Join(", ", vres.Calcs.Select(c => c.Tax.Code)); ge.VatAmount = g * vres.Calcs.Sum(c => c.TaxAmount);
                    }
                    foreach (var (acc, amt, memo) in glDrafts) Gl(d, d.Date, acc, amt, memo, 0, 0, l);
                    foreach (var vd in vatDrafts) AddVatEntry(d, "凭证", vd);
                    continue;
                }
                if (l.BankAccountId != 0) _bankCtx = (l.BankAccountId, l.BankAmount, d.Origin.StartsWith("收款") || d.Origin.StartsWith("付款") ? "付款" : "");
                else if (l.BankCode != null) _bankCtx = (Bank(l.BankCode).Id, l.BankAmount, d.Origin.StartsWith("收款") || d.Origin.StartsWith("付款") ? "付款" : "");
                Gl(d, d.Date, new Cell(l.AccountId, d.Origin == "" ? "手工凭证" : d.Origin), l.Debit - l.Credit, l.Memo, 0, 0, l);
                _bankCtx = null;
                continue;
            }
            var charge = l.ChargeNo == null ? null : M.Charge(l.ChargeNo);
            var item = charge != null ? ChargeItem(charge) : M.ItemById(l.ItemId)!;
            if (charge == null) CheckBlocked(item, d.Kind);
            var taxes = l.TaxIds.Select(id => M.Tax(id) ?? throw new ArgumentException($"找不到税种 #{id}")).ToList();
            // A foreign-currency document: the line amount (and its tax) in the currency, then in LCY at the document's rate.
            var amountF = Money.Round(Math.Abs(l.Qty) * l.Price, DecimalsOf(d.Currency));
            var amount = fcy ? ToLcy(amountF, d.Rate) : amountF;
            // The tax engine decides the net amount (price-included peels tax off; full-tax has net 0; supports multi-tax + compound tax).
            var calc = LineTaxes(d, taxes, amount, l.Qty, l.VatBase);
            var net = calc.NetAmount;
            l.NetAmount = net;
            var keepDec = Money.Decimals;
            Money.Decimals = DecimalsOf(d.Currency);
            var calcF = fcy ? LineTaxes(d, taxes, amountF, l.Qty, l.VatBase) : calc;
            Money.Decimals = keepDec;
            var grossSign = d.Kind is GlKind.SalesInvoice or GlKind.PurchaseCreditMemo ? 1 : -1;
            if (d.Kind is GlKind.SalesInvoice or GlKind.SalesCreditMemo or GlKind.PurchaseInvoice or GlKind.PurchaseCreditMemo)
                grossF += grossSign * (calcF.NetAmount + calcF.Charged);
            var ol = orig != null && l.OrigLine >= 0 ? orig.Lines[l.OrigLine] : null;
            if (charge != null)
            {
                if (d.Kind != GlKind.PurchaseInvoice) throw new ArgumentException("本原型只在采购发票上过账商品附加费行");
                charges.Add((l, charge, PostChargeLine(d, l, item, contact!, calc, net, ref gross)));
                continue;
            }
            if (l.ReceiptIleNo != 0)
            {
                if (d.Kind != GlKind.PurchaseInvoice) throw new ArgumentException("只有采购发票能从收货行开票");
                invoiced.Add((l, PostReceiptInvoiceLine(d, l, item, calc, net, ref gross)));
                continue;
            }
            if (d.Kind == GlKind.PurchaseReceipt && item.Type != ItemType.Inventory)
                throw new ArgumentException($"{item.Name} 不是库存商品：本原型的采购收货只收库存商品");
            if (item.Type != ItemType.Inventory)
            {
                // 服务 / 非库存: straight to the general posting setup accounts; no stock, no item ledger, no COGS.
                PostNonStock(d, l, item, contact, ol, orig, calc, net, ref gross);
                continue;
            }
            var inv = M.Inventory(item, d.LocationId);
            var ile = new Ile
            {
                No = Iles.Count + newIles.Count + 1, Date = d.Date, DocId = d.Id, DocNo = d.No, ItemId = item.Id,
                LocationId = d.LocationId, InvAccountId = inv.Id, SourceCode = reg.SourceCode,
                LotNo = l.LotNo, SerialNo = l.SerialNo, Expiry = l.Expiry
            };
            switch (d.Kind)
            {
                case GlKind.PurchaseInvoice:
                {
                    // Non-deductible VAT is part of the cost: it goes into the inventory value with the net amount.
                    var (vat, nd) = PostLineTaxes(d, l, item, calc, inv.Id);
                    ile.Qty = l.Qty; ile.FixedAmount = net + nd;
                    ile.OffsetAccountId = M.Cogs(item, contact).Id;
                    gross -= net + vat;
                    break;
                }
                case GlKind.SalesInvoice:
                {
                    var s = M.Sales(item, contact); var c = M.Cogs(item, contact);
                    l.SalesAccountId = s.Id; l.SalesSource = s.Source; l.CogsAccountId = c.Id; l.CogsSource = c.Source;
                    ile.Qty = -l.Qty; ile.OffsetAccountId = c.Id;
                    Gl(d, d.Date, s, -net, $"{item.Name} 收入", 0, item.Id, l);
                    var (vat, _) = PostLineTaxes(d, l, item, calc, s.Id);
                    gross += net + vat;
                    break;
                }
                case GlKind.SalesCreditMemo:
                {
                    // Revenue, tax and COGS go back exactly where the original line posted them.
                    l.SalesAccountId = ol!.SalesAccountId; l.CogsAccountId = ol.CogsAccountId;
                    l.SalesSource = ol.SalesSource + $"（原 {orig!.No}）"; l.CogsSource = ol.CogsSource + $"（原 {orig.No}）";
                    ile.Qty = l.Qty; ile.ApplyFromIle = ol.IleNo; ile.OffsetAccountId = ol.CogsAccountId;
                    Gl(d, d.Date, new Cell(l.SalesAccountId, l.SalesSource), net, $"{item.Name} 冲收入", 0, item.Id, l);
                    var (vat, _) = PostLineTaxes(d, l, item, calc, l.SalesAccountId);
                    gross -= net + vat;
                    break;
                }
                case GlKind.PurchaseCreditMemo:
                {
                    var src = Iles[ol!.IleNo - 1];
                    ile.Qty = -l.Qty; ile.ApplyFromIle = src.No; ile.InvAccountId = src.InvAccountId;
                    ile.OffsetAccountId = M.Cogs(item, contact).Id;
                    var (vat, _) = PostLineTaxes(d, l, item, calc, src.InvAccountId);
                    gross += net + vat;
                    break;
                }
                case GlKind.Transfer:
                    // Two entries: out of one location, into the other at the same cost.
                    ile.Qty = -l.Qty;
                    var into = new Ile
                    {
                        No = ile.No + 1, Date = d.Date, DocId = d.Id, DocNo = d.No, ItemId = item.Id, LocationId = d.ToLocationId,
                        Qty = l.Qty, ApplyFromIle = ile.No, InvAccountId = M.Inventory(item, d.ToLocationId).Id, SourceCode = reg.SourceCode,
                        LotNo = l.LotNo, SerialNo = l.SerialNo, Expiry = l.Expiry
                    };
                    l.IleNo = ile.No;
                    newIles.Add(ile);
                    newIles.Add(into);
                    continue;
                case GlKind.PurchaseReceipt:
                    // 预期成本 (expected cost): the receipt's amount until the invoice comes.
                    ile.Qty = l.Qty; ile.FixedAmount = net; ile.FromReceipt = true;
                    ile.OffsetAccountId = M.Cogs(item, contact).Id;
                    if (M.InvSetup.ExpectedCostPostingToGl)
                    {
                        ile.InterimAccountId = M.InventoryInterim(item, d.LocationId).Id;
                        ile.AccrualAccountId = M.InvtAccrualInterim(item, contact).Id;
                    }
                    break;
                case GlKind.Adjustment:
                    ile.Qty = l.Qty;
                    if (l.Qty > 0 && l.CostAmount is decimal costAmount) ile.FixedAmount = costAmount;
                    ile.OffsetAccountId = M.InvAdj(item).Id;
                    if (ol != null) ile.ApplyFromIle = ol.IleNo;
                    break;
            }
            l.IleNo = ile.No;
            newIles.Add(ile);
        }
        if (d.Kind is GlKind.PurchaseInvoice or GlKind.PurchaseCreditMemo or GlKind.SalesInvoice or GlKind.SalesCreditMemo)
            PartyEntry(d, orig, contact!, gross, fcy ? grossF : gross);

        // Inventory value: purchases at their invoiced amount; everything else at the cost the replay gives now.
        Iles.AddRange(newIles);
        foreach (var e in newIles) Index(e);
        var exp = Replay(newIles.Select(e => e.ItemId).Distinct());
        foreach (var ile in newIles)
        {
            if (ile.FromReceipt) { PostReceiptValue(d, ile); continue; }
            var first = true;
            var parts = ile.FixedAmount is decimal f
                ? [(ile.InvAccountId, f)]
                : exp.Where(kv => kv.Key.Ile == ile.No).Select(kv => (kv.Key.Acc, kv.Value)).ToList();
            foreach (var (acc, amount) in parts)
            {
                var item = M.ItemById(ile.ItemId)!;
                var offset = d.Kind is GlKind.PurchaseInvoice or GlKind.Transfer ? 0 : ile.OffsetAccountId;
                var ve = AddValue(d, ile, d.Date, acc, offset, amount, false);
                // Shipped / received and invoiced at once: the first value entry carries the quantity, invoiced in full.
                if (first) { ve.IleQty = ile.Qty; ve.InvoicedQty = ile.Qty; first = false; }
                var line = d.Lines.FirstOrDefault(x => x.IleNo == ile.No);
                Gl(d, d.Date, new Cell(acc, InvSource(item, ile, acc)), amount, $"{item.Name} 存货", ile.LocationId, item.Id, line);
                if (offset != 0) Gl(d, d.Date, new Cell(offset, OffsetSource(d, ile)), -amount, $"{item.Name} {(d.Kind == GlKind.Adjustment ? "调整" : "成本")}", ile.LocationId, item.Id, line);
            }
        }
        foreach (var (l, actual) in invoiced) InvoiceReceipt(d, l, actual);
        foreach (var (l, ch, total) in charges) AssignCharge(d, contact!, l, ch, total);
        // A vendor return at a cost different from its price: the difference goes to COGS so the entry balances.
        if (d.Kind == GlKind.PurchaseCreditMemo && newIles.Count > 0)
        {
            var diff = Entries.Where(e => e.RegisterNo == reg.No).Sum(e => e.Debit - e.Credit);
            if (diff != 0) Gl(d, d.Date, new Cell(newIles[0].OffsetAccountId, "差额"), -diff, "退货成本差额");
        }
        var hook = _hook;
        _hook = null;
        hook?.Invoke(d);
        d.Posted = true;
        Close();
        return null;
    }

    /// The receivables / payables line of a sales or purchase document and its customer / vendor ledger entry; a credit memo
    /// is applied to the invoice it corrects (BC: 核销到单据号 on a corrective credit memo).
    void PartyEntry(GlDoc d, GlDoc? orig, Contact contact, decimal gross, decimal grossF)
    {
        var sale = d.Kind is GlKind.SalesInvoice or GlKind.SalesCreditMemo;
        var control = sale ? M.Receivables(contact) : M.Payables(contact);
        Gl(d, d.Date, control, gross, sale ? "应收" : "应付");
        var side = sale ? CvSide.Customer : CvSide.Vendor;
        var type = d.Kind is GlKind.SalesInvoice or GlKind.PurchaseInvoice ? CvDocType.Invoice : CvDocType.CreditMemo;
        var (due, discDate, pct) = d.DueDate != null || d.PmtDiscDate != null ? (d.DueDate ?? d.Date, d.PmtDiscDate, d.PmtDiscPct) : DueDates(contact, d.Date, type);
        if (type == CvDocType.Invoice) { d.DueDate = due; d.PmtDiscDate = discDate; d.PmtDiscPct = pct; }
        var e = NewCv(side, d, contact, type, grossF, gross, control, $"{d.Kind.Text()} {d.No}", due, discDate, pct);
        if (orig != null && type == CvDocType.CreditMemo
            && CvEntries.FirstOrDefault(x => x.Side == side && x.DocId == orig.Id && x.DocNo == orig.No && x.Open) is { } inv && e.Remaining != 0)
            ApplySet(d, e, [new ApplyTarget(inv)], d.Date, NextApplicationNo());
    }

    void PostNonStock(GlDoc d, GlLine l, Item item, Contact? contact, GlLine? ol, GlDoc? orig, LineTaxResult calc, decimal net, ref decimal gross)
    {
        var what = item.Type.Text();
        var full = calc.FullTax;
        switch (d.Kind)
        {
            case GlKind.PurchaseInvoice:
            {
                var (vat, nd) = PostLineTaxes(d, l, item, calc, full ? 0 : M.Purchase(item, contact).Id);
                if (!full) Gl(d, d.Date, M.Purchase(item, contact), net + nd, $"{item.Name} 采购（{what}）{(nd != 0 ? "，含不可抵扣进项税" : "")}", 0, item.Id, l);
                gross -= net + vat;
                break;
            }
            case GlKind.SalesInvoice:
            {
                if (!full)
                {
                    var s = M.Sales(item, contact);
                    l.SalesAccountId = s.Id; l.SalesSource = s.Source;
                    Gl(d, d.Date, s, -net, $"{item.Name} 收入（{what}）", 0, item.Id, l);
                }
                var (vat, _) = PostLineTaxes(d, l, item, calc, l.SalesAccountId);
                gross += net + vat;
                break;
            }
            case GlKind.SalesCreditMemo:
            {
                l.SalesAccountId = ol!.SalesAccountId; l.SalesSource = ol.SalesSource + $"（原 {orig!.No}）";
                if (!full) Gl(d, d.Date, new Cell(l.SalesAccountId, l.SalesSource), net, $"{item.Name} 冲收入", 0, item.Id, l);
                var (vat, _) = PostLineTaxes(d, l, item, calc, l.SalesAccountId);
                gross -= net + vat;
                break;
            }
            case GlKind.PurchaseCreditMemo:
            {
                var (vat, nd) = PostLineTaxes(d, l, item, calc, full ? 0 : M.Purchase(item, contact).Id);
                if (!full) Gl(d, d.Date, M.Purchase(item, contact), -(net + nd), $"{item.Name} 冲采购", 0, item.Id, l);
                gross += net + vat;
                break;
            }
            default:
                throw new ArgumentException($"{item.Name} 是{what}商品，不能做库存调整或调拨");
        }
    }

    ValueEntry AddValue(GlDoc d, Ile ile, DateTime date, int acc, int offset, decimal amount, bool adj)
    {
        var v = new ValueEntry
        {
            No = Values.Count + 1, IleNo = ile.No, Date = date, DocNo = adj ? $"调整成本#{_reg!.No}" : d.No, ItemId = ile.ItemId,
            Amount = amount, InvAccountId = acc, OffsetAccountId = offset, IsAdjustment = adj, ValuationDate = ile.Date,
            SourceCode = _reg!.SourceCode
        };
        Values.Add(v);
        return v;
    }

    string InvSource(Item item, Ile ile, int acc)
    {
        try { var c = M.Inventory(item, ile.LocationId); return c.Id == acc ? c.Source : "入库时的存货科目"; }
        catch (ArgumentException) { return "入库时的存货科目"; }
    }

    string OffsetSource(GlDoc d, Ile ile) => d.Kind switch
    {
        GlKind.SalesInvoice => d.Lines.First(l => l.IleNo == ile.No).CogsSource,
        GlKind.SalesCreditMemo => d.Lines.First(l => l.IleNo == ile.No).CogsSource,
        GlKind.Adjustment => "② 调整科目",
        _ => "② 成本科目"
    };

    // ---------- cost ----------
    class Pool { public int Acc; public decimal Qty; public decimal Value; }

    /// What every item ledger entry's cost should be, per inventory account, replaying by posting date.
    /// Cost: moving average within each account's pool; outbound drains the oldest account's pool first,
    /// so stock received into an old account is relieved from that account.
    public Dictionary<(int Ile, int Acc), decimal> Replay(IEnumerable<int>? itemIds = null)
    {
        var exp = new Dictionary<(int Ile, int Acc), decimal>();
        var totals = new Dictionary<int, decimal>();
        decimal Total(int no) => totals.GetValueOrDefault(no);
        void Add(int no, int acc, decimal v)
        {
            exp[(no, acc)] = exp.GetValueOrDefault((no, acc)) + v;
            totals[no] = totals.GetValueOrDefault(no) + v;
        }
        bool Get(int no, out Ile e) { e = no >= 1 && no <= Iles.Count ? Iles[no - 1] : null!; return e != null; }
        GetIle getIle = Get;
        // An inbound purchase costs what was posted to it directly: the invoice, or the receipt's expected cost and its invoice,
        // plus item charges assigned to it later (BC: direct cost value entries; Adjust Cost carries them to what was sold).
        var direct = DirectCosts();
        decimal Fixed(Ile e, decimal f) => direct.TryGetValue(e.No, out var posted) ? posted : f;

        foreach (var id in itemIds ?? _byItem.Keys)
        {
            var g = _byItem.GetValueOrDefault(id) ?? [];
            if (M.ItemById(id) is { Costing: CostingMethod.Specific }) { ReplaySpecific(g, Add, Total, getIle, Fixed); continue; }
            var pools = new List<Pool>();
            decimal lastUnit = 0;
            Pool P(int acc)
            {
                var p = pools.FirstOrDefault(x => x.Acc == acc);
                if (p == null) pools.Add(p = new Pool { Acc = acc });
                return p;
            }
            foreach (var e in g)
            {
                var tq = pools.Sum(p => p.Qty);
                var avg = tq > 0 ? pools.Sum(p => p.Value) / tq : lastUnit;
                if (e.Qty > 0)
                {
                    decimal amount;
                    if (e.FixedAmount is decimal f) amount = Fixed(e, f);
                    else if (e.ApplyFromIle != 0 && Get(e.ApplyFromIle, out var from) && from.Qty != 0)
                        amount = Money.Round(e.Qty * Total(from.No) / from.Qty);
                    else amount = Money.Round(e.Qty * avg);
                    var p = P(e.InvAccountId);
                    p.Qty += e.Qty; p.Value += amount;
                    Add(e.No, p.Acc, amount);
                    // Quantity back to zero with value left: the residual goes to COGS.
                    if (p.Qty == 0 && p.Value != 0) { Add(e.No, p.Acc, -p.Value); p.Value = 0; }
                }
                else
                {
                    var remaining = -e.Qty;
                    if (e.ApplyFromIle != 0 && Get(e.ApplyFromIle, out var inb) && inb.Qty != 0)
                    {
                        var p = P(inb.InvAccountId);
                        var cost = Money.Round(remaining * Total(inb.No) / inb.Qty);
                        p.Qty -= remaining; p.Value -= cost; Add(e.No, p.Acc, -cost);
                        remaining = 0;
                    }
                    foreach (var p in pools.Where(p => p.Qty > 0).ToList())
                    {
                        if (remaining == 0) break;
                        var take = Math.Min(remaining, p.Qty);
                        var cost = take == p.Qty ? p.Value : Money.Round(take * p.Value / p.Qty);
                        p.Qty -= take; p.Value -= cost; Add(e.No, p.Acc, -cost);
                        remaining -= take;
                    }
                    if (remaining > 0)
                    {
                        // Negative stock: on the account in force at posting, at the last known cost.
                        var p = P(e.InvAccountId);
                        var cost = Money.Round(remaining * avg);
                        p.Qty -= remaining; p.Value -= cost; Add(e.No, p.Acc, -cost);
                    }
                }
                var q = pools.Sum(p => p.Qty);
                if (q > 0) lastUnit = pools.Sum(p => p.Value) / q;
            }
        }
        return exp;
    }

    /// 个别计价: every lot / serial is its own cost bucket; outbound takes the cost of the same lot / serial.
    static void ReplaySpecific(IEnumerable<Ile> g, Action<int, int, decimal> add, Func<int, decimal> total, GetIle get, Func<Ile, decimal, decimal> fixedOf)
    {
        var buckets = new Dictionary<string, (decimal Qty, decimal Value, int Acc)>();
        foreach (var e in g)
        {
            var key = e.SerialNo ?? e.LotNo ?? "";
            (decimal Qty, decimal Value, int Acc) b = buckets.GetValueOrDefault(key, (0m, 0m, e.InvAccountId));
            if (e.Qty > 0)
            {
                var amount = (e.FixedAmount is decimal f ? fixedOf(e, f) : (decimal?)null)
                    ?? (e.ApplyFromIle != 0 && get(e.ApplyFromIle, out var from) && from.Qty != 0 ? Money.Round(e.Qty * total(from.No) / from.Qty) : 0m);
                b = (b.Qty + e.Qty, b.Value + amount, e.InvAccountId);
                add(e.No, e.InvAccountId, amount);
            }
            else
            {
                var take = -e.Qty;
                var cost = b.Qty > 0 && take >= b.Qty ? b.Value : b.Qty > 0 ? Money.Round(take * b.Value / b.Qty) : 0m;
                b = (b.Qty - take, b.Value - cost, b.Acc);
                add(e.No, b.Acc, -cost);
            }
            buckets[key] = b;
        }
    }

    delegate bool GetIle(int no, out Ile e);

    public record Pending(Ile Ile, int Acc, decimal Diff, DateTime Date);

    /// Differences between what entries should cost and what was posted.
    public List<Pending> PendingAdjustments(HashSet<int>? items = null)
    {
        var exp = Replay(items);
        var act = Values.Where(v => items == null || items.Contains(v.ItemId)).GroupBy(v => (v.IleNo, v.InvAccountId)).ToDictionary(g => g.Key, g => g.Sum(v => v.Amount));
        var list = new List<Pending>();
        foreach (var key in exp.Keys.Union(act.Keys).OrderBy(k => k.Item1))
        {
            var diff = exp.GetValueOrDefault(key) - act.GetValueOrDefault(key);
            if (diff == 0) continue;
            var ile = Iles[key.Item1 - 1];
            list.Add(new(ile, key.Item2, diff, InRange(ile.Date) ? ile.Date : AllowFrom));
        }
        return list;
    }

    /// Adjust Cost: append value entries and G/L entries for every difference. Nothing is changed.
    /// items: BC's 商品编号筛选 (Item No. Filter) on 调整成本 - 商品分录; null = every item.
    public int AdjustCost(HashSet<int>? items = null)
    {
        var pending = PendingAdjustments(items);
        if (pending.Count == 0) return 0;
        var reg = Open("调整成本", "ADJCOST");
        var pseudo = new GlDoc { Id = 0, No = $"调整成本#{reg.No}" };
        foreach (var p in pending)
        {
            var item = M.ItemById(p.Ile.ItemId)!;
            AddValue(pseudo, p.Ile, p.Date, p.Acc, p.Ile.OffsetAccountId, p.Diff, true);
            var memo = $"{item.Name} 调整成本（{p.Ile.DocNo} {p.Ile.Date:MM-dd}）";
            Gl(pseudo, p.Date, new Cell(p.Acc, "入库时的存货科目"), p.Diff, memo, p.Ile.LocationId, item.Id);
            // Transfer legs have no offset: their two adjustments offset each other.
            if (p.Ile.OffsetAccountId != 0)
                Gl(pseudo, p.Date, new Cell(p.Ile.OffsetAccountId, "过账时记下的成本/调整科目"), -p.Diff, memo, p.Ile.LocationId, item.Id);
        }
        Close();
        return pending.Count;
    }

    // ---------- corrections ----------
    /// Credit memo for an invoice, or reversal of a journal / adjustment, as a new document copying the lines.
    public GlDoc Correction(GlDoc orig, DateTime date)
    {
        if (orig.Kind == GlKind.PurchaseReceipt) throw new ArgumentException("本原型不做撤销收货（Undo Receipt）");
        if (orig.Lines.Any(l => l.ChargeNo != null || l.ReceiptIleNo != 0)) throw new ArgumentException("本原型不给带附加费行或收货行的发票开贷项");
        var kind = orig.Kind switch
        {
            GlKind.SalesInvoice => GlKind.SalesCreditMemo,
            GlKind.PurchaseInvoice => GlKind.PurchaseCreditMemo,
            _ => orig.Kind
        };
        var d = NewDoc(kind, date);
        d.ContactId = orig.ContactId; d.LocationId = orig.LocationId; d.AppliesToDocId = orig.Id;
        d.Currency = orig.Currency; d.Rate = orig.Rate;
        if (orig.Kind == GlKind.Transfer) { d.LocationId = orig.ToLocationId; d.ToLocationId = orig.LocationId; }
        d.Lines = orig.Lines.Select((l, i) => new GlLine
        {
            ItemId = l.ItemId, Qty = kind == GlKind.Adjustment ? -l.Qty : l.Qty, Price = l.Price, TaxIds = l.TaxIds.ToList(),
            AccountId = l.AccountId, Debit = l.Credit, Credit = l.Debit, Memo = "冲销 " + orig.No, OrigLine = i,
            LotNo = l.LotNo, SerialNo = l.SerialNo, Expiry = l.Expiry
        }).ToList();
        return d;
    }

    public GlDoc? CorrectedBy(GlDoc d) => Docs.FirstOrDefault(x => x.Posted && x.AppliesToDocId == d.Id);

    // ---------- views ----------
    public Dictionary<int, decimal> Balances(DateTime asOf) => Entries.Where(e => e.Date <= asOf)
        .GroupBy(e => e.AccountId).ToDictionary(g => g.Key, g => g.Sum(e => e.Debit - e.Credit));

    public decimal ItemQty(int itemId) => _byItem.GetValueOrDefault(itemId)?.Sum(i => i.Qty) ?? 0;
    public IReadOnlyList<Ile> ItemIles(int itemId) => _byItem.GetValueOrDefault(itemId) ?? [];
    public decimal ItemValue(int itemId) => ItemValues().GetValueOrDefault(itemId);

    // Stock value per item, recomputed when value entries change (count, or a rollback / reset / load).
    Dictionary<int, decimal>? _valueByItem;
    (int, int) _valueKey = (-1, -1);
    int _version;
    public Dictionary<int, decimal> ItemValues()
    {
        if (_valueByItem != null && _valueKey == (Values.Count, _version)) return _valueByItem;
        var d = new Dictionary<int, decimal>();
        foreach (var v in Values) d[v.ItemId] = d.GetValueOrDefault(v.ItemId) + v.Amount;
        _valueKey = (Values.Count, _version);
        return _valueByItem = d;
    }
    public Dictionary<int, decimal> ItemValueByAccount(int itemId) => Values.Where(v => v.ItemId == itemId)
        .GroupBy(v => v.InvAccountId).ToDictionary(g => g.Key, g => g.Sum(v => v.Amount));

    // ---------- demo ----------
    /// The open company (BC: one company per country; each has its own setup and entries).
    public CompanyInfo Company => M.Company;

    /// Switch to another company: the open one is saved, the other is loaded from its store, or created from its starter data.
    public void OpenCompany(string code)
    {
        var def = _companies.Find(code);
        if (def.Code == M.Company.Code && def.Code == _store.CurrentCompany) return;
        _store.Save(this);
        _store.CurrentCompany = def.Code;
        if (!_store.TryLoad(this)) Reset(false);
        _store.Save(this);
    }

    /// Back to the open company's starter book, or to its basic setup only (chart of accounts; setup tables empty).
    public void Reset(bool empty)
    {
        var def = _companies.Find(_store.CurrentCompany);
        M = def.Basic();
        M.Company = def.Info();
        Money.Decimals = M.Company.AmountDecimals;
        Docs.Clear(); Entries.Clear(); Registers.Clear(); Iles.Clear(); Values.Clear();
        _seq.Clear(); _byItem.Clear(); _lastTxn = 0; _version++;
        Views.Clear(); Analyses.Clear();
        VatEntries.Clear(); VatPeriods.Clear(); VatReturns.Clear(); WhtEntries.Clear();
        CvEntries.Clear(); DtlEntries.Clear(); BankEntries.Clear(); BankRecs.Clear(); Reminders.Clear(); FinChargeMemos.Clear(); ExchAdjRegisters.Clear();
        _dtlIdx = null; _undo.Clear();
        ResetFeatures();
        _id = 1;
        AllowFrom = def.AllowFrom;
        AllowTo = def.AllowTo;
        if (!empty) def.Seed(this);
    }

}
