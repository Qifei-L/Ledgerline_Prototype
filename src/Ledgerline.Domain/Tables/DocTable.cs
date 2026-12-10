using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Tables;

/// 带单号（No，字符串）的单据 / 草稿表：按单号、按已过账凭证号、更正单、编号。
public interface IDocTable<T> : IRowTable<T> where T : class
{
    /// 按单号取一行；没有返回 null。
    T? ByNo(string no, bool ignoreCase = false);
    bool HasNo(string no);
    /// 有这个单号并且已不是未过账状态。
    bool HasNoNotOpen(string no);
    /// 有这个单号并且已经产生过凭证。
    bool HasNoWithPosting(string no);
    /// 过账后生成的凭证号对应的单据（第一条）。
    T? ByPostedDocNo(string docNo, bool ignoreCase = false);
    IReadOnlyList<T> OfPostedDocNo(string docNo);
    bool HasPostedDocNo(string docNo);
    /// 更正单（CorrectsDocNo 不为空）。
    IReadOnlyList<T> Corrections();
    /// 下一个草稿序号：「前缀-序号」里最大序号 + 1（数据库实现：max + 1，在账簿锁内）。
    int NextSeq(string prefix, bool ignoreCase = false);
}

public abstract class MemDocTable<T>(Func<T, string> no, Func<T, bool> isOpen, Func<T, IEnumerable<string>>? postedNos, Func<T, string?>? corrects)
    : MemRowTable<T>, IDocTable<T> where T : class
{
    static StringComparison Cmp(bool ic) => ic ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    public T? ByNo(string n, bool ignoreCase = false) => Rows.FirstOrDefault(x => no(x).Equals(n, Cmp(ignoreCase)));
    public bool HasNo(string n) => Rows.Any(x => no(x) == n);
    public bool HasNoWithPosting(string n) => Rows.Any(x => no(x) == n && postedNos!(x).Any());
    public bool HasNoNotOpen(string n) => Rows.Any(x => no(x) == n && !isOpen(x));
    public T? ByPostedDocNo(string docNo, bool ignoreCase = false) =>
        Rows.FirstOrDefault(x => postedNos!(x).Any(p => p.Equals(docNo, Cmp(ignoreCase))));
    public IReadOnlyList<T> OfPostedDocNo(string docNo) => Rows.Where(x => postedNos!(x).Contains(docNo)).ToList();
    public bool HasPostedDocNo(string docNo) => Rows.Any(x => postedNos!(x).Contains(docNo));
    public IReadOnlyList<T> Corrections() => Rows.Where(x => corrects!(x) != null).ToList();
    public int NextSeq(string prefix, bool ignoreCase = false) => NextSeqCore(no, prefix, ignoreCase);
}

public interface IVoucherTable : IDocTable<VoucherDoc> { }
public sealed class MemVoucherTable() : MemDocTable<VoucherDoc>(x => x.No, x => x.Status == VoucherStatus.Open, x => [x.PostedDocNo], x => x.CorrectsDocNo), IVoucherTable { }

public interface IPaymentDocTable : IDocTable<PaymentDoc> { }
public sealed class MemPaymentDocTable() : MemDocTable<PaymentDoc>(x => x.No, x => x.Status == BankDocStatus.Open, x => [x.PostedDocNo], x => x.CorrectsDocNo), IPaymentDocTable { }

public interface ITransferDocTable : IDocTable<BankTransferDoc> { }
public sealed class MemTransferDocTable() : MemDocTable<BankTransferDoc>(x => x.No, x => x.Status == BankDocStatus.Open, x => [x.PostedDocNo], x => x.CorrectsDocNo), ITransferDocTable { }

public interface IInvDocTable : IDocTable<InvDoc> { }
public sealed class MemInvDocTable() : MemDocTable<InvDoc>(x => x.No, x => x.Status == InvDocStatus.Open, x => [x.PostedDocNo], x => x.CorrectsDocNo), IInvDocTable { }

public interface IPhysCountTable : IDocTable<PhysCount> { }
public sealed class MemPhysCountTable() : MemDocTable<PhysCount>(x => x.No, x => x.Status == PhysCountStatus.Open, x => [x.PostedDocNo], null), IPhysCountTable { }

public interface IRevalDraftTable : IDocTable<RevalDraft> { }
public sealed class MemRevalDraftTable() : MemDocTable<RevalDraft>(x => x.No, x => x.Status == RevalDraftStatus.Open, x => x.PostedDocNos, null), IRevalDraftTable { }

