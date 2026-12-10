using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Tables;

namespace Ledgerline.Infrastructure.Postgres;

// The database implementation (direct mode) of document, draft and order tables. The base class PgRowTable handles the identity table, child tables, dirty rows and numbering; here there are only the query shapes of each table.
// One row = one document object, and child rows (lines, applications, receipts / shipments ...) are read back in a batch with the parent and rewritten when the parent changes.

/// Common queries of document / draft tables with a document number: by number, by posted voucher number, correction documents, taking a number.
/// open: the enum value of the "unposted" status (status column); postedCol: the text column that stores the posted voucher number, postedArrayCol: the text[] column that stores posted voucher numbers; neither = this table has no posted voucher number.
public abstract class PgDocTable<T>(PgOpContext ctx, string table, object open, string? postedCol, string? postedArrayCol, string? correctsCol)
    : PgRowTable<T>(ctx, table), IDocTable<T> where T : class
{
    protected object OpenValue => Db("status", open)!;

    string Posted() => postedCol ?? postedArrayCol ?? throw new NotSupportedException(L.T("{0} has no posted voucher no.", typeof(T).Name));

    public T? ByNo(string no, bool ignoreCase = false) =>
        ignoreCase ? QueryOne("where lower(no) = lower(@n)", "pos", ("n", no)) : QueryOne("where no = @n", "pos", ("n", no));
    public bool HasNo(string no) => Exists("where no = @n", ("n", no));
    public bool HasNoNotOpen(string no) => Exists("where no = @n and status is distinct from @o", ("n", no), ("o", OpenValue));
    /// Same as the in-memory implementation: a single-column "posted voucher number" always counts as present ([x.PostedDocNo].Any()); a list column must be non-empty.
    public bool HasNoWithPosting(string no)
    {
        // This table has no posted voucher number: the in-memory implementation only errors (null reference) when it meets a row with the same number, and when there is no row with the same number it is false.
        if (postedCol == null && postedArrayCol == null)
            return Exists("where no = @n", ("n", no)) ? throw new NotSupportedException(L.T("{0} has no posted voucher no.", typeof(T).Name)) : false;
        return postedCol != null ? Exists("where no = @n", ("n", no)) : Exists($"where no = @n and cardinality(\"{postedArrayCol}\") > 0", ("n", no));
    }

    public T? ByPostedDocNo(string docNo, bool ignoreCase = false)
    {
        var c = Posted();
        var w = postedCol != null
            ? (ignoreCase ? $"where lower(\"{c}\") = lower(@d)" : $"where \"{c}\" = @d")
            : (ignoreCase ? $"where exists (select 1 from unnest(\"{c}\") x where lower(x) = lower(@d))" : $"where @d = any(\"{c}\")");
        return QueryOne(w, "pos", ("d", docNo));
    }

    public IReadOnlyList<T> OfPostedDocNo(string docNo) => Query(PostedEq(), null, ("d", docNo));
    public bool HasPostedDocNo(string docNo) => Exists(PostedEq(), ("d", docNo));
    string PostedEq() { var c = Posted(); return postedCol != null ? $"where \"{c}\" = @d" : $"where @d = any(\"{c}\")"; }

    public IReadOnlyList<T> Corrections() =>
        Query($"where \"{correctsCol ?? throw new NotSupportedException(L.T("{0} has no correction document", typeof(T).Name))}\" is not null");

    public int NextSeq(string prefix, bool ignoreCase = false) => NextSeqOf("no", prefix, ignoreCase);
}

