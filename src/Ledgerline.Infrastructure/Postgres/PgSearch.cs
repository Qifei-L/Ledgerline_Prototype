namespace Ledgerline.Infrastructure.Postgres;

/// 全局搜索候选的 SQL 条件：把几个字段连成一个小写文本（字段之间用 chr(1) 隔开，所以搜索词不会跨字段），
/// 条件 = 整个搜索词出现在里面，或（多词搜索时）每个词都出现。比 C# 里的打分宽（只会多给，不会少给）。
static class PgSearch
{
    public static (string Where, (string Name, object? Value)[] Args) Where(string hayExpr, string term, string[] tokens, string prefix = "t")
    {
        var args = new List<(string, object?)> { ($"{prefix}0", term) };
        var whole = $"strpos({hayExpr}, lower(@{prefix}0)) > 0";
        if (tokens.Length <= 1) return (whole, args.ToArray());
        var each = new List<string>();
        for (var i = 0; i < tokens.Length; i++)
        {
            args.Add(($"{prefix}{i + 1}", tokens[i]));
            each.Add($"strpos({hayExpr}, lower(@{prefix}{i + 1})) > 0");
        }
        return ($"({whole} or ({string.Join(" and ", each)}))", args.ToArray());
    }
}
