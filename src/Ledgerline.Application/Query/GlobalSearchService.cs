using System.Globalization;
using Ledgerline.Application.Files;
using Ledgerline.Application.FixedAssets;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Query;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Application.Query;

/// Weighted book-scoped Global Search service (Ctrl+K command palette across master data, posted documents,
/// fixed assets, and file attachments) with RBAC-aware kind filtering.
public sealed class GlobalSearchService(
    MultiBookManager books,
    FixedAssetService fixedAssets,
    FileCenterService files,
    AccessControlService access,
    BookCommandExecutor exec)
{
    public const double ScoreExactCode = 100.0;
    public const double ScorePrefix = 85.0;
    public const double ScoreSubstring = 60.0;
    public const double ScoreMultiToken = 50.0;

    public const int DefaultLimit = 30;
    public const int MaxLimit = 200;

    public const string KindAccount = "account";
    public const string KindDocument = "document";
    public const string KindContact = "contact";
    public const string KindItem = "item";
    public const string KindTax = "tax";
    public const string KindFiscalPosition = "fiscal-position";
    public const string KindBankAccount = "bank-account";
    public const string KindFixedAsset = "fixed-asset";
    public const string KindFile = "file";

    /// Executes weighted search across a book's entities, respecting RBAC permissions and optional kind filters.
    public GlobalSearchResponse Search(
        Caller caller,
        string? query,
        IEnumerable<string>? kinds = null,
        int limit = DefaultLimit)
    {
        var (actorUserId, bookId) = (caller.UserId, caller.BookId);
        if (books.FindRecord(bookId) == null)
            throw new NotFoundDomainException(L.T("Book does not exist: #{0}", bookId));

        var term = query?.Trim() ?? "";
        var tokens = term.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var kindFilter = ParseKindFilter(kinds);
        var clampedLimit = Math.Clamp(limit, 1, MaxLimit);

        bool Wants(string canonicalKind) => kindFilter == null || kindFilter.Contains(canonicalKind);

        var canGl = access.HasPermission(actorUserId, bookId, Permissions.GlRead);
        var canAr = access.HasPermission(actorUserId, bookId, Permissions.ArRead);
        var canAp = access.HasPermission(actorUserId, bookId, Permissions.ApRead);
        var canInventory = access.HasPermission(actorUserId, bookId, Permissions.InventoryRead);
        var canTax = access.HasPermission(actorUserId, bookId, Permissions.TaxRead);
        var canBank = access.HasPermission(actorUserId, bookId, Permissions.BankRead);

        var hits = new List<GlobalSearchHit>();

        // 1. Live GlBook entities (read through the unified entry: checks book read permission, one lock to take a consistent snapshot); when the search term is empty only the permission is checked
        var emptyTerm = exec.Read(caller, Permissions.BooksRead, gl =>
        {
            if (term.Length == 0) return true;
            var lcy = gl.M.Company.Currency;
            var contactsById = new Dictionary<int, Contact?>();
            Contact? ContactOf(int id)
            {
                if (!contactsById.TryGetValue(id, out var c)) contactsById[id] = c = gl.M.ContactById(id);
                return c;
            }

            // Accounts
            if (canGl && Wants(KindAccount))
            {
                foreach (var a in gl.M.Accounts)
                {
                    var score = ComputeScore(term, tokens, a.Code, a.Name);
                    if (score <= 0) continue;

                    hits.Add(new GlobalSearchHit(
                        KindAccount,
                        a.Id,
                        a.Code,
                        a.Name,
                        L.T("G/L account · {0}", a.Code),
                        $"/accounts/{a.Id}",
                        score));
                }
            }

            // Posted Documents
            if (canGl && Wants(KindDocument))
            {
                var kindTexts = Enum.GetValues<GlKind>().Select(k => (k, k.Text())).ToList();
                var candidates = gl.Docs.PostedSearchCandidates(term, tokens, kindTexts).Where(x => x.Posted).ToList();
                // The parties of these documents are fetched in one go (not one query per party).
                var wanted = candidates.Select(x => (int)x.ContactId).Where(i => i != 0 && !contactsById.ContainsKey(i)).Distinct().ToList();
                if (wanted.Count > 0)
                {
                    foreach (var ct in gl.M.Contacts.ByIds(wanted)) contactsById[ct.Id] = ct;
                    foreach (var i in wanted) contactsById.TryAdd(i, null);
                }
                foreach (var d in candidates)
                {
                    if (!d.Posted) continue;
                    var contact = ContactOf(d.ContactId);
                    var title = $"{d.Kind.Text()} {d.No}";
                    var score = ComputeScore(
                        term,
                        tokens,
                        d.No,
                        title,
                        d.ExtDocNo,
                        d.Origin,
                        d.Kind.ToString(),
                        contact?.Name,
                        contact?.Code,
                        d.ReasonCode);
                    if (score <= 0) continue;

                    var subtitleParts = new List<string> { d.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
                    if (contact != null) subtitleParts.Add(contact.Name);
                    if (!string.IsNullOrWhiteSpace(d.ExtDocNo)) subtitleParts.Add(d.ExtDocNo);
                    if (!string.IsNullOrWhiteSpace(d.Origin)) subtitleParts.Add(d.Origin);

                    hits.Add(new GlobalSearchHit(
                        KindDocument,
                        d.Id,
                        d.No,
                        title,
                        string.Join(" · ", subtitleParts),
                        $"/documents/{d.Id}",
                        score));
                }
            }

            // Contacts (Customers / Vendors)
            if ((canAr || canAp) && Wants(KindContact))
            {
                foreach (var c in gl.M.Contacts.SearchCandidates(term, tokens))
                {
                    if (!(canAr && canAp) && !((canAr && c.IsCustomer) || (canAp && c.IsVendor)))
                        continue;

                    var score = ComputeScore(
                        term,
                        tokens,
                        c.Code,
                        c.Name,
                        c.SearchName,
                        c.Name2,
                        c.VatRegNo,
                        c.City,
                        c.Country,
                        c.Email,
                        c.Phone);
                    if (score <= 0) continue;

                    var roleLabel = (c.IsCustomer, c.IsVendor) switch
                    {
                        (true, true) => L.T("Customer / vendor"),
                        (true, false) => L.T("Customer"),
                        (false, true) => L.T("Vendor"),
                        _ => L.T("Business partner")
                    };

                    var subtitleParts = new List<string> { roleLabel };
                    if (!string.IsNullOrWhiteSpace(c.VatRegNo)) subtitleParts.Add(c.VatRegNo);
                    if (!string.IsNullOrWhiteSpace(c.City)) subtitleParts.Add(c.City);
                    else if (!string.IsNullOrWhiteSpace(c.Country)) subtitleParts.Add(c.Country);

                    hits.Add(new GlobalSearchHit(
                        KindContact,
                        c.Id,
                        c.Code,
                        c.Name,
                        string.Join(" · ", subtitleParts),
                        $"/contacts/{c.Id}",
                        score));
                }
            }

            // Items
            if (canInventory && Wants(KindItem))
            {
                foreach (var item in gl.M.Items.SearchCandidates(term, tokens))
                {
                    var score = ComputeScore(
                        term,
                        tokens,
                        item.No,
                        item.Name,
                        item.Category,
                        item.Unit,
                        item.GenProd,
                        item.InvGroup);
                    if (score <= 0) continue;

                    var subtitleParts = new List<string> { item.Type.Text(), item.Unit };
                    if (!string.IsNullOrWhiteSpace(item.Category)) subtitleParts.Add(item.Category);

                    hits.Add(new GlobalSearchHit(
                        KindItem,
                        item.Id,
                        item.No,
                        item.Name,
                        string.Join(" · ", subtitleParts),
                        $"/items/{item.Id}",
                        score));
                }
            }

            // Taxes
            if (canTax && Wants(KindTax))
            {
                foreach (var tax in gl.M.Taxes)
                {
                    var title = string.IsNullOrWhiteSpace(tax.Name) ? tax.Code : tax.Name;
                    var score = ComputeScore(
                        term,
                        tokens,
                        tax.Code,
                        title,
                        tax.ReturnForm,
                        tax.RevenueType,
                        tax.TaxPaymentForm,
                        tax.Clause);
                    if (score <= 0) continue;

                    var rateText = tax.AmountType == TaxAmountType.Fixed
                        ? tax.Rate.ToString("0.##", CultureInfo.InvariantCulture)
                        : $"{tax.Rate * 100m:0.##}%";

                    hits.Add(new GlobalSearchHit(
                        KindTax,
                        tax.Id,
                        tax.Code,
                        title,
                        $"{tax.Category.Text()} · {tax.Scope.Text()} · {rateText}",
                        $"/taxes/{tax.Id}",
                        score));
                }
            }

            // Fiscal Positions
            if (canTax && Wants(KindFiscalPosition))
            {
                foreach (var fp in gl.M.FiscalPositions)
                {
                    var title = string.IsNullOrWhiteSpace(fp.Name) ? fp.Code : fp.Name;
                    var score = ComputeScore(term, tokens, fp.Code, title, fp.Description);
                    if (score <= 0) continue;

                    var subtitle = string.IsNullOrWhiteSpace(fp.Description)
                        ? L.T("Tax mapping rule · {0} rules", fp.TaxMaps.Count)
                        : fp.Description;

                    hits.Add(new GlobalSearchHit(
                        KindFiscalPosition,
                        fp.Id,
                        fp.Code,
                        title,
                        subtitle,
                        $"/fiscal-positions/{fp.Id}",
                        score));
                }
            }

            // Bank Accounts
            if (canBank && Wants(KindBankAccount))
            {
                foreach (var bank in gl.M.BankAccounts)
                {
                    var score = ComputeScore(
                        term,
                        tokens,
                        bank.Code,
                        bank.Name,
                        bank.BankAccountNo,
                        bank.Currency,
                        bank.PostingGroup);
                    if (score <= 0) continue;

                    var curr = string.IsNullOrEmpty(bank.Currency) ? lcy : bank.Currency;
                    var subtitle = string.IsNullOrWhiteSpace(bank.BankAccountNo)
                        ? L.T("Bank account · {0}", curr)
                        : $"{curr} · {bank.BankAccountNo}";

                    hits.Add(new GlobalSearchHit(
                        KindBankAccount,
                        bank.Id,
                        bank.Code,
                        bank.Name,
                        subtitle,
                        $"/bank-accounts/{bank.Id}",
                        score));
                }
            }
            return false;
        });
        if (emptyTerm)
            return new GlobalSearchResponse("", 0, []);

        // 2. Fixed Assets
        if (canGl && Wants(KindFixedAsset))
        {
            foreach (var asset in fixedAssets.ListAssets(caller))
            {
                var score = ComputeScore(
                    term,
                    tokens,
                    asset.Code,
                    asset.Name,
                    asset.ClassCode,
                    asset.SubclassCode,
                    asset.LocationCode,
                    asset.SerialNo,
                    asset.ResponsibleEmployee,
                    asset.Notes);
                if (score <= 0) continue;

                var subtitleParts = new List<string> { asset.Status.ToString() };
                if (!string.IsNullOrWhiteSpace(asset.ClassCode)) subtitleParts.Add(asset.ClassCode);
                if (!string.IsNullOrWhiteSpace(asset.LocationCode)) subtitleParts.Add(asset.LocationCode);
                if (!string.IsNullOrWhiteSpace(asset.SerialNo)) subtitleParts.Add(asset.SerialNo);

                hits.Add(new GlobalSearchHit(
                    KindFixedAsset,
                    asset.Id,
                    asset.Code,
                    asset.Name,
                    string.Join(" · ", subtitleParts),
                    $"/books/{bookId}/fixed-assets/{asset.Id}",
                    score));
            }
        }

        // 3. File Attachments
        if (Wants(KindFile))
        {
            foreach (var att in files.ListByBook(caller))
            {
                var code = string.IsNullOrWhiteSpace(att.EntityCode) ? $"FILE-{att.Id}" : att.EntityCode;
                var tagsJoined = att.Tags.Count > 0 ? string.Join(" ", att.Tags) : null;
                var score = ComputeScore(
                    term,
                    tokens,
                    code,
                    att.FileName,
                    att.ContentType,
                    att.EntityType,
                    att.Sha256,
                    tagsJoined);
                if (score <= 0) continue;

                var subtitleParts = new List<string> { att.ContentType, FormatFileSize(att.SizeBytes) };
                if (!string.IsNullOrWhiteSpace(att.EntityType))
                    subtitleParts.Add($"{att.EntityType} {att.EntityCode}".Trim());

                hits.Add(new GlobalSearchHit(
                    KindFile,
                    att.Id,
                    code,
                    att.FileName,
                    string.Join(" · ", subtitleParts),
                    $"/books/{bookId}/files/{att.Id}",
                    score));
            }
        }

        // Rank by score descending, then deterministic kind/code/title order
        var ordered = hits
            .OrderByDescending(h => h.Score)
            .ThenBy(h => h.Kind, StringComparer.OrdinalIgnoreCase)
            .ThenBy(h => h.Code, StringComparer.OrdinalIgnoreCase)
            .ThenBy(h => h.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new GlobalSearchResponse(
            term,
            ordered.Count,
            ordered.Take(clampedLimit).ToList());
    }

    /// Computes weighted match score:
    /// exact code = 100, prefix = 85, substring = 60, multi-token match = 50, no match = 0.
    public static double ComputeScore(
        string term,
        string[] tokens,
        string? code,
        string? title,
        params string?[] extraFields)
    {
        var c = code?.Trim() ?? "";
        var t = title?.Trim() ?? "";

        // 1. Exact code match = 100
        if (c.Length > 0 && c.Equals(term, StringComparison.OrdinalIgnoreCase))
            return ScoreExactCode;

        // 2. Prefix match on code or title = 85
        if ((c.Length > 0 && c.StartsWith(term, StringComparison.OrdinalIgnoreCase))
            || (t.Length > 0 && t.StartsWith(term, StringComparison.OrdinalIgnoreCase)))
            return ScorePrefix;

        // 3. Substring match on code, title, or extra searchable fields = 60
        if ((c.Length > 0 && c.Contains(term, StringComparison.OrdinalIgnoreCase))
            || (t.Length > 0 && t.Contains(term, StringComparison.OrdinalIgnoreCase)))
            return ScoreSubstring;

        foreach (var extra in extraFields)
        {
            if (!string.IsNullOrWhiteSpace(extra) && extra.Contains(term, StringComparison.OrdinalIgnoreCase))
                return ScoreSubstring;
        }

        // 4. Multi-token match = 50 (every whitespace-separated token matches at least one field)
        if (tokens.Length > 1)
        {
            var allMatched = true;
            foreach (var tok in tokens)
            {
                var matched = (c.Length > 0 && c.Contains(tok, StringComparison.OrdinalIgnoreCase))
                    || (t.Length > 0 && t.Contains(tok, StringComparison.OrdinalIgnoreCase));

                if (!matched)
                {
                    foreach (var extra in extraFields)
                    {
                        if (!string.IsNullOrWhiteSpace(extra) && extra.Contains(tok, StringComparison.OrdinalIgnoreCase))
                        {
                            matched = true;
                            break;
                        }
                    }
                }

                if (!matched)
                {
                    allMatched = false;
                    break;
                }
            }

            if (allMatched)
                return ScoreMultiToken;
        }

        return 0.0;
    }

    static HashSet<string>? ParseKindFilter(IEnumerable<string>? kinds)
    {
        if (kinds == null) return null;

        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in kinds)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var canonical = CanonicalizeKind(raw);
            if (canonical != null)
                set.Add(canonical);
        }

        return set.Count == 0 ? null : set;
    }

    static string? CanonicalizeKind(string raw) =>
        raw.Trim().ToLowerInvariant().Replace('_', '-') switch
        {
            "account" or "accounts" or "gl-account" or "gl-accounts" => KindAccount,
            "document" or "documents" or "doc" or "docs" or "posted-doc" or "posted-docs" => KindDocument,
            "contact" or "contacts" or "customer" or "customers" or "vendor" or "vendors" or "party" or "parties" => KindContact,
            "item" or "items" or "product" or "products" => KindItem,
            "tax" or "taxes" => KindTax,
            "fiscal-position" or "fiscal-positions" or "fp" => KindFiscalPosition,
            "bank-account" or "bank-accounts" or "bank" or "banks" => KindBankAccount,
            "fixed-asset" or "fixed-assets" or "asset" or "assets" or "fa" => KindFixedAsset,
            "file" or "files" or "attachment" or "attachments" => KindFile,
            _ => raw.Trim().ToLowerInvariant().Replace('_', '-')
        };

    static string FormatFileSize(long bytes) => bytes switch
    {
        >= 1024 * 1024 => $"{bytes / (1024.0 * 1024.0):0.##} MB",
        >= 1024 => $"{bytes / 1024.0:0.#} KB",
        _ => $"{bytes} B"
    };
}
