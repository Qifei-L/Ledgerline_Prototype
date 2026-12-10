using System.Collections;
using System.Reflection;

namespace Ledgerline.Domain.GeneralLedger;

/// The change log of draft documents (voucher documents, receipts, shipments, transfer orders, counts, inventory revaluations, credit / debit memos, return orders, orders and reminders that are not posted yet):
/// one row when created (who, when, which document), after that one row for each field changed (including fields on lines) with the old and new value, one row each for a line added and a line deleted, and one row for deleting the document.
/// Creation does not record field by field. Lines are matched by line number (by order when there is no line number); numbers, accounts, items, warehouses and parties are shown as names. Append-only, no changes or deletions.
public static class DraftLog
{
    /// The fields to record on the document and its lines, and their display names; those not here (status, the number after posting, internal link numbers) are not recorded.
    static Dictionary<string, string> Labels => L.Cached<Dictionary<string, string>>(() => new()
    {
        ["Date"] = L.T("Date"), ["ReceiptDate"] = L.T("Receipt date"), ["PostingDate"] = L.T("Posting date"), ["DocumentDate"] = L.T("Document date"), ["DueDate"] = L.T("Due date"),
        ["ContactId"] = L.T("Customer/vendor"), ["LocationId"] = L.T("Warehouse"), ["FromLocationId"] = L.T("From warehouse"), ["ToLocationId"] = L.T("To warehouse"),
        ["GenBus"] = L.T("Gen. business posting group"), ["ReasonCode"] = L.T("Reason code"), ["Memo"] = L.T("Notes"), ["Comment"] = L.T("Notes"), ["Currency"] = L.T("Currency"),
        ["ExtDocNo"] = L.T("External document no."), ["AppliesToDocNo"] = L.T("Original document"), ["OrigInvoiceNo"] = L.T("Original invoice"), ["ExactCostReversing"] = L.T("Reverse at original cost"),
        ["Terms"] = L.T("Terms"), ["Level"] = L.T("Level"),
        ["LineType"] = L.T("Line type"), ["ItemId"] = L.T("Item"), ["AccountId"] = L.T("Account"), ["ChargeNo"] = L.T("Item charge"), ["Description"] = L.T("Description"),
        ["Qty"] = L.T("Quantity"), ["QtyCounted"] = L.T("Counted quantity"), ["UnitPrice"] = L.T("Unit price"), ["Price"] = L.T("Unit price"), ["UnitCost"] = L.T("Unit cost"), ["Amount"] = L.T("Amount"),
        ["Debit"] = L.T("Debit"), ["Credit"] = L.T("Credit"),
        ["LotNo"] = L.T("Lot no."), ["SerialNo"] = L.T("Serial no."), ["Expiry"] = L.T("Expiry date"), ["UnitOfMeasure"] = L.T("Unit of measure"), ["VariantCode"] = L.T("Variant"),
        ["Dept"] = L.T("Department"), ["Project"] = L.T("Project"), ["DiscountPct"] = L.T("Discount %"), ["Type"] = L.T("Type"), ["DocNo"] = L.T("Document no."), ["Days"] = L.T("Days"),
        ["NewUnitCost"] = L.T("New unit cost"), ["VarianceAccount"] = L.T("Revaluation variance account"),
        ["EntryNo"] = L.T("Entry no."), ["VatDate"] = L.T("VAT date"),
        ["BankAccountId"] = L.T("Bank account"), ["FromBankAccountId"] = L.T("From bank account"), ["ToBankAccountId"] = L.T("To bank account"), ["AmountIn"] = L.T("Transfer-in amount"),
        ["TaxType"] = L.T("Input / output"), ["TaxIds"] = L.T("Tax type"), ["VatBaseAmount"] = L.T("VAT base amount"), ["Allocations"] = L.T("Allocations"),
        ["PaymentTerms"] = L.T("Payment terms"), ["SourceDocNo"] = L.T("Source document"), ["SourceLineNo"] = L.T("Source line"), ["Assignments"] = L.T("Line-by-line assignments"),
        ["PrepaymentPct"] = L.T("Prepayment %"), ["OffsetAccountId"] = L.T("Offset account"), ["Reason"] = L.T("Revaluation reason"), ["ApplyToIleNo"] = L.T("Revalue entry only"),
        ["UpdateStandardCost"] = L.T("Also update standard cost"), ["Applies"] = L.T("Apply to"),
        ["CurrencyRate"] = L.T("Exchange rate"),["LineDiscountPct"] = L.T("Line discount %"), ["PricesIncludeTax"] = L.T("Prices include tax"),
        ["Salesperson"] = L.T("Salesperson / purchaser"), ["ShipTo"] = L.T("Ship-to address"), ["BillTo"] = L.T("Bill-to address"),
        ["ParallelRates"] = L.T("Parallel currency rate"),
        ["PaymentMethod"] = L.T("Payment method"), ["ShipmentMethod"] = L.T("Shipment method"), ["ShippingAgent"] = L.T("Carrier"), ["PackageTrackingNo"] = L.T("Tracking no."),
        ["InvoiceDiscountPct"] = L.T("Invoice discount %"), ["PartyGroup"] = L.T("Customer / vendor posting group"),
        ["DeferralCode"] = L.T("Deferral template"), ["DeferralStart"] = L.T("Deferral start date"), ["DeferralPeriods"] = L.T("Deferral periods"),
    });

