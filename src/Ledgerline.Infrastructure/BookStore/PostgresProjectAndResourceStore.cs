using Ledgerline.Domain.Abstractions.BookStore;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Projects;
using Ledgerline.Infrastructure.Postgres;

namespace Ledgerline.Infrastructure.BookStore;

/// The PostgreSQL implementation of projects and resources: the tables are in the book schema (Sql/0001_book.sql), and the behavior corresponds one to one to InMemoryProjectAndResourceStore
/// (ordering, id assignment, reaction when not found, case of numbers); each method queries the table directly and keeps no working set in memory.
public sealed class PostgresProjectAndResourceStore : IProjectAndResourceStore
{
    readonly object _lock = new();
    readonly PgBooks _books;
    readonly PgColl<ResourceMaster> _resources;
    readonly PgColl<ResourceLedgerEntry> _resourceEntries;
    readonly PgColl<ProjectMaster> _projects;
    readonly PgColl<ProjectLedgerEntry> _projectEntries;
    readonly PgColl<ProjectWipEntry> _wipEntries;

    public PostgresProjectAndResourceStore(PgDatabase db)
    {
        _books = new PgBooks(db);
        _resources = new PgColl<ResourceMaster>(db, "resource_master", r => r.BookId);
        _resourceEntries = new PgColl<ResourceLedgerEntry>(db, "resource_ledger_entry", e => e.BookId);
        _projects = new PgColl<ProjectMaster>(db, "project_master", p => p.BookId)
            .Kid("project_task", p => p.Tasks, "project_id");
        _projectEntries = new PgColl<ProjectLedgerEntry>(db, "project_ledger_entry", e => e.BookId);
        _wipEntries = new PgColl<ProjectWipEntry>(db, "project_wip_entry", w => w.BookId);
    }

    static string Key(string code) => code.Trim().ToUpperInvariant();

    // ---------- Resources ----------

    public IReadOnlyList<ResourceMaster> ListResources(int bookId)
    {
        lock (_lock)
        {
            return _resources.ForBook(_books, bookId)
                .Where(r => r.BookId == bookId)
                .OrderBy(r => r.Id)
                .ToList();
        }
    }

    public ResourceMaster? FindResourceById(int bookId, int resourceId)
    {
        lock (_lock)
            return _resources.Get(_books, bookId, resourceId);
    }

    public ResourceMaster? FindResourceByCode(int bookId, string code)
    {
        var norm = Key(code);
        lock (_lock)
        {
            return _resources.ForBook(_books, bookId).FirstOrDefault(r =>
                r.BookId == bookId && r.Code.Equals(norm, StringComparison.OrdinalIgnoreCase));
        }
    }

    public bool ResourceCodeExists(int bookId, string code, int excludeResourceId = 0)
    {
        var norm = Key(code);
        lock (_lock)
        {
            return _resources.ForBook(_books, bookId).Any(r =>
                r.BookId == bookId &&
                r.Id != excludeResourceId &&
                r.Code.Equals(norm, StringComparison.OrdinalIgnoreCase));
        }
    }

