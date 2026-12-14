using System.Security.Claims;
using ERental.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

// 审计日志：记录写操作的账号、IP、耗时与结果，标了 [SkipAudit] 的接口跳过。
namespace ERental.Filters;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class SkipAuditAttribute : Attribute;

public sealed class AuditLogFilter(IServiceScopeFactory scopeFactory, ILogger<AuditLogFilter> logger) : IAsyncActionFilter
{
    private readonly IServiceScopeFactory _scopeFactory = scopeFactory;
    private readonly ILogger<AuditLogFilter> _logger = logger;

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var request = context.HttpContext.Request;
        var metadata = context.ActionDescriptor.EndpointMetadata;

        if (!AuditModules.IsWriteMethod(request.Method) || metadata.OfType<IAllowAnonymous>().Any() || metadata.OfType<SkipAuditAttribute>().Any())
        {
            await next();
            return;
        }

        var executed = await next();

        try
        {
            var http = executed.HttpContext;
            var failedByException = executed.Exception is not null;
            var statusCode = failedByException ? StatusCodes.Status500InternalServerError : StatusOf(executed.Result);
            var success = !failedByException && statusCode < 400;

            var controller = context.ActionDescriptor.RouteValues.TryGetValue("controller", out var c) ? c : null;
            var module = AuditModules.Resolve(controller);

            var isCustomer = http.User.IsInRole(AuthService.RoleCustomer);
            var rawId = http.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            int? actorId = int.TryParse(rawId, out var id) ? id : null;
            int? userId = isCustomer ? null : actorId;
            int? customerId = isCustomer ? actorId : null;

            var content = $"{module}：{request.Method} {request.Path}";
            if (failedByException) content += "（处理异常）";
            else if (statusCode >= 400) content += $"（返回 {statusCode}）";
            if (content.Length > 200) content = content[..200];

            using var scope = _scopeFactory.CreateScope();
            var logs = scope.ServiceProvider.GetRequiredService<LogService>();
            await logs.WriteLog(userId, content, module, success ? "成功" : "失败", ClientIp(http), customerId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "写操作审计落库失败（不影响业务）：{Method} {Path}", request.Method, request.Path);
        }
    }

    private static int StatusOf(IActionResult? result) => result switch
    {
        ObjectResult o => o.StatusCode ?? StatusCodes.Status200OK,
        StatusCodeResult s => s.StatusCode,
        _ => StatusCodes.Status200OK
    };

    private static string? ClientIp(HttpContext http) => Services.ClientIp.Resolve(http);
}
