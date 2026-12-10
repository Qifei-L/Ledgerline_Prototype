using Ledgerline.Domain.Projects;

namespace Ledgerline.Domain.Abstractions.BookStore;

// Book database: projects and resources.

/// Repository port for multi-book Projects (WBS Tasks, Project Ledger, WIP) and Resources (Masters & Usage Ledger).
public interface IProjectAndResourceStore
{
    // Resources
    IReadOnlyList<ResourceMaster> ListResources(int bookId);
    ResourceMaster? FindResourceById(int bookId, int resourceId);
    ResourceMaster? FindResourceByCode(int bookId, string code);
    bool ResourceCodeExists(int bookId, string code, int excludeResourceId = 0);
    ResourceMaster AddResource(ResourceMaster resource);
    ResourceMaster UpdateResource(ResourceMaster resource);
    ResourceMaster RenameResourceCode(int bookId, int resourceId, string newCode);

    // Resource Ledger
    IReadOnlyList<ResourceLedgerEntry> ListResourceLedgerEntries(
        int bookId,
        int? resourceId = null,
        int? projectId = null,
        DateTime? from = null,
        DateTime? to = null);
    ResourceLedgerEntry AddResourceLedgerEntry(ResourceLedgerEntry entry);

    // Projects
    IReadOnlyList<ProjectMaster> ListProjects(int bookId);
    ProjectMaster? FindProjectById(int bookId, int projectId);
    ProjectMaster? FindProjectByCode(int bookId, string code);
    bool ProjectCodeExists(int bookId, string code, int excludeProjectId = 0);
    ProjectMaster AddProject(ProjectMaster project);
    ProjectMaster UpdateProject(ProjectMaster project);
    ProjectMaster RenameProjectCode(int bookId, int projectId, string newCode);

    // Project Ledger
    IReadOnlyList<ProjectLedgerEntry> ListProjectLedgerEntries(
        int bookId,
        int? projectId = null,
        string? taskCode = null,
        DateTime? asOfDate = null);
    ProjectLedgerEntry? FindProjectLedgerEntryById(int bookId, int entryId);
    ProjectLedgerEntry AddProjectLedgerEntry(ProjectLedgerEntry entry);
    ProjectLedgerEntry UpdateProjectLedgerEntry(ProjectLedgerEntry entry);

    // Project WIP
    IReadOnlyList<ProjectWipEntry> ListProjectWipEntries(int bookId, int? projectId = null);
    ProjectWipEntry? FindLatestPostedWipEntry(int bookId, int projectId);
    ProjectWipEntry AddProjectWipEntry(ProjectWipEntry entry);
    ProjectWipEntry UpdateProjectWipEntry(ProjectWipEntry entry);
    void RemoveUnpostedWipEntries(int bookId, int projectId);
}
