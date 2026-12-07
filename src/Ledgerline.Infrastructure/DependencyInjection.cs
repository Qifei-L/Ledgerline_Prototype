using Ledgerline.Application.Books;
using Ledgerline.Infrastructure.Persistence;
using Ledgerline.Prototypes.Demo;
using Ledgerline.Prototypes.GeneralLedger;
using Microsoft.Extensions.DependencyInjection;

namespace Ledgerline.Infrastructure;

public static class DependencyInjection
{
    /// Registers the layered Ledgerline ERP stack (Domain + Application + Persistence).
    public static IServiceCollection AddLedgerlineCore(
        this IServiceCollection services,
        string? dataDirectory = null)
    {
        services.AddSingleton<IBookStore>(_ => new JsonBookStore(dataDirectory));
        services.AddSingleton<ICompanyCatalog, BuiltInCompanyCatalog>();
        services.AddSingleton<GlBook>();
        services.AddSingleton<IBookSession, BookSession>();
        return services;
    }
}
