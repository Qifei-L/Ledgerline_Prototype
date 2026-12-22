using Ledgerline.Core.Persistence;
using Ledgerline.Modules.Sales;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Projects;

public static class ProjectsDbExtensions
{
    extension(BookDbContext db)
    {
        public DbSet<Project> Projects => db.Set<Project>();
        public DbSet<ProjectTask> ProjectTasks => db.Set<ProjectTask>();
        public DbSet<ProjectLedgerEntry> ProjectLedgerEntries => db.Set<ProjectLedgerEntry>();
        public DbSet<ProjectWipEntry> ProjectWipEntries => db.Set<ProjectWipEntry>();
    }
}

public sealed class ProjectsDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Project>(b =>
        {
            b.ToTable("prj_project");
            b.HasKey(x => x.Id);
            b.Property(x => x.ProjectNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(200).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.WipMethod).HasConversion<string>().HasMaxLength(32);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.ProjectNo).IsUnique();
            b.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ProjectTask>(b =>
        {
            b.ToTable("prj_task");
            b.HasKey(x => x.Id);
            b.Property(x => x.TaskCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.ParentTaskCode).HasMaxLength(32);
            b.Property(x => x.Name).HasMaxLength(200).IsRequired();
            b.Property(x => x.BudgetCost).HasPrecision(20, 4);
            b.Property(x => x.BudgetBillable).HasPrecision(20, 4);
            b.Property(x => x.Status).HasMaxLength(24).IsRequired();
            b.HasIndex(x => new { x.ProjectId, x.TaskCode }).IsUnique();
            b.HasOne(x => x.Project).WithMany(p => p.Tasks).HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ProjectLedgerEntry>(b =>
        {
            b.ToTable("prj_ledger_entry");
            b.HasKey(x => x.Id);
            b.Property(x => x.TaskCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.EntryType).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.SourceKind).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.SourceCode).HasMaxLength(64).IsRequired();
            b.Property(x => x.Quantity).HasPrecision(20, 6);
            b.Property(x => x.UnitCost).HasPrecision(20, 6);
            b.Property(x => x.TotalCost).HasPrecision(20, 4);
            b.Property(x => x.UnitPrice).HasPrecision(20, 6);
            b.Property(x => x.TotalPrice).HasPrecision(20, 4);
            b.Property(x => x.DocumentNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.Description).HasMaxLength(300).IsRequired();
            b.Property(x => x.GlDocNo).HasMaxLength(64);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.HasIndex(x => x.EntryNo).IsUnique();
            b.HasIndex(x => new { x.ProjectId, x.PostingDate });
            b.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ProjectWipEntry>(b =>
        {
            b.ToTable("prj_wip_entry");
            b.HasKey(x => x.Id);
            b.Property(x => x.Method).HasConversion<string>().HasMaxLength(32);
            b.Property(x => x.ActualCost).HasPrecision(20, 4);
            b.Property(x => x.ContractBillable).HasPrecision(20, 4);
            b.Property(x => x.InvoicedSales).HasPrecision(20, 4);
            b.Property(x => x.RecognizedCost).HasPrecision(20, 4);
            b.Property(x => x.RecognizedSales).HasPrecision(20, 4);
            b.Property(x => x.WipBalance).HasPrecision(20, 4);
            b.Property(x => x.GlDocNo).HasMaxLength(64);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.HasIndex(x => new { x.ProjectId, x.AsOfDate });
            b.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
