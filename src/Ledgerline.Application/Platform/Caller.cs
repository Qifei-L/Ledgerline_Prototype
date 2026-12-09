using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Application.Platform;

/// 调用方：谁、在哪本账、从哪条路进来（页面、接口、MCP、AI、后台任务）、从哪来。API 从令牌和请求头取，界面从登录会话（UserSession）取；
/// 应用层的每个方法都带着它去 BookCommandExecutor 授权、记审计。后台任务另带任务名，账本上的操作人记「系统」加任务名。
public sealed record Caller(int UserId, int BookId, ActorChannel Channel, string? Ip = null, string? JobName = null);
