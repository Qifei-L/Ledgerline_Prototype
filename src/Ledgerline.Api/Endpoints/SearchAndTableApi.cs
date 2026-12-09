using Ledgerline.Application.Platform;
using Ledgerline.Application.Query;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Query;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api.Endpoints;

/// Minimal APIs for book-scoped Global Search (Ctrl+K) and the Unified Table Query Protocol.
public static class SearchAndTableApi
{
    public static void MapSearchAndTableApi(this WebApplication app)
    {
        var bookGroup = app.MapGroup("/api/books/{bookId:int}");

        // GET /api/books/{bookId}/search?q=&kinds=&limit=30
        bookGroup.MapGet("/search", (
            HttpContext http,
            GlobalSearchService search,
            int bookId,
            string? q,
            string? kinds,
            int? limit) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                var kindList = string.IsNullOrWhiteSpace(kinds)
                    ? null
                    : kinds.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                return search.Search(new Caller(uid, bookId, ActorChannel.Api, PlatformHttp.ClientIp(http)), q, kindList, limit ?? GlobalSearchService.DefaultLimit);
            }));

        // GET /api/books/{bookId}/table/datasets
        bookGroup.MapGet("/table/datasets", (
            HttpContext http,
            DatasetQueryService tables,
            int bookId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return tables.ListDatasets(new Caller(uid, bookId, ActorChannel.Api, PlatformHttp.ClientIp(http)));
            }));

        // POST /api/books/{bookId}/table/{dataset}
        bookGroup.MapPost("/table/{dataset}", (
            HttpContext http,
            DatasetQueryService tables,
            int bookId,
            string dataset,
            TableQueryReq? req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return tables.Query(new Caller(uid, bookId, ActorChannel.Api, PlatformHttp.ClientIp(http)), dataset, req ?? new TableQueryReq());
            }));
    }
}
