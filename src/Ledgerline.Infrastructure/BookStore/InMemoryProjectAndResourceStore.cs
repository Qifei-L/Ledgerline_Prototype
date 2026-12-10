using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Projects;
using Ledgerline.Domain.Abstractions.BookStore;

namespace Ledgerline.Infrastructure.BookStore;

/// Thread-safe in-memory implementation of <see cref="IProjectAndResourceStore"/> returning defensive clones.
public sealed class InMemoryProjectAndResourceStore : IProjectAndResourceStore
{
    readonly object _lock = new();
    readonly Dictionary<int, ResourceMaster> _resources = new();
    readonly List<ResourceLedgerEntry> _resourceEntries = [];
    readonly Dictionary<int, ProjectMaster> _projects = new();
    readonly List<ProjectLedgerEntry> _projectEntries = [];
    readonly List<ProjectWipEntry> _wipEntries = [];

    int _nextResourceId = 1;
    int _nextResourceEntryId = 1;
    int _nextProjectId = 1;
    int _nextProjectEntryId = 1;
    int _nextWipEntryId = 1;

    static string Key(string code) => code.Trim().ToUpperInvariant();

    // ---------- Resources ----------

    public IReadOnlyList<ResourceMaster> ListResources(int bookId)
    {
        lock (_lock)
        {
            return _resources.Values
                .Where(r => r.BookId == bookId)
                .OrderBy(r => r.Id)
                .Select(r => r.Clone())
                .ToList();
        }
    }

    public ResourceMaster? FindResourceById(int bookId, int resourceId)
    {
        lock (_lock)
        {
            return _resources.TryGetValue(resourceId, out var res) && res.BookId == bookId
                ? res.Clone()
                : null;
        }
    }

    public ResourceMaster? FindResourceByCode(int bookId, string code)
    {
        var norm = Key(code);
        lock (_lock)
        {
            var found = _resources.Values.FirstOrDefault(r =>
                r.BookId == bookId && r.Code.Equals(norm, StringComparison.OrdinalIgnoreCase));
            return found?.Clone();
        }
    }

