namespace Ledgerline.Infrastructure.Postgres;

/// The SQL condition of global search candidates: several fields are joined into one lower-case text (the fields are separated by chr(1), so a search term does not span fields),
/// the condition = the whole search term appears in it, or (in a multi-term search) every term appears. It is looser than the scoring in C# (it only gives more, never fewer).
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
