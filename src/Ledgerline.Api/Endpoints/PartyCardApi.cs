using Ledgerline.Api;
using Ledgerline.Application.Ledger;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ledgerline.Domain.GeneralLedger;
namespace Ledgerline.Api.Endpoints;

/// The full customer / vendor card and its lookup tables: only forwards to PartyCardApp.
public static partial class FinanceApi
{
    public static void MapPartyCardApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");
        api.MapGet("/contacts/{name}/card", (HttpContext http, string name, PartyCardApp cards) => ApiExecutor.App(http, c => cards.Card(c, name)));
        api.MapPut("/contacts/{name}/card", (HttpContext http, string name, PartyCardReq r, PartyCardApp cards) => ApiExecutor.App(http, c => cards.SetCard(c, name, r)));
        api.MapGet("/party-setup", (HttpContext http, PartyCardApp cards) => ApiExecutor.App(http, c => cards.Lookups(c)));
        api.MapPut("/party-setup/{table}/{code}", (HttpContext http, string table, string code, LookupReq r, PartyCardApp cards) =>
            ApiExecutor.App(http, c => cards.PutLookup(c, table, code, r)));
    }
}
