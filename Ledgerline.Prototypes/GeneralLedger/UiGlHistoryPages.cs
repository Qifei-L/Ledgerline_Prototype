using System.Runtime.CompilerServices;

namespace Ledgerline.Prototypes.GeneralLedger;

// Read-only G/L history pages, on the desktop:
//   data change-log?from=&to=&table=&type=&search=     变更日志分录 (Change Log Entries): every changed field of master data and setup (BcMaster.Log)
//   data change-log-tables                             the tables that have change log rows (the page's 表 filter)
//   data exch-adj-registers?from=&to=&currency=        汇率调整登记 (Exch. Rate Adjmt. Registers): one row per run × account type × posting group × currency
//   data exch-adj-entries?register=                    the entries one register row adjusted (BC: Exch. Rate Adjmt. Ledger Entries)
// Registers itself when the assembly loads.
public static partial class UiData
{
    [ModuleInitializer]
    internal static void InitGlHistoryPages()
    {
        Sources["change-log"] = ChangeLogRows;
        Sources["change-log-tables"] = (gl, q) => List(gl.M.ChangeLog.GroupBy(c => c.Table).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => R(("table", g.Key), ("label", $"{g.Key}（{g.Count()}）"))), q, ["table"]);
        Sources["exch-adj-registers"] = ExchAdjRegisterRows;
        Sources["exch-adj-entries"] = ExchAdjEntryRows;
    }

    // ---------- 变更日志分录 ----------

    static object ChangeLogRows(GlBook gl, IQueryCollection q)
    {
        DateTime? from = Date(q, "from"), to = Date(q, "to");
        string? table = Str(q, "table"), type = Str(q, "type"), record = Str(q, "record");
        var rows = gl.M.ChangeLog
            .Where(c => (from == null || c.Time.Date >= from) && (to == null || c.Time.Date <= to) && (table == null || c.Table == table)
                && (type == null || c.Type == type) && (record == null || c.Record == record))
            .OrderBy(c => c.No)
            .Select(c => R(("entryNo", c.No), ("dateTime", c.Time.ToString("yyyy-MM-dd HH:mm:ss")), ("date", D(c.Time)), ("userId", c.User),
                ("tableCaption", c.Table), ("primaryKey", c.Record), ("fieldCaption", c.Field), ("typeOfChange", c.Type),
                ("oldValue", c.Old), ("newValue", c.New), ("muted", c.Type == "删除")));
        return List(rows, q, ["tableCaption", "primaryKey", "fieldCaption", "oldValue", "newValue", "userId"]);
    }

    // ---------- 汇率调整登记 ----------

    static string AdjTypeKey(string t) => t == CvSide.Customer.Text() ? "customer" : t == CvSide.Vendor.Text() ? "vendor" : "bank";

    static string? DetailedPage(string t) => t == CvSide.Customer.Text() ? "ar.detailed-entries" : t == CvSide.Vendor.Text() ? "ap.detailed-entries" : null;

    static object ExchAdjRegisterRows(GlBook gl, IQueryCollection q)
    {
        DateTime? from = Date(q, "from"), to = Date(q, "to");
        var cur = Str(q, "currency");
        var rows = gl.ExchAdjRegisters
            .Where(x => (from == null || x.PostingDate >= from) && (to == null || x.PostingDate <= to) && (cur == null || x.Currency == cur))
            .OrderBy(x => x.No)
            .Select(x => R(("no", x.No), ("postingDate", D(x.PostingDate)), ("endDate", D(x.EndDate)), ("documentNo", x.DocNo),
                ("accountType", x.AccountType), ("accountTypeKey", AdjTypeKey(x.AccountType)), ("detailedPage", DetailedPage(x.AccountType)), ("postingGroup", x.Group), ("currencyCode", x.Currency),
                ("adjustmentRate", x.Rate), ("adjustedBase", x.AdjustedBase), ("adjustedBaseLcy", x.AdjustedBaseLcy), ("adjustedAmount", x.AdjustedAmount),
                ("newBaseLcy", x.AdjustedBaseLcy + x.AdjustedAmount), ("entries", x.Entries), ("registerNo", x.RegisterNo),
                ("glFrom", gl.Registers.FirstOrDefault(g => g.No == x.RegisterNo)?.From), ("glTo", gl.Registers.FirstOrDefault(g => g.No == x.RegisterNo)?.To)));
        return List(rows, q, ["documentNo", "postingGroup", "currencyCode", "accountType"], "adjustedAmount");
    }

    /// The entries behind one register row: customer / vendor ledger entries with the 未实现收益 / 未实现损失 detailed entry this run
    /// wrote (base = the remaining amount before it, in the currency and in LCY), or the bank account's adjustment entry.
    static object ExchAdjEntryRows(GlBook gl, IQueryCollection q)
    {
        var no = int.TryParse(Str(q, "register"), out var n) ? n : throw new ArgumentException("请指定汇率调整登记编号（register）");
        var reg = gl.ExchAdjRegisters.FirstOrDefault(x => x.No == no) ?? throw new ArgumentException($"没有汇率调整登记 #{no}");
        var rows = new List<Row>();
        if (reg.AccountType == "银行账户")
        {
            var b = gl.M.BankAccounts.FirstOrDefault(x => x.Code == reg.Group);
            foreach (var be in gl.BankEntries.Where(e => e.RegisterNo == reg.RegisterNo && e.Bank == reg.Group && e.DocNo == reg.DocNo))
            {
                var before = gl.BankEntries.Where(e => e.Bank == be.Bank && e.No < be.No).ToList();
                var baseLcy = before.Sum(e => e.AmountLcy);
                rows.Add(R(("accountType", reg.AccountType), ("accountNo", be.Bank), ("accountName", b?.Name), ("ledgerEntryNo", be.No),
                    ("postingDate", D(be.Date)), ("documentNo", be.DocNo), ("currencyCode", be.Currency), ("base", before.Sum(e => e.Amount)),
                    ("baseLcy", baseLcy), ("adjustmentAmount", be.AmountLcy), ("newLcy", baseLcy + be.AmountLcy),
                    ("entryType", be.AmountLcy > 0 ? "未实现收益" : "未实现损失"), ("registerNo", reg.No)));
            }
        }
        else
        {
            var side = reg.AccountType == CvSide.Customer.Text() ? CvSide.Customer : CvSide.Vendor;
            foreach (var x in gl.DtlEntries.Where(x => x.Side == side && x.RegisterNo == reg.RegisterNo && x.DocNo == reg.DocNo && x.ApplicationNo == 0
                         && x.Type is DtlType.UnrealizedGain or DtlType.UnrealizedLoss && x.Currency == reg.Currency))
            {
                var e = gl.Cv(side, x.EntryNo);
                if (e.PostingGroup != reg.Group) continue;
                var before = gl.DtlOf(e).Where(d => d.No < x.No).ToList();
                var c = gl.M.ContactById(e.ContactId);
                var baseLcy = before.Sum(d => d.AmountLcy);
                rows.Add(R(("accountType", reg.AccountType), ("accountNo", side == CvSide.Customer ? c?.Cust.No : c?.Vend.No), ("accountName", c?.Name),
                    ("ledgerEntryNo", e.No), ("postingDate", D(x.Date)), ("documentNo", x.DocNo), ("originalDocumentType", side == CvSide.Customer ? CustDocText(e.DocType) : e.DocType.Text()),
                    ("originalDocumentNo", e.DocNo), ("dueDate", D(e.DueDate)), ("currencyCode", e.Currency), ("base", before.Sum(d => d.Amount)),
                    ("baseLcy", baseLcy), ("adjustmentAmount", x.AmountLcy), ("newLcy", baseLcy + x.AmountLcy), ("entryType", x.Type.Text()),
                    ("detailedEntryNo", x.No), ("side", side == CvSide.Customer ? "customer" : "vendor"), ("detailedPage", side == CvSide.Customer ? "ar.detailed-entries" : "ap.detailed-entries"), ("registerNo", reg.No)));
            }
        }
        var r = List(rows, q, ["accountNo", "accountName", "originalDocumentNo"], "adjustmentAmount", "baseLcy", "newLcy");
        r["record"] = R(("register", reg.No), ("documentNo", reg.DocNo),
            ("caption", $"汇率调整登记 #{reg.No}：{reg.AccountType} {reg.Group} {reg.Currency}，截至 {D(reg.EndDate)}，调整汇率 {reg.Rate}，调整金额 {reg.AdjustedAmount:N2}"));
        return r;
    }
}
