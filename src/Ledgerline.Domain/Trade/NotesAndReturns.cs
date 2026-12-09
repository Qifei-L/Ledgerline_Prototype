using System.Text.Json;
using System.Text.Json.Serialization;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

// Credit Memos (Sales & Purchase), strictly symmetric Debit Notes (Sales & Purchase),
// and Sales & Purchase Return Orders (SRO -> SRR -> SCM, PRO -> PRS -> PCM) with full/partial Undo.
// Every posting flows through GlBook.Post (Atomic + VerifyRegisterBalanced + TaxEngine + CvLedger).

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum NoteDocKind
{
    SalesCreditMemo,
    PurchaseCreditMemo,
    SalesDebitNote,
    PurchaseDebitNote
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum NoteStatus
{
    Draft,
    Posted,
    Cancelled
}

public static class NoteText
{
    public static string Text(this NoteDocKind k) => k switch
    {
        NoteDocKind.SalesCreditMemo => "销售贷项通知单",
        NoteDocKind.PurchaseCreditMemo => "采购贷项通知单",
        NoteDocKind.SalesDebitNote => "销售借项通知单",
        NoteDocKind.PurchaseDebitNote => "采购借项通知单",
        _ => "?"
    };

    public static string DraftPrefix(this NoteDocKind k) => k switch
    {
        NoteDocKind.SalesCreditMemo => "SCMD",
        NoteDocKind.PurchaseCreditMemo => "PCMD",
        NoteDocKind.SalesDebitNote => "SDND",
        NoteDocKind.PurchaseDebitNote => "PDND",
        _ => "ND"
    };

    public static GlKind ToGlKind(this NoteDocKind k) => k switch
    {
        NoteDocKind.SalesCreditMemo => GlKind.SalesCreditMemo,
        NoteDocKind.PurchaseCreditMemo => GlKind.PurchaseCreditMemo,
        NoteDocKind.SalesDebitNote => GlKind.SalesDebitNote,
        NoteDocKind.PurchaseDebitNote => GlKind.PurchaseDebitNote,
        _ => throw new ArgumentOutOfRangeException(nameof(k), k, null)
    };

    public static bool IsSales(this NoteDocKind k) => k is NoteDocKind.SalesCreditMemo or NoteDocKind.SalesDebitNote;
    public static bool IsDebitNote(this NoteDocKind k) => k is NoteDocKind.SalesDebitNote or NoteDocKind.PurchaseDebitNote;

    public static string Text(this NoteStatus s) => s switch
    {
        NoteStatus.Draft => "草稿",
        NoteStatus.Posted => "已过账",
        NoteStatus.Cancelled => "已取消",
        _ => "?"
    };

    public static NoteDocKind ParseCreditSide(string? s) => s?.Trim().ToLowerInvariant() switch
    {
        "sales" or "sale" or "customer" or "销售" => NoteDocKind.SalesCreditMemo,
        "purchase" or "vendor" or "采购" => NoteDocKind.PurchaseCreditMemo,
        _ => throw new ValidationDomainException($"贷项通知单方向看不懂：{s}（sales / purchase）")
    };

    public static NoteDocKind ParseDebitSide(string? s) => s?.Trim().ToLowerInvariant() switch
    {
        "sales" or "sale" or "customer" or "销售" => NoteDocKind.SalesDebitNote,
        "purchase" or "vendor" or "采购" => NoteDocKind.PurchaseDebitNote,
        _ => throw new ValidationDomainException($"借项通知单方向看不懂：{s}（sales / purchase）")
    };
}

public class NoteDraft
{
    public int Id { get; set; }
    public string No { get; set; } = "";
    public NoteDocKind Kind { get; set; }
    public ContactId ContactId { get; set; }
    public DateTime Date { get; set; }
    public LocationId LocationId { get; set; }
    public string Currency { get; set; } = "";
    public string ExtDocNo { get; set; } = "";
    public string AppliesToDocNo { get; set; } = "";
    public string ReasonCode { get; set; } = "";
    public bool ExactCostReversing { get; set; } = true;
    public NoteStatus Status { get; set; } = NoteStatus.Draft;
    public string PostedDocNo { get; set; } = "";
    public List<NoteDraftLine> Lines { get; set; } = new();
}

public class NoteDraftLine
{
    public int LineNo { get; set; }
    /// "Item" / "Account" / "Charge"
    public string LineType { get; set; } = "Item";
    public int ItemId { get; set; }
    public int AccountId { get; set; }
    public string? ChargeNo { get; set; }
    public string Description { get; set; } = "";
    public decimal Qty { get; set; } = 1m;
    public decimal UnitPrice { get; set; }
    public decimal Amount { get; set; }
    public List<int> TaxIds { get; set; } = new();
    public string? LotNo { get; set; }
    public string? SerialNo { get; set; }
    public DateTime? Expiry { get; set; }
    public string? UnitOfMeasure { get; set; }
    public string? VariantCode { get; set; }
    public List<string> AssignToDocs { get; set; } = new();
    public ChargeAssignMethod AssignMethod { get; set; }
    public int OrigLine { get; set; } = -1;
    public int OrigIleNo { get; set; }
    public string? Dept { get; set; }
    public string? Project { get; set; }
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ReturnOrderSide
{
    SalesReturn,
    PurchaseReturn
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ReturnOrderStatus
{
    Open,
    Completed
}

public static class ReturnOrderText
{
    public static string Text(this ReturnOrderSide s) => s == ReturnOrderSide.SalesReturn ? "销售退货订单" : "采购退货订单";
    public static string Prefix(this ReturnOrderSide s) => s == ReturnOrderSide.SalesReturn ? "SRO" : "PRO";
    public static string Text(this ReturnOrderStatus s) => s == ReturnOrderStatus.Open ? "未完成" : "已完成";

    public static ReturnOrderSide ParseSide(string? s) => s?.Trim().ToLowerInvariant() switch
    {
        "sales" or "sale" or "sales-return" or "salesreturn" or "销售" or "销售退货" => ReturnOrderSide.SalesReturn,
        "purchase" or "purchase-return" or "purchasereturn" or "采购" or "采购退货" => ReturnOrderSide.PurchaseReturn,
        _ => throw new ValidationDomainException($"退货订单方向看不懂：{s}（sales / purchase）")
    };
}

public class ReturnFulfillmentRef
{
    public string DocNo { get; set; } = "";
    /// 1-based line number on the SRR / PRS document.
    public int LineNo { get; set; }
    public int IleNo { get; set; }
    public decimal Qty { get; set; }
    public decimal QtyCredited { get; set; }
    public decimal QtyUndone { get; set; }
    [JsonIgnore] public decimal OpenToCredit => Qty - QtyUndone - QtyCredited;
    [JsonIgnore] public decimal OpenToUndo => Qty - QtyUndone - QtyCredited;
}

public class ReturnOrderLine
{
    public int LineNo { get; set; }
    public int ItemId { get; set; }
    public decimal Qty { get; set; }
    public decimal UnitPrice { get; set; }
    public List<int> TaxIds { get; set; } = new();
    public decimal QtyReturned { get; set; }
    public decimal QtyCredited { get; set; }
    public int OrigIleNo { get; set; }
    public int OrigLine { get; set; } = -1;
    public string? LotNo { get; set; }
    public string? SerialNo { get; set; }
    public DateTime? Expiry { get; set; }
    public string? UnitOfMeasure { get; set; }
    public string? VariantCode { get; set; }
    public List<ReturnFulfillmentRef> ReceiptsOrShipments { get; set; } = new();
    [JsonIgnore] public decimal OutstandingToReturn => Qty - QtyReturned;
    [JsonIgnore] public decimal OutstandingToCredit => QtyReturned - QtyCredited;
}

public class ReturnOrder
{
    public int Id { get; set; }
    public string No { get; set; } = "";
    public ReturnOrderSide Side { get; set; }
    public ContactId ContactId { get; set; }
    public DateTime Date { get; set; }
    public LocationId LocationId { get; set; }
    public string Currency { get; set; } = "";
    public string ExtDocNo { get; set; } = "";
    public string OrigInvoiceNo { get; set; } = "";
    public string ReasonCode { get; set; } = "";
    public bool ExactCostReversing { get; set; } = true;
    public ReturnOrderStatus Status { get; set; } = ReturnOrderStatus.Open;
    public List<ReturnOrderLine> Lines { get; set; } = new();
    public List<string> PostedDocs { get; set; } = new();
}

public partial class BcMaster
{
    public List<NoteDraft> NoteDrafts { get; set; } = new();
    public List<ReturnOrder> ReturnOrders { get; set; } = new();
}

// ---------- Request DTOs ----------

public record NoteDraftLineReq(
    string? LineType = null,
    string? Item = null,
    string? Account = null,
    string? Charge = null,
    string? Description = null,
    decimal? Qty = null,
    decimal? UnitPrice = null,
    decimal? Amount = null,
    List<string>? Taxes = null,
    string? Lot = null,
    string? Serial = null,
    DateTime? Expiry = null,
    string? UnitOfMeasure = null,
    string? VariantCode = null,
    List<string>? AssignTo = null,
    ChargeAssignMethod AssignMethod = ChargeAssignMethod.None,
    int? OrigLine = null,
    int? OrigIleNo = null,
    string? Dept = null,
    string? Project = null);

public record NoteDraftReq(
    string Side,
    string Contact,
    DateTime? Date = null,
    string? Location = null,
    string? CurrencyCode = null,
    string? ExternalDocNo = null,
    string? AppliesToDocNo = null,
    string? ReasonCode = null,
    bool ExactCostReversing = true,
    List<NoteDraftLineReq>? Lines = null,
    bool PostImmediately = false);

public record CopyFromInvoiceReq(
    string InvoiceNo,
    DateTime? Date = null,
    string? ReasonCode = null,
    string? ExternalDocNo = null,
    bool ExactCostReversing = true,
    List<GlBook.ReturnLineReq>? Lines = null,
    bool PostImmediately = false);

public record PostNoteReq(
    DateTime? Date = null,
    string? ReasonCode = null,
    string? ExternalDocNo = null);

public record ApplyCreditMemoTargetReq(
    string? DocNo = null,
    int? EntryNo = null,
    decimal? Amount = null);

public record ApplyCreditMemoReq(
    List<ApplyCreditMemoTargetReq> Targets,
    DateTime? Date = null);

public record ReturnOrderLineReq(
    string Item,
    decimal Qty,
    decimal? UnitPrice = null,
    List<string>? Taxes = null,
    int? OrigIleNo = null,
    string? Lot = null,
    string? Serial = null,
    DateTime? Expiry = null,
    string? UnitOfMeasure = null,
    string? VariantCode = null);

public record ReturnOrderReq(
    string Side,
    string? Contact = null,
    DateTime? Date = null,
    string? Location = null,
    string? CurrencyCode = null,
    string? ExternalDocNo = null,
    string? OrigInvoiceNo = null,
    string? ReasonCode = null,
    bool ExactCostReversing = true,
    List<ReturnOrderLineReq>? Lines = null);

public record ReturnActionLineReq(
    int LineNo,
    decimal Qty,
    string? Lot = null,
    string? Serial = null,
    DateTime? Expiry = null);

public record ReturnActionReq(
    DateTime? Date = null,
    List<ReturnActionLineReq>? Lines = null,
    string? ExternalDocNo = null,
    string? ReasonCode = null);

// ---------- Credit Memo & Debit Note Operations ----------

public static class NoteOps
{
    static int NextDraftNo(BcMaster m, NoteDocKind kind)
    {
        var prefix = kind.DraftPrefix() + "-";
        return m.NoteDrafts
            .Where(x => x.No.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(x => int.TryParse(x.No[prefix.Length..], out var n) ? n : 0)
            .DefaultIfEmpty(0).Max() + 1;
    }

    public static NoteDraft Draft(BcMaster m, string no) =>
        m.NoteDrafts.FirstOrDefault(x => x.No.Equals(no, StringComparison.OrdinalIgnoreCase))
        ?? throw new NotFoundDomainException($"找不到单据草稿：{no}");

    static Contact ResolveContact(BcMaster m, string key, bool isSales)
    {
        var c = m.Contacts.FirstOrDefault(x => x.Name.Equals(key, StringComparison.OrdinalIgnoreCase)
                    || x.Code.Equals(key, StringComparison.OrdinalIgnoreCase))
                ?? GlOps.Named(m.Contacts, x => x.Name, key, isSales ? "客户" : "供应商");
        if (isSales && !c.IsCustomer) throw new ValidationDomainException($"{c.Name} 不是客户");
        if (!isSales && !c.IsVendor) throw new ValidationDomainException($"{c.Name} 不是供应商");
        return c;
    }

    static string InferLineType(NoteDraftLineReq l)
    {
        if (!string.IsNullOrWhiteSpace(l.LineType))
        {
            return l.LineType.Trim().ToLowerInvariant() switch
            {
                "item" or "商品" => "Item",
                "account" or "gl" or "g/l" or "科目" or "总账科目" => "Account",
                "charge" or "itemcharge" or "item-charge" or "附加费" or "商品附加费" => "Charge",
                _ => throw new ValidationDomainException($"行类型看不懂：{l.LineType}（Item / Account / Charge）")
            };
        }
        if (!string.IsNullOrWhiteSpace(l.Charge)) return "Charge";
        if (!string.IsNullOrWhiteSpace(l.Account) && string.IsNullOrWhiteSpace(l.Item)) return "Account";
        return "Item";
    }

    static List<int> ResolveExplicitTaxes(BcMaster m, List<string> codes)
    {
        var ids = new List<int>();
        foreach (var raw in codes.Where(x => !string.IsNullOrWhiteSpace(x)))
        {
            var t = m.TaxByCode(raw.Trim());
            if (t.Blocked) throw new ValidationDomainException($"税种 {t.Code} 已冻结");
            if (!ids.Contains(t.Id)) ids.Add(t.Id);
        }
        return ids;
    }

    static List<NoteDraftLine> BuildLines(GlBook gl, NoteDocKind kind, Contact contact, DateTime date, string currency, List<NoteDraftLineReq> reqLines)
    {
        var m = gl.M;
        var isSales = kind.IsSales();
        var use = isSales ? TaxUse.Sale : TaxUse.Purchase;
        var decimals = gl.DecimalsOf(currency);
        var built = new List<NoteDraftLine>();

        foreach (var l in reqLines)
        {
            var lineType = InferLineType(l);
            var lineNo = built.Count + 1;

            if (lineType == "Account")
            {
                if (string.IsNullOrWhiteSpace(l.Account))
                    throw new ValidationDomainException($"第 {lineNo} 行类型为科目行，必须指定科目代码（account）");
                var accId = m.AccByCode(l.Account.Trim());
                if (gl.InfoOf(accId).Type != AccType.Posting)
                    throw new ValidationDomainException($"科目 {l.Account} 不是过账科目");

                var (qty, unitPrice, amount) = ResolveAmounts(l, decimals, null);
                if (amount <= 0m) throw new ValidationDomainException($"第 {lineNo} 行金额必须大于 0");
                var taxIds = l.Taxes != null ? ResolveExplicitTaxes(m, l.Taxes) : new List<int>();

                built.Add(new NoteDraftLine
                {
                    LineNo = lineNo,
                    LineType = "Account",
                    AccountId = accId,
                    Description = l.Description?.Trim() ?? m.AccLabel(accId),
                    Qty = qty,
                    UnitPrice = unitPrice,
                    Amount = amount,
                    TaxIds = taxIds,
                    Dept = l.Dept,
                    Project = l.Project
                });
                continue;
            }

            if (lineType == "Charge")
            {
                if (!kind.IsDebitNote())
                    throw new ValidationDomainException($"第 {lineNo} 行：商品附加费行仅支持在借项通知单（PDN / SDN）上使用");
                if (string.IsNullOrWhiteSpace(l.Charge))
                    throw new ValidationDomainException($"第 {lineNo} 行类型为附加费行，必须指定商品附加费编号（charge）");
                var ch = m.Charge(l.Charge.Trim());
                var (qty, unitPrice, amount) = ResolveAmounts(l, decimals, null);
                if (amount <= 0m) throw new ValidationDomainException($"第 {lineNo} 行附加费金额必须大于 0");
                var taxIds = l.Taxes != null
                    ? ResolveExplicitTaxes(m, l.Taxes)
                    : m.ResolveTaxes(ch.TaxIds, contact, use).Select(t => t.Id).ToList();

                built.Add(new NoteDraftLine
                {
                    LineNo = lineNo,
                    LineType = "Charge",
                    ChargeNo = ch.No,
                    Description = l.Description?.Trim() ?? $"{ch.No} {ch.Description}".Trim(),
                    Qty = qty,
                    UnitPrice = unitPrice,
                    Amount = amount,
                    TaxIds = taxIds,
                    AssignToDocs = l.AssignTo?.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).ToList() ?? new(),
                    AssignMethod = l.AssignMethod,
                    Dept = l.Dept,
                    Project = l.Project
                });
                continue;
            }

            // Item line
            if (string.IsNullOrWhiteSpace(l.Item))
                throw new ValidationDomainException($"第 {lineNo} 行类型为商品行，必须指定商品（item）");
            var item = GlOps.FindItem(m, l.Item.Trim());
            var defaultQty = l.Qty ?? 1m;
            if (defaultQty <= 0m) throw new ValidationDomainException($"第 {lineNo} 行商品 {item.Name} 的数量必须大于 0");
            var fallbackPrice = l.UnitPrice ?? (l.Amount is null
                ? (isSales
                    ? gl.PriceFor(OrderSide.Sales, item, contact.Id, currency, defaultQty, date) ?? gl.EffectivePrice(item)
                    : gl.PriceFor(OrderSide.Purchase, item, contact.Id, currency, defaultQty, date) ?? (gl.LastDirectCost(item) > 0m ? gl.LastDirectCost(item) : item.StandardCost))
                : (decimal?)null);
            var (iQty, iPrice, iAmount) = ResolveAmounts(l, decimals, fallbackPrice);
            if (iAmount <= 0m) throw new ValidationDomainException($"第 {lineNo} 行商品 {item.Name} 的金额必须大于 0");
            var defaultTaxIds = isSales ? item.SalesTaxIds : item.PurchaseTaxIds;
            var iTaxIds = l.Taxes != null
                ? ResolveExplicitTaxes(m, l.Taxes)
                : m.ResolveTaxes(defaultTaxIds, contact, use).Select(t => t.Id).ToList();

            built.Add(new NoteDraftLine
            {
                LineNo = lineNo,
                LineType = "Item",
                ItemId = item.Id,
                Description = l.Description?.Trim() ?? item.Name,
                Qty = iQty,
                UnitPrice = iPrice,
                Amount = iAmount,
                TaxIds = iTaxIds,
                LotNo = l.Lot,
                SerialNo = l.Serial,
                Expiry = l.Expiry,
                UnitOfMeasure = l.UnitOfMeasure ?? item.Unit,
                VariantCode = l.VariantCode,
                OrigLine = l.OrigLine ?? -1,
                OrigIleNo = l.OrigIleNo ?? 0,
                Dept = l.Dept,
                Project = l.Project
            });
        }

        return built;
    }

    static (decimal Qty, decimal UnitPrice, decimal Amount) ResolveAmounts(NoteDraftLineReq l, int decimals, decimal? fallbackPrice)
    {
        var qty = l.Qty is > 0m ? l.Qty.Value : 1m;
        if (l.UnitPrice is > 0m)
        {
            var up = l.UnitPrice.Value;
            return (qty, up, Money.Round(qty * up, decimals));
        }
        if (l.Amount is > 0m)
        {
            var amt = Money.Round(l.Amount.Value, decimals);
            var up = qty == 1m ? amt : Math.Round(amt / qty, 6, MidpointRounding.AwayFromZero);
            return (qty, up, amt);
        }
        if (fallbackPrice is > 0m)
        {
            var up = fallbackPrice.Value;
            return (qty, up, Money.Round(qty * up, decimals));
        }
        return (qty, 0m, 0m);
    }

    static LocationId ResolveNoteLocation(BcMaster m, NoteDocKind kind, string? locationName, List<NoteDraftLine> lines)
    {
        var needsInventoryLoc = !kind.IsDebitNote()
            && lines.Any(l => l.LineType == "Item" && m.ItemById(l.ItemId)?.Type == ItemType.Inventory);
        if (!string.IsNullOrWhiteSpace(locationName) || needsInventoryLoc)
            return m.RequireLocationId(locationName, $"{kind.Text()}创建");
        return m.DefaultLocationForNew != 0 ? LocationId.From(m.DefaultLocationForNew) : LocationId.None;
    }

    public static NoteDraft NewNoteDraft(GlBook gl, NoteDocKind kind, NoteDraftReq r)
    {
        var m = gl.M;
        var isSales = kind.IsSales();
        var contact = ResolveContact(m, r.Contact, isSales);
        var date = (r.Date ?? gl.Today()).Date;
        var currency = r.CurrencyCode ?? contact.Currency;
        if (currency != "") gl.Cur(currency);

        var reqLines = r.Lines ?? new List<NoteDraftLineReq>();
        if (reqLines.Count == 0) throw new ValidationDomainException($"{kind.Text()}至少需要一行明细");

        if (!string.IsNullOrWhiteSpace(r.AppliesToDocNo))
            ValidateReferenceInvoice(gl, kind, r.AppliesToDocNo.Trim());

        var lines = BuildLines(gl, kind, contact, date, currency, reqLines);
        var locId = ResolveNoteLocation(m, kind, r.Location, lines);

        var draft = new NoteDraft
        {
            Id = m.NextId(),
            No = $"{kind.DraftPrefix()}-{NextDraftNo(m, kind):000}",
            Kind = kind,
            ContactId = ContactId.From(contact.Id),
            Date = date,
            LocationId = locId,
            Currency = currency,
            ExtDocNo = r.ExternalDocNo?.Trim() ?? "",
            AppliesToDocNo = r.AppliesToDocNo?.Trim() ?? "",
            ReasonCode = r.ReasonCode?.Trim() ?? "",
            ExactCostReversing = r.ExactCostReversing,
            Status = NoteStatus.Draft,
            Lines = lines
        };
        m.NoteDrafts.Add(draft);
        DraftLog.Created(m, draft.Kind.Text(), draft.No);
        return draft;
    }

    static GlDoc ValidateReferenceInvoice(GlBook gl, NoteDocKind kind, string docNo)
    {
        var orig = gl.Doc(docNo) ?? throw new NotFoundDomainException($"找不到原单据：{docNo}");
        if (!orig.Posted) throw new ValidationDomainException($"原单据 {orig.No} 尚未过账");
        var expected = kind.IsSales() ? GlKind.SalesInvoice : GlKind.PurchaseInvoice;
        if (orig.Kind != expected)
            throw new ValidationDomainException($"{kind.Text()}只能关联已过账的{expected.Text()}（{orig.No} 是{orig.Kind.Text()}）");
        return orig;
    }

    public static NoteDraft CopyFromInvoice(GlBook gl, NoteDocKind kind, CopyFromInvoiceReq r)
    {
        var m = gl.M;
        var orig = ValidateReferenceInvoice(gl, kind, r.InvoiceNo.Trim());
        var date = (r.Date ?? gl.Today()).Date;
        var decimals = gl.DecimalsOf(orig.Currency);
        var returned = kind.IsDebitNote() ? new Dictionary<int, decimal>() : gl.ReturnedQtys(orig);

        var picks = new List<(int Idx, GlLine Orig, decimal Qty)>();
        if (r.Lines == null || r.Lines.Count == 0)
        {
            for (var i = 0; i < orig.Lines.Count; i++)
            {
                var ol = orig.Lines[i];
                if (ol.ChargeNo != null || ol.ItemId == 0) continue;
                var rem = kind.IsDebitNote() ? Math.Abs(ol.Qty) : Math.Abs(ol.Qty) - returned.GetValueOrDefault(i);
                if (rem > 0m) picks.Add((i, ol, rem));
            }
            if (picks.Count == 0)
                throw new ValidationDomainException($"{orig.No} 没有可复制的明细行");
        }
        else
        {
            var seen = new HashSet<int>();
            foreach (var rl in r.Lines)
            {
                var idx = rl.LineNo - 1;
                if (idx < 0 || idx >= orig.Lines.Count)
                    throw new ValidationDomainException($"{orig.No} 不存在第 {rl.LineNo} 行");
                if (!seen.Add(idx))
                    throw new ValidationDomainException($"请求中第 {rl.LineNo} 行重复");
                var ol = orig.Lines[idx];
                if (ol.ChargeNo != null || ol.ItemId == 0)
                    throw new ValidationDomainException($"{orig.No} 第 {rl.LineNo} 行不是商品行");
                if (rl.Qty <= 0m)
                    throw new ValidationDomainException($"第 {rl.LineNo} 行数量必须大于 0");
                if (!kind.IsDebitNote())
                {
                    var rem = Math.Abs(ol.Qty) - returned.GetValueOrDefault(idx);
                    if (rl.Qty > rem)
                        throw new ValidationDomainException($"第 {rl.LineNo} 行最多还能冲减 {rem:0.####}，不能填 {rl.Qty:0.####}");
                }
                picks.Add((idx, ol, rl.Qty));
            }
        }

        var draft = new NoteDraft
        {
            Id = m.NextId(),
            No = $"{kind.DraftPrefix()}-{NextDraftNo(m, kind):000}",
            Kind = kind,
            ContactId = ContactId.From(orig.ContactId),
            Date = date,
            LocationId = LocationId.From(orig.LocationId),
            Currency = orig.Currency,
            ExtDocNo = r.ExternalDocNo?.Trim() ?? orig.ExtDocNo,
            AppliesToDocNo = orig.No,
            ReasonCode = r.ReasonCode?.Trim() ?? (kind.IsDebitNote() ? "PRICE-ADJ" : "RETURN"),
            ExactCostReversing = r.ExactCostReversing,
            Status = NoteStatus.Draft,
            Lines = picks.Select((p, idx) =>
            {
                var item = m.ItemById(p.Orig.ItemId)!;
                var origIle = p.Orig.ShipmentIleNo != 0 ? p.Orig.ShipmentIleNo
                    : p.Orig.ReceiptIleNo != 0 ? p.Orig.ReceiptIleNo
                    : p.Orig.IleNo;
                return new NoteDraftLine
                {
                    LineNo = idx + 1,
                    LineType = "Item",
                    ItemId = item.Id,
                    Description = item.Name,
                    Qty = p.Qty,
                    UnitPrice = p.Orig.Price,
                    Amount = Money.Round(p.Qty * p.Orig.Price, decimals),
                    TaxIds = p.Orig.TaxIds.ToList(),
                    LotNo = p.Orig.LotNo,
                    SerialNo = p.Orig.SerialNo,
                    Expiry = p.Orig.Expiry,
                    UnitOfMeasure = p.Orig.UnitOfMeasure ?? item.Unit,
                    VariantCode = p.Orig.VariantCode,
                    OrigLine = p.Idx,
                    OrigIleNo = origIle,
                    Dept = p.Orig.Dept,
                    Project = p.Orig.Project
                };
            }).ToList()
        };
        m.NoteDrafts.Add(draft);
        DraftLog.Created(m, draft.Kind.Text(), draft.No);
        return draft;
    }

    public static NoteDraft UpdateNoteDraft(GlBook gl, string no, NoteDraftReq r)
    {
        var m = gl.M;
        var draft = Draft(m, no);
        if (draft.Status != NoteStatus.Draft)
            throw new ValidationDomainException($"{draft.No} 状态为{draft.Status.Text()}，仅草稿可以修改");

        var isSales = draft.Kind.IsSales();
        var contact = ResolveContact(m, r.Contact, isSales);
        var date = (r.Date ?? draft.Date).Date;
        var currency = r.CurrencyCode ?? contact.Currency;
        if (currency != "") gl.Cur(currency);

        var reqLines = r.Lines ?? new List<NoteDraftLineReq>();
        if (reqLines.Count == 0) throw new ValidationDomainException($"{draft.Kind.Text()}至少需要一行明细");
        if (!string.IsNullOrWhiteSpace(r.AppliesToDocNo))
            ValidateReferenceInvoice(gl, draft.Kind, r.AppliesToDocNo.Trim());

        var lines = BuildLines(gl, draft.Kind, contact, date, currency, reqLines);
        var locId = ResolveNoteLocation(m, draft.Kind, r.Location, lines);

        var before = DraftLog.Snap(m, draft);
        draft.ContactId = ContactId.From(contact.Id);
        draft.Date = date;
        draft.LocationId = locId;
        draft.Currency = currency;
        draft.ExtDocNo = r.ExternalDocNo?.Trim() ?? "";
        draft.AppliesToDocNo = r.AppliesToDocNo?.Trim() ?? "";
        draft.ReasonCode = r.ReasonCode?.Trim() ?? "";
        draft.ExactCostReversing = r.ExactCostReversing;
        draft.Lines = lines;
        DraftLog.Changed(m, draft.Kind.Text(), draft.No, before, draft);
        return draft;
    }

    public static void DeleteNoteDraft(GlBook gl, string no)
    {
        var draft = Draft(gl.M, no);
        if (draft.Status != NoteStatus.Draft)
            throw new ValidationDomainException($"{draft.No} 状态为{draft.Status.Text()}，仅草稿可以删除");
        gl.M.NoteDrafts.Remove(draft);
        DraftLog.Deleted(gl.M, draft.Kind.Text(), draft.No);
    }

    public static (NoteDraft Draft, GlDoc Doc) PostNoteDraft(GlBook gl, string no, PostNoteReq? r = null)
    {
        var m = gl.M;
        var draft = Draft(m, no);
        if (draft.Status != NoteStatus.Draft)
            throw new ValidationDomainException($"{draft.No} 状态为{draft.Status.Text()}，不能重复过账");
        if (draft.Lines.Count == 0)
            throw new ValidationDomainException($"{draft.No} 没有明细行，不能过账");

        var before = JsonSerializer.Serialize(draft);
        try
        {
            return gl.Atomic(() =>
            {
                var glKind = draft.Kind.ToGlKind();
                var postDate = (r?.Date ?? draft.Date).Date;
                var d = gl.NewDoc(glKind, postDate);
                d.ContactId = draft.ContactId;
                d.LocationId = draft.LocationId;
                d.Currency = draft.Currency;
                d.ExtDocNo = string.IsNullOrWhiteSpace(r?.ExternalDocNo) ? draft.ExtDocNo : r.ExternalDocNo.Trim();
                var reason = string.IsNullOrWhiteSpace(r?.ReasonCode) ? draft.ReasonCode : r.ReasonCode.Trim();
                d.ReasonCode = reason == "" ? null : reason;
                d.OriginalDocNo = draft.AppliesToDocNo;
                d.Origin = $"{draft.Kind.Text()} {draft.No}";

                GlDoc? orig = null;
                if (!string.IsNullOrWhiteSpace(draft.AppliesToDocNo))
                {
                    orig = ValidateReferenceInvoice(gl, draft.Kind, draft.AppliesToDocNo);
                    // Only Credit Memos link AppliesToDocId (so PartyEntry auto-applies to open invoice; Debit Notes NEVER cancel/apply to orig).
                    if (!draft.Kind.IsDebitNote())
                        d.AppliesToDocId = DocId.From(orig.Id);
                }

                var contact = m.ContactById(d.ContactId) ?? throw new NotFoundDomainException($"找不到往来方 #{d.ContactId}");
                foreach (var l in draft.Lines)
                {
                    if (l.LineType == "Account")
                    {
                        var qty = l.Qty > 0m ? l.Qty : 1m;
                        var price = l.Qty > 0m && l.UnitPrice > 0m ? l.UnitPrice : l.Amount;
                        d.Lines.Add(new GlLine
                        {
                            AccountId = AccountId.From(l.AccountId),
                            Qty = qty,
                            Price = price,
                            TaxIds = l.TaxIds.ToList(),
                            Memo = l.Description,
                            Dept = l.Dept,
                            Project = l.Project
                        });
                        continue;
                    }

                    if (l.LineType == "Charge")
                    {
                        var ch = m.Charge(l.ChargeNo!);
                        if (glKind == GlKind.PurchaseDebitNote)
                        {
                            var assignTo = l.AssignToDocs.Count > 0
                                ? l.AssignToDocs
                                : (!string.IsNullOrWhiteSpace(draft.AppliesToDocNo) ? new List<string> { draft.AppliesToDocNo } : null);
                            var chargeLine = InventoryCostOps.ChargeLine(gl, d, new LineReq(
                                Item: null, Qty: l.Qty, Price: l.UnitPrice, Tax: null, Account: null, Debit: 0, Credit: 0,
                                Memo: l.Description, Dept: l.Dept, Project: l.Project,
                                Taxes: l.TaxIds.Select(id => m.Tax(id)!.Code).ToList(),
                                Charge: ch.No, AssignMethod: l.AssignMethod, AssignTo: assignTo));
                            chargeLine.Memo = l.Description;
                            d.Lines.Add(chargeLine);
                        }
                        else
                        {
                            d.Lines.Add(new GlLine
                            {
                                ChargeId = ch.Id,
                                ChargeNo = ch.No,
                                Qty = l.Qty,
                                Price = l.UnitPrice,
                                TaxIds = l.TaxIds.ToList(),
                                Memo = l.Description,
                                Dept = l.Dept,
                                Project = l.Project
                            });
                        }
                        continue;
                    }

                    // Item line
                    var item = m.ItemById(l.ItemId) ?? throw new NotFoundDomainException($"找不到商品 #{l.ItemId}");
                    var validOrigLine = !draft.Kind.IsDebitNote() && orig != null && l.OrigLine >= 0 && l.OrigLine < orig.Lines.Count
                        ? l.OrigLine
                        : -1;
                    var applyIle = !draft.Kind.IsDebitNote() && draft.ExactCostReversing ? l.OrigIleNo : 0;

                    if (!draft.Kind.IsDebitNote() && item.Type == ItemType.Inventory && validOrigLine < 0)
                    {
                        var inbound = glKind == GlKind.SalesCreditMemo;
                        var given = l.LotNo != null || l.SerialNo != null
                            ? new List<TrackReq> { new(l.LotNo, l.SerialNo, l.Expiry, Math.Abs(l.Qty)) }
                            : null;
                        var parts = gl.TrackingParts(item, l.Qty, inbound, d.LocationId, given);
                        foreach (var part in parts)
                        {
                            d.Lines.Add(new GlLine
                            {
                                ItemId = ItemId.From(item.Id),
                                Qty = part.Qty,
                                Price = l.UnitPrice,
                                TaxIds = l.TaxIds.ToList(),
                                Memo = l.Description,
                                LotNo = part.Lot,
                                SerialNo = part.Serial,
                                Expiry = part.Expiry,
                                UnitOfMeasure = l.UnitOfMeasure,
                                VariantCode = l.VariantCode,
                                ApplyFromIleNo = applyIle,
                                Dept = l.Dept,
                                Project = l.Project
                            });
                        }
                    }
                    else
                    {
                        d.Lines.Add(new GlLine
                        {
                            ItemId = ItemId.From(item.Id),
                            Qty = l.Qty,
                            Price = l.UnitPrice,
                            TaxIds = l.TaxIds.ToList(),
                            Memo = l.Description,
                            LotNo = l.LotNo,
                            SerialNo = l.SerialNo,
                            Expiry = l.Expiry,
                            UnitOfMeasure = l.UnitOfMeasure,
                            VariantCode = l.VariantCode,
                            OrigLine = validOrigLine,
                            ApplyFromIleNo = applyIle,
                            Dept = l.Dept,
                            Project = l.Project
                        });
                    }
                }

                if (gl.Post(d) is { } err)
                {
                    gl.Docs.Remove(d);
                    throw new ValidationDomainException(err);
                }

                draft.Status = NoteStatus.Posted;
                draft.PostedDocNo = d.No;
                draft.Date = d.Date;
                return (draft, d);
            });
        }
        catch
        {
            var back = JsonSerializer.Deserialize<NoteDraft>(before)!;
            draft.Status = back.Status;
            draft.PostedDocNo = back.PostedDocNo;
            draft.Date = back.Date;
            throw;
        }
    }

    public static (int ApplicationNo, CvEntry CreditMemoEntry) ApplyCreditMemo(GlBook gl, string docNo, ApplyCreditMemoReq r)
    {
        if (r.Targets == null || r.Targets.Count == 0)
            throw new ValidationDomainException("至少需要指定一张待核销的发票或分类账分录");

        // Allow passing either the posted SCM/PCM number or the draft SCMD/PCMD number once posted.
        var resolvedNo = docNo.Trim();
        var maybeDraft = gl.M.NoteDrafts.FirstOrDefault(x => x.No.Equals(resolvedNo, StringComparison.OrdinalIgnoreCase));
        if (maybeDraft != null)
        {
            if (maybeDraft.Status != NoteStatus.Posted || string.IsNullOrWhiteSpace(maybeDraft.PostedDocNo))
                throw new ValidationDomainException($"{maybeDraft.No} 尚未过账，不能核销");
            resolvedNo = maybeDraft.PostedDocNo;
        }

        var cmDoc = gl.Doc(resolvedNo) ?? throw new NotFoundDomainException($"找不到已过账的贷项通知单：{resolvedNo}");
        if (!cmDoc.Posted || cmDoc.Kind is not (GlKind.SalesCreditMemo or GlKind.PurchaseCreditMemo))
            throw new ValidationDomainException($"{cmDoc.No} 不是已过账的销售或采购贷项通知单");

        var side = cmDoc.Kind == GlKind.SalesCreditMemo ? CvSide.Customer : CvSide.Vendor;
        var cmEntry = gl.CvEntries.FirstOrDefault(e => e.Side == side && e.DocId == cmDoc.Id && e.DocNo == cmDoc.No)
            ?? throw new NotFoundDomainException($"找不到 {cmDoc.No} 对应的{side.Text()}分类账分录");
        if (!cmEntry.Open || cmEntry.Remaining == 0m)
            throw new ValidationDomainException($"{cmDoc.No} 已经全部核销结清");

        var entries = new List<ApplyEntryReq>();
        foreach (var t in r.Targets)
        {
            CvEntry targetEntry;
            if (t.EntryNo is int eno && eno > 0)
            {
                targetEntry = gl.Cv(side, eno);
            }
            else if (!string.IsNullOrWhiteSpace(t.DocNo))
            {
                var targetDocNo = t.DocNo.Trim();
                targetEntry = gl.CvEntries.FirstOrDefault(e => e.Side == side && e.DocNo.Equals(targetDocNo, StringComparison.OrdinalIgnoreCase) && e.Open)
                    ?? throw new NotFoundDomainException($"找不到未结清的{side.Text()}单据分录：{targetDocNo}");
            }
            else
            {
                throw new ValidationDomainException("每个核销目标必须指定 docNo 或 entryNo");
            }
            entries.Add(new ApplyEntryReq(targetEntry.No, t.Amount));
        }

        var appNo = gl.PostApplication(new ApplyReq(side == CvSide.Customer ? "customer" : "vendor", cmEntry.No, entries, r.Date));
        return (appNo, cmEntry);
    }

    public static decimal EstimateDraftAmount(NoteDraft draft) =>
        draft.Lines.Sum(l => Math.Abs(l.Amount > 0m ? l.Amount : l.Qty * l.UnitPrice));

    public static decimal EstimateReqAmount(NoteDraftReq r) =>
        (r.Lines ?? []).Sum(l =>
        {
            if (l.Amount is > 0m) return l.Amount.Value;
            var qty = l.Qty is > 0m ? l.Qty.Value : 1m;
            return Math.Abs(qty * (l.UnitPrice ?? 0m));
        });
}

// ---------- Return Order Operations (SRO / PRO) ----------

public static class ReturnOrderOps
{
    static int NextNo(BcMaster m, ReturnOrderSide side)
    {
        var prefix = side.Prefix() + "-";
        return m.ReturnOrders
            .Where(o => o.No.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(o => int.TryParse(o.No[prefix.Length..], out var n) ? n : 0)
            .DefaultIfEmpty(0).Max() + 1;
    }

    public static ReturnOrder Order(BcMaster m, string no) =>
        m.ReturnOrders.FirstOrDefault(o => o.No.Equals(no, StringComparison.OrdinalIgnoreCase))
        ?? throw new NotFoundDomainException($"找不到退货订单：{no}");

    static ReturnOrder OpenOrder(BcMaster m, string no, ReturnOrderSide? expectedSide = null)
    {
        var o = Order(m, no);
        if (expectedSide is { } es && o.Side != es)
            throw new ValidationDomainException($"{o.No} 是{o.Side.Text()}，不能执行{es.Text()}操作");
        if (o.Status != ReturnOrderStatus.Open)
            throw new ValidationDomainException($"{o.No} 已完成");
        return o;
    }

    static GlDoc Guarded(GlBook gl, ReturnOrder o, Func<GlDoc> post)
    {
        var before = JsonSerializer.Serialize(o);
        try { return gl.Atomic(post); }
        catch
        {
            var back = JsonSerializer.Deserialize<ReturnOrder>(before)!;
            o.Lines = back.Lines;
            o.PostedDocs = back.PostedDocs;
            o.Status = back.Status;
            throw;
        }
    }

    static List<(ReturnOrderLine Line, decimal Qty, ReturnActionLineReq? Req)> Pick(
        ReturnOrder o, List<ReturnActionLineReq>? given, Func<ReturnOrderLine, decimal> open, string what)
    {
        if (given == null || given.Count == 0)
            return o.Lines.Where(l => open(l) > 0m).Select(l => (l, open(l), (ReturnActionLineReq?)null)).ToList();

        var picked = new List<(ReturnOrderLine, decimal, ReturnActionLineReq?)>();
        foreach (var g in given.Where(x => x.Qty != 0m))
        {
            var l = o.Lines.FirstOrDefault(x => x.LineNo == g.LineNo)
                ?? throw new ValidationDomainException($"{o.No} 没有第 {g.LineNo} 行");
            if (g.Qty < 0m) throw new ValidationDomainException($"第 {g.LineNo} 行的{what}数量不能小于 0");
            if (g.Qty > open(l)) throw new ValidationDomainException($"第 {g.LineNo} 行最多还能{what} {open(l):0.####}");
            picked.Add((l, g.Qty, g));
        }
        return picked;
    }

    public static ReturnOrder NewReturnOrder(GlBook gl, ReturnOrderReq r)
    {
        var m = gl.M;
        m.RequireTradeFeature(TradeFeature.ReturnOrders, "直接开贷项通知单");
        var side = ReturnOrderText.ParseSide(r.Side);
        var isSales = side == ReturnOrderSide.SalesReturn;
        var use = isSales ? TaxUse.Sale : TaxUse.Purchase;
        var date = (r.Date ?? gl.Today()).Date;

        GlDoc? orig = null;
        if (!string.IsNullOrWhiteSpace(r.OrigInvoiceNo))
        {
            orig = gl.Doc(r.OrigInvoiceNo.Trim()) ?? throw new NotFoundDomainException($"找不到原发票：{r.OrigInvoiceNo}");
            if (!orig.Posted) throw new ValidationDomainException($"原发票 {orig.No} 尚未过账");
            var expectedKind = isSales ? GlKind.SalesInvoice : GlKind.PurchaseInvoice;
            if (orig.Kind != expectedKind)
                throw new ValidationDomainException($"{side.Text()}只能关联{expectedKind.Text()}（{orig.No} 是{orig.Kind.Text()}）");
        }

        Contact contact;
        if (!string.IsNullOrWhiteSpace(r.Contact))
        {
            var key = r.Contact.Trim();
            contact = m.Contacts.FirstOrDefault(c => c.Name.Equals(key, StringComparison.OrdinalIgnoreCase)
                          || c.Code.Equals(key, StringComparison.OrdinalIgnoreCase))
                      ?? GlOps.Named(m.Contacts, c => c.Name, key, isSales ? "客户" : "供应商");
        }
        else if (orig != null)
        {
            contact = m.ContactById(orig.ContactId) ?? throw new NotFoundDomainException($"找不到原发票往来方 #{orig.ContactId}");
        }
        else
        {
            throw new ValidationDomainException("必须指定往来方（contact）或原发票号（origInvoiceNo）");
        }

        if (isSales && !contact.IsCustomer) throw new ValidationDomainException($"{contact.Name} 不是客户");
        if (!isSales && !contact.IsVendor) throw new ValidationDomainException($"{contact.Name} 不是供应商");

        var currency = r.CurrencyCode ?? orig?.Currency ?? contact.Currency;
        if (currency != "") gl.Cur(currency);

        var locId = !string.IsNullOrWhiteSpace(r.Location)
            ? m.RequireLocationId(r.Location, $"{side.Text()}创建")
            : orig != null && orig.LocationId != 0
                ? LocationId.From(orig.LocationId)
                : m.RequireLocationId(null, $"{side.Text()}创建");

        var orderLines = new List<ReturnOrderLine>();
        if (r.Lines == null || r.Lines.Count == 0)
        {
            if (orig == null) throw new ValidationDomainException($"{side.Text()}至少需要一行商品明细");
            var returned = gl.ReturnedQtys(orig);
            for (var i = 0; i < orig.Lines.Count; i++)
            {
                var ol = orig.Lines[i];
                if (ol.ChargeNo != null || ol.ItemId == 0) continue;
                var item = m.ItemById(ol.ItemId)!;
                if (item.Type != ItemType.Inventory) continue;
                var rem = Math.Abs(ol.Qty) - returned.GetValueOrDefault(i);
                if (rem <= 0m) continue;
                var origIleNo = ol.ShipmentIleNo != 0 ? ol.ShipmentIleNo
                    : ol.ReceiptIleNo != 0 ? ol.ReceiptIleNo
                    : ol.IleNo;
                orderLines.Add(new ReturnOrderLine
                {
                    LineNo = orderLines.Count + 1,
                    ItemId = item.Id,
                    Qty = rem,
                    UnitPrice = ol.Price,
                    TaxIds = ol.TaxIds.ToList(),
                    OrigIleNo = origIleNo,
                    OrigLine = i,
                    LotNo = ol.LotNo,
                    SerialNo = ol.SerialNo,
                    Expiry = ol.Expiry,
                    UnitOfMeasure = ol.UnitOfMeasure ?? item.Unit,
                    VariantCode = ol.VariantCode
                });
            }
            if (orderLines.Count == 0)
                throw new ValidationDomainException($"原发票 {orig.No} 没有可退货的库存商品行");
        }
        else
        {
            foreach (var rl in r.Lines)
            {
                var item = GlOps.FindItem(m, rl.Item.Trim());
                if (item.Type != ItemType.Inventory)
                    throw new ValidationDomainException($"{item.Name} 不是库存商品：退货订单仅处理库存商品退货（非库存折让请使用贷项通知单）");
                if (rl.Qty <= 0m) throw new ValidationDomainException($"{item.Name} 的退货数量必须大于 0");
                if (item.Blocked) throw new ValidationDomainException($"商品 {item.Name} 已冻结");

                // Match original invoice line automatically when OrigInvoiceNo is provided
                int matchedIdx = -1;
                GlLine? matchedOl = null;
                if (orig != null)
                {
                    for (var i = 0; i < orig.Lines.Count; i++)
                    {
                        var ol = orig.Lines[i];
                        if (ol.ItemId != item.Id || ol.ChargeNo != null) continue;
                        if (rl.Serial != null && !string.Equals(ol.SerialNo, rl.Serial, StringComparison.OrdinalIgnoreCase)) continue;
                        if (rl.Lot != null && !string.Equals(ol.LotNo, rl.Lot, StringComparison.OrdinalIgnoreCase)) continue;
                        matchedIdx = i;
                        matchedOl = ol;
                        break;
                    }
                }

                var origIleNo = rl.OrigIleNo ?? (matchedOl != null
                    ? (matchedOl.ShipmentIleNo != 0 ? matchedOl.ShipmentIleNo
                        : matchedOl.ReceiptIleNo != 0 ? matchedOl.ReceiptIleNo
                        : matchedOl.IleNo)
                    : 0);

                var price = rl.UnitPrice ?? matchedOl?.Price ?? (isSales
                    ? gl.PriceFor(OrderSide.Sales, item, contact.Id, currency, rl.Qty, date) ?? gl.EffectivePrice(item)
                    : gl.ResolvePurchasePrice(item, contact.Id, currency, rl.Qty, date));

                var taxIds = rl.Taxes != null
                    ? rl.Taxes.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => m.TaxByCode(x.Trim()).Id).Distinct().ToList()
                    : matchedOl != null
                        ? matchedOl.TaxIds.ToList()
                        : m.ResolveTaxes(isSales ? item.SalesTaxIds : item.PurchaseTaxIds, contact, use).Select(t => t.Id).ToList();

                orderLines.Add(new ReturnOrderLine
                {
                    LineNo = orderLines.Count + 1,
                    ItemId = item.Id,
                    Qty = rl.Qty,
                    UnitPrice = price,
                    TaxIds = taxIds,
                    OrigIleNo = origIleNo,
                    OrigLine = matchedIdx,
                    LotNo = rl.Lot ?? matchedOl?.LotNo,
                    SerialNo = rl.Serial ?? matchedOl?.SerialNo,
                    Expiry = rl.Expiry ?? matchedOl?.Expiry,
                    UnitOfMeasure = rl.UnitOfMeasure ?? matchedOl?.UnitOfMeasure ?? item.Unit,
                    VariantCode = rl.VariantCode ?? matchedOl?.VariantCode
                });
            }
        }

        var order = new ReturnOrder
        {
            Id = m.NextId(),
            No = $"{side.Prefix()}-{NextNo(m, side):000}",
            Side = side,
            ContactId = ContactId.From(contact.Id),
            Date = date,
            LocationId = locId,
            Currency = currency,
            ExtDocNo = r.ExternalDocNo?.Trim() ?? orig?.ExtDocNo ?? "",
            OrigInvoiceNo = orig?.No ?? "",
            ReasonCode = r.ReasonCode?.Trim() ?? "RETURN",
            ExactCostReversing = r.ExactCostReversing,
            Status = ReturnOrderStatus.Open,
            Lines = orderLines
        };
        m.ReturnOrders.Add(order);
        DraftLog.Created(m, "退货订单", order.No);
        return order;
    }

    /// Sales Return Order -> posts Sales Return Receipt (SRR-xxx): inbound inventory + expected cost (DR 1409 / CR 1406).
    public static GlDoc ReceiveSalesReturn(GlBook gl, string no, ReturnActionReq? r = null)
    {
        var m = gl.M;
        var o = OpenOrder(m, no, ReturnOrderSide.SalesReturn);
        var picks = Pick(o, r?.Lines, l => l.Qty - l.QtyReturned, "退货收货");
        if (picks.Count == 0) throw new ValidationDomainException($"{o.No} 没有待收货的退货行");

        return Guarded(gl, o, () =>
        {
            var postDate = (r?.Date ?? gl.Today()).Date;
            var d = gl.NewDoc(GlKind.SalesReturnReceipt, postDate);
            d.ContactId = o.ContactId;
            d.LocationId = o.LocationId;
            d.Currency = o.Currency;
            d.ExtDocNo = string.IsNullOrWhiteSpace(r?.ExternalDocNo) ? o.ExtDocNo : r.ExternalDocNo.Trim();
            var reason = string.IsNullOrWhiteSpace(r?.ReasonCode) ? o.ReasonCode : r.ReasonCode.Trim();
            d.ReasonCode = reason == "" ? null : reason;
            d.OriginalDocNo = o.OrigInvoiceNo;
            d.Origin = $"{o.Side.Text()} {o.No}";

            foreach (var (line, qty, rq) in picks)
            {
                var item = m.ItemById(line.ItemId)!;
                var lot = rq?.Lot ?? line.LotNo;
                var serial = rq?.Serial ?? line.SerialNo;
                var expiry = rq?.Expiry ?? line.Expiry;
                var given = lot != null || serial != null
                    ? new List<TrackReq> { new(lot, serial, expiry, Math.Abs(qty)) }
                    : null;
                var parts = gl.TrackingParts(item, qty, inbound: true, d.LocationId, given);
                foreach (var part in parts)
                {
                    d.Lines.Add(new GlLine
                    {
                        ItemId = ItemId.From(item.Id),
                        Qty = part.Qty,
                        Price = line.UnitPrice,
                        Memo = $"{o.No} 第 {line.LineNo} 行",
                        LotNo = part.Lot,
                        SerialNo = part.Serial,
                        Expiry = part.Expiry,
                        UnitOfMeasure = line.UnitOfMeasure,
                        VariantCode = line.VariantCode,
                        ApplyFromIleNo = o.ExactCostReversing ? line.OrigIleNo : 0
                    });
                }
            }

            if (gl.Post(d) is { } err) { gl.Docs.Remove(d); throw new ValidationDomainException(err); }

            var idx = 0;
            foreach (var (line, qty, _) in picks)
            {
                var left = qty;
                while (left > 0m && idx < d.Lines.Count)
                {
                    var dl = d.Lines[idx];
                    line.ReceiptsOrShipments.Add(new ReturnFulfillmentRef
                    {
                        DocNo = d.No,
                        LineNo = idx + 1,
                        IleNo = dl.IleNo,
                        Qty = dl.Qty
                    });
                    left -= dl.Qty;
                    idx++;
                }
                line.QtyReturned += qty;
            }
            o.PostedDocs.Add(d.No);
            return d;
        });
    }

    /// Purchase Return Order -> posts Purchase Return Shipment (PRS-xxx): outbound inventory + expected cost (CR 1409 / DR 220202).
    public static GlDoc ShipPurchaseReturn(GlBook gl, string no, ReturnActionReq? r = null)
    {
        var m = gl.M;
        var o = OpenOrder(m, no, ReturnOrderSide.PurchaseReturn);
        var picks = Pick(o, r?.Lines, l => l.Qty - l.QtyReturned, "退货发货");
        if (picks.Count == 0) throw new ValidationDomainException($"{o.No} 没有待发货的退货行");

        return Guarded(gl, o, () =>
        {
            var postDate = (r?.Date ?? gl.Today()).Date;
            var d = gl.NewDoc(GlKind.PurchaseReturnShipment, postDate);
            d.ContactId = o.ContactId;
            d.LocationId = o.LocationId;
            d.Currency = o.Currency;
            d.ExtDocNo = string.IsNullOrWhiteSpace(r?.ExternalDocNo) ? o.ExtDocNo : r.ExternalDocNo.Trim();
            var reason = string.IsNullOrWhiteSpace(r?.ReasonCode) ? o.ReasonCode : r.ReasonCode.Trim();
            d.ReasonCode = reason == "" ? null : reason;
            d.OriginalDocNo = o.OrigInvoiceNo;
            d.Origin = $"{o.Side.Text()} {o.No}";

            foreach (var (line, qty, rq) in picks)
            {
                var item = m.ItemById(line.ItemId)!;
                var lot = rq?.Lot ?? line.LotNo;
                var serial = rq?.Serial ?? line.SerialNo;
                var expiry = rq?.Expiry ?? line.Expiry;
                var given = lot != null || serial != null
                    ? new List<TrackReq> { new(lot, serial, expiry, Math.Abs(qty)) }
                    : null;
                var parts = gl.TrackingParts(item, qty, inbound: false, d.LocationId, given);
                foreach (var part in parts)
                {
                    d.Lines.Add(new GlLine
                    {
                        ItemId = ItemId.From(item.Id),
                        Qty = part.Qty,
                        Price = line.UnitPrice,
                        Memo = $"{o.No} 第 {line.LineNo} 行",
                        LotNo = part.Lot,
                        SerialNo = part.Serial,
                        Expiry = part.Expiry,
                        UnitOfMeasure = line.UnitOfMeasure,
                        VariantCode = line.VariantCode,
                        ApplyFromIleNo = o.ExactCostReversing ? line.OrigIleNo : 0
                    });
                }
            }

            if (gl.Post(d) is { } err) { gl.Docs.Remove(d); throw new ValidationDomainException(err); }

            var idx = 0;
            foreach (var (line, qty, _) in picks)
            {
                var left = qty;
                while (left > 0m && idx < d.Lines.Count)
                {
                    var dl = d.Lines[idx];
                    line.ReceiptsOrShipments.Add(new ReturnFulfillmentRef
                    {
                        DocNo = d.No,
                        LineNo = idx + 1,
                        IleNo = dl.IleNo,
                        Qty = dl.Qty
                    });
                    left -= dl.Qty;
                    idx++;
                }
                line.QtyReturned += qty;
            }
            o.PostedDocs.Add(d.No);
            return d;
        });
    }

    /// Undo Sales Return Receipt (whole or partial): reverses expected cost (CR 1409 / DR 1406) with zero 1901 pollution and updates SRO QtyReturned.
    public static GlDoc UndoReturnReceipt(GlBook gl, string receiptNo, UndoLinesReq? r = null)
    {
        var srr = gl.Doc(receiptNo) ?? throw new NotFoundDomainException($"找不到销售退货收货单：{receiptNo}");
        if (srr.Kind != GlKind.SalesReturnReceipt || !srr.Posted)
            throw new ValidationDomainException($"{receiptNo} 不是已过账的销售退货收货单");
        if (srr.AppliesToDocId != 0)
            throw new ValidationDomainException($"{receiptNo} 本身是撤销单，不能再次撤销");

        var partialLines = r?.Lines is { Count: > 0 } ? r.Lines : null;
        var orders = gl.M.ReturnOrders.Where(o => o.Lines.Any(l => l.ReceiptsOrShipments.Any(x => x.DocNo.Equals(srr.No, StringComparison.OrdinalIgnoreCase)))).ToList();
        var before = orders.Select(o => JsonSerializer.Serialize(o)).ToList();
        try
        {
            return gl.Atomic(() =>
            {
                var undoByLine = partialLines != null
                    ? partialLines.ToDictionary(x => x.LineNo, x => x.Qty)
                    : Enumerable.Range(1, srr.Lines.Count).ToDictionary(i => i, i =>
                    {
                        var ile = gl.Iles[srr.Lines[i - 1].IleNo - 1];
                        return ile.Qty - gl.Values.Where(v => v.IleNo == ile.No).Sum(v => v.InvoicedQty);
                    });

                var effectivePartial = partialLines ?? undoByLine.Where(kv => kv.Value > 0m)
                    .Select(kv => new GlBook.ReturnLineReq(kv.Key, kv.Value)).ToList();
                if (effectivePartial.Count == 0)
                    throw new ValidationDomainException($"{srr.No} 没有可撤销的未开贷项退货收货行");

                var d = gl.Correction(srr, (r?.Date ?? srr.Date).Date, effectivePartial);
                d.Correction = gl.CorrectionDefault;
                d.ReasonCode = r?.ReasonCode;
                d.Origin = partialLines == null ? $"撤销销售退货收货 {srr.No}" : $"部分撤销销售退货收货 {srr.No}";
                if (gl.Post(d) is { } err) { gl.Docs.Remove(d); throw new ValidationDomainException(err); }

                foreach (var line in orders.SelectMany(o => o.Lines))
                {
                    foreach (var rf in line.ReceiptsOrShipments.Where(x => x.DocNo.Equals(srr.No, StringComparison.OrdinalIgnoreCase)))
                    {
                        if (!undoByLine.TryGetValue(rf.LineNo, out var uQty) || uQty <= 0m) continue;
                        rf.QtyUndone += uQty;
                        line.QtyReturned -= uQty;
                    }
                }
                foreach (var o in orders)
                {
                    o.PostedDocs.Add(d.No);
                    if (o.Status == ReturnOrderStatus.Completed && o.Lines.Any(l => l.QtyCredited < l.Qty))
                        o.Status = ReturnOrderStatus.Open;
                }
                return d;
            });
        }
        catch
        {
            for (var i = 0; i < orders.Count; i++)
            {
                var back = JsonSerializer.Deserialize<ReturnOrder>(before[i])!;
                orders[i].Lines = back.Lines;
                orders[i].PostedDocs = back.PostedDocs;
                orders[i].Status = back.Status;
            }
            throw;
        }
    }

    /// Undo Purchase Return Shipment (whole or partial): reverses expected cost (DR 1409 / CR 220202) with zero 1901 pollution and updates PRO QtyReturned.
    public static GlDoc UndoReturnShipment(GlBook gl, string shipmentNo, UndoLinesReq? r = null)
    {
        var prs = gl.Doc(shipmentNo) ?? throw new NotFoundDomainException($"找不到采购退货发货单：{shipmentNo}");
        if (prs.Kind != GlKind.PurchaseReturnShipment || !prs.Posted)
            throw new ValidationDomainException($"{shipmentNo} 不是已过账的采购退货发货单");
        if (prs.AppliesToDocId != 0)
            throw new ValidationDomainException($"{shipmentNo} 本身是撤销单，不能再次撤销");

        var partialLines = r?.Lines is { Count: > 0 } ? r.Lines : null;
        var orders = gl.M.ReturnOrders.Where(o => o.Lines.Any(l => l.ReceiptsOrShipments.Any(x => x.DocNo.Equals(prs.No, StringComparison.OrdinalIgnoreCase)))).ToList();
        var before = orders.Select(o => JsonSerializer.Serialize(o)).ToList();
        try
        {
            return gl.Atomic(() =>
            {
                var undoByLine = partialLines != null
                    ? partialLines.ToDictionary(x => x.LineNo, x => x.Qty)
                    : Enumerable.Range(1, prs.Lines.Count).ToDictionary(i => i, i =>
                    {
                        var ile = gl.Iles[prs.Lines[i - 1].IleNo - 1];
                        return Math.Abs(ile.Qty) - Math.Abs(gl.Values.Where(v => v.IleNo == ile.No).Sum(v => v.InvoicedQty));
                    });

                var effectivePartial = partialLines ?? undoByLine.Where(kv => kv.Value > 0m)
                    .Select(kv => new GlBook.ReturnLineReq(kv.Key, kv.Value)).ToList();
                if (effectivePartial.Count == 0)
                    throw new ValidationDomainException($"{prs.No} 没有可撤销的未开贷项退货发货行");

                var d = gl.Correction(prs, (r?.Date ?? prs.Date).Date, effectivePartial);
                d.Correction = gl.CorrectionDefault;
                d.ReasonCode = r?.ReasonCode;
                d.Origin = partialLines == null ? $"撤销采购退货发货 {prs.No}" : $"部分撤销采购退货发货 {prs.No}";
                if (gl.Post(d) is { } err) { gl.Docs.Remove(d); throw new ValidationDomainException(err); }

                foreach (var line in orders.SelectMany(o => o.Lines))
                {
                    foreach (var rf in line.ReceiptsOrShipments.Where(x => x.DocNo.Equals(prs.No, StringComparison.OrdinalIgnoreCase)))
                    {
                        if (!undoByLine.TryGetValue(rf.LineNo, out var uQty) || uQty <= 0m) continue;
                        rf.QtyUndone += uQty;
                        line.QtyReturned -= uQty;
                    }
                }
                foreach (var o in orders)
                {
                    o.PostedDocs.Add(d.No);
                    if (o.Status == ReturnOrderStatus.Completed && o.Lines.Any(l => l.QtyCredited < l.Qty))
                        o.Status = ReturnOrderStatus.Open;
                }
                return d;
            });
        }
        catch
        {
            for (var i = 0; i < orders.Count; i++)
            {
                var back = JsonSerializer.Deserialize<ReturnOrder>(before[i])!;
                orders[i].Lines = back.Lines;
                orders[i].PostedDocs = back.PostedDocs;
                orders[i].Status = back.Status;
            }
            throw;
        }
    }

    /// Credit a Return Order (full or partial) from its received (SRR) or shipped (PRS) return lines -> posts SCM-xxx or PCM-xxx.
    public static GlDoc CreditReturnOrder(GlBook gl, string no, ReturnActionReq? r = null)
    {
        var m = gl.M;
        var o = OpenOrder(m, no);
        var picks = Pick(o, r?.Lines, l => l.QtyReturned - l.QtyCredited, "开具贷项");
        if (picks.Count == 0)
            throw new ValidationDomainException($"{o.No} 没有已退货且尚未开具贷项的数量");

        return Guarded(gl, o, () =>
        {
            var isSales = o.Side == ReturnOrderSide.SalesReturn;
            var postDate = (r?.Date ?? gl.Today()).Date;
            var d = gl.NewDoc(isSales ? GlKind.SalesCreditMemo : GlKind.PurchaseCreditMemo, postDate);
            d.ContactId = o.ContactId;
            d.LocationId = o.LocationId;
            d.Currency = o.Currency;
            d.ExtDocNo = string.IsNullOrWhiteSpace(r?.ExternalDocNo) ? o.ExtDocNo : r.ExternalDocNo.Trim();
            var reason = string.IsNullOrWhiteSpace(r?.ReasonCode) ? o.ReasonCode : r.ReasonCode.Trim();
            d.ReasonCode = reason == "" ? null : reason;
            d.OriginalDocNo = o.OrigInvoiceNo;
            d.Origin = $"{o.Side.Text()} {o.No}";

            if (!string.IsNullOrWhiteSpace(o.OrigInvoiceNo) && gl.Doc(o.OrigInvoiceNo) is { Posted: true } origInv)
                d.AppliesToDocId = DocId.From(origInv.Id);

            var plan = new List<(ReturnFulfillmentRef Ref, decimal Qty)>();
            foreach (var (line, qty, _) in picks)
            {
                var left = qty;
                foreach (var rf in line.ReceiptsOrShipments.Where(x => x.OpenToCredit > 0m))
                {
                    if (left <= 0m) break;
                    var take = Math.Min(left, rf.OpenToCredit);
                    var glLine = new GlLine
                    {
                        ItemId = ItemId.From(line.ItemId),
                        Qty = take,
                        Price = line.UnitPrice,
                        TaxIds = line.TaxIds.ToList(),
                        Memo = $"{o.No} 第 {line.LineNo} 行",
                        OrigLine = d.AppliesToDocId != 0 ? line.OrigLine : -1,
                        LotNo = line.LotNo,
                        SerialNo = line.SerialNo,
                        Expiry = line.Expiry,
                        UnitOfMeasure = line.UnitOfMeasure,
                        VariantCode = line.VariantCode,
                        ReturnReceiptIleNo = isSales ? rf.IleNo : 0,
                        ReturnShipmentIleNo = isSales ? 0 : rf.IleNo
                    };
                    d.Lines.Add(glLine);
                    plan.Add((rf, take));
                    left -= take;
                }
                if (left > 0m)
                    throw new ValidationDomainException($"{o.No} 第 {line.LineNo} 行可开贷项的退货单数量不足（差 {left:0.####}）");
            }

            if (gl.Post(d) is { } err) { gl.Docs.Remove(d); throw new ValidationDomainException(err); }

            foreach (var (rf, take) in plan) rf.QtyCredited += take;
            foreach (var (line, qty, _) in picks) line.QtyCredited += qty;
            o.PostedDocs.Add(d.No);
            if (o.Lines.All(l => l.QtyCredited >= l.Qty))
                o.Status = ReturnOrderStatus.Completed;
            return d;
        });
    }

    public static decimal EstimateActionAmount(ReturnOrder o, ReturnActionReq? r, Func<ReturnOrderLine, decimal> openQty)
    {
        if (r?.Lines == null || r.Lines.Count == 0)
            return o.Lines.Sum(l => Math.Max(0m, openQty(l)) * l.UnitPrice);
        decimal total = 0m;
        foreach (var g in r.Lines)
        {
            if (g.Qty <= 0m) continue;
            var l = o.Lines.FirstOrDefault(x => x.LineNo == g.LineNo);
            if (l != null) total += g.Qty * l.UnitPrice;
        }
        return total;
    }
}
