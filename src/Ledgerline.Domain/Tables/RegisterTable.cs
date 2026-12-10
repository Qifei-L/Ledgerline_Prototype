using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Tables;

/// Posting register (G/L Register). No = position.
public interface IRegisterTable : IAppendTable<GlRegister>
{
    GlRegister Get(int no);
    /// The registers of a source code, ordered by No.
    IReadOnlyList<GlRegister> OfSource(string sourceCode);
}

public sealed class MemRegisterTable : MemAppendTable<GlRegister>, IRegisterTable
{
    public IReadOnlyList<GlRegister> OfSource(string sourceCode) => Rows.Where(r => r.SourceCode == sourceCode).ToList();
}
