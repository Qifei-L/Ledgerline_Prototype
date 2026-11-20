namespace Ledgerline.Prototypes.GeneralLedger;

/// Read-only endpoints for the Slint desktop client: paged lists with totals, plain DTOs.
/// Nothing here writes to the book.
public static class UiApi
{
    static IResult Read(GlBook gl, Func<object> f)
    {
        lock (gl)
        {
            try { return Results.Ok(f()); }
            catch (ArgumentException e) { return Results.BadRequest(new { error = e.Message }); }
        }
    }

    public record UiGlEntry(int No, string Date, string Doc, string AccountCode, string Account, string Memo, decimal Debit, decimal Credit,
        string? Contact, string? Dept, string? Project, int Transaction, string? SourceCode, bool Reversed);

    public record UiGlPage(int Total, int Page, int PageSize, decimal TotalDebit, decimal TotalCredit, long Ms, List<UiGlEntry> Items);

    public static void MapUiApi(this WebApplication app)
    {
        app.UseUiMsgPack();
        var ui = app.MapGroup("/api/ui");

        // G/L entries, filtered and sorted on the server, one page at a time, with totals of the whole filter.
        ui.MapGet("/gl-entries", (GlBook gl, DateTime? from, DateTime? to, string? account, string? doc, string? search,
            string? sort, bool? desc, int? page, int? pageSize) => Read(gl, () =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var s = search?.Trim();
            var rows = gl.Entries
                .Where(e => string.IsNullOrEmpty(account) || gl.AccountMatches(e, account))
                .Where(e => string.IsNullOrEmpty(doc) || e.DocNo == doc)
                .Where(e => (from == null || e.Date >= from) && (to == null || e.Date <= to))
                .Where(e => string.IsNullOrEmpty(s) || e.DocNo.Contains(s, StringComparison.OrdinalIgnoreCase)
                    || e.Memo.Contains(s, StringComparison.OrdinalIgnoreCase)
                    || gl.M.AccLabel(e.AccountId).Contains(s, StringComparison.OrdinalIgnoreCase))
                .ToList();
            IEnumerable<GlEntry> sorted = sort switch
            {
                null or "no" => rows.OrderBy(e => e.No),
                "date" => rows.OrderBy(e => e.Date).ThenBy(e => e.No),
                "doc" => rows.OrderBy(e => e.DocNo, StringComparer.Ordinal).ThenBy(e => e.No),
                "account" => rows.OrderBy(e => gl.M.Acc(e.AccountId)?.Code, StringComparer.Ordinal).ThenBy(e => e.No),
                "debit" => rows.OrderBy(e => e.Debit).ThenBy(e => e.No),
                "credit" => rows.OrderBy(e => e.Credit).ThenBy(e => e.No),
                _ => throw new ArgumentException($"排序字段看不懂：{sort}（no / date / doc / account / debit / credit）")
            };
            if (desc == true) sorted = sorted.Reverse();
            var size = Math.Clamp(pageSize ?? 200, 1, 1000);
            var p = Math.Max(1, page ?? 1);
            var items = sorted.Skip((p - 1) * size).Take(size).Select(e => new UiGlEntry(
                e.No, e.Date.ToString("yyyy-MM-dd"), e.DocNo, gl.M.Acc(e.AccountId)?.Code ?? "", gl.M.AccLabel(e.AccountId), e.Memo,
                e.Debit, e.Credit, gl.M.ContactById(e.ContactId)?.Name, e.Dept, e.Project, e.TransactionNo, e.SourceCode,
                e.ReversedByNo != 0 || e.ReversalOfNo != 0)).ToList();
            return new UiGlPage(rows.Count, p, size, rows.Sum(e => e.Debit), rows.Sum(e => e.Credit), sw.ElapsedMilliseconds, items);
        }));
    }
}
