using Ledgerline.Core.Primitives;
using System.Text.Json.Serialization;

namespace Ledgerline.Modules.Projects;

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

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ProjectSourceKind
{
    Resource = 0,
    Item = 1,
    GlAccount = 2
}

/// <summary>Project (Job) master card with WBS tasks and WIP recognition method.</summary>
public sealed class Project : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string ProjectNo { get; set; } = "";
    public string Name { get; set; } = "";
    public int? CustomerId { get; set; }
    public ProjectStatus Status { get; set; } = ProjectStatus.Open;
    public WipMethod WipMethod { get; set; } = WipMethod.PercentageOfCompletion;
    public DateOnly? StartingDate { get; set; }
    public DateOnly? EndingDate { get; set; }
    public int? WipAssetAccountId { get; set; }
    public int? WipCostAccountId { get; set; }
    public int? WipSalesAccountId { get; set; }
    public int? RevenueAccountId { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; }
    public List<ProjectTask> Tasks { get; set; } = [];
}

/// <summary>Work Breakdown Structure (WBS) task inside a Project.</summary>
public sealed class ProjectTask
{
    public int Id { get; set; }
    public int ProjectId { get; set; }
    public string TaskCode { get; set; } = "";
    public string? ParentTaskCode { get; set; }
    public string Name { get; set; } = "";
    public decimal BudgetCost { get; set; }
    public decimal BudgetBillable { get; set; }
    public string Status { get; set; } = "Open";
    public Project? Project { get; set; }
}

/// <summary>Append-only project ledger entry tracking resource, item, or G/L usage and billed sales.</summary>
public sealed class ProjectLedgerEntry : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public int EntryNo { get; set; }
    public int ProjectId { get; set; }
    public string TaskCode { get; set; } = "";
    public DateOnly PostingDate { get; set; }
    public ProjectEntryType EntryType { get; set; } = ProjectEntryType.Usage;
    public ProjectSourceKind SourceKind { get; set; } = ProjectSourceKind.Resource;
    public int? SourceId { get; set; }
    public string SourceCode { get; set; } = "";
    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal TotalCost { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal TotalPrice { get; set; }
    public bool Billable { get; set; } = true;
    public bool Invoiced { get; set; }
    public string DocumentNo { get; set; } = "";
    public string Description { get; set; } = "";
    public string? GlDocNo { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Calculated or posted Project WIP recognition snapshot.</summary>
public sealed class ProjectWipEntry : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public int ProjectId { get; set; }
    public DateOnly AsOfDate { get; set; }
    public WipMethod Method { get; set; }
    public decimal ActualCost { get; set; }
    public decimal ContractBillable { get; set; }
    public decimal InvoicedSales { get; set; }
    public decimal RecognizedCost { get; set; }
    public decimal RecognizedSales { get; set; }
    public decimal WipBalance { get; set; }
    public string? GlDocNo { get; set; }
    public bool PostedToGl { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
