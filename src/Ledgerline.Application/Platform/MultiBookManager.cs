using System.Collections.Concurrent;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Abstractions.BookStore;
using Ledgerline.Domain.Abstractions.ManagementStore;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Application.Platform;

/// Manages isolated live GlBook instances for all books in memory (json / postgres store modes), or — in direct mode
/// (store is an IDirectBookStore) — no book is kept: every Read / Write builds a new book from the database inside one transaction.
/// Each book has an immutable integer Id and an editable business Code.
/// 账本自己不保存：每本账的快照存储由这里持有，统一入口写完后调 Save，其余整本账的操作（建账、复制、重置、恢复、导入）也在这里或经这里保存。
/// 所有人拿账本都走 Read / Write（不再有人直接拿到"活账本"）：json / postgres 模式是在活账本上加锁，直连模式是一次一个事务。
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
    /// 直连模式：存储是直连存储。
    readonly bool _direct = defaultBookStore is IDirectBookStore;
    /// 直连模式：这个进程里已经确认"账套的数据在库里"的账套（没有就按模板建好存一份）。
    readonly ConcurrentDictionary<int, bool> _ready = new();
    /// 直连模式：用默认账本存储的那个账套（它的账本用全部国家的目录，其余账套用只有自己的目录）。
    int _defaultBookId = -1;
    readonly AsyncLocal<Frame?> _frame = new();

    /// 直连模式下正在进行的一次操作：同一个异步调用流里再对同一本账 Read / Write 就并入它（和活账本上 lock 可重入一样）。
    sealed record Frame(int BookId, GlBook Gl, bool Write, Frame? Parent);

    public bool Direct => _direct;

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
        gl.UnbindTables();   // 直连模式：离开的公司的数据库表对象不再用（数据留在库里）；新公司在 TryLoad 里重新绑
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

    IBookStore StoreOf(int bookId)
    {
        if (_stores.TryGetValue(bookId, out var store)) return store;
        // 直连模式：存储只有一个当前公司代码，需要时才造。
        if (_direct && registry.FindById(bookId) is { } rec)
            return _stores.GetOrAdd(bookId, _ => storeFactory!.Create(rec.Code)!);
        throw new NotFoundDomainException(L.T("Book is not loaded: #{0}", bookId));
    }

    public BookRecord? FindRecord(int bookId) => registry.FindById(bookId);

    public BookRecord? FindRecordByCode(string code) => registry.FindByCode(code);

    public BookRecord GetDefaultBookRecord() =>
        registry.FindByCode("DEMO")
        ?? registry.List(includeArchived: false).FirstOrDefault()
        ?? throw new NotFoundDomainException(L.T("No active book has been initialized yet"));

    /// 活账本（json / postgres 模式）：按账套号找，第一次用时按模板建或从库里载入。直连模式没有活账本。
    GlBook GetLiveBook(int bookId)
    {
        var rec = registry.FindById(bookId) ?? throw new NotFoundDomainException(L.T("Book does not exist: #{0}", bookId));
        return _liveBooks.GetOrAdd(rec.Id, _ => BuildGlBook(rec, seedDemoData: true));
    }

    /// 在一本账上读：json / postgres 模式在活账本上加锁；直连模式载入一本新账（可重复读的只读事务，不加锁），用完丢掉。
    public T Read<T>(int bookId, Func<GlBook, T> f) => Run(bookId, write: false, f);

    /// 在一本账上写：json / postgres 模式在活账本上加锁；直连模式开事务、按账套加锁、载入一本新账。
    /// 保存仍由调用方在 f 里调 Save（统一入口就是这样）；f 正常返回后直连模式提交事务，抛异常回滚，什么都不留。
    public T Write<T>(int bookId, Func<GlBook, T> f) => Run(bookId, write: true, f);

    T Run<T>(int bookId, bool write, Func<GlBook, T> f)
    {
        if (!_direct)
        {
            var live = GetLiveBook(bookId);
            lock (live) return f(live);
        }

        for (var fr = _frame.Value; fr != null; fr = fr.Parent)
        {
            if (fr.BookId != bookId) continue;
            if (write && !fr.Write) throw new InvalidOperationException(L.T("Book #{0} is in a read-only operation and cannot be written", bookId));
            return f(fr.Gl);
        }

        var rec = registry.FindById(bookId) ?? throw new NotFoundDomainException(L.T("Book does not exist: #{0}", bookId));
        EnsureReady(rec);
        var store = (IDirectBookStore)StoreOf(rec.Id);
        // 只读操作（含预览 / 试过账）：可重复读的事务里试过账会写行，别的写操作同时提交了同一批行就会冲突（40001 / 23505）。
        // 只读操作永远回滚、没有副作用，所以冲突时从头再来：不占账套锁，也不会让写操作等预览。
        // 每次重来换一个新快照；写操作连续提交时一次预览可能连输几次，所以最多 8 次，重试之间按次数等一小会儿（10 ms × 次数 + 随机 0–9 ms）错开。
        for (var attempt = 1; ; attempt++)
        {
            try { return RunOnce(rec, store, write, f); }
            catch (Exception e) when (!write && attempt < MaxReadAttempts && store.IsConflict(e))
            {
                Thread.Sleep(10 * attempt + Random.Shared.Next(10));
            }
        }
    }

    const int MaxReadAttempts = 8;

    T RunOnce<T>(BookRecord rec, IDirectBookStore store, bool write, Func<GlBook, T> f)
    {
        var bookId = rec.Id;
        var gl = NewDirectBook(rec, store);
        using var op = store.Begin(write);
        var frame = new Frame(rec.Id, gl, write, _frame.Value);
        _frame.Value = frame;
        try
        {
            if (!store.TryLoad(gl)) throw new InvalidOperationException(L.T("The data of book #{0} cannot be loaded (it is not in the database, or has an old snapshot format)", bookId));
            var result = f(gl);
            if (write) op.Commit();
            return result;
        }
        catch
        {
            // 失败：这次操作写的数据全部撤销，只有已用掉的号码留下（和一直在内存里的账本一样，失败的过账不退号）。
            if (write)
            {
                try { op.Abandon(gl); }
                catch { /* 撤销本身出错时事务照样回滚，抛出原来的异常 */ }
            }
            throw;
        }
        finally { _frame.Value = frame.Parent; }
    }

    /// 直连模式每次操作用的新账本：只带基础设置，马上被库里的内容盖掉（不用建一遍演示数据）。
    GlBook NewDirectBook(BookRecord rec, IBookStore store) =>
        rec.Id == _defaultBookId
            ? new GlBook(templates, store.CurrentCompany, seedStarterData: false)
            : new GlBook(SingleCatalogOf(rec, seedDemoData: false), rec.Code, seedStarterData: false);

    /// 直连模式：这个账套的数据在库里了吗？没有（新建的内置账套之外的、或库被清过）就按模板建好存一份。
    void EnsureReady(BookRecord rec)
    {
        if (_ready.ContainsKey(rec.Id)) return;
        lock (_createLock)
        {
            if (_ready.ContainsKey(rec.Id)) return;
            var store = StoreOf(rec.Id);
            if (!store.Exists(store.CurrentCompany)) BuildGlBook(rec, seedDemoData: true);
            _ready[rec.Id] = true;
        }
    }

    /// 账套登记（只读）：按账套号 / 代码 / 缺省找账套记录，不碰账本。
    public BookRecord ResolveRecord(int? bookId, string? bookCode)
    {
        if (bookId is int id && id > 0)
            return registry.FindById(id) ?? throw new NotFoundDomainException(L.T("Book does not exist: #{0}", id));
        if (!string.IsNullOrWhiteSpace(bookCode))
            return registry.FindByCode(bookCode.Trim()) ?? throw new NotFoundDomainException(L.T("Book code does not exist: {0}", bookCode));
        return GetDefaultBookRecord();
    }

    /// 模块开关的前置检查（API 在请求进端点之前调用，还没查用户）：路径上有账套号就按它找，否则按请求头/查询里的账套；
    /// 账套解析不了返回 null，交给端点用自己的话报错。
    public bool? ModuleOn(BookModule mod, int? routeBookId, int? bookId, string? bookCode)
    {
        int id;
        try { id = routeBookId is { } rid ? (registry.FindById(rid) ?? throw new NotFoundDomainException(L.T("Book does not exist: #{0}", rid))).Id : ResolveRecord(bookId, bookCode).Id; }
        catch (Exception) { return null; }
        if (_direct && !InFrame(id))
        {
            // 直连模式：只读 book_setting.modules_off，不载入账本。
            var rec = registry.FindById(id)!;
            EnsureReady(rec);
            return !((IDirectBookStore)StoreOf(id)).ModulesOff().Contains(mod);
        }
        return Read(id, gl => gl.M.ModuleOn(mod));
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
                roleName = L.T("Super administrator");
            }

            result.Add(ToSummary(rec, roleCode, roleName));
        }

        return result;
    }

    public BookSummaryView GetBookSummary(int actorUserId, int bookId)
    {
        access.RequirePermission(actorUserId, bookId, Permissions.BooksRead);
        var rec = registry.FindById(bookId) ?? throw new NotFoundDomainException(L.T("Book does not exist: #{0}", bookId));
        var mem = memberships.Find(actorUserId, bookId);
        var role = mem != null ? roles.FindById(mem.RoleId) : null;
        return ToSummary(rec, role?.Code, role?.Name);
    }

    public BookSummaryView CreateBook(int actorUserId, CreateBookReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, null, Permissions.BooksManage);

        var code = AccessControlService.NormalizeRequired(req.Code, L.T("Book code")).ToUpperInvariant();
        var name = AccessControlService.NormalizeRequired(req.Name, L.T("Book name"));
        if (code.Length > 24 || code.Any(c => !(char.IsLetterOrDigit(c) || c == '-' || c == '_')))
            throw new ArgumentException(L.T("The book code only allows 1-24 letters, digits, hyphens or underscores"));

        BookRecord created;
        lock (_createLock)
        {
            if (registry.CodeExists(code))
                throw new ConflictDomainException(L.T("The book code already exists: {0}", code));
            lifecycle?.CheckCodeFree(code);

            var tplCode = string.IsNullOrWhiteSpace(req.TemplateCode) ? "EMPTY" : req.TemplateCode.Trim().ToUpperInvariant();
            var tpl = tplCode == "EMPTY" ? null : FindTemplateOrNull(tplCode);
            if (tplCode != "EMPTY" && tpl == null)
                throw new ArgumentException(L.T("Unknown country/book template: {0} (available: DEMO / TH / VN / KH / EMPTY)", tplCode));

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
            Remember(created.Id, live);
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
            L.T("Created book #{0} {1} (template {2}, currency {3}, demo data preset={4})", created.Id, created.Name, created.TemplateCode, created.Currency, req.SeedDemoData), true, ip);

        return ToSummary(created, "owner", ownerRole?.Name ?? L.T("Book owner"));
    }

    public BookSummaryView UpdateBook(int actorUserId, int bookId, UpdateBookReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.BooksManage);

        var rec = registry.FindById(bookId) ?? throw new NotFoundDomainException(L.T("Book does not exist: #{0}", bookId));
        if (req.Name != null) rec.Name = AccessControlService.NormalizeRequired(req.Name, L.T("Book name"));
        if (req.Country != null) rec.Country = AccessControlService.NormalizeRequired(req.Country, L.T("Country (alias)")).ToUpperInvariant();
        if (req.VatDueDay is int day) rec.VatDueDay = Math.Clamp(day, 1, 28);
        if (req.TimeZone != null) rec.TimeZone = AccessControlService.NormalizeRequired(req.TimeZone, L.T("Time zone"));
        if (req.Locale != null) rec.Locale = AccessControlService.NormalizeRequired(req.Locale, L.T("Language"));
        if (req.Notes != null) rec.Notes = req.Notes.Trim();
        rec.UpdatedAtUtc = DateTime.UtcNow;

        var saved = registry.Update(rec);
        SyncCompanyInfo(saved);

        access.Log(actor, saved.Id, AuditAction.BookUpdated, saved.Code, L.T("Updated book information {0} (time zone {1})", saved.Name, saved.TimeZone), true, ip);
        return ToSummary(saved);
    }

    public BookSummaryView RenameBookCode(int actorUserId, int bookId, string newCode, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.BooksManage);

        var code = AccessControlService.NormalizeRequired(newCode, L.T("Book code")).ToUpperInvariant();
        if (code.Length > 24 || code.Any(c => !(char.IsLetterOrDigit(c) || c == '-' || c == '_')))
            throw new ArgumentException(L.T("The book code only allows 1-24 letters, digits, hyphens or underscores"));

        BookRecord saved;
        string oldCode;
        lock (_createLock)
        {
            var rec = registry.FindById(bookId) ?? throw new NotFoundDomainException(L.T("Book does not exist: #{0}", bookId));
            if (registry.CodeExists(code, excludeId: bookId))
                throw new ConflictDomainException(L.T("The book code is already taken: {0}", code));
            oldCode = rec.Code;
            // 账套数据存在数据库里时：内置账套（启动时按代码认的那几本）不能改码；新代码不能和别的账套落在同一个存储区域；
            // 存储区域改名和登记行改码在一个事务里做完，再往下走 registry.Update（写的是同一个代码）。
            if (lifecycle is { Persistent: true })
            {
                if (templates.All.Any(c => c.Code.Equals(oldCode, StringComparison.OrdinalIgnoreCase)))
                    throw new ConflictDomainException(L.T("The built-in book {0} is recognized by this code at startup; the code cannot be changed while the data is stored in the database", oldCode));
                lifecycle.CheckCodeFree(code, bookId);
                lifecycle.RenameBook(bookId, oldCode, code);
            }
            rec.Code = code;
            rec.UpdatedAtUtc = DateTime.UtcNow;
            saved = registry.Update(rec);
        }

        SyncCompanyInfo(saved);
        access.Log(actor, saved.Id, AuditAction.BookRenamed, saved.Code, L.T("Book #{0} code changed: {1} → {2}", saved.Id, oldCode, saved.Code), true, ip);
        return ToSummary(saved);
    }

    public BookSummaryView CopyBook(int actorUserId, int sourceBookId, CopyBookReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, sourceBookId, Permissions.BooksRead);
        access.RequirePermission(actorUserId, null, Permissions.BooksManage);

        var sourceRec = registry.FindById(sourceBookId) ?? throw new NotFoundDomainException(L.T("Source book does not exist: #{0}", sourceBookId));
        var code = AccessControlService.NormalizeRequired(req.Code, L.T("New book code")).ToUpperInvariant();
        var name = AccessControlService.NormalizeRequired(req.Name, L.T("New book name"));
        if (code.Length > 24 || code.Any(c => !(char.IsLetterOrDigit(c) || c == '-' || c == '_')))
            throw new ArgumentException(L.T("The book code only allows 1-24 letters, digits, hyphens or underscores"));

        var snap = Read(sourceBookId, sourceBook =>
        {
            var json = System.Text.Json.JsonSerializer.Serialize(sourceBook.ToSnapshot());
            return System.Text.Json.JsonSerializer.Deserialize<GlSnapshot>(json)
                ?? throw new InvalidOperationException(L.T("The source book snapshot cannot be serialized"));
        });

        BookRecord created;
        lock (_createLock)
        {
            if (registry.CodeExists(code))
                throw new ConflictDomainException(L.T("The book code already exists: {0}", code));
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
                Notes = req.Notes?.Trim() ?? L.T("Copied from {0}", sourceRec.Code),
                CreatedAtUtc = now,
                CreatedByUserId = actorUserId,
                UpdatedAtUtc = now
            });

            // 账套登记之后任何一步失败，都要把已经建出来的半成品账套（schema 和管理库里的行）清掉，再把原来的异常抛出去。
            try
            {
                var built = BuildGlBook(created, seedDemoData: false);
                WriteNew(created.Id, built, targetBook =>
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
                });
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
            L.T("Copied book #{1} from {0} (with transaction entries={2})", sourceRec.Code, created.Id, req.IncludeTransactions), true, ip);

        return ToSummary(created, "owner", ownerRole?.Name ?? L.T("Book owner"));
    }

    /// 复制账套 / 从备份恢复成新账套时，账套登记之后某一步失败：数据库模式下把这个新账套整个清掉
    /// （schema 和管理库里指向它的行，包括账套登记行），内存里的缓存也丢掉。清理自己出错不盖住原来的异常。
    /// json 模式（lifecycle 不持久）什么都不做，和以前一样。
    public void DiscardNewBook(int bookId)
    {
        if (lifecycle is not { Persistent: true }) return;
        _liveBooks.TryRemove(bookId, out _);
        _stores.TryRemove(bookId, out _);
        _ready.TryRemove(bookId, out _);
        try { lifecycle.DeleteBook(bookId); }
        catch { /* 保留原来的异常 */ }
    }

    public BookSummaryView SetStatus(int actorUserId, int bookId, BookStatus status, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.BooksManage);

        var rec = registry.FindById(bookId) ?? throw new NotFoundDomainException(L.T("Book does not exist: #{0}", bookId));
        if (status == BookStatus.Archived && registry.List(includeArchived: false).Count <= 1 && rec.Status == BookStatus.Active)
            throw new ArgumentException(L.T("The system must keep at least one active book"));

        rec.Status = status;
        rec.UpdatedAtUtc = DateTime.UtcNow;
        var saved = registry.Update(rec);

        access.Log(actor, saved.Id, status == BookStatus.Archived ? AuditAction.BookArchived : AuditAction.BookRestored,
            saved.Code, L.T("Changed the book status to {0}", status), true, ip);
        return ToSummary(saved);
    }

    public BookSummaryView ResetBook(int actorUserId, int bookId, bool empty, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.BooksManage);

        var rec = registry.FindById(bookId) ?? throw new NotFoundDomainException(L.T("Book does not exist: #{0}", bookId));
        Write(bookId, book =>
        {
            book.Reset(empty);
            ApplyCompanyInfo(book, rec);
            Save(bookId, book);
            // 模块表也清空（数据库模式）；json 模式什么都不做。
            lifecycle?.ClearModuleData(bookId);
            return 0;
        });

        access.Log(actor, rec.Id, AuditAction.BookReset, rec.Code, empty ? L.T("Cleared the book's business data (basic accounts only kept)") : L.T("Reset to the template demo data"), true, ip);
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
            Notes = L.T("Built-in country template book ({0} · {1})", def.Country, def.Currency),
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        if (existingInstance != null) Register(created.Id, existingInstance, defaultBookStore);
        else Remember(created.Id, BuildGlBook(created, seedDemoData: true));
        return created;
    }

    /// 启动时把默认账本登记成某个账套：它的快照存在默认账套库里。
    void Register(int bookId, GlBook gl, IBookStore store)
    {
        _stores[bookId] = store;
        if (_direct) _defaultBookId = bookId;
        Remember(bookId, gl);
    }

    /// 建好 / 登记好的账本：json / postgres 模式放进活账本表；直连模式不留账本，只记下"数据已经在库里"。
    void Remember(int bookId, GlBook gl)
    {
        if (_direct) _ready[bookId] = true;
        else _liveBooks[bookId] = gl;
    }

    /// 新建账套的第二步（复制账套用）：json / postgres 模式在刚建好的活账本上做（并从此留着它）；直连模式在新账套上开一次写操作。
    void WriteNew(int bookId, GlBook built, Action<GlBook> init)
    {
        if (_direct)
        {
            Write(bookId, gl => { init(gl); return 0; });
            return;
        }
        lock (built) init(built);
        _liveBooks[bookId] = built;
    }

    ICompanyCatalog SingleCatalogOf(BookRecord rec, bool seedDemoData)
    {
        var tpl = FindTemplateOrNull(rec.TemplateCode);
        return new SingleCompanyCatalog(new CompanyDef(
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
    }

    GlBook BuildGlBook(BookRecord rec, bool seedDemoData)
    {
        var singleCatalog = SingleCatalogOf(rec, seedDemoData);

        // 注册了账本存储工厂（postgres / direct 模式）：每个账套用自己的存储，库里存过就载入，没有才用模板数据并存一份。
        // 没注册就一直是纯内存存储，和以前一样。
        IBookStore store;
        IBookStore? external = null;
        if (_direct) store = StoreOf(rec.Id);
        else
        {
            external = storeFactory?.Create(rec.Code);
            store = external ?? new InMemoryBookStore { CurrentCompany = rec.Code };
            _stores[rec.Id] = store;
        }
        var gl = new GlBook(singleCatalog, rec.Code);
        if (external != null && store.TryLoad(gl)) return gl;
        ApplyCompanyInfo(gl, rec);
        store.Save(gl);   // 直连模式：没有进行中的操作，整本写进库里
        return gl;
    }

    void SyncCompanyInfo(BookRecord rec)
    {
        if (_direct)
        {
            // 直连模式没有"已加载"的账本：每次都在库里改。
            Write(rec.Id, book =>
            {
                ApplyCompanyInfo(book, rec);
                Save(rec.Id, book);
                return 0;
            });
            return;
        }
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

    /// 账套的汇总数字：直连模式用几条聚合查询（不载入账本、不占账套锁）；这本账正在本线程的操作里时用操作里的账本（看得到还没提交的改动）。
    (int PostedDocs, int Entries, int Taxes, int Contacts, int Items, decimal TotalDebit) CountsOf(BookRecord rec)
    {
        if (_direct && !InFrame(rec.Id))
        {
            EnsureReady(rec);
            var c = ((IDirectBookStore)StoreOf(rec.Id)).Counts();
            return (c.PostedDocs, c.Entries, c.Taxes, c.Contacts, c.Items, c.TotalDebit);
        }
        return Read(rec.Id, gl => (gl.Docs.CountPosted(), gl.Entries.Count, gl.M.Taxes.Count, gl.M.Contacts.Count, gl.M.Items.Count, gl.Entries.Totals().Debit));
    }

    /// 本线程的异步流里有没有一个这本账的操作在进行（直连模式）。
    bool InFrame(int bookId)
    {
        for (var fr = _frame.Value; fr != null; fr = fr.Parent) if (fr.BookId == bookId) return true;
        return false;
    }

    BookSummaryView ToSummary(BookRecord rec, string? roleCode = null, string? roleName = null)
    {
        var (postedDocs, entries, taxes, contacts, items, totalDebit) = CountsOf(rec);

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
