using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Application.Platform;

/// 模块功能开关 for the module services, which keep their data outside the book: refuse when the book has the feature off.
public static class ModuleFeatureGuard
{
    public static void RequireModuleFeature(this MultiBookManager books, int bookId, ModuleFeature f, string? what = null)
    {
        var gl = books.GetLiveBook(bookId);
        lock (gl) gl.M.RequireModuleFeature(f, what);
    }
}