public sealed class PgVoucherTable(PgOpContext ctx) : PgDocTable<VoucherDoc>(ctx, "voucher_doc", VoucherStatus.Open, "posted_doc_no", null, "corrects_doc_no"), IVoucherTable;
public sealed class PgPaymentDocTable(PgOpContext ctx) : PgDocTable<PaymentDoc>(ctx, "payment_doc", BankDocStatus.Open, "posted_doc_no", null, "corrects_doc_no"), IPaymentDocTable;
public sealed class PgTransferDocTable(PgOpContext ctx) : PgDocTable<BankTransferDoc>(ctx, "bank_transfer_doc", BankDocStatus.Open, "posted_doc_no", null, "corrects_doc_no"), ITransferDocTable;
public sealed class PgInvDocTable(PgOpContext ctx) : PgDocTable<InvDoc>(ctx, "inv_doc", InvDocStatus.Open, "posted_doc_no", null, "corrects_doc_no"), IInvDocTable;
public sealed class PgPhysCountTable(PgOpContext ctx) : PgDocTable<PhysCount>(ctx, "phys_count", PhysCountStatus.Open, "posted_doc_no", null, null), IPhysCountTable;
public sealed class PgRevalDraftTable(PgOpContext ctx) : PgDocTable<RevalDraft>(ctx, "reval_draft", RevalDraftStatus.Open, null, "posted_doc_nos", null), IRevalDraftTable;
public sealed class PgNoteDraftTable(PgOpContext ctx) : PgDocTable<NoteDraft>(ctx, "note_draft", NoteStatus.Draft, "posted_doc_no", null, "corrects_doc_no"), INoteDraftTable;

public sealed class PgInvoiceDraftTable(PgOpContext ctx) : PgDocTable<InvoiceDraft>(ctx, "invoice_draft", InvoiceDraftStatus.Open, "posted_doc_no", null, "corrects_doc_no"), IInvoiceDraftTable
{
    public IReadOnlyList<InvoiceDraft> OpenOfSide(OrderSide side) =>
        Query("where status = @o and side = @s", null, ("o", OpenValue), ("s", Db("side", side)));
}

public sealed class PgApplicationDocTable(PgOpContext ctx) : PgDocTable<ApplicationDoc>(ctx, "application_doc", ApplicationDocStatus.Open, null, null, "corrects_doc_no"), IApplicationDocTable
{
    public IReadOnlyList<ApplicationDoc> OfSide(CvSide side) => Query("where side = @s", null, ("s", Db("side", side)));
    public ApplicationDoc? PostedOfApplication(CvSide side, int applicationNo) =>
        QueryOne("where side = @s and application_no = @n and status is distinct from @o", "pos", ("s", Db("side", side)), ("n", applicationNo), ("o", OpenValue));
}

public sealed class PgTransferOrderTable(PgOpContext ctx) : PgDocTable<TransferDoc>(ctx, "warehouse_transfer", TransferStatus.Open, null, null, "corrects_doc_no"), ITransferOrderTable
{
    public TransferDoc? ShippedBy(string docNo) => QueryOne("where ship_doc_no = @d and receive_doc_no is distinct from @d", "pos", ("d", docNo));
    public TransferDoc? ReceivedBy(string docNo) => QueryOne("where receive_doc_no = @d and ship_doc_no is distinct from @d", "pos", ("d", docNo));
    public TransferDoc? ByShipDocNo(string docNo) => QueryOne("where ship_doc_no = @d", "pos", ("d", docNo));
    public bool AnyShipDocNo(string docNo) => Exists("where ship_doc_no = @d", ("d", docNo));
    public IReadOnlyList<TransferDoc> OfShipOrReceiveDocNo(string docNo) => Query("where ship_doc_no = @d or receive_doc_no = @d", null, ("d", docNo));
    public bool AnyOpenAtLocation(int locationId) =>
        Exists("where status = @o and (from_location_id = @i or to_location_id = @i)", ("o", OpenValue), ("i", locationId));
    public bool AnyShipped() => Exists("where status = @s", ("s", Db("status", TransferStatus.Shipped)));
}

public sealed class PgAssemblyTable(PgOpContext ctx) : PgRowTable<AssemblyRecord>(ctx, "assembly_record"), IAssemblyTable
{
    public int NextSeq(string prefix) => NextSeqOf("no", prefix, false);
    public AssemblyRecord? ByDocNo(string docNo) => QueryOne("where consumption_doc_no = @d or output_doc_no = @d", "pos", ("d", docNo));
}