    public bool ResourceCodeExists(int bookId, string code, int excludeResourceId = 0)
    {
        var norm = Key(code);
        lock (_lock)
        {
            return _resources.Values.Any(r =>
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
            if (_resources.Values.Any(r => r.BookId == copy.BookId && r.Code.Equals(copy.Code, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("The resource no. already exists: {0}", copy.Code));

            copy.Id = copy.Id > 0 && !_resources.ContainsKey(copy.Id) ? copy.Id : _nextResourceId++;
            if (copy.Id >= _nextResourceId) _nextResourceId = copy.Id + 1;
            _resources[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public ResourceMaster UpdateResource(ResourceMaster resource)
    {
        lock (_lock)
        {
            if (!_resources.TryGetValue(resource.Id, out var existing) || existing.BookId != resource.BookId)
                throw new NotFoundDomainException(L.T("Resource does not exist: #{0}", resource.Id));

            var copy = resource.Clone();
            copy.Code = existing.Code; // Code changes must go through RenameResourceCode
            _resources[copy.Id] = copy;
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
            if (!_resources.TryGetValue(resourceId, out var existing) || existing.BookId != bookId)
                throw new NotFoundDomainException(L.T("Resource does not exist: #{0}", resourceId));

            if (!existing.Code.Equals(norm, StringComparison.OrdinalIgnoreCase) &&
                _resources.Values.Any(r => r.BookId == bookId && r.Id != resourceId && r.Code.Equals(norm, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("The resource no. is already taken: {0}", norm));

            existing.Code = norm;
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
            IEnumerable<ResourceLedgerEntry> q = _resourceEntries.Where(e => e.BookId == bookId);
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
                .Select(e => e.Clone())
                .ToList();
        }
    }

    public ResourceLedgerEntry AddResourceLedgerEntry(ResourceLedgerEntry entry)
    {
        lock (_lock)
        {
            var copy = entry.Clone();
            copy.Id = _nextResourceEntryId++;
            _resourceEntries.Add(copy);
            return copy.Clone();
        }
    }

    // ---------- Projects ----------

    public IReadOnlyList<ProjectMaster> ListProjects(int bookId)
    {
        lock (_lock)
        {
            return _projects.Values
                .Where(p => p.BookId == bookId)
                .OrderBy(p => p.Id)
                .Select(p => p.Clone())
                .ToList();
        }
    }

    public ProjectMaster? FindProjectById(int bookId, int projectId)
    {
        lock (_lock)
        {
            return _projects.TryGetValue(projectId, out var prj) && prj.BookId == bookId
                ? prj.Clone()
                : null;
        }
    }

    public ProjectMaster? FindProjectByCode(int bookId, string code)
    {
        var norm = Key(code);
        lock (_lock)
        {
            var found = _projects.Values.FirstOrDefault(p =>
                p.BookId == bookId && p.Code.Equals(norm, StringComparison.OrdinalIgnoreCase));
            return found?.Clone();
        }
    }

    public bool ProjectCodeExists(int bookId, string code, int excludeProjectId = 0)
    {
        var norm = Key(code);
        lock (_lock)
        {
            return _projects.Values.Any(p =>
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
            if (_projects.Values.Any(p => p.BookId == copy.BookId && p.Code.Equals(copy.Code, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("The project no. already exists: {0}", copy.Code));

            copy.Id = copy.Id > 0 && !_projects.ContainsKey(copy.Id) ? copy.Id : _nextProjectId++;
            if (copy.Id >= _nextProjectId) _nextProjectId = copy.Id + 1;
            _projects[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public ProjectMaster UpdateProject(ProjectMaster project)
    {
        lock (_lock)
        {
            if (!_projects.TryGetValue(project.Id, out var existing) || existing.BookId != project.BookId)
                throw new NotFoundDomainException(L.T("Project does not exist: #{0}", project.Id));

            var copy = project.Clone();
            copy.Code = existing.Code; // Code changes must go through RenameProjectCode
            _projects[copy.Id] = copy;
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
            if (!_projects.TryGetValue(projectId, out var existing) || existing.BookId != bookId)
                throw new NotFoundDomainException(L.T("Project does not exist: #{0}", projectId));

            if (!existing.Code.Equals(norm, StringComparison.OrdinalIgnoreCase) &&
                _projects.Values.Any(p => p.BookId == bookId && p.Id != projectId && p.Code.Equals(norm, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("The project no. is already taken: {0}", norm));

            existing.Code = norm;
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
            IEnumerable<ProjectLedgerEntry> q = _projectEntries.Where(e => e.BookId == bookId);
            if (projectId is int pid)
                q = q.Where(e => e.ProjectId == pid);
            if (normTask != null)
                q = q.Where(e => e.TaskCode.Equals(normTask, StringComparison.OrdinalIgnoreCase));
            if (asOfDate is DateTime asOf)
                q = q.Where(e => e.PostingDate.Date <= asOf.Date);

            return q.OrderBy(e => e.PostingDate)
                .ThenBy(e => e.Id)
                .Select(e => e.Clone())
                .ToList();
        }
    }

    public ProjectLedgerEntry? FindProjectLedgerEntryById(int bookId, int entryId)
    {
        lock (_lock)
        {
            var found = _projectEntries.FirstOrDefault(e => e.BookId == bookId && e.Id == entryId);
            return found?.Clone();
        }
    }

    public ProjectLedgerEntry AddProjectLedgerEntry(ProjectLedgerEntry entry)
    {
        lock (_lock)
        {
            var copy = entry.Clone();
            copy.Id = _nextProjectEntryId++;
            _projectEntries.Add(copy);
            return copy.Clone();
        }
    }

    public ProjectLedgerEntry UpdateProjectLedgerEntry(ProjectLedgerEntry entry)
    {
        lock (_lock)
        {
            var idx = _projectEntries.FindIndex(e => e.Id == entry.Id && e.BookId == entry.BookId);
            if (idx < 0)
                throw new NotFoundDomainException(L.T("Project ledger entry does not exist: #{0}", entry.Id));

            var copy = entry.Clone();
            _projectEntries[idx] = copy;
            return copy.Clone();
        }
    }

    // ---------- Project WIP ----------

    public IReadOnlyList<ProjectWipEntry> ListProjectWipEntries(int bookId, int? projectId = null)
    {
        lock (_lock)
        {
            IEnumerable<ProjectWipEntry> q = _wipEntries.Where(w => w.BookId == bookId);
            if (projectId is int pid)
                q = q.Where(w => w.ProjectId == pid);

            return q.OrderBy(w => w.AsOfDate)
                .ThenBy(w => w.Id)
                .Select(w => w.Clone())
                .ToList();
        }
    }

    public ProjectWipEntry? FindLatestPostedWipEntry(int bookId, int projectId)
    {
        lock (_lock)
        {
            var found = _wipEntries
                .Where(w => w.BookId == bookId && w.ProjectId == projectId && w.PostedToGl)
                .OrderByDescending(w => w.AsOfDate)
                .ThenByDescending(w => w.Id)
                .FirstOrDefault();
            return found?.Clone();
        }
    }

    public ProjectWipEntry AddProjectWipEntry(ProjectWipEntry entry)
    {
        lock (_lock)
        {
            var copy = entry.Clone();
            copy.Id = _nextWipEntryId++;
            _wipEntries.Add(copy);
            return copy.Clone();
        }
    }

    public ProjectWipEntry UpdateProjectWipEntry(ProjectWipEntry entry)
    {
        lock (_lock)
        {
            var idx = _wipEntries.FindIndex(w => w.Id == entry.Id && w.BookId == entry.BookId);
            if (idx < 0)
                throw new NotFoundDomainException(L.T("Project WIP entry does not exist: #{0}", entry.Id));

            var copy = entry.Clone();
            _wipEntries[idx] = copy;
            return copy.Clone();
        }
    }

    public void RemoveUnpostedWipEntries(int bookId, int projectId)
    {
        lock (_lock)
        {
            _wipEntries.RemoveAll(w => w.BookId == bookId && w.ProjectId == projectId && !w.PostedToGl);
        }
    }
}
