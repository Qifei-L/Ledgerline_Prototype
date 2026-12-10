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
/// The ledger does not save itself: the snapshot store of each book is held here; the unified entry calls Save after a write, and the other whole-book operations (creating, copying, resetting, restoring, importing) are also saved here or through here.
/// Everyone gets the ledger through Read / Write (nobody gets the "live ledger" directly any more): in json / postgres mode it locks the live ledger, in direct mode it is one transaction at a time.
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
    /// Direct mode: the store is the direct store.
    readonly bool _direct = defaultBookStore is IDirectBookStore;
    /// Direct mode: the books in this process that have already been confirmed to have "the book's data in the database" (otherwise it is built from the template and one copy is saved).
    readonly ConcurrentDictionary<int, bool> _ready = new();
    /// Direct mode: the book that uses the default ledger store (its ledger uses the catalog of all countries, the other books use a catalog of only their own).
    int _defaultBookId = -1;
    readonly AsyncLocal<Frame?> _frame = new();

    /// The operation currently running in direct mode: a Read / Write on the same book inside the same async call flow joins it (as a lock on the live ledger is reentrant).
    sealed record Frame(int BookId, GlBook Gl, bool Write, Frame? Parent);

    public bool Direct => _direct;

    public IReadOnlyList<CompanyDef> Templates => templates.All;

    /// Save one book (the caller already holds this book's lock).
    public void Save(int bookId, GlBook gl) => StoreOf(bookId).Save(gl);

    /// Whether this book has ever saved a snapshot for a company (used by the company list).
    public bool CompanyStored(int bookId, string companyCode) => StoreOf(bookId).Exists(companyCode);

    /// Switch company inside the ledger: first save the company being left, then load the snapshot saved for the other company, or start from its initial data if there is none. Saving after the switch is done by the unified entry after the write.
    public void OpenCompany(int bookId, GlBook gl, string code)
    {
        var store = StoreOf(bookId);
        var target = gl.CatalogCode(code);
        if (target == gl.Company.Code && target == store.CurrentCompany) return;
        store.Save(gl);
        gl.UnbindTables();   // Direct mode: the database table objects of the company that was left are no longer used (the data stays in the database); the new company is bound again in TryLoad
        store.CurrentCompany = target;
        gl.UseCompany(target);
        if (!store.TryLoad(gl)) gl.Reset(false);
    }

    /// When starting, open the default ledger: load it if the book database has stored it, otherwise use the initial data and save a copy.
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
        // Direct mode: the store has only one current company code and is built when needed.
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

    /// The live ledger (json / postgres mode): found by book number, built from the template on first use or loaded from the database. Direct mode has no live ledger.
    GlBook GetLiveBook(int bookId)
    {
        var rec = registry.FindById(bookId) ?? throw new NotFoundDomainException(L.T("Book does not exist: #{0}", bookId));
        return _liveBooks.GetOrAdd(rec.Id, _ => BuildGlBook(rec, seedDemoData: true));
    }

    /// Read on a book: in json / postgres mode it locks the live ledger; in direct mode it loads a new ledger (a repeatable-read read-only transaction, no lock) and drops it after use.
    public T Read<T>(int bookId, Func<GlBook, T> f) => Run(bookId, write: false, f);

    /// Write on a book: in json / postgres mode it locks the live ledger; in direct mode it opens a transaction, locks by book and loads a new ledger.
    /// Saving is still called by the caller in f (that is how the unified entry does it); after f returns normally the direct mode commits the transaction, and on an exception it rolls back and leaves nothing.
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
        // Read-only operations (including preview / trial posting): a trial posting in a repeatable-read transaction writes rows, and if another write committed the same rows at the same time they conflict (40001 / 23505).
        // A read-only operation always rolls back and has no side effects, so on a conflict it starts again from the beginning: it does not take the book lock, and writes never wait for a preview.
        // Each retry takes a new snapshot; when writes commit one after another one preview may lose several times, so at most 8 times, with a short wait between retries by count (10 ms x count + random 0-9 ms) to stagger them.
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
            // Failure: all the data written by this operation is undone, and only the numbers already used remain (as with a ledger that always stays in memory, a failed posting does not give the number back).
            if (write)
            {
                try { op.Abandon(gl); }
                catch { /* If the undo itself fails the transaction still rolls back, and the original exception is thrown */ }
            }
            throw;
        }
        finally { _frame.Value = frame.Parent; }
    }

    /// In direct mode, the new ledger used for each operation: it carries only the basic setup and is immediately overwritten by what is in the database (there is no need to build the demo data once).
    GlBook NewDirectBook(BookRecord rec, IBookStore store) =>
        rec.Id == _defaultBookId
            ? new GlBook(templates, store.CurrentCompany, seedStarterData: false)
            : new GlBook(SingleCatalogOf(rec, seedDemoData: false), rec.Code, seedStarterData: false);

    /// Direct mode: is this book's data in the database? If not (a book other than the newly created built-in ones, or the database was cleared) it is built from the template and one copy is saved.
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

    /// Book registry (read-only): find the book record by book number / code / default, without touching the ledger.
    public BookRecord ResolveRecord(int? bookId, string? bookCode)
    {
        if (bookId is int id && id > 0)
            return registry.FindById(id) ?? throw new NotFoundDomainException(L.T("Book does not exist: #{0}", id));
        if (!string.IsNullOrWhiteSpace(bookCode))
            return registry.FindByCode(bookCode.Trim()) ?? throw new NotFoundDomainException(L.T("Book code does not exist: {0}", bookCode));
        return GetDefaultBookRecord();
    }

    /// Pre-check of the module switches (the API calls it before the request enters the endpoint, before the user is checked): if there is a book number in the path use it, otherwise use the book in the request header / query;
    /// if the book cannot be resolved it returns null, and the endpoint reports the error in its own words.
    public bool? ModuleOn(BookModule mod, int? routeBookId, int? bookId, string? bookCode)
    {
        int id;
        try { id = routeBookId is { } rid ? (registry.FindById(rid) ?? throw new NotFoundDomainException(L.T("Book does not exist: #{0}", rid))).Id : ResolveRecord(bookId, bookCode).Id; }
        catch (Exception) { return null; }
        if (_direct && !InFrame(id))
        {
            // Direct mode: only reads book_setting.modules_off, without loading the ledger.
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
            // When the book's data is in the database: a built-in book (the ones recognized by code at startup) cannot change its code; a new code cannot land in the same storage area as another book;
            // renaming the storage area and changing the code of the registry row are done in one transaction, and then it goes on to registry.Update (which writes the same code).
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

            // If any step fails after the book is registered, the half-built book that was already created (schema and rows in the management database) must be cleaned up, and then the original exception is thrown.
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
                    // Module tables other than the ledger snapshot (fixed assets, approval, files ...): copied together in database mode, and nothing is done in json mode.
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

    /// When copying a book / restoring from a backup as a new book fails at a step after the book is registered: in database mode this new book is removed entirely
    /// (the schema and the rows in the management database that point to it, including the book registry row), and the cache in memory is dropped too. If the cleanup itself fails it does not cover the original exception.
    /// In json mode (lifecycle is not persisted) nothing is done, as before.
    public void DiscardNewBook(int bookId)
    {
        if (lifecycle is not { Persistent: true }) return;
        _liveBooks.TryRemove(bookId, out _);
        _stores.TryRemove(bookId, out _);
        _ready.TryRemove(bookId, out _);
        try { lifecycle.DeleteBook(bookId); }
        catch { /* Keep the original exception */ }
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
            // Module tables are also emptied (database mode); in json mode nothing is done.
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

    /// At startup register the default ledger as a book: its snapshot is stored in the default book database.
    void Register(int bookId, GlBook gl, IBookStore store)
    {
        _stores[bookId] = store;
        if (_direct) _defaultBookId = bookId;
        Remember(bookId, gl);
    }

    /// The ledger that was built / registered: in json / postgres mode it is put into the live ledger table; direct mode keeps no ledger and only records that "the data is already in the database".
    void Remember(int bookId, GlBook gl)
    {
        if (_direct) _ready[bookId] = true;
        else _liveBooks[bookId] = gl;
    }

    /// Step two of creating a new book (used for copying a book): in json / postgres mode it works on the live ledger just created (and keeps it from then on); in direct mode it opens one write operation on the new book.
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

        // A ledger store factory is registered (postgres / direct mode): each book uses its own store; if the database has it, it is loaded, and only if not is the template data used and one copy saved.
        // When none is registered it stays a pure in-memory store, as before.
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
        store.Save(gl);   // Direct mode: there is no operation in progress, the whole ledger is written into the database
        return gl;
    }

    void SyncCompanyInfo(BookRecord rec)
    {
        if (_direct)
        {
            // Direct mode has no "loaded" ledger: every time the change is made in the database.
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

    /// The summary numbers of a book: direct mode uses a few aggregate queries (the ledger is not loaded and the book lock is not taken); when this book is inside an operation of this thread, the ledger in the operation is used (so uncommitted changes are visible).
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

    /// Whether an operation on this book is in progress in the async flow of this thread (direct mode).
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