public sealed class PgOrderTable(PgOpContext ctx) : PgDocTable<TradeOrder>(ctx, "trade_order", OrderStatus.Open, null, "posted_docs", null), IOrderTable
{
    public IReadOnlyList<TradeOrder> Open() => Query("where status = @o", null, ("o", OpenValue));
    public IReadOnlyList<TradeOrder> OpenOfSide(OrderSide side) => Query("where side = @s and status = @o", null, ("s", Db("side", side)), ("o", OpenValue));
    public IReadOnlyList<TradeOrder> WithDeliveredNotInvoiced(OrderSide side) =>
        Query($"where side = @s and id in (select order_id from {Tb("order_line")} where qty_delivered > qty_invoiced)", null, ("s", Db("side", side)));
    public IReadOnlyList<TradeOrder> TouchedByDocs(HashSet<string> docNos)
    {
        var a = docNos.ToArray();
        return Query($"where posted_docs && @a or id in (select order_id from {Tb("order_receipt")} where doc_no = any(@a)) or id in (select order_id from {Tb("order_shipment")} where doc_no = any(@a))",
            null, ("a", a));
    }
    public IReadOnlyList<TradeOrder> OfReceiptDoc(string docNo) => Query($"where id in (select order_id from {Tb("order_receipt")} where doc_no = @d)", null, ("d", docNo));
    public IReadOnlyList<TradeOrder> OfShipmentDoc(string docNo) => Query($"where id in (select order_id from {Tb("order_shipment")} where doc_no = @d)", null, ("d", docNo));
    public bool AnyReceiptDoc(string docNo) => Exists($"where id in (select order_id from {Tb("order_receipt")} where doc_no = @d)", ("d", docNo));
    public bool AnyShipmentDoc(string docNo) => Exists($"where id in (select order_id from {Tb("order_shipment")} where doc_no = @d)", ("d", docNo));
    public void RemoveAfter(int count) => TrimTo(count);
}

public sealed class PgReturnOrderTable(PgOpContext ctx) : PgDocTable<ReturnOrder>(ctx, "return_order", ReturnOrderStatus.Open, null, "posted_docs", null), IReturnOrderTable
{
    public IReadOnlyList<ReturnOrder> Open() => Query("where status = @o", null, ("o", OpenValue));
    public IReadOnlyList<ReturnOrder> OfFulfilmentDocs(HashSet<string> docNos) =>
        Query($"where id in (select order_id from {Tb("return_fulfillment_ref")} where doc_no = any(@a))", null, ("a", docNos.ToArray()));
    public IReadOnlyList<ReturnOrder> OfFulfilmentDoc(string docNo) =>
        Query($"where id in (select order_id from {Tb("return_fulfillment_ref")} where lower(doc_no) = lower(@d))", null, ("d", docNo));
}

// ---- Book-level, undoable row tables (Appendable: Count + TrimTo) ----

