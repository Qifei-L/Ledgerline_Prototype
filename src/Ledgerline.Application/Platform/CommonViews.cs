namespace Ledgerline.Application.Platform;

/// Delete result: the number or id of the one deleted (JSON: { "deleted": ... }).
public sealed record DeletedView<T>(T Deleted);
