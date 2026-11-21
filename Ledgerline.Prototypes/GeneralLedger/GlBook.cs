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
        // Persisted book if there is one, otherwise the company's starter book (which is then saved).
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

    // ---------- corrections ----------
    /// Credit memo for an invoice, or reversal of a journal / adjustment, as a new document copying the lines.
    public GlDoc Correction(GlDoc orig, DateTime date)
    {
        if (orig.Kind == GlKind.PurchaseReceipt) throw new ArgumentException("收货单不整张冲销：在已过账采购收货的行上用「撤销收货」（Undo Receipt，PurchTracking.cs）");
        if (orig.Kind == GlKind.SalesShipment) throw new ArgumentException("销售发货单不整张冲销：在已过账销售发货的行上用「撤销发货」（Undo Shipment，SalesReturns.cs），或用销售退货订单把货收回");
        if (orig.Kind == GlKind.SalesReturnReceipt) throw new ArgumentException("退货收货单不整张冲销：在已过账退货收货的行上用「撤销退货收货」（Undo Return Receipt，SalesReturns.cs）");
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

    // ---------- companies ----------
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

    /// Back to the open company's starter book (master data and setup from Demo/*, no business data),
    /// or to its basic setup only (chart of accounts; setup tables empty).
    public void Reset(bool empty)
    {
        var def = Demo.Companies.Find(GlStore.Current);
        M = def.Basic();
        M.Company = def.Info();
        Money.Decimals = M.Company.AmountDecimals;
        Docs.Clear(); Entries.Clear(); Registers.Clear(); Iles.Clear(); Values.Clear(); GlItemRelations.Clear(); CostQueue.Clear();
        _seq.Clear(); _byItem.Clear(); _lastTxn = 0; _version++;
        Batches.Clear(); PostedJournals.Clear();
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
        // An empty book still gets the starter financial reports (利润表 and the IFRS statement), as company setup writes them.
        else FinReports.Seed(this);
        // New books only (a saved book is loaded as it was saved): every item has its base unit as a unit of measure,
        // and 计量单位 the codes in use; the purchase variance account on the inventory posting setup.
        M.EnsureUoms();
        StandardCostSetup.Ensure(this);
    }
}

/// 商品应用分录 (Item Application Entry): an outbound item ledger entry took Qty of an inbound one (FIFO items).
public record ItemApplication(int OutboundEntryNo, int InboundEntryNo, decimal Qty);
