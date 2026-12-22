using Ledgerline.Modules.Reporting;
using Xunit;

namespace Ledgerline.Tests;

public sealed class ReportingDatasetTests
{
    [Fact]
    public void SqlDatasetEngine_RegistersAllEightCoreDatasets_WithValidMetadata()
    {
        var datasets = SqlDatasetEngine.ListDatasets();
        var codes = datasets.Select(d => d.Code).ToHashSet(StringComparer.Ordinal);

        string[] expected =
        [
            "gl_entries",
            "ar_ledger",
            "ap_ledger",
            "bank_ledger",
            "item_ledger",
            "value_entries",
            "fa_ledger",
            "vat_entries"
        ];

        foreach (var code in expected)
            Assert.Contains(code, codes);

        foreach (var ds in datasets)
        {
            Assert.NotEmpty(ds.Name);
            Assert.NotEmpty(ds.Columns);
            Assert.Contains(ds.Columns, c => c.Summable);
            Assert.Contains(ds.Columns, c => c.Groupable);
            Assert.Equal(ds.Columns.Count, ds.Columns.Select(c => c.Field).Distinct(StringComparer.Ordinal).Count());
        }
    }

    [Fact]
    public void ReportingModule_UsesPureSqlReadPath_WithoutEfCoreQueries()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Ledgerline.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);

        var reportingDir = Path.Combine(dir!.FullName, "src", "Ledgerline.Modules", "Reporting");
        foreach (var file in Directory.EnumerateFiles(reportingDir, "*.cs"))
        {
            var src = File.ReadAllText(file);
            Assert.DoesNotContain("ReadBookAsync", src);
            Assert.DoesNotContain("WriteBookAsync", src);
            Assert.DoesNotContain("Microsoft.EntityFrameworkCore", src);
        }
    }
}