public interface IInvoiceDraftTable : IDocTable<InvoiceDraft>
{
    /// 某方向、未过账的发票草稿。
    IReadOnlyList<InvoiceDraft> OpenOfSide(OrderSide side);
}
public sealed class MemInvoiceDraftTable() : MemDocTable<InvoiceDraft>(x => x.No, x => x.Status == InvoiceDraftStatus.Open, x => [x.PostedDocNo], x => x.CorrectsDocNo), IInvoiceDraftTable
{
    public IReadOnlyList<InvoiceDraft> OpenOfSide(OrderSide side) => Rows.Where(x => x.Status == InvoiceDraftStatus.Open && x.Side == side).ToList();
}

public interface INoteDraftTable : IDocTable<NoteDraft> { }
public sealed class MemNoteDraftTable() : MemDocTable<NoteDraft>(x => x.No, x => x.Status == NoteStatus.Draft, x => [x.PostedDocNo], x => x.CorrectsDocNo), INoteDraftTable { }

public interface IApplicationDocTable : IDocTable<ApplicationDoc>
{
    IReadOnlyList<ApplicationDoc> OfSide(CvSide side);
    /// 某一方某次核销号对应的、已过账的核销单（第一条）。
    ApplicationDoc? PostedOfApplication(CvSide side, int applicationNo);
}
public sealed class MemApplicationDocTable() : MemDocTable<ApplicationDoc>(x => x.No, x => x.Status == ApplicationDocStatus.Open, null, x => x.CorrectsDocNo), IApplicationDocTable
{
    public IReadOnlyList<ApplicationDoc> OfSide(CvSide side) => Rows.Where(d => d.Side == side).ToList();
    public ApplicationDoc? PostedOfApplication(CvSide side, int applicationNo) =>
        Rows.FirstOrDefault(x => x.Side == side && x.ApplicationNo == applicationNo && x.Status != ApplicationDocStatus.Open);
}

public interface ITransferOrderTable : IDocTable<TransferDoc>
{
    /// 发货凭证号为 docNo 且收货凭证号不是它的调拨单。
    TransferDoc? ShippedBy(string docNo);
    /// 收货凭证号为 docNo 且发货凭证号不是它的调拨单。
    TransferDoc? ReceivedBy(string docNo);
    TransferDoc? ByShipDocNo(string docNo);
    bool AnyShipDocNo(string docNo);
    /// 发货或收货凭证号为 docNo 的调拨单。
    IReadOnlyList<TransferDoc> OfShipOrReceiveDocNo(string docNo);
    bool AnyOpenAtLocation(int locationId);
    bool AnyShipped();
}
public sealed class MemTransferOrderTable() : MemDocTable<TransferDoc>(x => x.No, x => x.Status == TransferStatus.Open, null, x => x.CorrectsDocNo), ITransferOrderTable
{
    public TransferDoc? ShippedBy(string docNo) => Rows.FirstOrDefault(t => t.ShipDocNo == docNo && t.ReceiveDocNo != docNo);
    public TransferDoc? ReceivedBy(string docNo) => Rows.FirstOrDefault(t => t.ReceiveDocNo == docNo && t.ShipDocNo != docNo);
    public TransferDoc? ByShipDocNo(string docNo) => Rows.FirstOrDefault(x => x.ShipDocNo == docNo);
    public bool AnyShipDocNo(string docNo) => Rows.Any(x => x.ShipDocNo == docNo);
    public IReadOnlyList<TransferDoc> OfShipOrReceiveDocNo(string docNo) => Rows.Where(x => x.ShipDocNo == docNo || x.ReceiveDocNo == docNo).ToList();
    public bool AnyOpenAtLocation(int id) => Rows.Any(t => t.Status == TransferStatus.Open && (t.FromLocationId == id || t.ToLocationId == id));
    public bool AnyShipped() => Rows.Any(t => t.Status == TransferStatus.Shipped);
}

public interface IAssemblyTable : IRowTable<AssemblyRecord>
{
    int NextSeq(string prefix);
    /// 领料凭证号或产出凭证号为 docNo 的装配记录。
    AssemblyRecord? ByDocNo(string docNo);
}
public sealed class MemAssemblyTable : MemRowTable<AssemblyRecord>, IAssemblyTable
{
    public int NextSeq(string prefix) => NextSeqCore(x => x.No, prefix, false);
    public AssemblyRecord? ByDocNo(string docNo) => Rows.FirstOrDefault(a => a.ConsumptionDocNo == docNo || a.OutputDocNo == docNo);
}

