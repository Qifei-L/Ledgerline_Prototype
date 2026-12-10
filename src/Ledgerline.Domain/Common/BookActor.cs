namespace Ledgerline.Domain.GeneralLedger;

/// 操作从哪条路进来：页面、接口、MCP、AI、后台任务。由各入口自己说明，账本只照抄。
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

/// 这次写入是谁在做：入口在写入期间交给账本（和时钟一样，写完就拿走）。账本不查用户、不管权限，只把这些值抄到自己的记录上。
/// 名称是当时的名称，之后用户改名或停用也不改。后台任务没有人点时，名称是「系统」加任务名，用户号为空。
public sealed record BookActor(int? UserId, string Name, ActorChannel Channel);
