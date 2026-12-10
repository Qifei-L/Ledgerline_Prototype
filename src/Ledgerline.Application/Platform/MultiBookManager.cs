using System.Collections.Concurrent;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Abstractions.BookStore;
using Ledgerline.Domain.Abstractions.ManagementStore;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Application.Platform;

/// Manages isolated live GlBook instances for all books in memory (no DB persistence yet).
/// Each book has an immutable integer Id and an editable business Code.
/// 账本自己不保存：每本账的快照存储由这里持有，统一入口写完后调 Save，其余整本账的操作（建账、复制、重置、恢复、导入）也在这里或经这里保存。
public sealed class MultiBookManager(
    IBookRegistryStore registry,
    ICompanyCatalog templates,
    IMembershipStore memberships,
    IRoleStore roles,
    AccessControlService access,
    IBookStore defaultBookStore,
    IBookStoreFactory? storeFactory = null,
    IBookLifecycleStore? lifecycle = null)
{
    readonly ConcurrentDictionary<int, GlBook> _liveBooks = new();
    readonly ConcurrentDictionary<int, IBookStore> _stores = new();
    readonly object _createLock = new();

    public IReadOnlyList<CompanyDef> Templates => templates.All;

    /// 保存一本账（调用方已持有这本账的锁）。
    public void Save(int bookId, GlBook gl) => StoreOf(bookId).Save(gl);

    /// 这本账里有没有存过某个公司的快照（公司列表用）。
    public bool CompanyStored(int bookId, string companyCode) => StoreOf(bookId).Exists(companyCode);

    /// 账本里切换公司：先存下要离开的公司，再载入另一个公司存过的快照，没有就从它的初始数据开始。切换后的保存由统一入口在写完后做。
    public void OpenCompany(int bookId, GlBook gl, string code)
    {
        var store = StoreOf(bookId);
        var target = gl.CatalogCode(code);
        if (target == gl.Company.Code && target == store.CurrentCompany) return;
        store.Save(gl);
        store.CurrentCompany = target;
        gl.UseCompany(target);
        if (!store.TryLoad(gl)) gl.Reset(false);
    }

    /// 启动时打开默认账本：账套库里存过就载入，没有就用初始数据并存一份。
    internal GlBook LoadDefaultBook()
    {
        var gl = new GlBook(templates, defaultBookStore.CurrentCompany);
        if (!defaultBookStore.TryLoad(gl))
        {
            gl.Reset(false);
            defaultBookStore.Save(gl);
        }
        return gl;
    }

    IBookStore StoreOf(int bookId) =>
        _stores.TryGetValue(bookId, out var store) ? store : throw new NotFoundDomainException($"账套没有加载：#{bookId}");

    public BookRecord? FindRecord(int bookId) => registry.FindById(bookId);

    public BookRecord? FindRecordByCode(string code) => registry.FindByCode(code);

    public BookRecord GetDefaultBookRecord() =>
        registry.FindByCode("DEMO")
        ?? registry.List(includeArchived: false).FirstOrDefault()
        ?? throw new NotFoundDomainException("尚未初始化任何活动账套");

    /// Resolves a live isolated GlBook instance by immutable BookId (lazily instantiating from its template if needed).
    public GlBook GetLiveBook(int bookId)
    {
        var rec = registry.FindById(bookId) ?? throw new NotFoundDomainException($"账套不存在：#{bookId}");
        return _liveBooks.GetOrAdd(rec.Id, _ => BuildGlBook(rec, seedDemoData: true));
    }

    /// 某个已加载的账本对象是哪个账套（按对象本身找，不按公司代码）：页面用的那本账就是启动时登记的那个账套，
    /// 页面上切换公司只是换了这本账里的内容，账套号不变。找不到返回 null。
    public int? BookIdOf(GlBook gl) =>
        _liveBooks.FirstOrDefault(kv => ReferenceEquals(kv.Value, gl)) is { Value: not null } hit ? hit.Key : null;

    public (BookRecord Record, GlBook Book) ResolveBook(int? bookId, string? bookCode)
    {
        BookRecord? rec = null;
        if (bookId is int id && id > 0)
            rec = registry.FindById(id) ?? throw new NotFoundDomainException($"账套不存在：#{id}");
        else if (!string.IsNullOrWhiteSpace(bookCode))
            rec = registry.FindByCode(bookCode.Trim()) ?? throw new NotFoundDomainException($"账套代码不存在：{bookCode}");
        else
            rec = GetDefaultBookRecord();

        return (rec, GetLiveBook(rec.Id));
    }

    /// 模块开关的前置检查（API 在请求进端点之前调用，还没查用户）：路径上有账套号就按它找，否则按请求头/查询里的账套；
    /// 账套解析不了返回 null，交给端点用自己的话报错。
    public bool? ModuleOn(BookModule mod, int? routeBookId, int? bookId, string? bookCode)
    {
        GlBook gl;
        try { gl = routeBookId is { } id ? GetLiveBook(id) : ResolveBook(bookId, bookCode).Book; }
        catch (Exception) { return null; }
        lock (gl) return gl.M.ModuleOn(mod);
    }

    public IReadOnlyList<BookSummaryView> ListBooks(int actorUserId, bool includeArchived = false)
    {
        var user = access.RequireActiveUser(actorUserId);
        var allRoles = roles.List().ToDictionary(r => r.Id);
        var myMemberships = memberships.ListByUser(actorUserId).ToDictionary(m => m.BookId);
        var result = new List<BookSummaryView>();

        foreach (var rec in registry.List(includeArchived))
        {
            var hasMembership = myMemberships.TryGetValue(rec.Id, out var mem);
            if (!user.IsSuperAdmin && !hasMembership) continue;

            string? roleCode = null, roleName = null;
            if (hasMembership && mem != null && allRoles.TryGetValue(mem.RoleId, out var r))
            {
                roleCode = r.Code;
                roleName = r.Name;
            }
            else if (user.IsSuperAdmin)
            {
                roleCode = "superadmin";
                roleName = "超级管理员";
            }

            result.Add(ToSummary(rec, roleCode, roleName));
        }

        return result;
    }

    public BookSummaryView GetBookSummary(int actorUserId, int bookId)
    {
        access.RequirePermission(actorUserId, bookId, Permissions.BooksRead);
        var rec = registry.FindById(bookId) ?? throw new NotFoundDomainException($"账套不存在：#{bookId}");
        var mem = memberships.Find(actorUserId, bookId);
        var role = mem != null ? roles.FindById(mem.RoleId) : null;
        return ToSummary(rec, role?.Code, role?.Name);
    }

    public BookSummaryView CreateBook(int actorUserId, CreateBookReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, null, Permissions.BooksManage);

        var code = AccessControlService.NormalizeRequired(req.Code, "账套代码").ToUpperInvariant();
        var name = AccessControlService.NormalizeRequired(req.Name, "账套名称");
        if (code.Length > 24 || code.Any(c => !(char.IsLetterOrDigit(c) || c == '-' || c == '_')))
            throw new ArgumentException("账套代码仅允许 1-24 位字母、数字、连字符或下划线");

        BookRecord created;
        lock (_createLock)
        {
            if (registry.CodeExists(code))
                throw new ConflictDomainException($"账套代码已存在：{code}");
            lifecycle?.CheckCodeFree(code);

            var tplCode = string.IsNullOrWhiteSpace(req.TemplateCode) ? "EMPTY" : req.TemplateCode.Trim().ToUpperInvariant();
            var tpl = tplCode == "EMPTY" ? null : FindTemplateOrNull(tplCode);
            if (tplCode != "EMPTY" && tpl == null)
                throw new ArgumentException($"未知国家/账套模板：{tplCode}（可选：DEMO / TH / VN / KH / EMPTY）");

            var now = DateTime.UtcNow;
            var rec = new BookRecord
            {
                Code = code,
                Name = name,
                Country = (req.Country ?? tpl?.Country ?? "CN").Trim().ToUpperInvariant(),
                Currency = (req.Currency ?? tpl?.Currency ?? "CNY").Trim().ToUpperInvariant(),
                AmountDecimals = Math.Clamp(req.AmountDecimals ?? tpl?.Decimals ?? 2, 0, 4),
                VatDueDay = Math.Clamp(req.VatDueDay ?? tpl?.VatDueDay ?? 15, 1, 28),
                TemplateCode = tplCode,
                TimeZone = string.IsNullOrWhiteSpace(req.TimeZone) ? DefaultTimeZone(req.Country ?? tpl?.Country ?? "CN") : req.TimeZone.Trim(),
                Locale = string.IsNullOrWhiteSpace(req.Locale) ? DefaultLocale(req.Country ?? tpl?.Country ?? "CN") : req.Locale.Trim(),
                Status = BookStatus.Active,
                Notes = req.Notes?.Trim() ?? "",
                CreatedAtUtc = now,
                CreatedByUserId = actorUserId,
                UpdatedAtUtc = now
            };

            created = registry.Add(rec);
            var live = BuildGlBook(created, seedDemoData: req.SeedDemoData && tpl != null);
            _liveBooks[created.Id] = live;
        }

        // Assign creator as owner of the new book
        var ownerRole = roles.FindByCode("owner");
        if (ownerRole != null)
        {
            memberships.Upsert(new BookMembership
            {
                UserId = actorUserId,
                BookId = created.Id,
                RoleId = ownerRole.Id,
                IsDefault = false,
                AssignedAtUtc = DateTime.UtcNow,
                AssignedByUserId = actorUserId
            });
        }

        access.Log(actor, created.Id, AuditAction.BookCreated, created.Code,
            $"创建账套 #{created.Id} {created.Name}（模板 {created.TemplateCode}，币种 {created.Currency}，预置演示数据={req.SeedDemoData}）", true, ip);

        return ToSummary(created, "owner", ownerRole?.Name ?? "账套所有者");
    }

    public BookSummaryView UpdateBook(int actorUserId, int bookId, UpdateBookReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.BooksManage);

        var rec = registry.FindById(bookId) ?? throw new NotFoundDomainException($"账套不存在：#{bookId}");
        if (req.Name != null) rec.Name = AccessControlService.NormalizeRequired(req.Name, "账套名称");
        if (req.Country != null) rec.Country = AccessControlService.NormalizeRequired(req.Country, "国家").ToUpperInvariant();
        if (req.VatDueDay is int day) rec.VatDueDay = Math.Clamp(day, 1, 28);
        if (req.TimeZone != null) rec.TimeZone = AccessControlService.NormalizeRequired(req.TimeZone, "时区");
        if (req.Locale != null) rec.Locale = AccessControlService.NormalizeRequired(req.Locale, "语言");
        if (req.Notes != null) rec.Notes = req.Notes.Trim();
        rec.UpdatedAtUtc = DateTime.UtcNow;

        var saved = registry.Update(rec);
        SyncCompanyInfo(saved);

        access.Log(actor, saved.Id, AuditAction.BookUpdated, saved.Code, $"更新账套信息 {saved.Name}（时区 {saved.TimeZone}）", true, ip);
        return ToSummary(saved);
    }

    public BookSummaryView RenameBookCode(int actorUserId, int bookId, string newCode, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.BooksManage);

        var code = AccessControlService.NormalizeRequired(newCode, "账套代码").ToUpperInvariant();
        if (code.Length > 24 || code.Any(c => !(char.IsLetterOrDigit(c) || c == '-' || c == '_')))
            throw new ArgumentException("账套代码仅允许 1-24 位字母、数字、连字符或下划线");

        BookRecord saved;
        string oldCode;
        lock (_createLock)
        {
            var rec = registry.FindById(bookId) ?? throw new NotFoundDomainException($"账套不存在：#{bookId}");
            if (registry.CodeExists(code, excludeId: bookId))
                throw new ConflictDomainException($"账套代码已被占用：{code}");
            oldCode = rec.Code;
            // 账套数据存在数据库里时：内置账套（启动时按代码认的那几本）不能改码；新代码不能和别的账套落在同一个存储区域；
            // 存储区域改名和登记行改码在一个事务里做完，再往下走 registry.Update（写的是同一个代码）。
            if (lifecycle is { Persistent: true })
            {
                if (templates.All.Any(c => c.Code.Equals(oldCode, StringComparison.OrdinalIgnoreCase)))
                    throw new ConflictDomainException($"内置账套 {oldCode} 启动时按这个代码认，数据存在数据库里时不能改码");
                lifecycle.CheckCodeFree(code, bookId);
                lifecycle.RenameBook(bookId, oldCode, code);
            }
            rec.Code = code;
            rec.UpdatedAtUtc = DateTime.UtcNow;
            saved = registry.Update(rec);
        }

        SyncCompanyInfo(saved);
        access.Log(actor, saved.Id, AuditAction.BookRenamed, saved.Code, $"账套 #{saved.Id} 改码：{oldCode} → {saved.Code}", true, ip);
        return ToSummary(saved);
    }

    public BookSummaryView CopyBook(int actorUserId, int sourceBookId, CopyBookReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, sourceBookId, Permissions.BooksRead);
        access.RequirePermission(actorUserId, null, Permissions.BooksManage);

        var sourceRec = registry.FindById(sourceBookId) ?? throw new NotFoundDomainException($"源账套不存在：#{sourceBookId}");
        var code = AccessControlService.NormalizeRequired(req.Code, "新账套代码").ToUpperInvariant();
        var name = AccessControlService.NormalizeRequired(req.Name, "新账套名称");
        if (code.Length > 24 || code.Any(c => !(char.IsLetterOrDigit(c) || c == '-' || c == '_')))
            throw new ArgumentException("账套代码仅允许 1-24 位字母、数字、连字符或下划线");

        var sourceBook = GetLiveBook(sourceBookId);
        GlSnapshot snap;
        lock (sourceBook)
        {
            var json = System.Text.Json.JsonSerializer.Serialize(sourceBook.ToSnapshot());
            snap = System.Text.Json.JsonSerializer.Deserialize<GlSnapshot>(json)
                ?? throw new InvalidOperationException("无法序列化源账套快照");
        }

        BookRecord created;
        lock (_createLock)
        {
            if (registry.CodeExists(code))
                throw new ConflictDomainException($"账套代码已存在：{code}");
            lifecycle?.CheckCodeFree(code);

            var now = DateTime.UtcNow;
            created = registry.Add(new BookRecord
            {
                Code = code,
                Name = name,
                Country = sourceRec.Country,
                Currency = sourceRec.Currency,
                AmountDecimals = sourceRec.AmountDecimals,
                VatDueDay = sourceRec.VatDueDay,
                TemplateCode = sourceRec.TemplateCode,
                TimeZone = sourceRec.TimeZone,
                Locale = sourceRec.Locale,
                Status = BookStatus.Active,
                Notes = req.Notes?.Trim() ?? $"复制自 {sourceRec.Code}",
                CreatedAtUtc = now,
                CreatedByUserId = actorUserId,
                UpdatedAtUtc = now
            });

            // 账套登记之后任何一步失败，都要把已经建出来的半成品账套（schema 和管理库里的行）清掉，再把原来的异常抛出去。
            try
            {
                var targetBook = BuildGlBook(created, seedDemoData: false);
                lock (targetBook)
                {
                    if (req.IncludeTransactions)
                    {
                        targetBook.FromSnapshot(snap);
                    }
                    else
                    {
                        // Copy master setup only (no historical transactions)
                        var masterOnly = new GlSnapshot
                        {
                            Format = snap.Format,
                            M = snap.M,
                            AllowFrom = snap.AllowFrom,
                            AllowTo = snap.AllowTo,
                            Info = snap.Info,
                            ItemDims = snap.ItemDims,
                            ContactDims = snap.ContactDims,
                            ShowReversed = snap.ShowReversed,
                            CorrectionDefault = snap.CorrectionDefault,
                            Views = snap.Views,
                            Analyses = snap.Analyses,
                            ColumnPrefs = snap.ColumnPrefs
                        };
                        targetBook.FromSnapshot(masterOnly);
                    }
                    ApplyCompanyInfo(targetBook, created);
                    Save(created.Id, targetBook);
                    // 账本快照以外的模块表（固定资产、审批、文件……）：数据库模式下一起复制，json 模式什么都不做。
                    lifecycle?.CopyModuleData(sourceBookId, created.Id, req.IncludeTransactions);
                }
                _liveBooks[created.Id] = targetBook;
            }
            catch
            {
                DiscardNewBook(created.Id);
                throw;
            }
        }

        var ownerRole = roles.FindByCode("owner");
        if (ownerRole != null)
        {
            try
            {
                memberships.Upsert(new BookMembership
                {
                    UserId = actorUserId,
                    BookId = created.Id,
                    RoleId = ownerRole.Id,
                    IsDefault = false,
                    AssignedAtUtc = DateTime.UtcNow,
                    AssignedByUserId = actorUserId
                });
            }
            catch
            {
                DiscardNewBook(created.Id);
                throw;
            }
        }

        access.Log(actor, created.Id, AuditAction.BookCopied, created.Code,
            $"从 {sourceRec.Code} 复制账套 #{created.Id}（含交易分录={req.IncludeTransactions}）", true, ip);

        return ToSummary(created, "owner", ownerRole?.Name ?? "账套所有者");
    }

    /// 复制账套 / 从备份恢复成新账套时，账套登记之后某一步失败：数据库模式下把这个新账套整个清掉
    /// （schema 和管理库里指向它的行，包括账套登记行），内存里的缓存也丢掉。清理自己出错不盖住原来的异常。
    /// json 模式（lifecycle 不持久）什么都不做，和以前一样。
    public void DiscardNewBook(int bookId)
    {
        if (lifecycle is not { Persistent: true }) return;
        _liveBooks.TryRemove(bookId, out _);
        _stores.TryRemove(bookId, out _);
        try { lifecycle.DeleteBook(bookId); }
        catch { /* 保留原来的异常 */ }
    }

    public BookSummaryView SetStatus(int actorUserId, int bookId, BookStatus status, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.BooksManage);

        var rec = registry.FindById(bookId) ?? throw new NotFoundDomainException($"账套不存在：#{bookId}");
        if (status == BookStatus.Archived && registry.List(includeArchived: false).Count <= 1 && rec.Status == BookStatus.Active)
            throw new ArgumentException("系统至少需要保留一个活动账套");

        rec.Status = status;
        rec.UpdatedAtUtc = DateTime.UtcNow;
        var saved = registry.Update(rec);

        access.Log(actor, saved.Id, status == BookStatus.Archived ? AuditAction.BookArchived : AuditAction.BookRestored,
            saved.Code, $"变更账套状态为 {status}", true, ip);
        return ToSummary(saved);
    }

    public BookSummaryView ResetBook(int actorUserId, int bookId, bool empty, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.BooksManage);

        var rec = registry.FindById(bookId) ?? throw new NotFoundDomainException($"账套不存在：#{bookId}");
        var book = GetLiveBook(bookId);
        lock (book)
        {
            book.Reset(empty);
            ApplyCompanyInfo(book, rec);
            Save(bookId, book);
            // 模块表也清空（数据库模式）；json 模式什么都不做。
            lifecycle?.ClearModuleData(bookId);
        }

        access.Log(actor, rec.Id, AuditAction.BookReset, rec.Code, empty ? "清空账套业务数据（仅保留基础科目）" : "重置为模板演示数据", true, ip);
        return ToSummary(rec);
    }

    /// Registers a pre-built starter book during startup seeding.
    internal BookRecord EnsureSeedBook(CompanyDef def, GlBook? existingInstance = null)
    {
        var existing = registry.FindByCode(def.Code);
        if (existing != null)
        {
            if (existingInstance != null) Register(existing.Id, existingInstance, defaultBookStore);
            return existing;
        }

        var now = DateTime.UtcNow;
        var created = registry.Add(new BookRecord
        {
            Code = def.Code,
            Name = def.Name,
            Country = def.Country,
            Currency = def.Currency,
            AmountDecimals = def.Decimals,
            VatDueDay = def.VatDueDay,
            TemplateCode = def.Code,
            TimeZone = DefaultTimeZone(def.Country),
            Locale = DefaultLocale(def.Country),
            Status = BookStatus.Active,
            Notes = $"内置国家模板账套（{def.Country} · {def.Currency}）",
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        if (existingInstance != null) Register(created.Id, existingInstance, defaultBookStore);
        else _liveBooks[created.Id] = BuildGlBook(created, seedDemoData: true);
        return created;
    }

    /// 启动时把默认账本登记成某个账套：它的快照存在默认账套库里。
    void Register(int bookId, GlBook gl, IBookStore store)
    {
        _stores[bookId] = store;
        _liveBooks[bookId] = gl;
    }

    GlBook BuildGlBook(BookRecord rec, bool seedDemoData)
    {
        var tpl = FindTemplateOrNull(rec.TemplateCode);
        var singleCatalog = new SingleCompanyCatalog(new CompanyDef(
            rec.Code,
            rec.Name,
            rec.Country,
            rec.Currency,
            rec.AmountDecimals,
            rec.VatDueDay,
            tpl != null ? tpl.Basic : BcMaster.Basic,
            tpl != null && seedDemoData ? tpl.Seed : _ => { },
            tpl?.AllowFrom ?? new DateTime(2026, 1, 1),
            tpl?.AllowTo ?? new DateTime(2026, 12, 31),
            // The template's switch values; an empty book gets the SME values (docs/setup-switches.md).
            tpl != null ? tpl.Setups : Ledgerline.Application.Seeding.SetupSwitches.Sme()));

        // 注册了账本存储工厂（postgres 模式）：每个账套用自己的存储，库里存过就载入，没有才用模板数据并存一份。
        // 没注册就一直是纯内存存储，和以前一样。
        var external = storeFactory?.Create(rec.Code);
        IBookStore store = external ?? new InMemoryBookStore { CurrentCompany = rec.Code };
        var gl = new GlBook(singleCatalog, rec.Code);
        _stores[rec.Id] = store;
        if (external != null && store.TryLoad(gl)) return gl;
        ApplyCompanyInfo(gl, rec);
        store.Save(gl);
        return gl;
    }

    void SyncCompanyInfo(BookRecord rec)
    {
        if (_liveBooks.TryGetValue(rec.Id, out var book))
        {
            lock (book)
            {
                ApplyCompanyInfo(book, rec);
                Save(rec.Id, book);
            }
        }
    }

    static void ApplyCompanyInfo(GlBook gl, BookRecord rec)
    {
        gl.M.Company.Code = rec.Code;
        gl.M.Company.Name = rec.Name;
        gl.M.Company.Country = rec.Country;
        gl.M.Company.Currency = rec.Currency;
        gl.M.Company.AmountDecimals = rec.AmountDecimals;
        gl.M.Company.VatDueDay = rec.VatDueDay;
    }

    BookSummaryView ToSummary(BookRecord rec, string? roleCode = null, string? roleName = null)
    {
        var gl = GetLiveBook(rec.Id);
        int postedDocs, entries, taxes, contacts, items;
        decimal totalDebit;
        lock (gl)
        {
            postedDocs = gl.Docs.Count(d => d.Posted);
            entries = gl.Entries.Count;
            taxes = gl.M.Taxes.Count;
            contacts = gl.M.Contacts.Count;
            items = gl.M.Items.Count;
            totalDebit = gl.Entries.Sum(e => e.Debit);
        }

        return new BookSummaryView(
            rec.Id, rec.Code, rec.Name, rec.Country, rec.Currency,
            rec.AmountDecimals, rec.VatDueDay,
            rec.TemplateCode, rec.TimeZone, rec.Locale, rec.Status.ToString(),
            rec.Notes, rec.CreatedAtUtc, rec.UpdatedAtUtc,
            memberships.ListByBook(rec.Id).Count,
            postedDocs, entries, taxes, contacts, items, totalDebit,
            roleCode, roleName);
    }

    CompanyDef? FindTemplateOrNull(string code) =>
        templates.All.FirstOrDefault(c => c.Code.Equals(code, StringComparison.OrdinalIgnoreCase));

    static string DefaultTimeZone(string country) => country.ToUpperInvariant() switch
    {
        "TH" => "Asia/Bangkok",
        "VN" => "Asia/Ho_Chi_Minh",
        "KH" => "Asia/Phnom_Penh",
        "US" => "America/New_York",
        _ => "Asia/Shanghai"
    };

    static string DefaultLocale(string country) => country.ToUpperInvariant() switch
    {
        "TH" => "en-US",
        "VN" => "en-US",
        "KH" => "km-KH",
        _ => "zh-CN"
    };

    sealed class SingleCompanyCatalog(CompanyDef def) : ICompanyCatalog
    {
        public IReadOnlyList<CompanyDef> All { get; } = [def];
        public CompanyDef Find(string code) => def;
    }
}
