using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Application.Platform;

/// The caller: who, in which book, through which route (page, API, MCP, AI, background task), from where. The API takes it from the token and request headers, the UI from the sign-in session (UserSession);
/// every method of the application layer takes it to BookCommandExecutor for authorization and audit. A background task also carries the task name, and the operator on the ledger is recorded as "System" plus the task name.
public sealed record Caller(int UserId, int BookId, ActorChannel Channel, string? Ip = null, string? JobName = null);
