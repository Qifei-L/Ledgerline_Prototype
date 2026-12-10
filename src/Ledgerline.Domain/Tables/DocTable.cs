using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Tables;

/// Tables of documents / drafts with a document number (No, a string): by number, by posted voucher number, correction documents, numbering.
public interface IDocTable<T> : IRowTable<T> where T : class
{
    /// Get a row by number; null if none.
    T? ByNo(string no, bool ignoreCase = false);
    bool HasNo(string no);
    /// Has this number and is no longer unposted.
    bool HasNoNotOpen(string no);
    /// Has this number and has already produced a voucher.
    bool HasNoWithPosting(string no);
    /// The document (the first one) of a voucher number generated after posting.
    T? ByPostedDocNo(string docNo, bool ignoreCase = false);
    IReadOnlyList<T> OfPostedDocNo(string docNo);
    bool HasPostedDocNo(string docNo);
    /// Correction documents (CorrectsDocNo is not empty).
    IReadOnlyList<T> Corrections();
    /// The next draft sequence: the largest sequence in "prefix-sequence" + 1 (database implementation: max + 1, inside the book lock).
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
    /// Unposted invoice drafts of a direction.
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
    /// The posted application document (the first one) of an application number on one side.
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
    /// Transfer orders whose shipment voucher number is docNo and whose receipt voucher number is not.
    TransferDoc? ShippedBy(string docNo);
    /// Transfer orders whose receipt voucher number is docNo and whose shipment voucher number is not.
    TransferDoc? ReceivedBy(string docNo);
    TransferDoc? ByShipDocNo(string docNo);
    bool AnyShipDocNo(string docNo);
    /// Transfer orders whose shipment or receipt voucher number is docNo.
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
    /// Assembly records whose component-issue voucher number or output voucher number is docNo.
    AssemblyRecord? ByDocNo(string docNo);
}
public sealed class MemAssemblyTable : MemRowTable<AssemblyRecord>, IAssemblyTable
{
    public int NextSeq(string prefix) => NextSeqCore(x => x.No, prefix, false);
    public AssemblyRecord? ByDocNo(string docNo) => Rows.FirstOrDefault(a => a.ConsumptionDocNo == docNo || a.OutputDocNo == docNo);
}

public interface IOrderTable : IDocTable<TradeOrder>
{
    /// Orders that are not complete.
    IReadOnlyList<TradeOrder> Open();
    /// Orders of a direction that are not complete.
    IReadOnlyList<TradeOrder> OpenOfSide(OrderSide side);
    /// Orders of a direction that have a line whose received / shipped quantity is greater than the invoiced quantity.
    IReadOnlyList<TradeOrder> WithDeliveredNotInvoiced(OrderSide side);
    /// Orders whose posting voucher number or receipt / shipment voucher number is in docNos (used for the backup before undoing).
    IReadOnlyList<TradeOrder> TouchedByDocs(HashSet<string> docNos);
    /// The order of a receipt (the receipt record on the line).
    IReadOnlyList<TradeOrder> OfReceiptDoc(string docNo);
    IReadOnlyList<TradeOrder> OfShipmentDoc(string docNo);
    bool AnyReceiptDoc(string docNo);
    bool AnyShipmentDoc(string docNo);
    /// For undo: cut off the orders appended after count.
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
    /// Return orders that are not complete.
    IReadOnlyList<ReturnOrder> Open();
    /// Return orders whose posting / receipt / shipment voucher number is in docNos (used for the backup before undoing).
    IReadOnlyList<ReturnOrder> OfFulfilmentDocs(HashSet<string> docNos);
    /// The return order of a receipt / shipment voucher (document number, case-insensitive).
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
