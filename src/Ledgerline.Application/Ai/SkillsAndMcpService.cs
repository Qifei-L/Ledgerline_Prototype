using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Ledgerline.Application.FixedAssets;
using Ledgerline.Application.Governance;
using Ledgerline.Application.Ledger;
using Ledgerline.Application.Platform;
using Ledgerline.Application.Reporting;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Ai;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Application.Ai;

/// Discovers and caches declarative accounting & regional tax markdown playbooks under Assets/Skills
/// (ported from Rust crates/apps/mcp/src/skills.rs).
public sealed class AccountingSkillsService
{
    readonly object _cacheLock = new();
    string? _resolvedRoot;
    List<AccountingSkillDetail>? _cached;

    public string? SkillsDirectory
    {
        get
        {
            EnsureLoaded();
            return _resolvedRoot;
        }
    }

    public IReadOnlyList<AccountingSkillSummary> ListSkills() =>
        EnsureLoaded()
            .Select(s => new AccountingSkillSummary(s.Id, s.Category, s.Title, s.Content.Length))
            .ToList();

    public AccountingSkillDetail? GetSkill(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        var norm = NormalizeSkillId(id);
        var all = EnsureLoaded();

        // 1. Exact ID match (e.g. "accounting/general-journal", "regions/KH/vat", "system")
        var exact = all.FirstOrDefault(s => s.Id.Equals(norm, StringComparison.OrdinalIgnoreCase));
        if (exact != null) return exact;

        // 2. Short topic match: "general-journal" -> "accounting/general-journal", "KH/vat" -> "regions/KH/vat"
        var byAccounting = all.FirstOrDefault(s => s.Id.Equals($"accounting/{norm}", StringComparison.OrdinalIgnoreCase));
        if (byAccounting != null) return byAccounting;

        var byRegion = all.FirstOrDefault(s => s.Id.Equals($"regions/{norm}", StringComparison.OrdinalIgnoreCase));
        if (byRegion != null) return byRegion;

        // 3. Suffix match on leaf name when unambiguous
        return all.FirstOrDefault(s => s.Id.EndsWith($"/{norm}", StringComparison.OrdinalIgnoreCase));
    }

    public string? GetSystemPrompt() => GetSkill("system")?.Content;

    public void Reload()
    {
        lock (_cacheLock)
        {
            _cached = null;
            _resolvedRoot = null;
        }
    }

    IReadOnlyList<AccountingSkillDetail> EnsureLoaded()
    {
        lock (_cacheLock)
        {
            if (_cached != null) return _cached;

            var root = FindSkillsDirectory();
            _resolvedRoot = root;
            var list = new List<AccountingSkillDetail>();

            if (root != null && Directory.Exists(root))
            {
                var files = Directory.EnumerateFiles(root, "*.md", SearchOption.AllDirectories)
                    .OrderBy(p => p, StringComparer.OrdinalIgnoreCase);

                foreach (var file in files)
                {
                    var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                    var id = rel.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ? rel[..^3] : rel;
                    var slashIdx = id.LastIndexOf('/');
                    var category = slashIdx > 0 ? id[..slashIdx] : "system";
                    var content = File.ReadAllText(file);
                    var title = ExtractTitle(content, id);
                    list.Add(new AccountingSkillDetail(id, category, title, content));
                }
            }

            _cached = list;
            return _cached;
        }
    }

    static string? FindSkillsDirectory()
    {
        string[] probeRoots =
        [
            AppContext.BaseDirectory,
            Directory.GetCurrentDirectory()
        ];

        string[] relativeCandidates =
        [
            Path.Combine("Assets", "Skills"),
            Path.Combine("src", "Ledgerline.Application", "Assets", "Skills"),
            Path.Combine("Ledgerline.Application", "Assets", "Skills")
        ];

        foreach (var start in probeRoots)
        {
            if (string.IsNullOrWhiteSpace(start)) continue;
            var dir = new DirectoryInfo(start);
            for (var depth = 0; depth < 8 && dir != null; depth++)
            {
                foreach (var rel in relativeCandidates)
                {
                    var candidate = Path.Combine(dir.FullName, rel);
                    if (Directory.Exists(candidate))
                        return candidate;
                }
                dir = dir.Parent;
            }
        }

        return null;
    }

    static string NormalizeSkillId(string raw)
    {
        var s = raw.Trim().Replace('\\', '/');
        if (s.StartsWith("skill://", StringComparison.OrdinalIgnoreCase))
            s = s["skill://".Length..];
        s = s.Trim('/');
        if (s.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
            s = s[..^3];
        return s;
    }

    static string ExtractTitle(string markdown, string fallbackId)
    {
        using var reader = new StringReader(markdown);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("# ", StringComparison.Ordinal))
                return trimmed[2..].Trim();
        }
        return fallbackId.Equals("system", StringComparison.OrdinalIgnoreCase)
            ? "Ledgerline AI Accounting Assistant System Prompt"
            : fallbackId;
    }
}