public interface IOrderTable : IDocTable<TradeOrder>
{
    /// 未完成的订单。
    IReadOnlyList<TradeOrder> Open();
    /// 某方向、未完成的订单。
    IReadOnlyList<TradeOrder> OpenOfSide(OrderSide side);
    /// 某方向、有行已收 / 已发货数量大于已开票数量的订单。
    IReadOnlyList<TradeOrder> WithDeliveredNotInvoiced(OrderSide side);
    /// 过账凭证号或收 / 发货凭证号落在 docNos 里的订单（撤销前备份用）。
    IReadOnlyList<TradeOrder> TouchedByDocs(HashSet<string> docNos);
    /// 某收货单对应的订单（行上的收货记录）。
    IReadOnlyList<TradeOrder> OfReceiptDoc(string docNo);
    IReadOnlyList<TradeOrder> OfShipmentDoc(string docNo);
    bool AnyReceiptDoc(string docNo);
    bool AnyShipmentDoc(string docNo);
    /// 撤销用：砍掉 count 之后追加的订单。
    void RemoveAfter(int count);
}
public sealed class MemOrderTable() : MemDocTable<TradeOrder>(x => x.No, x => x.Status == OrderStatus.Open, x => x.PostedDocs, null), IOrderTable
{
    public IReadOnlyList<TradeOrder> Open() => Rows.Where(o => o.Status == OrderStatus.Open).ToList();
    public IReadOnlyList<TradeOrder> OpenOfSide(OrderSide side) => Rows.Where(o => o.Side == side && o.Status == OrderStatus.Open).ToList();
    public IReadOnlyList<TradeOrder> WithDeliveredNotInvoiced(OrderSide side) => Rows.Where(o => o.Side == side && o.Lines.Any(l => l.QtyDelivered > l.QtyInvoiced)).ToList();
    public IReadOnlyList<TradeOrder> TouchedByDocs(HashSet<string> nos) =>
        Rows.Where(o => o.PostedDocs.Any(nos.Contains)
            || o.Lines.Any(l => l.Receipts.Any(x => nos.Contains(x.DocNo)) || l.Shipments.Any(x => nos.Contains(x.DocNo)))).ToList();
    public IReadOnlyList<TradeOrder> OfReceiptDoc(string no) => Rows.Where(o => o.Lines.Any(l => l.Receipts.Any(x => x.DocNo == no))).ToList();
    public IReadOnlyList<TradeOrder> OfShipmentDoc(string no) => Rows.Where(o => o.Lines.Any(l => l.Shipments.Any(x => x.DocNo == no))).ToList();
    public bool AnyReceiptDoc(string no) => Rows.Any(o => o.Lines.Any(l => l.Receipts.Any(x => x.DocNo == no)));
    public bool AnyShipmentDoc(string no) => Rows.Any(o => o.Lines.Any(l => l.Shipments.Any(x => x.DocNo == no)));
    public void RemoveAfter(int count) { if (Rows.Count > count) Rows.RemoveRange(count, Rows.Count - count); }
}

public interface IReturnOrderTable : IDocTable<ReturnOrder>
{
    /// 未完成的退货订单。
    IReadOnlyList<ReturnOrder> Open();
    /// 过账 / 收发货凭证号落在 docNos 里的退货订单（撤销前备份用）。
    IReadOnlyList<ReturnOrder> OfFulfilmentDocs(HashSet<string> docNos);
    /// 某收 / 发货凭证（单号不分大小写）对应的退货订单。
    IReadOnlyList<ReturnOrder> OfFulfilmentDoc(string docNo);
}
public sealed class MemReturnOrderTable() : MemDocTable<ReturnOrder>(x => x.No, x => x.Status == ReturnOrderStatus.Open, x => x.PostedDocs, null), IReturnOrderTable
{
    public IReadOnlyList<ReturnOrder> Open() => Rows.Where(o => o.Status == ReturnOrderStatus.Open).ToList();
    public IReadOnlyList<ReturnOrder> OfFulfilmentDocs(HashSet<string> nos) =>
        Rows.Where(o => o.Lines.Any(l => l.ReceiptsOrShipments.Any(x => nos.Contains(x.DocNo)))).ToList();
    public IReadOnlyList<ReturnOrder> OfFulfilmentDoc(string docNo) =>
        Rows.Where(o => o.Lines.Any(l => l.ReceiptsOrShipments.Any(x => x.DocNo.Equals(docNo, StringComparison.OrdinalIgnoreCase)))).ToList();
}
