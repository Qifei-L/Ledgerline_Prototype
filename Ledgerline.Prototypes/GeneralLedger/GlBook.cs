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
    int _id = 1;
    readonly Dictionary<GlKind, int> _seq = new();
    /// Each item's ledger entries in (date, entry no.) order, kept sorted on insert.
    readonly Dictionary<int, List<Ile>> _byItem = new();

    public GlBook()
    {
        // Persisted book if there is one, otherwise the demo book (which is then saved).
        if (!GlStore.TryLoad(this)) { Reset(false); GlStore.Save(this); }
    }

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
        // Older books: give items without a number one, in creation order.
        for (var i = 0; i < M.Items.Count; i++) if (M.Items[i].No == "") M.Items[i].No = (10001 + i).ToString();
        // Older books: every item gets its base unit as its (only) unit of measure, and 计量单位 the codes in use.
        M.EnsureUoms();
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
        var ge = new GlEntry
        {
            No = Entries.Count + 1, Date = date, DocId = d.Id, DocNo = d.No, AccountId = acc.Id,
            Debit = debit, Credit = credit, ContactId = d.ContactId, LocationId = loc,
            Memo = memo, Source = acc.Source, RegisterNo = _reg!.No, TransactionNo = _txn, Dept = dept, Project = proj,
            SourceCode = _reg.SourceCode, ReasonCode = line?.ReasonCode ?? d.ReasonCode, Correction = d.Correction,
            AddCurrAmount = AcyOf(d, dmc, date, line)
        };
        // Inventory cost (InventoryPosting.cs): with 自动成本过账 off it waits in 过账值分录到总账; otherwise it is related to its value entries.
        if (_cost is { Length: > 0 } cost && DeferCost) { Defer(cost[0], ge); return; }
        Entries.Add(ge);
        if (_cost != null) foreach (var v in _cost) Relate(ge, v.No);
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
        NoCost();
        return _reg = new GlRegister { No = Registers.Count + 1, What = what, From = Entries.Count + 1, SourceCode = sourceCode };
    }

    static string SourceCodeOf(GlDoc d) => d.Kind switch
    {
        GlKind.SalesInvoice or GlKind.SalesCreditMemo => "SALES",
        GlKind.PurchaseInvoice or GlKind.PurchaseCreditMemo or GlKind.PurchaseReceipt or GlKind.ReturnShipment => "PURCHASES",
        GlKind.Adjustment => d.Origin switch { ItemJnlOrigin.Item => "ITEMJNL", ItemJnlOrigin.Phys => "PHYSINVJNL", _ => "INVTADJ" },
        GlKind.Transfer => d.Origin == ItemJnlOrigin.Reclass ? "RECLASSJNL" : "TRANSFER",
        GlKind.TransferShipment or GlKind.TransferReceipt => "TRANSFER",
        GlKind.Assembly => "ASSEMBLY",
        _ => d.Origin.StartsWith("定期") ? "RECURRING" : "GENJNL"
    };
    void Close() { NoCost(); AcyResiduals(); _reg!.To = Entries.Count; Registers.Add(_reg); }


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
        try
        {
            var err = PostCore(d, orig);
            // 自动调整成本 (Automatic Cost Adjustment): within the period from the work date, Adjust Cost runs for the items just posted.
            if (err == null) AutoAdjustCost(d.Date, Values.Skip(mark.Counts[3]).Select(v => v.ItemId).ToHashSet());
            return err;
        }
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
        if (d.Lines.Any(l => l.TaxCodeId != 0)) CheckVatPeriod(d.VatDate ?? d.Date);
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
        // Credit memo lines crediting a posted return shipment: the cost comes off the shipment's entry afterwards.
        var returned = new List<GlLine>();

        foreach (var l in d.Lines)
        {
            if (d.Kind == GlKind.Journal)
            {
                if (l.BankCode != null) _bankCtx = (l.BankCode, l.BankAmount, d.Origin.StartsWith("收款") || d.Origin.StartsWith("付款") ? "付款" : "");
                Gl(d, d.Date, new Cell(l.AccountId, d.Origin == "" ? "手工凭证" : d.Origin), l.Debit - l.Credit, l.Memo, 0, 0, l);
                _bankCtx = null;
                continue;
            }
            var charge = l.ChargeNo == null ? null : M.Charge(l.ChargeNo);
            // A G/L account line (purchase documents): goes through the same VAT lookup with a stand-in item.
            var item = charge != null ? ChargeItem(charge) : l.ItemId == 0 && l.AccountId != 0 ? AccountItem(l) : M.ItemById(l.ItemId)!;
            if (charge == null) CheckBlocked(item, d.Kind);
            var tax = M.Tax(l.TaxCodeId);
            // A foreign-currency document: the line amount (and its tax) in the currency, then in LCY at the document's rate.
            // Qty is the base quantity; the price is per the line's unit of measure (PriceQty = the quantity in that unit).
            // 发票折扣 (PurchPricing.cs): the line's invoice discount comes off its amount (VAT base and cost follow).
            var amountF = Money.Round(Math.Abs(l.PriceQty) * l.Price, DecimalsOf(d.Currency)) - (l.InvDiscAmount ?? 0);
            var amount = fcy ? l.LcyAmount ?? ToLcy(amountF, d.Rate) : amountF;
            // The tax engine decides the net amount (a price-included row peels the tax off; a full-VAT line has none).
            // A prepayment deduction line (negative, PurchaseDocs.cs): VAT worked out on the positive amount and turned around.
            var calc = l.PrepmtDeduction ? LineTax(d, tax, -amount, l.VatBase)?.Negate() : LineTax(d, tax, amount, l.VatBase);
            var net = NetOf(calc, amount);
            l.NetAmount = net;
            var keepDec = Money.Decimals;
            Money.Decimals = DecimalsOf(d.Currency);
            var calcF = fcy ? l.PrepmtDeduction ? LineTax(d, tax, -amountF, l.VatBase)?.Negate() : LineTax(d, tax, amountF, l.VatBase) : calc;
            Money.Decimals = keepDec;
            var grossSign = d.Kind is GlKind.SalesInvoice or GlKind.PurchaseCreditMemo ? 1 : -1;
            if (d.Kind is GlKind.SalesInvoice or GlKind.SalesCreditMemo or GlKind.PurchaseInvoice or GlKind.PurchaseCreditMemo)
                grossF += grossSign * (NetOf(calcF, amountF) + (calcF?.Charged ?? 0));
            // 折扣过账 (PurchPricing.cs): discounts on accounts of their own when the purchases setup separates them.
            if (d.Kind is GlKind.PurchaseInvoice or GlKind.PurchaseCreditMemo) PostPurchDiscounts(d, l, item, contact, fcy);
            var ol = orig != null && l.OrigLine >= 0 ? orig.Lines[l.OrigLine] : null;
            if (charge != null)
            {
                if (d.Kind != GlKind.PurchaseInvoice) throw new ArgumentException("本原型只在采购发票上过账商品附加费行");
                charges.Add((l, charge, PostChargeLine(d, l, item, contact!, tax, calc, net, ref gross)));
                continue;
            }
            if (l.ItemId == 0 && l.AccountId != 0)
            {
                PostAccountLine(d, l, item, tax, calc, net, ref gross);
                continue;
            }
            if (l.ShipmentIleNo != 0)
            {
                if (d.Kind != GlKind.PurchaseCreditMemo) throw new ArgumentException("只有采购贷项能从退货发货行开贷项");
                var (vat, _) = PostLineVat(d, l, item, tax, calc, Iles[l.ShipmentIleNo - 1].InvAccountId);
                gross += net + vat;
                returned.Add(l);
                continue;
            }
            if (l.ReceiptIleNo != 0)
            {
                if (d.Kind != GlKind.PurchaseInvoice) throw new ArgumentException("只有采购发票能从收货行开票");
                invoiced.Add((l, PostReceiptInvoiceLine(d, l, item, tax, calc, net, ref gross)));
                continue;
            }
            if (d.Kind is GlKind.PurchaseReceipt or GlKind.ReturnShipment && item.Type != ItemType.Inventory)
                throw new ArgumentException($"{item.Name} 不是库存商品：本原型的采购收货 / 退货发货只收发库存商品");
            if (item.Type != ItemType.Inventory)
            {
                // 服务 / 非库存: straight to the general posting setup accounts; no stock, no item ledger, no COGS.
                PostNonStock(d, l, item, contact, ol, orig, tax, calc, net, ref gross);
                continue;
            }
            // A line may name its own location (item journals); else the document's.
            var lineLoc = l.LocationId != 0 ? l.LocationId : d.LocationId;
            var inv = M.Inventory(item, lineLoc);
            var ile = new Ile
            {
                No = Iles.Count + newIles.Count + 1, Date = d.Date, DocId = d.Id, DocNo = d.No, ItemId = item.Id,
                LocationId = lineLoc, InvAccountId = inv.Id, SourceCode = reg.SourceCode,
                LotNo = l.LotNo, SerialNo = l.SerialNo, Expiry = l.Expiry, VariantCode = l.VariantCode
            };
            switch (d.Kind)
            {
                case GlKind.PurchaseInvoice:
                {
                    // Non-deductible VAT is part of the cost: it goes into the inventory value with the net amount.
                    var (vat, nd) = PostLineVat(d, l, item, tax, calc, inv.Id);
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
                    var (vat, _) = PostLineVat(d, l, item, tax, calc, s.Id);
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
                    var (vat, _) = PostLineVat(d, l, item, tax, calc, l.SalesAccountId);
                    gross -= net + vat;
                    break;
                }
                case GlKind.PurchaseCreditMemo:
                {
                    // The entry it reverses: the original line's (corrective credit memo), or 应用到商品分录 on the line; none = at average cost.
                    var src = ol != null ? Iles[ol.IleNo - 1] : l.ApplToIleNo != 0 ? Iles[l.ApplToIleNo - 1] : null;
                    ile.Qty = -l.Qty; ile.ApplyFromIle = src?.No ?? 0; ile.InvAccountId = src?.InvAccountId ?? inv.Id;
                    ile.OffsetAccountId = M.Cogs(item, contact).Id;
                    var (vat, _) = PostLineVat(d, l, item, tax, calc, ile.InvAccountId);
                    gross += net + vat;
                    break;
                }
                case GlKind.Transfer:
                case GlKind.TransferShipment:
                case GlKind.TransferReceipt:
                    // Two entries: out of one location, into the other at the same cost. 应用到商品分录 on the line: the outbound
                    // takes that inbound entry's cost (a transfer receipt takes what its shipment put in transit). A reclassification
                    // line may give a new lot / serial / expiry for the inbound entry.
                    ile.Qty = -l.Qty;
                    if (l.ApplToIleNo != 0) ile.ApplyFromIle = l.ApplToIleNo;
                    var toLoc = l.NewLocationId != 0 ? l.NewLocationId : d.ToLocationId;
                    var into = new Ile
                    {
                        No = ile.No + 1, Date = d.Date, DocId = d.Id, DocNo = d.No, ItemId = item.Id, LocationId = toLoc,
                        Qty = l.Qty, ApplyFromIle = ile.No, InvAccountId = M.Inventory(item, toLoc).Id, SourceCode = reg.SourceCode,
                        LotNo = l.NewLotNo ?? l.LotNo, SerialNo = l.NewSerialNo ?? l.SerialNo, Expiry = l.NewExpiry ?? l.Expiry, VariantCode = l.VariantCode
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
                case GlKind.ReturnShipment:
                    ReturnShipmentEntry(d, l, item, contact!, ile);
                    break;
                case GlKind.Assembly:
                    // Consumption (negative) and output (positive), both against the inventory adjustment account (BC);
                    // the output's cost is the consumption's (Assembly.cs), worked out by the replay.
                    ile.Qty = l.Qty;
                    ile.OffsetAccountId = M.InvAdj(item).Id;
                    ile.AsmOutput = l.Qty > 0;
                    // A reserved component (Reservations.cs): the consumption takes the reserved entry (FIFO: its cost layer).
                    if (l.Qty < 0 && l.ApplToIleNo != 0) ile.ApplyFromIle = l.ApplToIleNo;
                    break;
                case GlKind.Adjustment:
                    ile.Qty = l.Qty;
                    ile.OffsetAccountId = M.InvAdj(item).Id;
                    if (ol != null) ile.ApplyFromIle = ol.IleNo;
                    else if (l.ApplToIleNo != 0) ile.ApplyFromIle = l.ApplToIleNo;
                    // An item journal's positive adjustment comes in at its unit amount (BC: Unit Amount → Cost Amount).
                    if (l.Qty > 0 && ile.ApplyFromIle == 0 && l.UnitCost is decimal uc) ile.FixedAmount = Money.Round(l.PriceQty * uc);
                    // A standard cost item comes in at its standard cost, whatever the unit amount (BC: no variance on adjustments).
                    if (l.Qty > 0 && ile.ApplyFromIle == 0 && IsStandard(item)) ile.FixedAmount = StdValue(item, l.Qty);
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
        // Bins (Warehouse.cs): warehouse entries at bin-mandatory locations; reserved stock is not free (Reservations.cs).
        PostWhse(d, newIles);
        CheckReservedStock(d, newIles);
        var exp = Replay(newIles.Select(e => e.ItemId).Distinct());
        // Transfers: the G/L lines of both legs are netted per account and item (BC's posting buffer), so a move between
        // locations on the same inventory account (or a reclassification of lot / serial) posts no G/L entries.
        var transferGl = new List<(int Acc, Item Item, Ile Ile, GlLine? Line, decimal Amount, ValueEntry Ve)>();
        foreach (var ile in newIles)
        {
            if (ile.FromReceipt) { PostReceiptValue(d, ile); continue; }
            var first = true;
            var parts = ile.FixedAmount is decimal f
                ? [(ile.InvAccountId, f)]
                : exp.Where(kv => kv.Key.Ile == ile.No).Select(kv => (kv.Key.Acc, kv.Value)).ToList();
            if (ile.FromShipment) { PostReturnShipmentValue(d, ile, parts); continue; }
            foreach (var (acc, amount) in parts)
            {
                var item = M.ItemById(ile.ItemId)!;
                // 自动成本过账 off: a purchase invoice's inventory cost is posted later against 直接成本应用科目 (InventoryPosting.cs).
                var dca = d.Kind == GlKind.PurchaseInvoice ? DeferredDca(d, item) : null;
                var offset = dca?.Id ?? (d.Kind == GlKind.PurchaseInvoice || d.Kind.IsTransfer() ? 0 : ile.OffsetAccountId);
                var ve = AddValue(d, ile, d.Date, acc, offset, amount, false);
                // Shipped / received and invoiced at once: the first value entry carries the quantity, invoiced in full.
                if (first) { ve.IleQty = ile.Qty; ve.InvoicedQty = ile.Qty; first = false; }
                var line = d.Lines.FirstOrDefault(x => x.IleNo == ile.No);
                if (d.Kind.IsTransfer())
                {
                    transferGl.Add((acc, item, ile, line ?? d.Lines.FirstOrDefault(x => x.IleNo == ile.ApplyFromIle), amount, ve));
                    continue;
                }
                Gl(d, d.Date, new Cell(acc, InvSource(item, ile, acc)), amount, $"{item.Name} 存货", ile.LocationId, item.Id, line);
                if (dca != null) DeferredPurchase(d, item, dca, amount, ile.LocationId, line);
                else if (offset != 0) Gl(d, d.Date, new Cell(offset, OffsetSource(d, ile)), -amount, $"{item.Name} {d.Kind switch { GlKind.Adjustment => "调整", GlKind.Assembly => "组装", _ => "成本" }}", ile.LocationId, item.Id, line);
                // Standard cost: the invoiced amount is the direct cost; the difference to standard is a variance entry.
                if (d.Kind == GlKind.PurchaseInvoice && IsStandard(item)) PostVariance(d, ile, item, StdValue(item, ile.Qty) - amount, line);
                // An assembled standard cost item: the output is at standard; the difference to the consumption is material variance.
                if (ile.AsmOutput && IsStandard(item)) PostMaterialVariance(d, ile, item, StdValue(item, ile.Qty) - amount, line);
            }
        }
        foreach (var g in transferGl.GroupBy(x => (x.Acc, x.Item.Id)))
        {
            var (acc, item, ile, line, _, _) = g.First();
            if (DeferCost)
            {
                // Waiting for 过账存货成本到总账: each leg on its own value entry; the batch nets the document's legs again per account.
                foreach (var x in g) { CostOf(x.Ve); _costGroup = d.No; Gl(d, d.Date, new Cell(acc, InvSource(item, ile, acc)), x.Amount, $"{item.Name} 存货", ile.LocationId, item.Id, line); }
                continue;
            }
            _cost = g.Select(x => x.Ve).ToArray();
            Gl(d, d.Date, new Cell(acc, InvSource(item, ile, acc)), g.Sum(x => x.Amount), $"{item.Name} 存货", ile.LocationId, item.Id, line);
        }
        NoCost();
        foreach (var (l, actual) in invoiced) InvoiceReceipt(d, l, actual);
        foreach (var l in returned) InvoiceReturnShipment(d, l);
        // Charge lines assigned to this document's own item lines (-n = line n): their entries exist now.
        foreach (var a in charges.SelectMany(c => c.Line.Assign).Where(a => a.IleNo < 0)) a.IleNo = d.Lines[-a.IleNo - 1].IleNo;
        foreach (var (l, ch, total) in charges) AssignCharge(d, contact!, l, ch, total);
        // A vendor return at a cost different from its price: the difference goes to COGS so the entry balances.
        if (d.Kind == GlKind.PurchaseCreditMemo && (newIles.Count > 0 || returned.Count > 0))
        {
            NoCost();
            var diff = Entries.Where(e => e.RegisterNo == reg.No).Sum(e => e.Debit - e.Credit);
            var offset = newIles.Count > 0 ? newIles[0].OffsetAccountId : Iles[returned[0].ShipmentIleNo - 1].OffsetAccountId;
            if (diff != 0) Gl(d, d.Date, new Cell(offset, "差额"), -diff, "退货成本差额");
        }
        NoCost();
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
        // In the additional reporting currency a document in that currency takes its own amount (BC: the source currency amount).
        if (Arc != null && d.Currency == Arc && gross != 0) _acyNext = grossF;
        Gl(d, d.Date, control, gross, sale ? "应收" : "应付");
        var side = sale ? CvSide.Customer : CvSide.Vendor;
        var type = d.Kind is GlKind.SalesInvoice or GlKind.PurchaseInvoice ? CvDocType.Invoice : CvDocType.CreditMemo;
        var (due, discDate, pct) = d.DueDate != null || d.PmtDiscDate != null ? (d.DueDate ?? d.Date, d.PmtDiscDate, d.PmtDiscPct) : DueDates(contact, d.Date, type);
        if (type == CvDocType.Invoice) { d.DueDate = due; d.PmtDiscDate = discDate; d.PmtDiscPct = pct; }
        // BC: the entry's description is the document's 过账说明 (Posting Description).
        var e = NewCv(side, d, contact, type, grossF, gross, control, d.PostingDescription is { Length: > 0 } pd ? pd : $"{d.Kind.Text()} {d.No}", due, discDate, pct);
        if (orig != null && type == CvDocType.CreditMemo
            && CvEntries.FirstOrDefault(x => x.Side == side && x.DocId == orig.Id && x.DocNo == orig.No && x.Open) is { } inv && e.Remaining != 0)
            ApplySet(d, e, [new ApplyTarget(inv)], d.Date, NextApplicationNo());
    }

    void PostNonStock(GlDoc d, GlLine l, Item item, Contact? contact, GlLine? ol, GlDoc? orig, VatSetup? tax, TaxCalc? calc, decimal net, ref decimal gross)
    {
        var what = item.Type.Text();
        // 全额税: the whole line amount is VAT, nothing goes to purchases / revenue.
        var full = calc?.FullVat == true;
        switch (d.Kind)
        {
            case GlKind.PurchaseInvoice:
            {
                var (vat, nd) = PostLineVat(d, l, item, tax, calc, full ? 0 : M.Purchase(item, contact).Id);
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
                var (vat, _) = PostLineVat(d, l, item, tax, calc, l.SalesAccountId);
                gross += net + vat;
                break;
            }
            case GlKind.SalesCreditMemo:
            {
                l.SalesAccountId = ol!.SalesAccountId; l.SalesSource = ol.SalesSource + $"（原 {orig!.No}）";
                if (!full) Gl(d, d.Date, new Cell(l.SalesAccountId, l.SalesSource), net, $"{item.Name} 冲收入", 0, item.Id, l);
                var (vat, _) = PostLineVat(d, l, item, tax, calc, l.SalesAccountId);
                gross -= net + vat;
                break;
            }
            case GlKind.PurchaseCreditMemo:
            {
                var (vat, nd) = PostLineVat(d, l, item, tax, calc, full ? 0 : M.Purchase(item, contact).Id);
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
            SourceCode = _reg.SourceCode, VariantCode = ile.VariantCode
        };
        Values.Add(v);
        CostOf(v);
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
        GlKind.Assembly => "② 存货调整科目（组装）",
        _ => "② 成本科目"
    };

    // ---------- cost ----------
    class Pool { public int Acc; public decimal Qty; public decimal Value; }

    /// What every item ledger entry's cost should be, per inventory account, replaying by posting date.
    /// Cost: moving average within each account's pool; outbound drains the oldest account's pool first,
    /// so stock received into an old account is relieved from that account.
    /// FIFO items: see ReplayFifo; apps, when given, collects their item applications.
    /// 重估 (Revaluation.cs): a revaluation value entry is put in at its date (after the entries that existed when it was posted):
    /// it adds to the pool / layer / lot of the entry it revalues, so later outbounds take the revalued cost; earlier ones keep theirs.
    /// asOf: only entries up to that date; states, when given, gets each item's open pools / layers / lots at the end (计算存货价值).
    public Dictionary<(int Ile, int Acc), decimal> Replay(IEnumerable<int>? itemIds = null, List<ItemApplication>? apps = null,
        DateTime? asOf = null, Dictionary<int, CostState>? states = null)
    {
        var exp = new Dictionary<(int Ile, int Acc), decimal>();
        var totals = new Dictionary<int, decimal>();
        decimal Total(int no) => totals.GetValueOrDefault(no);
        void Add(int no, int acc, decimal v)
        {
            exp[(no, acc)] = exp.GetValueOrDefault((no, acc)) + v;
            totals[no] = totals.GetValueOrDefault(no) + v;
        }
        // A revaluation is what the entry should hold, but not part of its own cost (a correction applied from it takes that).
        void AddExp(int no, int acc, decimal v) => exp[(no, acc)] = exp.GetValueOrDefault((no, acc)) + v;
        var revals = Revaluations();
        bool Get(int no, out Ile e) { e = no >= 1 && no <= Iles.Count ? Iles[no - 1] : null!; return e != null; }
        GetIle getIle = Get;
        // An inbound purchase costs what was posted to it directly: the invoice, or the receipt's expected cost and its invoice,
        // plus item charges assigned to it later (BC: direct cost value entries; Adjust Cost carries them to what was sold).
        var direct = DirectCosts();
        decimal Fixed(Ile e, decimal f) => e.AsmOutput ? AsmOutputCost(e, direct, Total) : direct.TryGetValue(e.No, out var posted) ? posted : f;
        // Assembly (Assembly.cs): components before the items assembled from them; components not asked for are replayed but not returned.
        var order = ReplayOrder(itemIds, out var extra);

        // 变体 (PurchPricing.cs): each variant of an item is a cost unit of its own; an item without variants is one unit, as before.
        foreach (var (id, unit) in order.SelectMany(id => VariantUnits((IEnumerable<Ile>?)_byItem.GetValueOrDefault(id) ?? []).Select(u => (id, u))))
        {
            IEnumerable<Ile> g = unit;
            if (asOf is { } cut) g = g.Where(e => e.Date <= cut);
            var rq = new RevalQueue(RevalsOfUnit(revals.GetValueOrDefault(id), unit), asOf);
            var st = states == null ? null : states.TryGetValue(id, out var st0) ? st0 : states[id] = new CostState();
            if (M.ItemById(id) is { Costing: CostingMethod.Specific }) { ReplaySpecific(g, Add, AddExp, Total, getIle, Fixed, rq, st); continue; }
            if (M.ItemById(id) is { Costing: CostingMethod.Fifo }) { ReplayFifo(g, Add, AddExp, Total, getIle, Fixed, extra?.Contains(id) == true ? null : apps, rq, st); continue; }
            // Average and standard cost: a pool per inventory account (a standard cost item's inbound entries are all at standard).
            var pools = new List<Pool>();
            decimal lastUnit = 0;
            Pool P(int acc)
            {
                var p = pools.FirstOrDefault(x => x.Acc == acc);
                if (p == null) pools.Add(p = new Pool { Acc = acc });
                return p;
            }
            void Revalue(ValueEntry v)
            {
                var p = P(v.InvAccountId);
                if (p.Qty <= 0) return;   // nothing left to revalue: Adjust Cost takes it back to the entry's offset
                p.Value += v.Amount;
                AddExp(v.IleNo, v.InvAccountId, v.Amount);
            }
            foreach (var e in g)
            {
                foreach (var v in rq.Before(e)) Revalue(v);
                var tq = pools.Sum(p => p.Qty);
                var avg = tq > 0 ? pools.Sum(p => p.Value) / tq : lastUnit;
                if (e.Qty > 0)
                {
                    decimal amount;
                    if (e.FixedAmount is decimal f || e.AsmOutput) amount = Fixed(e, e.FixedAmount ?? 0);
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
            foreach (var v in rq.Before(null)) Revalue(v);
            if (st != null) foreach (var p in pools) st.Pools[p.Acc] = st.Pools.TryGetValue(p.Acc, out var had) ? (had.Qty + p.Qty, had.Value + p.Value) : (p.Qty, p.Value);
        }
        if (extra != null)
            foreach (var k in exp.Keys.Where(k => extra.Contains(Iles[k.Ile - 1].ItemId)).ToList()) exp.Remove(k);
        return exp;
    }

    /// 个别计价: every lot / serial is its own cost bucket; outbound takes the cost of the same lot / serial.
    static void ReplaySpecific(IEnumerable<Ile> g, Action<int, int, decimal> add, Action<int, int, decimal> addExp, Func<int, decimal> total,
        GetIle get, Func<Ile, decimal, decimal> fixedOf, RevalQueue rq, CostState? st)
    {
        var buckets = new Dictionary<string, (decimal Qty, decimal Value, int Acc)>();
        void Revalue(ValueEntry v)
        {
            if (!get(v.IleNo, out var ie)) return;
            var k = ie.SerialNo ?? ie.LotNo ?? "";
            if (!buckets.TryGetValue(k, out var bk) || bk.Qty <= 0) return;
            buckets[k] = (bk.Qty, bk.Value + v.Amount, bk.Acc);
            addExp(v.IleNo, v.InvAccountId, v.Amount);
        }
        foreach (var e in g)
        {
            foreach (var v in rq.Before(e)) Revalue(v);
            var key = e.SerialNo ?? e.LotNo ?? "";
            (decimal Qty, decimal Value, int Acc) b = buckets.GetValueOrDefault(key, (0m, 0m, e.InvAccountId));
            if (e.Qty > 0)
            {
                var amount = (e.FixedAmount is decimal || e.AsmOutput ? fixedOf(e, e.FixedAmount ?? 0) : (decimal?)null)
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
        foreach (var v in rq.Before(null)) Revalue(v);
        if (st != null) foreach (var (k, b) in buckets) st.Buckets[k] = b;
    }

    /// A FIFO cost layer: what is left of one inbound item ledger entry at its location (and lot / serial). A transfer receipt
    /// gets one layer per layer its shipment took, so the original costs travel with the goods. Qty below zero: an outbound
    /// that found no stock, waiting for the next inbound at that location.
    sealed class Layer
    {
        public int Ile, Acc, Loc;
        public string? Lot, Serial;
        public decimal Qty, Value;
        public bool Transfer;
    }

    /// 先进先出 (FIFO), as BC's item application entries. Every inbound entry is a cost layer at its location: its direct cost
    /// (invoice, or the receipt's expected cost then its invoice, plus item charges), or for a correction the cost of the entry it
    /// is applied from. An outbound takes the oldest open layers at its location (and lot / serial) by posting date, then entry
    /// no., each at that layer's unit cost; a layer taken in full gives up all its value, so nothing is left behind by rounding.
    /// An outbound with an applies-from entry (return to vendor, reversed adjustment) takes that entry's layer first.
    /// The replay runs again on every posting and Adjust Cost, so a later cost change of an inbound reaches whatever took it.
    /// No stock: the outbound is costed at the last known unit cost (open layers' average, as the average path) and waits;
    /// the next inbound at that location is applied to it and the outbound takes that inbound's cost (BC: Adjust Cost revalues
    /// it). A transfer shipped with no stock keeps what it carried to its receipt; the difference stays in the inbound's layer.
    static void ReplayFifo(IEnumerable<Ile> g, Action<int, int, decimal> add, Action<int, int, decimal> addExp, Func<int, decimal> total, GetIle get,
        Func<Ile, decimal, decimal> fixedOf, List<ItemApplication>? apps, RevalQueue rq, CostState? st)
    {
        var layers = new List<Layer>();
        // Transfer shipments: the quantity and cost each layer gave, for the receipt that follows.
        var shipped = new Dictionary<int, List<(decimal Qty, decimal Cost)>>();
        decimal lastUnit = 0;

        static List<(Layer L, decimal Qty, decimal Cost)> Take(IEnumerable<Layer> from, decimal qty)
        {
            var parts = new List<(Layer, decimal, decimal)>();
            foreach (var l in from)
            {
                if (qty == 0) break;
                if (l.Qty <= 0) continue;
                var take = Math.Min(qty, l.Qty);
                var cost = take == l.Qty ? l.Value : Money.Round(take * l.Value / l.Qty);
                l.Qty -= take; l.Value -= cost; qty -= take;
                parts.Add((l, take, cost));
            }
            return parts;
        }

        // A revaluation changes the value of what is left of the entry's layer(s), so its unit cost; spread by quantity.
        void Revalue(ValueEntry v)
        {
            var mine = layers.Where(l => l.Ile == v.IleNo && l.Qty > 0).ToList();
            if (mine.Count == 0) return;   // the layer is gone: Adjust Cost takes it back to the entry's offset
            var q = mine.Sum(l => l.Qty);
            var left = v.Amount;
            for (var i = 0; i < mine.Count; i++)
            {
                var part = i == mine.Count - 1 ? left : Money.Round(v.Amount * mine[i].Qty / q);
                mine[i].Value += part; left -= part;
            }
            addExp(v.IleNo, v.InvAccountId, v.Amount);
        }

        foreach (var e in g)
        {
            foreach (var v in rq.Before(e)) Revalue(v);
            decimal oq = 0, ov = 0;
            foreach (var l in layers) if (l.Qty > 0) { oq += l.Qty; ov += l.Value; }
            var avg = oq > 0 ? ov / oq : lastUnit;
            if (e.Qty > 0)
            {
                var mine = new List<Layer>();
                void New(decimal q, decimal v)
                {
                    var l = new Layer { Ile = e.No, Acc = e.InvAccountId, Loc = e.LocationId, Lot = e.LotNo, Serial = e.SerialNo, Qty = q, Value = v };
                    layers.Add(l); mine.Add(l);
                    add(e.No, l.Acc, v);
                }
                if (e.FixedAmount is decimal || e.AsmOutput) New(e.Qty, fixedOf(e, e.FixedAmount ?? 0));
                else if (e.ApplyFromIle != 0 && get(e.ApplyFromIle, out var from) && from.Qty != 0)
                {
                    if (from.DocId == e.DocId && from.Qty == -e.Qty && shipped.TryGetValue(from.No, out var took))
                        foreach (var (q, c) in took) New(q, c);
                    else New(e.Qty, Money.Round(e.Qty * total(from.No) / from.Qty));
                }
                else New(e.Qty, Money.Round(e.Qty * avg));

                // Outbounds still waiting for stock at this location are applied to this inbound, oldest first.
                foreach (var n in layers.Where(n => n.Qty < 0 && n.Loc == e.LocationId
                             && (n.Lot == null || n.Lot == e.LotNo) && (n.Serial == null || n.Serial == e.SerialNo)).ToList())
                {
                    var avail = mine.Sum(l => l.Qty);
                    if (avail <= 0) break;
                    var fill = Math.Min(avail, -n.Qty);
                    var prov = fill == -n.Qty ? -n.Value : Money.Round(fill * n.Value / n.Qty);
                    n.Qty += fill; n.Value += prov;
                    var parts = Take(mine, fill);
                    foreach (var p in parts) apps?.Add(new(n.Ile, p.L.Ile, p.Qty));
                    if (!n.Transfer)
                    {
                        add(n.Ile, n.Acc, prov);
                        foreach (var p in parts) add(n.Ile, p.L.Acc, -p.Cost);
                    }
                    else
                    {
                        var diff = parts.Sum(p => p.Cost) - prov;
                        if (mine.FirstOrDefault(l => l.Qty > 0) is { } keep) keep.Value += diff;
                        else add(e.No, mine[0].Acc, -diff);   // nothing left of this inbound: the residual goes to its offset, as the average path
                    }
                }
            }
            else if (e.Qty < 0)
            {
                var qty = -e.Qty;
                var parts = new List<(Layer L, decimal Qty, decimal Cost)>();
                if (e.ApplyFromIle != 0 && get(e.ApplyFromIle, out var inb) && inb.Qty > 0)
                    parts.AddRange(Take(layers.Where(l => l.Ile == inb.No), qty));
                qty -= parts.Sum(p => p.Qty);
                parts.AddRange(Take(layers.Where(l => l.Loc == e.LocationId
                    && (e.LotNo == null || l.Lot == e.LotNo) && (e.SerialNo == null || l.Serial == e.SerialNo)), qty));
                qty = -e.Qty - parts.Sum(p => p.Qty);
                foreach (var p in parts) { add(e.No, p.L.Acc, -p.Cost); apps?.Add(new(e.No, p.L.Ile, p.Qty)); }
                var took = parts.Select(p => (p.Qty, p.Cost)).ToList();
                if (qty > 0)
                {
                    var cost = Money.Round(qty * avg);
                    layers.Add(new Layer
                    {
                        Ile = e.No, Acc = e.InvAccountId, Loc = e.LocationId, Lot = e.LotNo, Serial = e.SerialNo,
                        Qty = -qty, Value = -cost, Transfer = e.OffsetAccountId == 0
                    });
                    add(e.No, e.InvAccountId, -cost);
                    took.Add((qty, cost));
                }
                if (e.OffsetAccountId == 0) shipped[e.No] = took;
            }
            layers.RemoveAll(l => l.Qty == 0 && l.Value == 0);
            oq = 0; ov = 0;
            foreach (var l in layers) if (l.Qty > 0) { oq += l.Qty; ov += l.Value; }
            if (oq > 0) lastUnit = ov / oq;
        }
        foreach (var v in rq.Before(null)) Revalue(v);
        if (st != null) st.Layers.AddRange(layers.Where(l => l.Qty > 0).Select(l => (l.Ile, l.Acc, l.Qty, l.Value)));
    }

    /// 商品应用分录 (Item Application Entries) of a FIFO item, from the cost replay: which outbound entry took how much of which
    /// inbound entry. Not stored: worked out again each time, like the costs.
    public List<ItemApplication> ItemApplications(int itemId)
    {
        var apps = new List<ItemApplication>();
        Replay([itemId], apps);
        // A transfer receipt's layers are one inbound entry: one row per outbound / inbound pair.
        return apps.GroupBy(a => (a.OutboundEntryNo, a.InboundEntryNo))
            .Select(g => new ItemApplication(g.Key.OutboundEntryNo, g.Key.InboundEntryNo, g.Sum(a => a.Qty))).ToList();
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
        var asm = AsmVariancePending(items);
        if (pending.Count == 0 && asm.Count == 0) return 0;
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
        foreach (var a in asm) AdjustAsmVariance(pseudo, a);
        Close();
        return pending.Count + asm.Count * 2;
    }

    // ---------- corrections ----------
    /// Credit memo for an invoice, or reversal of a journal / adjustment, as a new document copying the lines.
    public GlDoc Correction(GlDoc orig, DateTime date)
    {
        if (orig.Kind == GlKind.PurchaseReceipt) throw new ArgumentException("收货单不整张冲销：在已过账采购收货的行上用「撤销收货」（Undo Receipt，PurchTracking.cs）");
        if (orig.Kind == GlKind.ReturnShipment) throw new ArgumentException("退货发货单不整张冲销：在已过账退货发货的行上用「撤销退货发货」（Undo Return Shipment，PurchTracking.cs）");
        if (orig.Kind == GlKind.Assembly) throw new ArgumentException("本原型不做撤销组装（Undo Assembly）：用商品日记账调整");
        if (orig.Kind is GlKind.TransferShipment or GlKind.TransferReceipt) throw new ArgumentException("本原型不做撤销调拨发货 / 收货：另开一张反向的调拨单");
        if (orig.Lines.Any(l => l.ChargeNo != null || l.ReceiptIleNo != 0)) throw new ArgumentException("本原型不给带附加费行或收货行的发票开贷项");
        if (orig.PrepaymentOrderNo != null) throw new ArgumentException($"{orig.No} 是订单 {orig.PrepaymentOrderNo} 的预付款单据：请在订单上用「过账预付款贷项通知单」（BC：Post Prepayment Credit Memo）");
        var kind = orig.Kind switch
        {
            GlKind.SalesInvoice => GlKind.SalesCreditMemo,
            GlKind.PurchaseInvoice => GlKind.PurchaseCreditMemo,
            _ => orig.Kind
        };
        var d = NewDoc(kind, date);
        d.ContactId = orig.ContactId; d.BuyFromId = orig.BuyFromId; d.LocationId = orig.LocationId; d.AppliesToDocId = orig.Id;
        d.Currency = orig.Currency; d.Rate = orig.Rate;
        if (orig.Kind == GlKind.Transfer) { d.LocationId = orig.ToLocationId; d.ToLocationId = orig.LocationId; }
        d.Lines = orig.Lines.Select((l, i) => new GlLine
        {
            ItemId = l.ItemId, Qty = kind == GlKind.Adjustment ? -l.Qty : l.Qty, Price = l.Price, TaxCodeId = l.TaxCodeId,
            AccountId = l.AccountId, Debit = l.Credit, Credit = l.Debit, Memo = "冲销 " + orig.No, OrigLine = i,
            LotNo = l.LotNo, SerialNo = l.SerialNo, Expiry = l.Expiry,
            // Bins: back into the bin it came from (a transfer / reclassification reversed: from its inbound bin to its outbound bin).
            BinCode = orig.Kind == GlKind.Transfer ? l.NewBinCode : l.BinCode, NewBinCode = orig.Kind == GlKind.Transfer ? l.BinCode : null,
            Uom = l.Uom, QtyPerUom = l.QtyPerUom, UomQty = l.UomQty is decimal u && kind == GlKind.Adjustment ? -u : l.UomQty,
            VariantCode = l.VariantCode, ItemRefNo = l.ItemRefNo, InvDiscAmount = l.InvDiscAmount, DirectUnitCost = l.DirectUnitCost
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

    /// Switch to another company: the open one is saved, the other is loaded from its file, or created from its starter data.
    public void OpenCompany(string code)
    {
        var def = Demo.Companies.Find(code);
        if (def.Code == M.Company.Code && def.Code == GlStore.Current) return;
        GlStore.Save(this);
        GlStore.Current = def.Code;
        if (!GlStore.TryLoad(this)) Reset(false);
        GlStore.Save(this);
    }

    /// Back to the open company's starter book (Demo/DemoBook.cs for the default company, Demo/*Book.cs for the others),
    /// or to its basic setup only (chart of accounts; setup tables empty).
    public void Reset(bool empty)
    {
        var def = Demo.Companies.Find(GlStore.Current);
        M = def.Basic();
        M.Company = def.Info();
        Money.Decimals = M.Company.AmountDecimals;
        Docs.Clear(); Entries.Clear(); Registers.Clear(); Iles.Clear(); Values.Clear(); GlItemRelations.Clear(); CostQueue.Clear();
        _seq.Clear(); _byItem.Clear(); _lastTxn = 0; _version++;
        Batches.Clear(); PostedJournals.Clear(); Views.Clear(); Analyses.Clear();
        VatEntries.Clear(); VatPeriods.Clear(); VatReturns.Clear(); WhtEntries.Clear();
        CvEntries.Clear(); DtlEntries.Clear(); BankEntries.Clear(); BankRecs.Clear(); Reminders.Clear(); FinChargeMemos.Clear(); ExchAdjRegisters.Clear();
        _dtlIdx = null; _undo.Clear();
        PurchDrafts.Clear(); PurchSeq.Clear();
        ItemJnlBatches.Clear(); TransferOrders.Clear(); InvSeq.Clear(); RevalBatches.Clear(); AssemblyOrders.Clear(); Whse = new();
        ResetFeatures();
        _id = 1;
        AllowFrom = def.AllowFrom;
        AllowTo = def.AllowTo;
        if (!empty) def.Seed(this);
        // New CN demo books: number series for serials / lots and a serial-tracked imported car (PurchTracking.cs).
        if (!empty) SeedTrackingDemo(this);
        M.EnsureUoms();
        StandardCostSetup.Ensure(this);
    }

}

/// 商品应用分录 (Item Application Entry): an outbound item ledger entry took Qty of an inbound one (FIFO items).
public record ItemApplication(int OutboundEntryNo, int InboundEntryNo, decimal Qty);
