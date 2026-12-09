using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Tables;

namespace Ledgerline.Infrastructure.Postgres;

// 账本分录类大表的数据库实现（直连模式）。每个查询形状一条带索引的 SQL，见各表的注释和 0001_book.sql 里的索引。

/// 过账登记簿（gl_register，主键 no）。
public sealed class PgRegisterTable(PgOpContext ctx) : PgAppendTable<GlRegister>(ctx, "gl_register", r => r.No), IRegisterTable
{
    public GlRegister Get(int no) => GetOrThrow(no);

    /// where source_code = $1 order by no（索引 gl_register_source_ix）。
    public IReadOnlyList<GlRegister> OfSource(string sourceCode) =>
        Query("where source_code = @c", null, ("c", sourceCode));
}
