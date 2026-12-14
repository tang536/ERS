using System.Security.Claims;
using ERental.Models;
using ERental.Services;

namespace ERental.Middleware;

public sealed class SingleSessionMiddleware(RequestDelegate next)
{
    public const string SessionClaim = "sid";

    private readonly RequestDelegate _next = next;

    public async Task InvokeAsync(HttpContext context, SessionRegistry registry)
    {
        if (context.User.Identity?.IsAuthenticated == true)
        {
            var sid = context.User.FindFirst(SessionClaim)?.Value;
            var rawId = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            var userType = context.User.FindFirst("user_type")?.Value ?? "staff";

            var hasId = int.TryParse(rawId, out var userId);
            (bool Online, string? Reason) state = sid is not null && hasId ? await registry.CheckAsync(userType, userId, sid) : (false, null);
            var online = state.Online;

            if (!online)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.ContentType = "application/json; charset=utf-8";
                await context.Response.WriteAsJsonAsync(new ApiResponse<object>
                {
                    Code = 401,
                    Success = false,
                    Message = sid is null ? "登录状态已更新，请重新登录" : state.Reason ?? "该账号已在其他设备登录，当前登录已被下线"
                }, context.RequestAborted);
                return;
            }

            if (context.User.FindFirst("must_change")?.Value == "1")
            {
                var path = context.Request.Path.Value ?? string.Empty;
                var allowed = path.EndsWith("/api/auth/staff-change-password", StringComparison.OrdinalIgnoreCase)
                    || path.EndsWith("/api/auth/logout", StringComparison.OrdinalIgnoreCase);
                if (!allowed)
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    context.Response.ContentType = "application/json; charset=utf-8";
                    await context.Response.WriteAsJsonAsync(new ApiResponse<object>
                    {
                        Code = 403,
                        Success = false,
                        Message = "当前使用的是临时密码，请先修改密码后再继续操作"
                    }, context.RequestAborted);
                    return;
                }
            }
        }

        await _next(context);
    }
}