/// MCP Tool Dispatcher with preview-first Two-Phase Confirmation Gate for write tools
/// (ported from Rust crates/apps/mcp/src/confirm.rs & dispatch.rs).
public sealed class McpDispatcherService(
    MultiBookManager books,
    AccessControlService access,
    BookCommandExecutor exec,
    StandardReportService reports,
    FixedAssetService fixedAssets,
    AccountingSkillsService skills,
    IMcpTicketStore? ticketStore = null)
{
    static readonly TimeSpan ConfirmationTtl = TimeSpan.FromMinutes(5);
    static ApprovalRequirement TaxSetup => L.Cached<ApprovalRequirement>(() => ApprovalRequirement.Exempt(L.T("Creates/changes tax types only; nothing is posted")));

    /// Where the tickets of the two-step confirmation are kept: in memory by default; in postgres mode they switch to a table of the management database.
    readonly IMcpTicketStore _tickets = ticketStore ?? throw new ArgumentNullException(nameof(ticketStore));
    readonly object _ticketLock = new();

    static readonly IReadOnlyList<McpToolDefinition> ToolCatalog =
    [
        // ---------- Read Tools (immediate) ----------
        new(
            Name: "list_books",
            Description: "List accounting books accessible to the signed-in user, including code, currency, and role.",
            Category: "platform",
            RequiresConfirmation: false,
            RequiredPermission: Permissions.BooksRead,
            Parameters: new Dictionary<string, string>
            {
                ["includeArchived"] = "boolean? (default false)"
            }),
        new(
            Name: "get_gl_summary",
            Description: "Return a live summary of the book's General Ledger (company profile, posting window, counts, total debits/credits, and active account balances).",
            Category: "gl",
            RequiresConfirmation: false,
            RequiredPermission: Permissions.GlRead,
            Parameters: new Dictionary<string, string>
            {
                ["asOf"] = "string? (YYYY-MM-DD, optional cutoff date for account balances)"
            }),
        new(
            Name: "get_trial_balance",
            Description: "Run the live Trial Balance standard report for an optional date range.",
            Category: "reports",
            RequiresConfirmation: false,
            RequiredPermission: Permissions.ReportsRead,
            Parameters: new Dictionary<string, string>
            {
                ["from"] = "string? (YYYY-MM-DD)",
                ["to"] = "string? (YYYY-MM-DD)"
            }),
        new(
            Name: "list_taxes",
            Description: "List purely configurable tax master definitions (VAT, WHT, Other) in the book.",
            Category: "tax",
            RequiresConfirmation: false,
            RequiredPermission: Permissions.TaxRead,
            Parameters: new Dictionary<string, string>
            {
                ["category"] = "string? (vat | wht | other)"
            }),
        new(
            Name: "compute_tax",
            Description: "Simulate multi-tax / compound tax calculation using the book's TaxEngine.",
            Category: "tax",
            RequiresConfirmation: false,
            RequiredPermission: Permissions.TaxRead,
            Parameters: new Dictionary<string, string>
            {
                ["taxes"] = "string[] (tax codes, e.g. [\"VAT10\"])",
                ["use"] = "string (sale | purchase, default sale)",
                ["amount"] = "decimal (line amount)",
                ["qty"] = "decimal? (default 1)",
                ["doc"] = "string? (invoice | credit-memo, default invoice)",
                ["amountIncludesTax"] = "boolean? (default false)",
                ["fullTaxBase"] = "decimal? (optional, for full-tax lines)"
            }),
        new(
            Name: "get_aged_ar",
            Description: "Run the Aged Accounts Receivable (Customer Aging) report as of a date.",
            Category: "reports",
            RequiresConfirmation: false,
            RequiredPermission: Permissions.ReportsRead,
            Parameters: new Dictionary<string, string>
            {
                ["asOf"] = "string? (YYYY-MM-DD)",
                ["party"] = "string? (optional customer code or name filter)"
            }),
        new(
            Name: "get_aged_ap",
            Description: "Run the Aged Accounts Payable (Vendor Aging) report as of a date.",
            Category: "reports",
            RequiresConfirmation: false,
            RequiredPermission: Permissions.ReportsRead,
            Parameters: new Dictionary<string, string>
            {
                ["asOf"] = "string? (YYYY-MM-DD)",
                ["party"] = "string? (optional vendor code or name filter)"
            }),
        new(
            Name: "list_fixed_assets",
            Description: "List Fixed Asset master cards in the book, optionally filtered by status, class, or location.",
            Category: "fixed_assets",
            RequiresConfirmation: false,
            RequiredPermission: Permissions.GlRead,
            Parameters: new Dictionary<string, string>
            {
                ["status"] = "string? (Draft | Active | Inactive | Disposed)",
                ["classCode"] = "string?",
                ["locationCode"] = "string?"
            }),
        new(
            Name: "list_skills",
            Description: "List declarative accounting and regional tax playbooks available to the assistant.",
            Category: "skills",
            RequiresConfirmation: false,
            RequiredPermission: "",
            Parameters: new Dictionary<string, string>
            {
                ["category"] = "string? (e.g. accounting, regions/KH)"
            }),
        new(
            Name: "get_skill",
            Description: "Read the full markdown playbook of an accounting or regional tax skill by ID/topic.",
            Category: "skills",
            RequiresConfirmation: false,
            RequiredPermission: "",
            Parameters: new Dictionary<string, string>
            {
                ["id"] = "string (e.g. accounting/general-journal or regions/KH/vat)"
            }),

        // ---------- Write Tools (Two-Phase Confirmation Gate) ----------
        new(
            Name: "post_voucher",
            Description: "Preview and post a balanced G/L journal voucher. First invocation validates, runs DryRun preview, and returns a 5-minute single-use confirmation token.",
            Category: "gl",
            RequiresConfirmation: true,
            RequiredPermission: Permissions.GlPost,
            Parameters: new Dictionary<string, string>
            {
                ["date"] = "string? (YYYY-MM-DD, defaults to book work date)",
                ["description"] = "string? (voucher memo)",
                ["dept"] = "string?",
                ["project"] = "string?",
                ["reasonCode"] = "string?",
                ["lines"] = "array<{ account?: string, bank?: string, debit?: decimal, credit?: decimal, side?: 'debit'|'credit', amount?: decimal, memo?: string }>"
            }),
        new(
            Name: "post_direct_payment",
            Description: "Preview and post a direct customer receipt or vendor payment voucher. First invocation validates, runs DryRun preview, and returns a 5-minute single-use confirmation token.",
            Category: "finance",
            RequiresConfirmation: true,
            RequiredPermission: Permissions.ArWrite,
            Parameters: new Dictionary<string, string>
            {
                ["side"] = "string (customer | vendor | receipt | payment)",
                ["contact"] = "string (customer/vendor name or code)",
                ["amount"] = "decimal (> 0)",
                ["date"] = "string? (YYYY-MM-DD, defaults to book work date)",
                ["bank"] = "string? (bank account code)",
                ["description"] = "string?",
                ["docNo"] = "string?",
                ["currencyCode"] = "string?",
                ["appliesToDocNo"] = "string?"
            }),
        new(
            Name: "create_tax",
            Description: "Preview and create/update a configurable Tax master record (VAT/WHT/Other). First invocation validates inputs and returns a 5-minute single-use confirmation token.",
            Category: "tax",
            RequiresConfirmation: true,
            RequiredPermission: Permissions.TaxManage,
            Parameters: new Dictionary<string, string>
            {
                ["code"] = "string (unique tax code, e.g. VAT10)",
                ["name"] = "string?",
                ["percent"] = "decimal (e.g. 10 for 10%, or fixed amount)",
                ["category"] = "string? (vat | wht | other)",
                ["scope"] = "string? (both | sale | purchase)",
                ["amountType"] = "string? (percent | division | fixed | full-tax)",
                ["salesAccount"] = "string? (G/L account code)",
                ["purchaseAccount"] = "string? (G/L account code)",
                ["reverseChargeAccount"] = "string? (G/L account code)",
                ["priceIncluded"] = "boolean?",
                ["includeBaseAmount"] = "boolean?",
                ["trigger"] = "string? (invoice | payment | tax-payment)",
                ["returnForm"] = "string?",
                ["revenueType"] = "string?",
                ["clause"] = "string?"
            })
    ];

    public IReadOnlyList<McpToolDefinition> ListTools() => ToolCatalog;

    public McpInvokeResult Invoke(Caller c, string toolName, JsonElement? args)
    {
        var (userId, bookId) = (c.UserId, c.BookId);
        access.RequireActiveUser(userId);
        if (string.IsNullOrWhiteSpace(toolName))
            return Fail(L.T("Tool name (tool) cannot be empty"));

        var normalizedTool = toolName.Trim().ToLowerInvariant();
        var root = args is { ValueKind: JsonValueKind.Object } el ? el : ParseEmptyObject();

        return normalizedTool switch
        {
            // Read tools (immediate)
            "list_books" => RunListBooks(userId, root),
            "get_gl_summary" => RunGetGlSummary(c, root),
            "get_trial_balance" => RunGetTrialBalance(userId, bookId, root),
            "list_taxes" => RunListTaxes(c, root),
            "compute_tax" => RunComputeTax(c, root),
            "get_aged_ar" => RunGetAgedReport(userId, bookId, "aged-accounts-receivable", root),
            "get_aged_ap" => RunGetAgedReport(userId, bookId, "aged-accounts-payable", root),
            "list_fixed_assets" => RunListFixedAssets(userId, bookId, root),
            "list_skills" => RunListSkills(root),
            "get_skill" => RunGetSkill(root),

            // Write tools (Phase 1: validate + preview + issue 5-minute single-use confirmation ticket)
            "post_voucher" => PreviewPostVoucher(c, root),
            "post_direct_payment" => PreviewPostDirectPayment(c, root),
            "create_tax" => PreviewCreateTax(c, root),

            _ => Fail(L.T("Unknown MCP tool: {0}", toolName))
        };
    }

    public McpInvokeResult ConfirmAndExecute(Caller c, string token)
    {
        var (userId, bookId) = (c.UserId, c.BookId);
        access.RequireActiveUser(userId);
        if (string.IsNullOrWhiteSpace(token))
            return Fail(L.T("The confirmation token cannot be empty"));

        var trimmedToken = token.Trim();
        McpConfirmationTicket ticket;

        lock (_ticketLock)
        {
            PruneExpiredTicketsLocked();

            if (_tickets.Find(trimmedToken) is not { } existing)
                return Fail(L.T("The confirmation token does not exist or has expired; call the tool again to generate a preview"), trimmedToken);

            if (existing.UserId != userId)
                return Fail(L.T("The confirmation token does not belong to the signed-in user"), trimmedToken);

            if (existing.BookId != bookId)
                return Fail(L.T("The confirmation token is bound to book #{0} and does not match the requested book #{1}", existing.BookId, bookId), trimmedToken);

            if (existing.Consumed)
                return Fail(L.T("The confirmation token has already been used and cannot be run again"), trimmedToken, existing.PreviewSummary);

            if (DateTime.UtcNow > existing.ExpiresAtUtc)
                return Fail(L.T("The confirmation token has expired (valid for 5 minutes); call the tool again to generate a preview"), trimmedToken, existing.PreviewSummary);

            // Re-validate RBAC before consuming so a permission failure does not silently execute.
            ValidateWritePermission(userId, bookId, existing.ToolName, existing.ArgsJson);

            // Mark consumed atomically before executing to prevent double posting.
            ticket = existing with { Consumed = true };
            _tickets.Put(ticket);
        }

        using var doc = JsonDocument.Parse(ticket.ArgsJson);
        var root = doc.RootElement;

        var data = ticket.ToolName switch
        {
            "post_voucher" => ExecutePostVoucher(c, root),
            "post_direct_payment" => ExecutePostDirectPayment(c, root),
            "create_tax" => ExecuteCreateTax(c, root),
            _ => throw new InvalidOperationException(L.T("Tool does not support confirmed execution: {0}", ticket.ToolName))
        };

        return new McpInvokeResult(
            Ok: true,
            NeedsConfirmation: false,
            ConfirmationToken: trimmedToken,
            PreviewSummary: ticket.PreviewSummary,
            Data: data,
            Error: null);
    }

    // =========================================================================
    // Read Tool Implementations
    // =========================================================================

    McpInvokeResult RunListBooks(int userId, JsonElement args)
    {
        var includeArchived = GetBool(args, "includeArchived") ?? false;
        var list = books.ListBooks(userId, includeArchived);
        return Ok(new { count = list.Count, books = list });
    }

    McpInvokeResult RunGetGlSummary(Caller c, JsonElement args)
    {
        var bookId = c.BookId;
        EnsureBookExists(bookId);
        return exec.Read(c, Permissions.GlRead, gl => GlSummary(gl, bookId, GetDate(args, "asOf")));
    }

    static McpInvokeResult GlSummary(GlBook gl, int bookId, DateTime? asOf)
    {
        {
            var balances = gl.Balances(asOf ?? DateTime.MaxValue)
                .Where(kv => kv.Value != 0)
                .OrderBy(kv => gl.M.Acc(kv.Key)?.Code, StringComparer.Ordinal)
                .Select(kv => new
                {
                    accountCode = gl.M.Code(kv.Key),
                    accountName = gl.M.Acc(kv.Key)?.Name ?? "",
                    balance = kv.Value
                })
                .ToList();

            return Ok(new
            {
                bookId,
                company = new
                {
                    code = gl.Company.Code,
                    name = gl.Company.Name,
                    country = gl.Company.Country,
                    currency = gl.Company.Currency,
                    amountDecimals = gl.Company.AmountDecimals
                },
                allowFrom = gl.AllowFrom.ToString("yyyy-MM-dd"),
                allowTo = gl.AllowTo.ToString("yyyy-MM-dd"),
                workDate = gl.WorkDate.ToString("yyyy-MM-dd"),
                asOf = asOf?.ToString("yyyy-MM-dd"),
                counts = new
                {
                    accounts = gl.M.Accounts.Count,
                    postedDocs = gl.Docs.CountPosted(),
                    glEntries = gl.Entries.Count,
                    registers = gl.Registers.Count,
                    vatEntries = gl.VatEntries.Count,
                    taxes = gl.M.Taxes.Count,
                    contacts = gl.M.Contacts.Count,
                    items = gl.M.Items.Count,
                    bankAccounts = gl.M.BankAccounts.Count
                },
                totalDebit = gl.Entries.Totals().Debit,
                totalCredit = gl.Entries.Totals().Credit,
                nonZeroAccounts = balances
            });
        }
    }

    McpInvokeResult RunGetTrialBalance(int userId, int bookId, JsonElement args)
    {
        EnsureBookExists(bookId);
        var from = GetDate(args, "from");
        var to = GetDate(args, "to");
        var report = reports.Run(new Caller(userId, bookId, ActorChannel.Mcp), "trial-balance", from: from, to: to);
        return Ok(report);
    }

    McpInvokeResult RunListTaxes(Caller c, JsonElement args)
    {
        EnsureBookExists(c.BookId);
        return exec.Read(c, Permissions.TaxRead, gl =>
        {
            var category = GetString(args, "category");
            TaxCategory? filter = string.IsNullOrWhiteSpace(category) ? null : CodeEnum.Parse<TaxCategory>(category);
            var list = gl.M.Taxes
                .Where(t => filter == null || t.Category == filter)
                .Select(t => FormatTax(gl, t))
                .ToList();
            return Ok(new { count = list.Count, taxes = list });
        });
    }

    McpInvokeResult RunComputeTax(Caller c, JsonElement args)
    {
        EnsureBookExists(c.BookId);
        return exec.Read(c, Permissions.TaxRead, gl => ComputeTax(gl, args));
    }

    static McpInvokeResult ComputeTax(GlBook gl, JsonElement args)
    {

        var taxCodes = GetStringList(args, "taxes");
        if (taxCodes.Count == 0)
        {
            var single = GetString(args, "tax") ?? GetString(args, "taxCode");
            if (!string.IsNullOrWhiteSpace(single))
                taxCodes.Add(single);
        }
        if (taxCodes.Count == 0)
            throw new ArgumentException(L.T("Provide at least one tax type code (taxes or tax)"));

        var use = CodeEnum.Parse<TaxUse>(GetString(args, "use") ?? "sale");
        var doc = CodeEnum.Parse<TaxDoc>(GetString(args, "doc"));
        var amount = GetDecimal(args, "amount") ?? throw new ArgumentException(L.T("Amount (amount) is required"));
        var qty = GetDecimal(args, "qty") ?? 1m;
        var amountIncludesTax = GetBool(args, "amountIncludesTax") ?? false;
        var fullTaxBase = GetDecimal(args, "fullTaxBase");

        {
            var taxes = taxCodes.Select(gl.M.TaxByCode).ToList();
            var res = TaxEngine.ComputeAll(taxes, use, doc, amount, qty, amountIncludesTax, fullTaxBase);
            return Ok(new
            {
                use = use.Text(),
                doc = doc.Text(),
                inputAmount = amount,
                qty,
                amountIncludesTax,
                netAmount = res.NetAmount,
                charged = res.Charged,
                intoLine = res.IntoLine,
                total = res.NetAmount + res.Charged,
                taxes = res.Calcs.Select(c => new
                {
                    taxId = c.Tax.Id,
                    code = c.Tax.Code,
                    name = c.Tax.Name,
                    @base = c.Base,
                    taxAmount = c.TaxAmount,
                    charged = c.Charged,
                    intoLine = c.IntoLine,
                    parts = c.Parts.Select(p => new
                    {
                        line = p.Index + 1,
                        percent = p.Rep.Percent,
                        @base = p.Base,
                        amount = p.Amount,
                        account = p.Rep.AccountId == 0 ? "(line account)" : gl.M.AccLabel(p.Rep.AccountId),
                        nonDeductible = p.Rep.IsNonDeductible,
                        tags = p.Rep.Tags
                    }).ToList()
                }).ToList()
            });
        }
    }

    McpInvokeResult RunGetAgedReport(int userId, int bookId, string reportCode, JsonElement args)
    {
        EnsureBookExists(bookId);
        var asOf = GetDate(args, "asOf");
        var party = GetString(args, "party");
        var report = reports.Run(new Caller(userId, bookId, ActorChannel.Mcp), reportCode, asOf: asOf, party: party);
        return Ok(report);
    }

    McpInvokeResult RunListFixedAssets(int userId, int bookId, JsonElement args)
    {
        EnsureBookExists(bookId);
        access.RequirePermission(userId, bookId, Permissions.GlRead);
        var status = GetString(args, "status");
        var classCode = GetString(args, "classCode");
        var locationCode = GetString(args, "locationCode");
        var list = fixedAssets.ListAssets(new Caller(userId, bookId, ActorChannel.Mcp), status, classCode, locationCode);
        return Ok(new { count = list.Count, assets = list });
    }

    McpInvokeResult RunListSkills(JsonElement args)
    {
        var category = GetString(args, "category");
        var all = skills.ListSkills();
        var filtered = string.IsNullOrWhiteSpace(category)
            ? all
            : all.Where(s => s.Category.Equals(category, StringComparison.OrdinalIgnoreCase)
                             || s.Category.StartsWith(category, StringComparison.OrdinalIgnoreCase)).ToList();
        return Ok(new { count = filtered.Count, skills = filtered });
    }

    McpInvokeResult RunGetSkill(JsonElement args)
    {
        var id = GetString(args, "id") ?? GetString(args, "topic");
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException(L.T("Provide the skill identifier (id or topic)"));
        var detail = skills.GetSkill(id)
            ?? throw new NotFoundDomainException(L.T("Accounting skill not found: {0}", id));
        return Ok(detail);
    }

    // =========================================================================
    // Write Tool Phase 1: Validate + DryRun Preview + Issue Ticket
    // =========================================================================

    McpInvokeResult PreviewPostVoucher(Caller c, JsonElement args)
    {
        var (userId, bookId) = (c.UserId, c.BookId);
        EnsureBookExists(bookId);
        return exec.Read(c, Permissions.GlPost, gl =>
        {
            var req = ParseVoucherReq(gl, args);
            var preview = gl.DryRun(L.T("MCP journal voucher ({0:yyyy-MM-dd})", req.Date), () => GlOps.Post(gl, req));
            if (preview.Error != null)
                return Fail(preview.Error);

            var totalDebit = preview.Entries.Sum(e => e.Debit);
            var totalCredit = preview.Entries.Sum(e => e.Credit);
            var linesPreview = preview.Entries
                .Select(e => $"{(e.Debit > 0 ? "Dr" : "Cr")} {gl.M.AccLabel(e.AccountId)} {(e.Debit > 0 ? e.Debit : e.Credit):N2}")
                .Take(6);
            var summary = $"Post G/L voucher on {req.Date:yyyy-MM-dd} ({preview.Entries.Count} entries, Dr {totalDebit:N2} / Cr {totalCredit:N2}): {string.Join("; ", linesPreview)}";

            var ticket = IssueTicket(userId, bookId, "post_voucher", args, summary);
            return new McpInvokeResult(
                Ok: true,
                NeedsConfirmation: true,
                ConfirmationToken: ticket.Token,
                PreviewSummary: ticket.PreviewSummary,
                Data: new
                {
                    expiresAtUtc = ticket.ExpiresAtUtc,
                    date = req.Date.ToString("yyyy-MM-dd"),
                    totalDebit,
                    totalCredit,
                    glEntries = preview.Entries.Select(e => new
                    {
                        date = e.Date.ToString("yyyy-MM-dd"),
                        account = gl.M.AccLabel(e.AccountId),
                        debit = e.Debit,
                        credit = e.Credit,
                        memo = e.Memo
                    }).ToList()
                },
                Error: null);
        });
    }

    McpInvokeResult PreviewPostDirectPayment(Caller c, JsonElement args)
    {
        var (userId, bookId) = (c.UserId, c.BookId);
        EnsureBookExists(bookId);
        var side = NormalizePaymentSide(GetString(args, "side"));

        return exec.Read(c, DirectPaymentPermission(side), gl =>
        {
            var req = ParseDirectPaymentReq(gl, args);
            var preview = gl.DryRun(L.T("MCP direct receipt/payment ({0} {1} {2:N2})", req.Side, req.Contact, req.Amount), () => gl.PostDirectPayment(req));
            if (preview.Error != null)
                return Fail(preview.Error);

            var actionLabel = req.Side.Equals("customer", StringComparison.OrdinalIgnoreCase) ? "Customer Receipt" : "Vendor Payment";
            var summary = $"Post {actionLabel} for '{req.Contact}' of {req.Amount:N2} on {req.Date:yyyy-MM-dd} (bank: {req.Bank ?? "default"}, {preview.Entries.Count} G/L entries)";
            var ticket = IssueTicket(userId, bookId, "post_direct_payment", args, summary);

            return new McpInvokeResult(
                Ok: true,
                NeedsConfirmation: true,
                ConfirmationToken: ticket.Token,
                PreviewSummary: ticket.PreviewSummary,
                Data: new
                {
                    expiresAtUtc = ticket.ExpiresAtUtc,
                    side = req.Side,
                    contact = req.Contact,
                    date = req.Date.ToString("yyyy-MM-dd"),
                    amount = req.Amount,
                    bank = req.Bank,
                    glEntries = preview.Entries.Select(e => new
                    {
                        date = e.Date.ToString("yyyy-MM-dd"),
                        account = gl.M.AccLabel(e.AccountId),
                        debit = e.Debit,
                        credit = e.Credit,
                        memo = e.Memo
                    }).ToList()
                },
                Error: null);
        });
    }

    McpInvokeResult PreviewCreateTax(Caller c, JsonElement args)
    {
        var (userId, bookId) = (c.UserId, c.BookId);
        EnsureBookExists(bookId);
        return exec.Read(c, Permissions.TaxManage, gl =>
        {
            var req = ParseTaxReq(args);
            ValidateTaxReqWithoutMutation(gl.M, req);
            var existing = gl.M.Taxes.FirstOrDefault(t => t.Code.Equals(req.Code, StringComparison.OrdinalIgnoreCase));
            var verb = existing == null ? "Create" : "Update";
            var cat = (req.Category ?? TaxCategory.Vat).Code();
            var summary = $"{verb} tax '{req.Code}' ({req.Name ?? req.Code}, category={cat}, rate={req.Percent:0.####}%, salesAcc={req.SalesAccount ?? "-"}, purchAcc={req.PurchaseAccount ?? "-"})";
            var ticket = IssueTicket(userId, bookId, "create_tax", args, summary);

            return new McpInvokeResult(
                Ok: true,
                NeedsConfirmation: true,
                ConfirmationToken: ticket.Token,
                PreviewSummary: ticket.PreviewSummary,
                Data: new
                {
                    expiresAtUtc = ticket.ExpiresAtUtc,
                    action = verb.ToLowerInvariant(),
                    code = req.Code,
                    name = req.Name ?? req.Code,
                    percent = req.Percent,
                    category = cat,
                    scope = (req.Scope ?? TaxScope.Both).Code(),
                    salesAccount = req.SalesAccount,
                    purchaseAccount = req.PurchaseAccount,
                    reverseChargeAccount = req.ReverseChargeAccount
                },
                Error: null);
        });
    }

    // =========================================================================
    // Write Tool Phase 2: Confirmed Real Execution on GlBook
    // Goes through the unified entry: like posting from the web, it is bound by the user's posting period, the pre-posting checks and the approval rules.
    // =========================================================================

    object ExecutePostVoucher(Caller c, JsonElement args) =>
        exec.Write(c, Permissions.GlPost,
            ApprovalRequirement.Check(gl => LedgerApp.DocApproval(gl, ParseVoucherReq(gl, args))),
            AuditAction.McpPostVoucher, gl =>
        {
            var req = ParseVoucherReq(gl, args);
            var doc = GlOps.Post(gl, req);
            var entries = gl.Entries.OfDoc(doc.Id).ToList();

            return new
            {
                id = doc.Id,
                docNo = doc.No,
                date = doc.Date.ToString("yyyy-MM-dd"),
                registerNo = doc.RegisterNo,
                entriesCount = entries.Count,
                totalDebit = entries.Sum(e => e.Debit),
                totalCredit = entries.Sum(e => e.Credit),
                entries = entries.Select(e => new
                {
                    no = e.No,
                    account = gl.M.AccLabel(e.AccountId),
                    debit = e.Debit,
                    credit = e.Credit,
                    memo = e.Memo
                }).ToList()
            };
        }, v => v.docNo);

    object ExecutePostDirectPayment(Caller c, JsonElement args)
    {
        var side = NormalizePaymentSide(GetString(args, "side"));
        return exec.Write(c, DirectPaymentPermission(side),
            ApprovalRequirement.Check(gl => FinanceApp.DirectPaymentApproval(gl, ParseDirectPaymentReq(gl, args))),
            AuditAction.McpPostDirectPayment, gl =>
        {
            var req = ParseDirectPaymentReq(gl, args);
            var doc = gl.PostDirectPayment(req);
            var entries = gl.Entries.OfDoc(doc.Id).ToList();

            return new
            {
                id = doc.Id,
                docNo = doc.No,
                side = req.Side,
                contact = req.Contact,
                amount = req.Amount,
                date = doc.Date.ToString("yyyy-MM-dd"),
                registerNo = doc.RegisterNo,
                entriesCount = entries.Count
            };
        }, v => v.docNo);
    }

    object ExecuteCreateTax(Caller c, JsonElement args) =>
        exec.Write(c, Permissions.TaxManage, TaxSetup, AuditAction.McpCreateTax, gl =>
        {
            var tax = GlOps.PutTax(gl.M, ParseTaxReq(args));
            return (tax.Code, View: FormatTax(gl, tax));
        }, v => v.Code).View;

    // =========================================================================
    // Ticket Management & Validation Helpers
    // =========================================================================

    McpConfirmationTicket IssueTicket(int userId, int bookId, string toolName, JsonElement args, string previewSummary)
    {
        var now = DateTime.UtcNow;
        var token = $"cfm_{Guid.NewGuid():N}";
        var ticket = new McpConfirmationTicket(
            Token: token,
            UserId: userId,
            BookId: bookId,
            ToolName: toolName,
            ArgsJson: args.GetRawText(),
            PreviewSummary: previewSummary,
            CreatedAtUtc: now,
            ExpiresAtUtc: now.Add(ConfirmationTtl),
            Consumed: false);

        lock (_ticketLock)
        {
            PruneExpiredTicketsLocked();
            _tickets.Put(ticket);
        }

        return ticket;
    }

    void PruneExpiredTicketsLocked() => _tickets.RemoveExpired(DateTime.UtcNow.AddMinutes(-10));

    void EnsureBookExists(int bookId)
    {
        if (books.FindRecord(bookId) == null)
            throw new NotFoundDomainException(L.T("Book does not exist: #{0}", bookId));
    }

    void ValidateWritePermission(int userId, int bookId, string toolName, string argsJson)
    {
        EnsureBookExists(bookId);
        switch (toolName)
        {
            case "post_voucher":
                access.RequirePermission(userId, bookId, Permissions.GlPost);
                break;
            case "post_direct_payment":
                using (var doc = JsonDocument.Parse(argsJson))
                {
                    var side = NormalizePaymentSide(GetString(doc.RootElement, "side"));
                    RequireDirectPaymentPermission(userId, bookId, side);
                }
                break;
            case "create_tax":
                access.RequirePermission(userId, bookId, Permissions.TaxManage);
                break;
            default:
                throw new ArgumentException(L.T("Unknown write tool: {0}", toolName));
        }
    }

    void RequireDirectPaymentPermission(int userId, int bookId, string normalizedSide) =>
        access.RequirePermission(userId, bookId, DirectPaymentPermission(normalizedSide));

    static string DirectPaymentPermission(string normalizedSide) =>
        normalizedSide.Equals("customer", StringComparison.OrdinalIgnoreCase)
            ? Permissions.ArWrite
            : Permissions.ApWrite;

    static DocReq ParseVoucherReq(GlBook gl, JsonElement args)
    {
        var date = GetDate(args, "date") ?? GetDate(args, "postingDate") ?? gl.WorkDate;
        var defaultMemo = GetString(args, "description") ?? GetString(args, "memo");
        var dept = GetString(args, "dept");
        var project = GetString(args, "project");
        var reasonCode = GetString(args, "reasonCode");
        var extDocNo = GetString(args, "externalDocNo");

        if (!TryGetProp(args, "lines", out var linesEl) || linesEl.ValueKind != JsonValueKind.Array)
            throw new ArgumentException(L.T("Voucher lines (lines) are required and must be an array"));

        var lines = new List<LineReq>();
        foreach (var item in linesEl.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
                throw new ArgumentException(L.T("Voucher line elements must be JSON objects"));

            var account = GetString(item, "account") ?? GetString(item, "accountCode");
            var bank = GetString(item, "bank") ?? GetString(item, "bankCode");
            if (string.IsNullOrWhiteSpace(account) && string.IsNullOrWhiteSpace(bank))
                throw new ArgumentException(L.T("Every voucher line must give an account code (account) or bank code (bank)"));

            var debit = GetDecimal(item, "debit") ?? 0m;
            var credit = GetDecimal(item, "credit") ?? 0m;
            var side = GetString(item, "side");
            var amount = GetDecimal(item, "amount");
            if (debit == 0m && credit == 0m && amount is decimal amt && amt > 0m)
            {
                if (string.Equals(side, "credit", StringComparison.OrdinalIgnoreCase))
                    credit = amt;
                else if (string.Equals(side, "debit", StringComparison.OrdinalIgnoreCase))
                    debit = amt;
                else
                    throw new ArgumentException(L.T("When amount is used, side (debit or credit) must be given"));
            }

            if (debit < 0m || credit < 0m)
                throw new ArgumentException(L.T("Voucher line debit/credit amounts cannot be negative"));
            if (debit == 0m && credit == 0m)
                throw new ArgumentException(L.T("A voucher line's debit or credit amount must be greater than 0"));
            if (debit > 0m && credit > 0m)
                throw new ArgumentException(L.T("A single voucher line cannot have both a debit and a credit amount"));

            lines.Add(new LineReq(
                Item: null,
                Qty: 0m,
                Price: 0m,
                Tax: null,
                Account: account,
                Debit: debit,
                Credit: credit,
                Memo: GetString(item, "memo") ?? GetString(item, "description") ?? defaultMemo,
                Dept: GetString(item, "dept") ?? dept,
                Project: GetString(item, "project") ?? project,
                Bank: bank));
        }

        if (lines.Count < 2)
            throw new ArgumentException(L.T("A voucher needs at least 2 lines"));

        var sumDr = lines.Sum(l => l.Debit);
        var sumCr = lines.Sum(l => l.Credit);
        if (sumDr != sumCr)
            throw new ArgumentException(L.T("Voucher is unbalanced: debit {0:N2} ≠ credit {1:N2}", sumDr, sumCr));

        return new DocReq(
            Type: "manual",
            Date: date,
            Contact: null,
            Location: null,
            ToLocation: null,
            Lines: lines,
            Dept: dept,
            Project: project,
            ReasonCode: reasonCode,
            ExternalDocNo: extDocNo);
    }

    static DirectPaymentReq ParseDirectPaymentReq(GlBook gl, JsonElement args)
    {
        var side = NormalizePaymentSide(GetString(args, "side"));
        var contact = GetString(args, "contact") ?? throw new ArgumentException(L.T("Customer/vendor (contact) is required"));
        var amount = GetDecimal(args, "amount") ?? throw new ArgumentException(L.T("Amount (amount) is required"));
        if (amount <= 0m)
            throw new ArgumentException(L.T("Receipt/payment amount (amount) must be greater than 0"));

        var date = GetDate(args, "date") ?? GetDate(args, "postingDate") ?? gl.WorkDate;
        return new DirectPaymentReq(
            Side: side,
            Contact: contact,
            Date: date,
            Amount: amount,
            Bank: GetString(args, "bank"),
            Description: GetString(args, "description") ?? GetString(args, "memo"),
            DocNo: GetString(args, "docNo"),
            CurrencyCode: GetString(args, "currencyCode") ?? GetString(args, "currency"),
            AppliesToDocNo: GetString(args, "appliesToDocNo"),
            Dept: GetString(args, "dept"),
            Project: GetString(args, "project"),
            ReasonCode: GetString(args, "reasonCode"));
    }

    static string NormalizePaymentSide(string? raw)
    {
        var s = raw?.Trim().ToLowerInvariant();
        return L.Norm(s) switch
        {
            "customer" or "receipt" or "ar" or "Customer" or "Payment received" => "customer",
            "vendor" or "payment" or "ap" or "Vendor" or "Payment" => "vendor",
            _ => throw new ArgumentException(L.T("Invalid receipt/payment direction: {0} (use customer/receipt or vendor/payment)", raw))
        };
    }

    static TaxReq ParseTaxReq(JsonElement args)
    {
        var code = GetString(args, "code");
        if (string.IsNullOrWhiteSpace(code))
            throw new ArgumentException(L.T("Tax type code (code) is required"));

        var percent = GetDecimal(args, "percent") ?? GetDecimal(args, "rate") ?? 0m;
        if (percent < 0m)
            throw new ArgumentException(L.T("Tax rate (percent) cannot be negative"));

        return new TaxReq(
            Code: code.Trim(),
            Name: GetString(args, "name"),
            Percent: percent,
            Category: CodeEnum.ParseOptional<TaxCategory>(GetString(args, "category")),
            Scope: CodeEnum.ParseOptional<TaxScope>(GetString(args, "scope")),
            AmountType: CodeEnum.ParseOptional<TaxAmountType>(GetString(args, "amountType")),
            PriceIncluded: GetBool(args, "priceIncluded"),
            IncludeBaseAmount: GetBool(args, "includeBaseAmount"),
            Sequence: GetInt(args, "sequence"),
            Trigger: CodeEnum.ParseOptional<TaxTrigger>(GetString(args, "trigger")),
            UnrealizedSalesAccount: GetString(args, "unrealizedSalesAccount"),
            UnrealizedPurchaseAccount: GetString(args, "unrealizedPurchaseAccount"),
            TaxPaymentForm: GetString(args, "taxPaymentForm"),
            ReturnForm: GetString(args, "returnForm"),
            RevenueType: GetString(args, "revenueType"),
            SalesAccount: GetString(args, "salesAccount"),
            PurchaseAccount: GetString(args, "purchaseAccount"),
            ReverseChargeAccount: GetString(args, "reverseChargeAccount"),
            NonDeductiblePercent: GetDecimal(args, "nonDeductiblePercent"),
            Clause: GetString(args, "clause"),
            Blocked: GetBool(args, "blocked"));
    }

    static void ValidateTaxReqWithoutMutation(BcMaster m, TaxReq r)
    {
        if (string.IsNullOrWhiteSpace(r.Code)) throw new ArgumentException(L.T("Tax type code is required"));
        var trigger = r.Trigger ?? TaxTrigger.Invoice;
        if (trigger == TaxTrigger.TaxPayment && string.IsNullOrWhiteSpace(r.TaxPaymentForm))
            throw new ArgumentException(L.T("Tax type {0}: for realization on payment, the tax payment form (taxPaymentForm) is required", r.Code));

        if (r.NonDeductiblePercent is decimal nd && (nd < 0m || nd > 100m))
            throw new ArgumentException(L.T("Non-deductible % must be between 0 and 100"));

        EnsureAccountExistsIfSet(m, r.SalesAccount);
        EnsureAccountExistsIfSet(m, r.PurchaseAccount);
        EnsureAccountExistsIfSet(m, r.ReverseChargeAccount);
        EnsureAccountExistsIfSet(m, r.UnrealizedSalesAccount);
        EnsureAccountExistsIfSet(m, r.UnrealizedPurchaseAccount);
    }

    static void EnsureAccountExistsIfSet(BcMaster m, string? accountCode)
    {
        if (string.IsNullOrWhiteSpace(accountCode)) return;
        if (!m.Accounts.Any(a => a.Code == accountCode))
            throw new ArgumentException(L.T("Account not found: {0}", accountCode));
    }

    static object FormatTax(GlBook gl, Tax t) => new
    {
        id = t.Id,
        code = t.Code,
        name = t.Name,
        category = t.Category.Text(),
        scope = t.Scope.Text(),
        amountType = t.AmountType.Text(),
        rate = t.AmountType == TaxAmountType.Fixed ? t.Rate : t.Rate * 100m,
        priceIncluded = t.PriceIncluded,
        includeBaseAmount = t.IncludeBaseAmount,
        sequence = t.Sequence,
        trigger = t.Trigger.Text(),
        salesAccount = gl.M.Code(t.SalesAccountId),
        purchaseAccount = gl.M.Code(t.PurchaseAccountId),
        reverseChargeAccount = gl.M.Code(t.ReverseChargeAccountId),
        returnForm = t.ReturnForm == "" ? null : t.ReturnForm,
        revenueType = t.RevenueType == "" ? null : t.RevenueType,
        clause = t.Clause,
        blocked = t.Blocked
    };

    static McpInvokeResult Ok(object data) => new(true, false, null, null, data, null);

    static McpInvokeResult Fail(string error, string? token = null, string? preview = null) =>
        new(false, false, token, preview, null, error);

    // =========================================================================
    // JSON Parameter Extraction Helpers
    // =========================================================================

    static JsonElement ParseEmptyObject()
    {
        using var d = JsonDocument.Parse("{}");
        return d.RootElement.Clone();
    }

    static bool TryGetProp(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.ValueKind == JsonValueKind.Object)
        {
            if (obj.TryGetProperty(name, out value))
                return true;
            foreach (var p in obj.EnumerateObject())
            {
                if (p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    value = p.Value;
                    return true;
                }
            }
        }
        value = default;
        return false;
    }

    static string? GetString(JsonElement obj, string name)
    {
        if (!TryGetProp(obj, name, out var el) || el.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        return el.ValueKind == JsonValueKind.String ? el.GetString()?.Trim() : el.ToString();
    }

    static List<string> GetStringList(JsonElement obj, string name)
    {
        var list = new List<string>();
        if (!TryGetProp(obj, name, out var el)) return list;
        if (el.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in el.EnumerateArray())
            {
                var s = item.ValueKind == JsonValueKind.String ? item.GetString() : item.ToString();
                if (!string.IsNullOrWhiteSpace(s)) list.Add(s.Trim());
            }
        }
        else if (el.ValueKind == JsonValueKind.String)
        {
            var raw = el.GetString();
            if (!string.IsNullOrWhiteSpace(raw))
                list.AddRange(raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }
        return list;
    }

    static decimal? GetDecimal(JsonElement obj, string name)
    {
        if (!TryGetProp(obj, name, out var el) || el.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetDecimal(out var d))
            return d;
        if (el.ValueKind == JsonValueKind.String &&
            decimal.TryParse(el.GetString()?.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
            return parsed;
        throw new ArgumentException(L.T("Field {0} is not a valid number", name));
    }

    static int? GetInt(JsonElement obj, string name)
    {
        if (!TryGetProp(obj, name, out var el) || el.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var n))
            return n;
        if (el.ValueKind == JsonValueKind.String &&
            int.TryParse(el.GetString()?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            return parsed;
        throw new ArgumentException(L.T("Field {0} is not a valid integer", name));
    }

    static bool? GetBool(JsonElement obj, string name)
    {
        if (!TryGetProp(obj, name, out var el) || el.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        if (el.ValueKind == JsonValueKind.True) return true;
        if (el.ValueKind == JsonValueKind.False) return false;
        if (el.ValueKind == JsonValueKind.String && bool.TryParse(el.GetString()?.Trim(), out var b))
            return b;
        throw new ArgumentException(L.T("Field {0} is not a valid boolean", name));
    }

    static DateTime? GetDate(JsonElement obj, string name)
    {
        var raw = GetString(obj, name);
        if (string.IsNullOrWhiteSpace(raw)) return null;
        if (DateTime.TryParseExact(raw, ["yyyy-MM-dd", "yyyy/MM/dd"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var exact))
            return exact.Date;
        if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            return dt.Date;
        throw new ArgumentException(L.T("Field {0} is not a valid date (use YYYY-MM-DD): {1}", name, raw));
    }
}
