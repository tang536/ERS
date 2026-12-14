using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace ERental.Authorization;

public sealed class RequireAuthorizationFilter(ILogger<RequireAuthorizationFilter> logger) : IAsyncAuthorizationFilter
{
    private readonly ILogger<RequireAuthorizationFilter> _logger = logger;

    public Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var metadata = context.ActionDescriptor.EndpointMetadata;

        var decided = metadata.OfType<IAllowAnonymous>().Any() || metadata.OfType<IAuthorizeData>().Any();
        if (decided) return Task.CompletedTask;

        var action = context.ActionDescriptor.DisplayName ?? context.HttpContext.Request.Path;
        var user = context.HttpContext.User;
        var authenticated = user.Identity?.IsAuthenticated == true;

        _logger.LogWarning("接口 {Action} 未声明任何授权特性，已被全局兜底过滤器拒绝（{Method} {Path}，已认证={Auth}）", action, context.HttpContext.Request.Method, context.HttpContext.Request.Path, authenticated);

        context.Result = new ObjectResult(new
        {
            code = authenticated ? StatusCodes.Status403Forbidden : StatusCodes.Status401Unauthorized,
            success = false,
            message = authenticated
                ? "该接口未配置访问策略，已按最小权限原则拒绝访问"
                : "请先登录后再访问该接口"
        })
        {
            StatusCode = authenticated
                ? StatusCodes.Status403Forbidden
                : StatusCodes.Status401Unauthorized
        };

        return Task.CompletedTask;
    }
}