    /// Create a draft: one row.
    public static void Created(BcMaster m, string table, string no)
    {
        if (!m.Quiet) m.AppendChange(table, no, L.T("Document"), null, no, L.T("Created"));
    }

    /// Delete a draft: one row.
    public static void Deleted(BcMaster m, string table, string no)
    {
        if (!m.Quiet) m.AppendChange(table, no, L.T("Document"), no, null, L.T("Deleted"));
    }

    /// The state before the change: the fields to record on the document header and each line (display text).
    public static Dictionary<string, string?> Snap(BcMaster m, object doc)
    {
        var d = new Dictionary<string, string?>();
        foreach (var p in Props(doc.GetType()))
        {
            if (p.Name == "Lines")
            {
                if (p.GetValue(doc) is not IEnumerable lines) continue;
                var i = 0;
                foreach (var line in lines)
                {
                    i++;
                    if (line == null) continue;
                    var key = line.GetType().GetProperty("LineNo")?.GetValue(line) is int n && n > 0 ? n : i;
                    d[L.T("Line {0}", key)] = "";
                    foreach (var lp in Props(line.GetType()))
                        if (Labels.TryGetValue(lp.Name, out var label)) d[L.T("Line {0} · {1}", key, label)] = Text(m, lp.Name, lp.GetValue(line));
                }
            }
            else if (Labels.TryGetValue(p.Name, out var label)) d[label] = Text(m, p.Name, p.GetValue(doc));
        }
        return d;
    }

    /// After the change: compared with before, one row for each field changed (old value, new value), and one row each for a line added and a line deleted.
    public static void Changed(BcMaster m, string table, string no, Dictionary<string, string?> before, object doc)
    {
        if (m.Quiet) return;
        var after = Snap(m, doc);
        bool IsLine(string k) => k.StartsWith(L.T("Line ")) && !k.Contains(" · ");
        var added = after.Keys.Where(k => IsLine(k) && !before.ContainsKey(k)).ToList();
        var removed = before.Keys.Where(k => IsLine(k) && !after.ContainsKey(k)).ToList();
        foreach (var k in removed) m.AppendChange(table, no, k, k, null, L.T("Deleted"));
        foreach (var k in added) m.AppendChange(table, no, k, null, k, L.T("Created"));
        bool InLine(string k, List<string> lines) => lines.Any(l => k.StartsWith(l + " · "));
        foreach (var (k, v) in after)
        {
            if (IsLine(k) || InLine(k, added) || !before.TryGetValue(k, out var old)) continue;
            if (old != v) m.AppendChange(table, no, k, old, v, L.T("Changed"));
        }
    }

    static IEnumerable<PropertyInfo> Props(Type t) =>
        t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanRead && p.GetIndexParameters().Length == 0);

    /// Display text: numbers are replaced by names (accounts, items, warehouses, parties), dates by the day, and amounts and quantities with the extra zeros removed.
    static string? Text(BcMaster m, string name, object? v)
    {
        if (v == null) return null;
        var id = v switch { int i => i, ContactId c => c.Value, LocationId l => l.Value, _ => (int?)null };
        if (id is int x && name is "ContactId" or "LocationId" or "FromLocationId" or "ToLocationId" or "ItemId" or "AccountId"
            or "BankAccountId" or "FromBankAccountId" or "ToBankAccountId" or "OffsetAccountId")
        {
            if (x == 0) return "";
            return name switch
            {
                "ContactId" => m.ContactById(x)?.Name ?? $"#{x}",
                "BankAccountId" or "FromBankAccountId" or "ToBankAccountId" => m.BankById(x)?.Code ?? $"#{x}",
                "ItemId" => m.ItemById(x) is { } it ? $"{it.No} {it.Name}" : $"#{x}",
                "AccountId" or "OffsetAccountId" => m.AccLabel(x),
                _ => m.LocationById(x)?.Name ?? $"#{x}",
            };
        }
        // Lists (tax codes, allocation, entry-by-entry allocation): one piece of text per item, separated by commas; tax codes are shown by code.
        if (v is IEnumerable list and not string)
        {
            var parts = list.Cast<object?>().Select(o => o switch
            {
                int t when name == "TaxIds" => m.Tax(t)?.Code ?? $"#{t}",
                AssignReq a => $"#{a.Entry} × {a.Qty:0.######}",
                PaymentApply p => p.Amount is { } amt ? $"#{p.EntryNo} {amt:0.######}" : L.T("#{0} all", p.EntryNo),
                KeyValuePair<string, decimal> kv => $"{kv.Key} {kv.Value:0.######}",
                null => "",
                _ => Text(m, "", o) ?? ""
            }).ToList();
            return parts.Count == 0 ? "" : string.Join(L.T(" / "), parts);
        }
        return v switch
        {
            DateTime dt => dt.TimeOfDay == TimeSpan.Zero ? dt.ToString("yyyy-MM-dd") : dt.ToString("yyyy-MM-dd HH:mm"),
            decimal dec => dec.ToString("0.######"),
            bool b => b ? L.T("Yes") : L.T("No"),
            VatEntryType t => t.Text(),
            _ => v.ToString()
        };
    }
}
