namespace Ledgerline.Application.Platform;

/// 调用方：谁、在哪本账、从哪来。API 从令牌和请求头取，界面从登录会话（UserSession）取；
/// 应用层的每个方法都带着它去 BookCommandExecutor 授权、记审计。
public sealed record Caller(int UserId, int BookId, string? Ip = null);