/// Posted documents (gl_doc, primary key id).
public sealed class PgDocsTable(PgOpContext ctx) : PgRowTable<GlDoc>(ctx, "gl_doc"), IDocsTable
{
    public GlDoc? ById(int id) => Loaded(id) ?? QueryOne("where id = @i", "pos", ("i", id));
    public GlDoc? ByNo(string no) => QueryOne("where lower(no) = lower(@n)", "pos", ("n", no));
    public IReadOnlyList<GlDoc>? PageOf(string field, bool desc, int skip, int take)
    {
        var col = field switch { "pos" => "pos", "id" => "id", "date" => "date", "registerNo" => "register_no", _ => null };
        return col == null ? null : QueryPage("", $"{col}{(desc ? " desc" : "")}, pos", skip, take);
    }
    public int MaxId() => Scalar("select coalesce(max(id), 0) from " + Table) is { } v ? Convert.ToInt32(v) : 0;
    public IEnumerable<GlDoc> PostedSearchCandidates(string term, string[] tokens, IReadOnlyList<(GlKind Kind, string Text)> kindTexts)
    {
        if (!SearchPrefilter.CanUse(term)) return Query("where posted");
        var hay = "lower(concat_ws(chr(1), (select kt.t from unnest(@ks, @ts) as kt(k, t) where kt.k = kind) || ' ' || no, no, ext_doc_no, origin, kind, "
            + $"(select concat_ws(chr(1), c.name, c.code) from {Tb("contact")} c where c.id = contact_id), reason_code))";
        var (w, args) = PgSearch.Where(hay, term, tokens);
        var ks = kindTexts.Select(k => (string)Db("kind", k.Kind)!).ToArray();
        var ts = kindTexts.Select(k => k.Text).ToArray();
        return Query("where posted and " + w, null, args.Append(("ks", (object?)ks)).Append(("ts", (object?)ts)).ToArray());
    }
    public IReadOnlyList<GlDoc> SearchNo(string q, int take) =>
        QueryPage("where no <> '' and (@q = '' or strpos(lower(no), lower(@q)) > 0)", "date desc, id desc", 0, take, ("q", q));
    public IEnumerable<GlDoc> Posted() => Query("where posted");
    public IEnumerable<GlDoc> Unposted() => Query("where not posted");
    public int CountUnpostedOfKinds(params GlKind[] kinds) =>
        ScalarInt($"select count(*) from {Table} where not posted and kind = any(@k)", ("k", kinds.Select(k => (string)Db("kind", k)!).ToArray()));
    public int CountPosted() => ScalarInt($"select count(*) from {Table} where posted");
    public int CountUnposted() => ScalarInt($"select count(*) from {Table} where not posted");
    public IEnumerable<GlDoc> PostedOfKind(GlKind kind) => Query("where posted and kind = @k", null, ("k", Db("kind", kind)));
    public IEnumerable<GlDoc> PostedBetween(DateTime from, DateTime to) => Query("where posted and date >= @f and date <= @t", null, ("f", from), ("t", to));
    public IEnumerable<GlDoc> PostedAppliedTo(int id) => Query("where posted and applies_to_doc_id = @i", null, ("i", id));
    public IEnumerable<GlDoc> PostedCorrections() => Query("where posted and applies_to_doc_id <> 0");
    public IEnumerable<GlDoc> PostedOriginals() => Query("where posted and applies_to_doc_id = 0");
    public IEnumerable<GlDoc> PostedReferencingIles(ICollection<int> ileNos)
    {
        var line = Tb("gl_line");
        return Query($"where posted and id in (select doc_id from {line} where receipt_ile_no = any(@i) union select doc_id from {line} where shipment_ile_no = any(@i) "
            + $"union select doc_id from {line} where return_receipt_ile_no = any(@i) union select doc_id from {line} where return_shipment_ile_no = any(@i) "
            + $"union select doc_id from {Tb("gl_line_charge_assign")} where ile_no = any(@i))", null, ("i", ileNos.ToArray()));
    }

    /// The largest sequence number of each kind of document (the integer of the last segment of the document number); used to restore numbering on load.
    public Dictionary<GlKind, int> MaxSeqByKind()
    {
        var res = new Dictionary<GlKind, int>();
        var from = PgConv.For(typeof(GlKind), Info.Columns[Info.Index("kind")]).From;
        Flush();
        var seg = "substring(no from '[^-]*$')";
        using var cmd = new Npgsql.NpgsqlCommand(
            $"select kind, max(({seg})::int) from {Table} where {seg} ~ '^[0-9]{{1,9}}$' group by kind", Ctx.Conn, Ctx.Tx);
        using var r = cmd.ExecuteReader();
        while (PgStats.Read(r))
        {
            var n = r.GetInt32(1);
            if (n > 0) res[(GlKind)from(r.GetString(0))!] = n;
        }
        return res;
    }
}

