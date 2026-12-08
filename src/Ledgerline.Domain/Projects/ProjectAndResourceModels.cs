using System.Text.Json.Serialization;
using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Domain.Projects;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ResourceType
{
    Person = 0,
    Machine = 1
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ResourceEntryType
{
    Usage = 0,
    Sale = 1
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ProjectStatus
{
    Planning = 0,
    Quote = 1,
    Open = 2,
    Completed = 3
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum WipMethod
{
    CostValue = 0,
    SalesValue = 1,
    PercentageOfCompletion = 2,
    CompletedContract = 3
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ProjectEntryType
{
    Usage = 0,
    Sale = 1
}

/// Resource master card (BC Table 156). System Id is immutable; business Code can be safely renamed without breaking ledger history.
public sealed class ResourceMaster : IMasterEntity
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public ResourceType Type { get; set; } = ResourceType.Person;
    public string BaseUom { get; set; } = "HOUR";
    public decimal DirectUnitCost { get; set; }
    public decimal IndirectCostPct { get; set; }
    public decimal UnitCost { get; set; }
    public decimal UnitPrice { get; set; }
    public bool Blocked { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public ResourceMaster Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        Code = Code,
        Name = Name,
        Type = Type,
        BaseUom = BaseUom,
        DirectUnitCost = DirectUnitCost,
        IndirectCostPct = IndirectCostPct,
        UnitCost = UnitCost,
        UnitPrice = UnitPrice,
        Blocked = Blocked,
        CreatedAtUtc = CreatedAtUtc
    };
}

/// Append-only resource usage/sale ledger entry tied to an immutable ResourceId (BC Table 203).
public sealed class ResourceLedgerEntry
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public int ResourceId { get; set; }
    public DateTime PostingDate { get; set; }
    public ResourceEntryType EntryType { get; set; } = ResourceEntryType.Usage;
    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal TotalCost { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal TotalPrice { get; set; }
    public int? ProjectId { get; set; }
    public string? TaskCode { get; set; }
    public string Description { get; set; } = "";
    public string? GlDocNo { get; set; }

    public ResourceLedgerEntry Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        ResourceId = ResourceId,
        PostingDate = PostingDate,
        EntryType = EntryType,
        Quantity = Quantity,
        UnitCost = UnitCost,
        TotalCost = TotalCost,
        UnitPrice = UnitPrice,
        TotalPrice = TotalPrice,
        ProjectId = ProjectId,
        TaskCode = TaskCode,
        Description = Description,
        GlDocNo = GlDocNo
    };
}

/// Work Breakdown Structure (WBS) task inside a project (BC Table 1001).
public sealed class ProjectTask
{
    public string TaskCode { get; set; } = "";
    public string? ParentTaskCode { get; set; }
    public string Name { get; set; } = "";
    public decimal BudgetCost { get; set; }
    public decimal BudgetBillable { get; set; }
    public string Status { get; set; } = "Open";

    public ProjectTask Clone() => new()
    {
        TaskCode = TaskCode,
        ParentTaskCode = ParentTaskCode,
        Name = Name,
        BudgetCost = BudgetCost,
        BudgetBillable = BudgetBillable,
        Status = Status
    };
}

/// Project master card (BC Table 167 Job). System Id is immutable; business Code can be safely renamed without breaking ledger/WIP history.
public sealed class ProjectMaster : IMasterEntity
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string CustomerCode { get; set; } = "";
    public ProjectStatus Status { get; set; } = ProjectStatus.Open;
    public WipMethod WipMethod { get; set; } = WipMethod.PercentageOfCompletion;
    public DateTime? StartingDate { get; set; }
    public DateTime? EndingDate { get; set; }
    public string WipAssetAccountCode { get; set; } = "";
    public string WipCostAccountCode { get; set; } = "";
    public string WipSalesAccountCode { get; set; } = "";
    public List<ProjectTask> Tasks { get; set; } = [];
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public ProjectMaster Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        Code = Code,
        Name = Name,
        CustomerCode = CustomerCode,
        Status = Status,
        WipMethod = WipMethod,
        StartingDate = StartingDate,
        EndingDate = EndingDate,
        WipAssetAccountCode = WipAssetAccountCode,
        WipCostAccountCode = WipCostAccountCode,
        WipSalesAccountCode = WipSalesAccountCode,
        Tasks = Tasks.Select(t => t.Clone()).ToList(),
        CreatedAtUtc = CreatedAtUtc
    };
}

/// Project ledger entry tracking resource, item, or G/L expense usage and invoiced sales (BC Table 169).
public sealed class ProjectLedgerEntry
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public int ProjectId { get; set; }
    public string TaskCode { get; set; } = "";
    public DateTime PostingDate { get; set; }
    public ProjectEntryType EntryType { get; set; } = ProjectEntryType.Usage;
    public string SourceKind { get; set; } = "";
    public string SourceCode { get; set; } = "";
    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal TotalCost { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal TotalPrice { get; set; }
    public bool Billable { get; set; } = true;
    public bool Invoiced { get; set; }
    public string Description { get; set; } = "";
    public string? GlDocNo { get; set; }

    public ProjectLedgerEntry Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        ProjectId = ProjectId,
        TaskCode = TaskCode,
        PostingDate = PostingDate,
        EntryType = EntryType,
        SourceKind = SourceKind,
        SourceCode = SourceCode,
        Quantity = Quantity,
        UnitCost = UnitCost,
        TotalCost = TotalCost,
        UnitPrice = UnitPrice,
        TotalPrice = TotalPrice,
        Billable = Billable,
        Invoiced = Invoiced,
        Description = Description,
        GlDocNo = GlDocNo
    };
}

/// Calculated or posted Project WIP recognition snapshot (BC Tables 1004 / 1005 / 1021).
public sealed class ProjectWipEntry
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public int ProjectId { get; set; }
    public DateTime AsOfDate { get; set; }
    public WipMethod Method { get; set; }
    public decimal ActualCost { get; set; }
    public decimal ContractBillable { get; set; }
    public decimal InvoicedSales { get; set; }
    public decimal RecognizedCost { get; set; }
    public decimal RecognizedSales { get; set; }
    public decimal WipBalance { get; set; }
    public string? GlDocNo { get; set; }
    public bool PostedToGl { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public ProjectWipEntry Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        ProjectId = ProjectId,
        AsOfDate = AsOfDate,
        Method = Method,
        ActualCost = ActualCost,
        ContractBillable = ContractBillable,
        InvoicedSales = InvoicedSales,
        RecognizedCost = RecognizedCost,
        RecognizedSales = RecognizedSales,
        WipBalance = WipBalance,
        GlDocNo = GlDocNo,
        PostedToGl = PostedToGl,
        CreatedAtUtc = CreatedAtUtc
    };
}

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
