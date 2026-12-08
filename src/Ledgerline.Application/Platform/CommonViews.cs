namespace Ledgerline.Application.Platform;

/// 删除结果：被删的那条的编号或 id（JSON：{ "deleted": ... }）。
public sealed record DeletedView<T>(T Deleted);
