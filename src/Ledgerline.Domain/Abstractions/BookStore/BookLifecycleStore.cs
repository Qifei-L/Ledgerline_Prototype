namespace Ledgerline.Domain.Abstractions.BookStore;

/// 整本账套的生命周期里"账本快照以外的数据"（postgres 模式：账套 schema 里除账本快照那些表以外的所有业务模块表）：
/// 复制账套、重置账套、备份和恢复、改账套代码、删账套都要带上它们。
/// 账本快照本身还是走 IBookStore；这里只管模块表、管理库里指向这个账套的行、以及账套代码和存储区域（schema）名的对应。
/// json / 纯内存模式用 NoBookLifecycleStore：什么都不做，和以前一样。
public interface IBookLifecycleStore
{
    /// 账套数据是不是存在数据库里（postgres 模式 true；json / 纯内存模式 false）。
    bool Persistent { get; }

    /// 这个代码能不能给账套用：和别的账套在数据库里是同一个区域名（如 A-B 和 A_B），或者库里已有没人认领的残留区域，就抛冲突。
    /// excludeBookId = 正在改码的账套自己（它自己的区域不算冲突）。
    void CheckCodeFree(string code, int? excludeBookId = null);

    /// 复制账套：源账套的模块表数据复制到新账套（新账套的 id 列和引用重新编号、账套号换成新账套的）。
    /// includeTransactions = false 时只复制设置类的表（编号规则、审批规则、BOM、库位等），带过去的编号规则不带"已用到哪个号"。
    void CopyModuleData(int sourceBookId, int targetBookId, bool includeTransactions);

    /// 重置账套：清空这个账套的所有模块表。
    void ClearModuleData(int bookId);

    /// 备份：这个账套所有模块表的内容（一致的一刻）。不需要带的实现返回 null。
    byte[]? ExportModuleData(int bookId);

    /// 恢复：用备份里的模块表内容替换这个账套的所有模块表（一个事务，失败整个回滚）。
    void ImportModuleData(int bookId, byte[] data);

    /// 改账套代码：账套的存储区域改名，登记行、当前公司设置里的旧代码一起改，一个事务。
    void RenameBook(int bookId, string oldCode, string newCode);

    /// 删账套：账套的存储区域整个删掉，管理库里所有指向这个账套的行一起删，一个事务。
    void DeleteBook(int bookId);
}

/// 不做任何事的生命周期（json / 纯内存模式）。
public sealed class NoBookLifecycleStore : IBookLifecycleStore
{
    public bool Persistent => false;
    public void CheckCodeFree(string code, int? excludeBookId = null) { }
    public void CopyModuleData(int sourceBookId, int targetBookId, bool includeTransactions) { }
    public void ClearModuleData(int bookId) { }
    public byte[]? ExportModuleData(int bookId) => null;
    public void ImportModuleData(int bookId, byte[] data) { }
    public void RenameBook(int bookId, string oldCode, string newCode) { }
    public void DeleteBook(int bookId) { }
}
