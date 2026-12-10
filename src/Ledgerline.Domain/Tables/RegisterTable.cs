using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Tables;

/// 过账登记簿（G/L Register）。No = 位置。
public interface IRegisterTable : IAppendTable<GlRegister>
{
    GlRegister Get(int no);
    /// 某来源代码的登记，按 No 排。
    IReadOnlyList<GlRegister> OfSource(string sourceCode);
}

public sealed class MemRegisterTable : MemAppendTable<GlRegister>, IRegisterTable
{
    public IReadOnlyList<GlRegister> OfSource(string sourceCode) => Rows.Where(r => r.SourceCode == sourceCode).ToList();
}
