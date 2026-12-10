using Ledgerline.Domain.Platform;

namespace Ledgerline.Domain.GeneralLedger;

/// 草稿 / 订单的版本：新建 = 1，每保存一次加 1。保存请求带着界面载入时的版本；对不上说明别人已经改过，拒绝保存。
/// 请求里没有版本（null）= 不检查（老的调用方照旧）。
public static class DraftVersion
{
    public static string ConflictMessage => L.T("This document was changed by someone else just now; refresh and try again");

    public static void Check(int current, int? expected)
    {
        if (expected is int v && v != current) throw new ConflictDomainException(ConflictMessage);
    }
}
