namespace Ledgerline.Domain.GeneralLedger;

/// Which route the operation came in through: page, API, MCP, AI, background task. Each entry point states it itself, and the ledger only copies it.
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum ActorChannel { Page, Api, Mcp, Ai, Job }

public static class ActorChannelText
{
    public static string Text(this ActorChannel c) => c switch
    {
        ActorChannel.Page => L.T("Page"), ActorChannel.Api => L.T("API"), ActorChannel.Mcp => "MCP", ActorChannel.Ai => "AI",
        _ => L.T("Background job")
    };
}

/// Who is doing this write: the entry hands it to the ledger during the write (like the clock, it is taken away after the write). The ledger does not check users or permissions, it only copies these values onto its own records.
/// The name is the name at that time and does not change if the user is renamed or disabled later. When a background task has no person who clicked, the name is "System" plus the task name, and the user id is empty.
public sealed record BookActor(int? UserId, string Name, ActorChannel Channel);