public sealed class PgVatReturnTable(PgOpContext ctx) : PgRowTable<VatReturn>(ctx, "vat_return"), IVatReturnTable
{
    public VatReturn? ByNo(string no) => Loaded(no) ?? QueryOne("where no = @n", "pos", ("n", no));
    public IEnumerable<VatReturn> NotSubmitted() => Query("where status is distinct from @s", null, ("s", Db("status", VatReturnStatus.Submitted)));
    public VatReturn? LastSubmittedBefore(string template, string statement, DateTime from) =>
        QueryOne("where template = @t and statement = @s and status = @st and \"end\" < @f", "\"end\" desc, pos",
            ("t", template), ("s", statement), ("st", Db("status", VatReturnStatus.Submitted)), ("f", from));
}

public sealed class PgBankRecTable(PgOpContext ctx) : PgRowTable<BankRec>(ctx, "bank_rec"), IBankRecTable
{
    public BankRec? ByStatement(int bankAccountId, string no, BankRecType? type) =>
        type == null
            ? QueryOne("where bank_account_id = @i and statement_no = @n", "pos", ("i", bankAccountId), ("n", no))
            : QueryOne("where bank_account_id = @i and statement_no = @n and type = @t", "pos", ("i", bankAccountId), ("n", no), ("t", Db("type", type.Value)));
    public IReadOnlyList<BankRec> OfStatementNo(string no) => Query("where statement_no = @n", null, ("n", no));
    public IEnumerable<BankRec> OfBankAccount(int bankAccountId) => Query("where bank_account_id = @i", null, ("i", bankAccountId));
    public int CountOfBankAccount(int bankAccountId) => ScalarInt($"select count(*) from {Table} where bank_account_id = @i", ("i", bankAccountId));
    public int CountUnposted() => ScalarInt($"select count(*) from {Table} where not posted");
}

/// Reminders (reminder_doc) / finance charge memos (fin_charge_memo), one object for each of the two tables, primary key no.
public sealed class PgReminderTable(PgOpContext ctx, string table) : PgRowTable<ReminderDoc>(ctx, table), IReminderTable
{
    public bool AnyUnissuedOf(int contactId) => Exists("where not issued and contact_id = @c", ("c", contactId));
    public ReminderDoc? ByNoOrIssuedNo(string no) => QueryOne("where no = @n or issued_no = @n", "pos", ("n", no));
    public ReminderDoc? ByIssuedNo(string issuedNo) => QueryOne("where issued and issued_no = @n", "pos", ("n", issuedNo));
    public int CountIssued() => ScalarInt($"select count(*) from {Table} where issued");
    public int CountIssuedOfContact(int contactId) => ScalarInt($"select count(*) from {Table} where issued and contact_id = @c", ("c", contactId));
    public IEnumerable<ReminderDoc> Unissued() => Query("where not issued");
    public IEnumerable<ReminderDoc> IssuedAfter(ReminderDoc doc) => Query("where issued and pos > @p and no <> @n", null, ("p", PosOf(doc)), ("n", doc.No));
    public IEnumerable<ReminderDoc> IssuedBefore(ReminderDoc doc) => Query("where issued and pos < @p and no <> @n", null, ("p", PosOf(doc)), ("n", doc.No));
}

/// VAT return periods (vat_return_period, primary key no): ordered by start date.
public sealed class PgVatPeriodTable(PgOpContext ctx) : PgRowTable<VatReturnPeriod>(ctx, "vat_return_period"), IVatPeriodTable
{
    protected override string? ScanOrder => "start, pos";
    public VatReturnPeriod? ByNo(string no) => Loaded(no) ?? QueryOne("where no = @n", "pos", ("n", no));
    public VatReturnPeriod? ForDate(DateTime d) => QueryOne("where start <= @d and @d <= \"end\"", "start, pos", ("d", d));
    public VatReturnPeriod? FirstNotClosed() => QueryOne("where status is distinct from @s", "start, pos", ("s", Db("status", VatPeriodStatus.Closed)));
    public VatReturnPeriod? Last() => QueryOne("", "start desc, pos desc");
    public List<VatReturnPeriod> Within(DateTime from, DateTime to) => Query("where start >= @f and \"end\" <= @t", "start, pos", ("f", from), ("t", to));
    public List<VatReturnPeriod> OrderedByStartDesc() => Query("", "start desc, pos desc");
    public void SortByStart() { }
}
