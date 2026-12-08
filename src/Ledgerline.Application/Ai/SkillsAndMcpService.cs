using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Ledgerline.Application.FixedAssets;
using Ledgerline.Application.Platform;
using Ledgerline.Application.Reporting;
using Ledgerline.Domain.Ai;
using Ledgerline.Domain.Platform;
using Ledgerline.Prototypes.GeneralLedger;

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
    StandardReportService reports,
    FixedAssetService fixedAssets,
    AccountingSkillsService skills)
{
    static readonly TimeSpan ConfirmationTtl = TimeSpan.FromMinutes(5);

    readonly ConcurrentDictionary<string, McpConfirmationTicket> _tickets = new(StringComparer.Ordinal);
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

    public McpInvokeResult Invoke(int userId, int bookId, string toolName, JsonElement? args, string? ip = null)
    {
        access.RequireActiveUser(userId);
        if (string.IsNullOrWhiteSpace(toolName))
            return Fail("工具名称 (tool) 不能为空");

        var normalizedTool = toolName.Trim().ToLowerInvariant();
        var root = args is { ValueKind: JsonValueKind.Object } el ? el : ParseEmptyObject();

        return normalizedTool switch
        {
            // Read tools (immediate)
            "list_books" => RunListBooks(userId, root),
            "get_gl_summary" => RunGetGlSummary(userId, bookId, root),
            "get_trial_balance" => RunGetTrialBalance(userId, bookId, root),
            "list_taxes" => RunListTaxes(userId, bookId, root),
            "compute_tax" => RunComputeTax(userId, bookId, root),
            "get_aged_ar" => RunGetAgedReport(userId, bookId, "aged-accounts-receivable", root),
            "get_aged_ap" => RunGetAgedReport(userId, bookId, "aged-accounts-payable", root),
            "list_fixed_assets" => RunListFixedAssets(userId, bookId, root),
            "list_skills" => RunListSkills(root),
            "get_skill" => RunGetSkill(root),

            // Write tools (Phase 1: validate + preview + issue 5-minute single-use confirmation ticket)
            "post_voucher" => PreviewPostVoucher(userId, bookId, root),
            "post_direct_payment" => PreviewPostDirectPayment(userId, bookId, root),
            "create_tax" => PreviewCreateTax(userId, bookId, root),

            _ => Fail($"未知 MCP 工具：{toolName}")
        };
    }

    public McpInvokeResult ConfirmAndExecute(int userId, int bookId, string token, string? ip = null)
    {
        var actor = access.RequireActiveUser(userId);
        if (string.IsNullOrWhiteSpace(token))
            return Fail("确认令牌不能为空");

        var trimmedToken = token.Trim();
        McpConfirmationTicket ticket;

        lock (_ticketLock)
        {
            PruneExpiredTicketsLocked();

            if (!_tickets.TryGetValue(trimmedToken, out var existing))
                return Fail("确认令牌不存在或已失效，请重新调用工具生成预览", trimmedToken);

            if (existing.UserId != userId)
                return Fail("确认令牌不属于当前登录用户", trimmedToken);

            if (existing.BookId != bookId)
                return Fail($"确认令牌绑定于账套 #{existing.BookId}，与请求账套 #{bookId} 不匹配", trimmedToken);

            if (existing.Consumed)
                return Fail("确认令牌已被使用，不可重复执行", trimmedToken, existing.PreviewSummary);

            if (DateTime.UtcNow > existing.ExpiresAtUtc)
                return Fail("确认令牌已过期（有效期 5 分钟），请重新调用工具生成预览", trimmedToken, existing.PreviewSummary);

            // Re-validate RBAC before consuming so a permission failure does not silently execute.
            ValidateWritePermission(userId, bookId, existing.ToolName, existing.ArgsJson);

            // Mark consumed atomically before executing to prevent double posting.
            ticket = existing with { Consumed = true };
            _tickets[trimmedToken] = ticket;
        }

        using var doc = JsonDocument.Parse(ticket.ArgsJson);
        var root = doc.RootElement;

        var data = ticket.ToolName switch
        {
            "post_voucher" => ExecutePostVoucher(actor, bookId, root, trimmedToken, ip),
            "post_direct_payment" => ExecutePostDirectPayment(actor, bookId, root, trimmedToken, ip),
            "create_tax" => ExecuteCreateTax(actor, bookId, root, trimmedToken, ip),
            _ => throw new InvalidOperationException($"不支持确认执行的工具：{ticket.ToolName}")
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

    McpInvokeResult RunGetGlSummary(int userId, int bookId, JsonElement args)
    {
        EnsureBookExists(bookId);
        access.RequirePermission(userId, bookId, Permissions.GlRead);
        var asOf = GetDate(args, "asOf");
        var gl = books.GetLiveBook(bookId);

        lock (gl)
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
                    postedDocs = gl.Docs.Count(d => d.Posted),
                    glEntries = gl.Entries.Count,
                    registers = gl.Registers.Count,
                    vatEntries = gl.VatEntries.Count,
                    taxes = gl.M.Taxes.Count,
                    contacts = gl.M.Contacts.Count,
                    items = gl.M.Items.Count,
                    bankAccounts = gl.M.BankAccounts.Count
                },
                totalDebit = gl.Entries.Sum(e => e.Debit),
                totalCredit = gl.Entries.Sum(e => e.Credit),
                nonZeroAccounts = balances
            });
        }
    }

    McpInvokeResult RunGetTrialBalance(int userId, int bookId, JsonElement args)
    {
        EnsureBookExists(bookId);
        var from = GetDate(args, "from");
        var to = GetDate(args, "to");
        var report = reports.Run(new Caller(userId, bookId), "trial-balance", from: from, to: to);
        return Ok(report);
    }

    McpInvokeResult RunListTaxes(int userId, int bookId, JsonElement args)
    {
        EnsureBookExists(bookId);
        access.RequirePermission(userId, bookId, Permissions.TaxRead);
        var category = GetString(args, "category");
        TaxCategory? filter = string.IsNullOrWhiteSpace(category) ? null : TaxText.ParseCategory(category);

        var gl = books.GetLiveBook(bookId);
        lock (gl)
        {
            var list = gl.M.Taxes
                .Where(t => filter == null || t.Category == filter)
                .Select(t => FormatTax(gl, t))
                .ToList();
            return Ok(new { count = list.Count, taxes = list });
        }
    }

    McpInvokeResult RunComputeTax(int userId, int bookId, JsonElement args)
    {
        EnsureBookExists(bookId);
        access.RequirePermission(userId, bookId, Permissions.TaxRead);

        var taxCodes = GetStringList(args, "taxes");
        if (taxCodes.Count == 0)
        {
            var single = GetString(args, "tax") ?? GetString(args, "taxCode");
            if (!string.IsNullOrWhiteSpace(single))
                taxCodes.Add(single);
        }
        if (taxCodes.Count == 0)
            throw new ArgumentException("请提供至少一个税种代码（taxes 或 tax）");

        var use = TaxText.ParseUse(GetString(args, "use") ?? "sale");
        var doc = TaxText.ParseDoc(GetString(args, "doc"));
        var amount = GetDecimal(args, "amount") ?? throw new ArgumentException("金额 (amount) 必填");
        var qty = GetDecimal(args, "qty") ?? 1m;
        var amountIncludesTax = GetBool(args, "amountIncludesTax") ?? false;
        var fullTaxBase = GetDecimal(args, "fullTaxBase");

        var gl = books.GetLiveBook(bookId);
        lock (gl)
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
        var report = reports.Run(new Caller(userId, bookId), reportCode, asOf: asOf, party: party);
        return Ok(report);
    }

    McpInvokeResult RunListFixedAssets(int userId, int bookId, JsonElement args)
    {
        EnsureBookExists(bookId);
        access.RequirePermission(userId, bookId, Permissions.GlRead);
        var status = GetString(args, "status");
        var classCode = GetString(args, "classCode");
        var locationCode = GetString(args, "locationCode");
        var list = fixedAssets.ListAssets(new Caller(userId, bookId), status, classCode, locationCode);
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
            throw new ArgumentException("请提供技能标识（id 或 topic）");
        var detail = skills.GetSkill(id)
            ?? throw new NotFoundDomainException($"未找到会计技能：{id}");
        return Ok(detail);
    }

    // =========================================================================
    // Write Tool Phase 1: Validate + DryRun Preview + Issue Ticket
    // =========================================================================

    McpInvokeResult PreviewPostVoucher(int userId, int bookId, JsonElement args)
    {
        EnsureBookExists(bookId);
        access.RequirePermission(userId, bookId, Permissions.GlPost);

        var gl = books.GetLiveBook(bookId);
        lock (gl)
        {
            var req = ParseVoucherReq(gl, args);
            var preview = gl.DryRun($"MCP 记账凭证（{req.Date:yyyy-MM-dd}）", () => GlOps.Post(gl, req));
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
        }
    }

    McpInvokeResult PreviewPostDirectPayment(int userId, int bookId, JsonElement args)
    {
        EnsureBookExists(bookId);
        var req = ParseDirectPaymentReq(books.GetLiveBook(bookId), args);
        RequireDirectPaymentPermission(userId, bookId, req.Side);

        var gl = books.GetLiveBook(bookId);
        lock (gl)
        {
            var preview = gl.DryRun($"MCP 直接收付款（{req.Side} {req.Contact} {req.Amount:N2}）", () => gl.PostDirectPayment(req));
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
        }
    }

    McpInvokeResult PreviewCreateTax(int userId, int bookId, JsonElement args)
    {
        EnsureBookExists(bookId);
        access.RequirePermission(userId, bookId, Permissions.TaxManage);

        var req = ParseTaxReq(args);
        var gl = books.GetLiveBook(bookId);
        lock (gl)
        {
            ValidateTaxReqWithoutMutation(gl.M, req);
            var existing = gl.M.Taxes.FirstOrDefault(t => t.Code.Equals(req.Code, StringComparison.OrdinalIgnoreCase));
            var verb = existing == null ? "Create" : "Update";
            var cat = req.Category ?? "vat";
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
                    scope = req.Scope ?? "both",
                    salesAccount = req.SalesAccount,
                    purchaseAccount = req.PurchaseAccount,
                    reverseChargeAccount = req.ReverseChargeAccount
                },
                Error: null);
        }
    }

    // =========================================================================
    // Write Tool Phase 2: Confirmed Real Execution on GlBook
    // =========================================================================

    object ExecutePostVoucher(UserAccount actor, int bookId, JsonElement args, string token, string? ip)
    {
        var gl = books.GetLiveBook(bookId);
        lock (gl)
        {
            var req = ParseVoucherReq(gl, args);
            var doc = GlOps.Post(gl, req);
            gl.Save();

            var entries = gl.Entries.Where(e => e.DocId == doc.Id).ToList();
            access.Log(actor, bookId, "mcp.post_voucher", doc.No,
                $"MCP 确认过账凭证 {doc.No}（token={token}，{entries.Count} 条分录）", true, ip);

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
        }
    }

    object ExecutePostDirectPayment(UserAccount actor, int bookId, JsonElement args, string token, string? ip)
    {
        var gl = books.GetLiveBook(bookId);
        lock (gl)
        {
            var req = ParseDirectPaymentReq(gl, args);
            var doc = gl.PostDirectPayment(req);
            gl.Save();

            var entries = gl.Entries.Where(e => e.DocId == doc.Id).ToList();
            access.Log(actor, bookId, "mcp.post_direct_payment", doc.No,
                $"MCP 确认过账直接收付款 {doc.No}（{req.Side} {req.Contact} {req.Amount:N2}，token={token}）", true, ip);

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
        }
    }

    object ExecuteCreateTax(UserAccount actor, int bookId, JsonElement args, string token, string? ip)
    {
        var gl = books.GetLiveBook(bookId);
        lock (gl)
        {
            var req = ParseTaxReq(args);
            var tax = GlOps.PutTax(gl.M, req);
            gl.Save();

            access.Log(actor, bookId, "mcp.create_tax", tax.Code,
                $"MCP 确认创建/更新税种 {tax.Code}（税率 {tax.Rate:0.####}，token={token}）", true, ip);

            return FormatTax(gl, tax);
        }
    }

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
            _tickets[token] = ticket;
        }

        return ticket;
    }

    void PruneExpiredTicketsLocked()
    {
        var now = DateTime.UtcNow;
        foreach (var kv in _tickets)
        {
            if (kv.Value.ExpiresAtUtc < now.AddMinutes(-10))
                _tickets.TryRemove(kv.Key, out _);
        }
    }

    void EnsureBookExists(int bookId)
    {
        if (books.FindRecord(bookId) == null)
            throw new NotFoundDomainException($"账套不存在：#{bookId}");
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
                throw new ArgumentException($"未知写入工具：{toolName}");
        }
    }

    void RequireDirectPaymentPermission(int userId, int bookId, string normalizedSide)
    {
        var required = normalizedSide.Equals("customer", StringComparison.OrdinalIgnoreCase)
            ? Permissions.ArWrite
            : Permissions.ApWrite;
        access.RequirePermission(userId, bookId, required);
    }

    static DocReq ParseVoucherReq(GlBook gl, JsonElement args)
    {
        var date = GetDate(args, "date") ?? GetDate(args, "postingDate") ?? gl.WorkDate;
        var defaultMemo = GetString(args, "description") ?? GetString(args, "memo");
        var dept = GetString(args, "dept");
        var project = GetString(args, "project");
        var reasonCode = GetString(args, "reasonCode");
        var extDocNo = GetString(args, "externalDocNo");

        if (!TryGetProp(args, "lines", out var linesEl) || linesEl.ValueKind != JsonValueKind.Array)
            throw new ArgumentException("凭证分录行 (lines) 必填且必须为数组");

        var lines = new List<LineReq>();
        foreach (var item in linesEl.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
                throw new ArgumentException("凭证分录行元素必须为 JSON 对象");

            var account = GetString(item, "account") ?? GetString(item, "accountCode");
            var bank = GetString(item, "bank") ?? GetString(item, "bankCode");
            if (string.IsNullOrWhiteSpace(account) && string.IsNullOrWhiteSpace(bank))
                throw new ArgumentException("每条凭证行必须提供科目代码 (account) 或银行代码 (bank)");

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
                    throw new ArgumentException("使用 amount 时必须指定 side（debit 或 credit）");
            }

            if (debit < 0m || credit < 0m)
                throw new ArgumentException("凭证行借方/贷方金额不能为负数");
            if (debit == 0m && credit == 0m)
                throw new ArgumentException("凭证行借方或贷方金额必须大于 0");
            if (debit > 0m && credit > 0m)
                throw new ArgumentException("单条凭证行不能同时填写借方和贷方金额");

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
            throw new ArgumentException("记账凭证至少需要 2 条分录行");

        var sumDr = lines.Sum(l => l.Debit);
        var sumCr = lines.Sum(l => l.Credit);
        if (sumDr != sumCr)
            throw new ArgumentException($"凭证借贷不平衡：借方 {sumDr:N2} ≠ 贷方 {sumCr:N2}");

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
        var contact = GetString(args, "contact") ?? throw new ArgumentException("往来方 (contact) 必填");
        var amount = GetDecimal(args, "amount") ?? throw new ArgumentException("金额 (amount) 必填");
        if (amount <= 0m)
            throw new ArgumentException("收付款金额 (amount) 必须大于 0");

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
        return s switch
        {
            "customer" or "receipt" or "ar" or "客户" or "收款" => "customer",
            "vendor" or "payment" or "ap" or "供应商" or "付款" => "vendor",
            _ => throw new ArgumentException($"收付款方向无效：{raw}（请填写 customer/receipt 或 vendor/payment）")
        };
    }

    static TaxReq ParseTaxReq(JsonElement args)
    {
        var code = GetString(args, "code");
        if (string.IsNullOrWhiteSpace(code))
            throw new ArgumentException("税种代码 (code) 必填");

        var percent = GetDecimal(args, "percent") ?? GetDecimal(args, "rate") ?? 0m;
        if (percent < 0m)
            throw new ArgumentException("税率 (percent) 不能为负数");

        return new TaxReq(
            Code: code.Trim(),
            Name: GetString(args, "name"),
            Percent: percent,
            Category: GetString(args, "category"),
            Scope: GetString(args, "scope"),
            AmountType: GetString(args, "amountType"),
            PriceIncluded: GetBool(args, "priceIncluded"),
            IncludeBaseAmount: GetBool(args, "includeBaseAmount"),
            Sequence: GetInt(args, "sequence"),
            Trigger: GetString(args, "trigger"),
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
        if (string.IsNullOrWhiteSpace(r.Code)) throw new ArgumentException("税种代码必填");
        if (r.Category != null) _ = TaxText.ParseCategory(r.Category);
        if (r.Scope != null) _ = TaxText.ParseScope(r.Scope);
        if (r.AmountType != null) _ = TaxText.ParseAmountType(r.AmountType);
        var trigger = r.Trigger != null ? TaxText.ParseTrigger(r.Trigger) : TaxTrigger.Invoice;
        if (trigger == TaxTrigger.TaxPayment && string.IsNullOrWhiteSpace(r.TaxPaymentForm))
            throw new ArgumentException($"税种 {r.Code}：缴税时实现要填缴税单据（taxPaymentForm）");

        if (r.NonDeductiblePercent is decimal nd && (nd < 0m || nd > 100m))
            throw new ArgumentException("不可抵扣 % 要在 0 ~ 100");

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
            throw new ArgumentException($"找不到科目：{accountCode}");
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
        throw new ArgumentException($"字段 {name} 不是有效数字");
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
        throw new ArgumentException($"字段 {name} 不是有效整数");
    }

    static bool? GetBool(JsonElement obj, string name)
    {
        if (!TryGetProp(obj, name, out var el) || el.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        if (el.ValueKind == JsonValueKind.True) return true;
        if (el.ValueKind == JsonValueKind.False) return false;
        if (el.ValueKind == JsonValueKind.String && bool.TryParse(el.GetString()?.Trim(), out var b))
            return b;
        throw new ArgumentException($"字段 {name} 不是有效布尔值");
    }

    static DateTime? GetDate(JsonElement obj, string name)
    {
        var raw = GetString(obj, name);
        if (string.IsNullOrWhiteSpace(raw)) return null;
        if (DateTime.TryParseExact(raw, ["yyyy-MM-dd", "yyyy/MM/dd"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var exact))
            return exact.Date;
        if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            return dt.Date;
        throw new ArgumentException($"字段 {name} 不是有效日期（请使用 YYYY-MM-DD）：{raw}");
    }
}