    public ResourceMaster AddResource(ResourceMaster resource)
    {
        lock (_lock)
        {
            var copy = resource.Clone();
            copy.Code = Key(copy.Code);
            using var s = _books.Write(copy.BookId);
            if (_resources.Select(s, "book_id = $1", copy.BookId).Any(r => r.BookId == copy.BookId && r.Code.Equals(copy.Code, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("The resource no. already exists: {0}", copy.Code));

            copy.Id = _books.AllocateId(s, "resource_master", copy.Id);
            _resources.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public ResourceMaster UpdateResource(ResourceMaster resource)
    {
        lock (_lock)
        {
            using var s = _books.Write(resource.BookId);
            if (_resources.One(s, resource.Id) is not { } existing || existing.BookId != resource.BookId)
                throw new NotFoundDomainException(L.T("Resource does not exist: #{0}", resource.Id));

            var copy = resource.Clone();
            copy.Code = existing.Code; // Code changes must go through RenameResourceCode
            _resources.Put(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public ResourceMaster RenameResourceCode(int bookId, int resourceId, string newCode)
    {
        var norm = Key(newCode);
        if (string.IsNullOrWhiteSpace(norm))
            throw new ArgumentException(L.T("The resource no. cannot be empty"));

        lock (_lock)
        {
            using var s = _books.Write(bookId);
            if (_resources.One(s, resourceId) is not { } existing || existing.BookId != bookId)
                throw new NotFoundDomainException(L.T("Resource does not exist: #{0}", resourceId));

            if (!existing.Code.Equals(norm, StringComparison.OrdinalIgnoreCase) &&
                _resources.Select(s, "book_id = $1", bookId).Any(r => r.BookId == bookId && r.Id != resourceId && r.Code.Equals(norm, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("The resource no. is already taken: {0}", norm));

            existing.Code = norm;
            _resources.Put(s, existing);
            s.Commit();
            return existing.Clone();
        }
    }

    // ---------- Resource Ledger ----------

    public IReadOnlyList<ResourceLedgerEntry> ListResourceLedgerEntries(
        int bookId,
        int? resourceId = null,
        int? projectId = null,
        DateTime? from = null,
        DateTime? to = null)
    {
        lock (_lock)
        {
            IEnumerable<ResourceLedgerEntry> q = _resourceEntries.ForBook(_books, bookId).Where(e => e.BookId == bookId);
            if (resourceId is int rid)
                q = q.Where(e => e.ResourceId == rid);
            if (projectId is int pid)
                q = q.Where(e => e.ProjectId == pid);
            if (from is DateTime f)
                q = q.Where(e => e.PostingDate.Date >= f.Date);
            if (to is DateTime t)
                q = q.Where(e => e.PostingDate.Date <= t.Date);

            return q.OrderBy(e => e.PostingDate)
                .ThenBy(e => e.Id)
                .ToList();
        }
    }

    public ResourceLedgerEntry AddResourceLedgerEntry(ResourceLedgerEntry entry)
    {
        lock (_lock)
        {
            var copy = entry.Clone();
            using var s = _books.Write(copy.BookId);
            copy.Id = _books.NextId(s, "resource_ledger_entry");
            _resourceEntries.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    // ---------- Projects ----------

    public IReadOnlyList<ProjectMaster> ListProjects(int bookId)
    {
        lock (_lock)
        {
            return _projects.ForBook(_books, bookId)
                .Where(p => p.BookId == bookId)
                .OrderBy(p => p.Id)
                .ToList();
        }
    }

    public ProjectMaster? FindProjectById(int bookId, int projectId)
    {
        lock (_lock)
            return _projects.Get(_books, bookId, projectId);
    }

    public ProjectMaster? FindProjectByCode(int bookId, string code)
    {
        var norm = Key(code);
        lock (_lock)
        {
            return _projects.ForBook(_books, bookId).FirstOrDefault(p =>
                p.BookId == bookId && p.Code.Equals(norm, StringComparison.OrdinalIgnoreCase));
        }
    }

    public bool ProjectCodeExists(int bookId, string code, int excludeProjectId = 0)
    {
        var norm = Key(code);
        lock (_lock)
        {
            return _projects.ForBook(_books, bookId).Any(p =>
                p.BookId == bookId &&
                p.Id != excludeProjectId &&
                p.Code.Equals(norm, StringComparison.OrdinalIgnoreCase));
        }
    }

    public ProjectMaster AddProject(ProjectMaster project)
    {
        lock (_lock)
        {
            var copy = project.Clone();
            copy.Code = Key(copy.Code);
            using var s = _books.Write(copy.BookId);
            if (_projects.Select(s, "book_id = $1", copy.BookId).Any(p => p.BookId == copy.BookId && p.Code.Equals(copy.Code, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("The project no. already exists: {0}", copy.Code));

            copy.Id = _books.AllocateId(s, "project_master", copy.Id);
            _projects.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public ProjectMaster UpdateProject(ProjectMaster project)
    {
        lock (_lock)
        {
            using var s = _books.Write(project.BookId);
            if (_projects.One(s, project.Id) is not { } existing || existing.BookId != project.BookId)
                throw new NotFoundDomainException(L.T("Project does not exist: #{0}", project.Id));

            var copy = project.Clone();
            copy.Code = existing.Code; // Code changes must go through RenameProjectCode
            _projects.Put(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public ProjectMaster RenameProjectCode(int bookId, int projectId, string newCode)
    {
        var norm = Key(newCode);
        if (string.IsNullOrWhiteSpace(norm))
            throw new ArgumentException(L.T("The project no. cannot be empty"));

        lock (_lock)
        {
            using var s = _books.Write(bookId);
            if (_projects.One(s, projectId) is not { } existing || existing.BookId != bookId)
                throw new NotFoundDomainException(L.T("Project does not exist: #{0}", projectId));

            if (!existing.Code.Equals(norm, StringComparison.OrdinalIgnoreCase) &&
                _projects.Select(s, "book_id = $1", bookId).Any(p => p.BookId == bookId && p.Id != projectId && p.Code.Equals(norm, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("The project no. is already taken: {0}", norm));

            existing.Code = norm;
            _projects.Put(s, existing);
            s.Commit();
            return existing.Clone();
        }
    }

    // ---------- Project Ledger ----------

    public IReadOnlyList<ProjectLedgerEntry> ListProjectLedgerEntries(
        int bookId,
        int? projectId = null,
        string? taskCode = null,
        DateTime? asOfDate = null)
    {
        var normTask = string.IsNullOrWhiteSpace(taskCode) ? null : Key(taskCode);
        lock (_lock)
        {
            IEnumerable<ProjectLedgerEntry> q = _projectEntries.ForBook(_books, bookId).Where(e => e.BookId == bookId);
            if (projectId is int pid)
                q = q.Where(e => e.ProjectId == pid);
            if (normTask != null)
                q = q.Where(e => e.TaskCode.Equals(normTask, StringComparison.OrdinalIgnoreCase));
            if (asOfDate is DateTime asOf)
                q = q.Where(e => e.PostingDate.Date <= asOf.Date);

            return q.OrderBy(e => e.PostingDate)
                .ThenBy(e => e.Id)
                .ToList();
        }
    }

    public ProjectLedgerEntry? FindProjectLedgerEntryById(int bookId, int entryId)
    {
        lock (_lock)
            return _projectEntries.Get(_books, bookId, entryId);
    }

    public ProjectLedgerEntry AddProjectLedgerEntry(ProjectLedgerEntry entry)
    {
        lock (_lock)
        {
            var copy = entry.Clone();
            using var s = _books.Write(copy.BookId);
            copy.Id = _books.NextId(s, "project_ledger_entry");
            _projectEntries.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public ProjectLedgerEntry UpdateProjectLedgerEntry(ProjectLedgerEntry entry)
    {
        lock (_lock)
        {
            using var s = _books.Write(entry.BookId);
            if (_projectEntries.One(s, entry.Id) is not { } existing || existing.BookId != entry.BookId)
                throw new NotFoundDomainException(L.T("Project ledger entry does not exist: #{0}", entry.Id));

            var copy = entry.Clone();
            _projectEntries.Put(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    // ---------- Project WIP ----------

    public IReadOnlyList<ProjectWipEntry> ListProjectWipEntries(int bookId, int? projectId = null)
    {
        lock (_lock)
        {
            IEnumerable<ProjectWipEntry> q = _wipEntries.ForBook(_books, bookId).Where(w => w.BookId == bookId);
            if (projectId is int pid)
                q = q.Where(w => w.ProjectId == pid);

            return q.OrderBy(w => w.AsOfDate)
                .ThenBy(w => w.Id)
                .ToList();
        }
    }

    public ProjectWipEntry? FindLatestPostedWipEntry(int bookId, int projectId)
    {
        lock (_lock)
        {
            return _wipEntries.ForBook(_books, bookId)
                .Where(w => w.BookId == bookId && w.ProjectId == projectId && w.PostedToGl)
                .OrderByDescending(w => w.AsOfDate)
                .ThenByDescending(w => w.Id)
                .FirstOrDefault();
        }
    }

    public ProjectWipEntry AddProjectWipEntry(ProjectWipEntry entry)
    {
        lock (_lock)
        {
            var copy = entry.Clone();
            using var s = _books.Write(copy.BookId);
            copy.Id = _books.NextId(s, "project_wip_entry");
            _wipEntries.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public ProjectWipEntry UpdateProjectWipEntry(ProjectWipEntry entry)
    {
        lock (_lock)
        {
            using var s = _books.Write(entry.BookId);
            if (_wipEntries.One(s, entry.Id) is not { } existing || existing.BookId != entry.BookId)
                throw new NotFoundDomainException(L.T("Project WIP entry does not exist: #{0}", entry.Id));

            var copy = entry.Clone();
            _wipEntries.Put(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public void RemoveUnpostedWipEntries(int bookId, int projectId)
    {
        lock (_lock)
        {
            using var s = _books.TryWrite(bookId);
            if (s == null) return;
            _wipEntries.DeleteWhere(s, "book_id = $1 and project_id = $2 and posted_to_gl is not true", bookId, projectId);
            s.Commit();
        }
    }
}
