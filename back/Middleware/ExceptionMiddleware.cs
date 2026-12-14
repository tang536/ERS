using System.Net;
using System.Security.Claims;
using System.Text.Json;
using ERental.Services;

namespace ERental.Middleware;

public class ExceptionMiddleware(RequestDelegate next, ILogger<ExceptionMiddleware> logger, IServiceScopeFactory scopeFactory)
{
    private readonly RequestDelegate _next = next;
    private readonly ILogger<ExceptionMiddleware> _logger = logger;
    private readonly IServiceScopeFactory _scopeFactory = scopeFactory;

    public async Task InvokeAsync(HttpContext context)
    {
        var traceId = context.TraceIdentifier;
        context.Response.Headers["X-Request-Id"] = traceId;

        using var scope = _logger.BeginScope(new Dictionary<string, object> { ["TraceId"] = traceId });
        try
        {
            await _next(context);
        }
        catch (Exception ex)
        {
            var isBusiness = ErrorText.IsBusiness(ex) || ex is ConcurrentOperationException;
            if (isBusiness) _logger.LogInformation("请求 {Method} {Path} 业务校验未通过：{Message}", context.Request.Method, context.Request.Path, ex.Message);
            else _logger.LogError(ex, "请求 {Method} {Path} 处理失败（{ExType}，TraceId={TraceId}）", context.Request.Method, context.Request.Path, ex.GetType().Name, traceId);

            if (!isBusiness && !AuditModules.IsWriteMethod(context.Request.Method))
                await WriteFaultLogAsync(context, ex, traceId);

            var safeMessage = ErrorText.Safe(ex);

            var status = ErrorText.IsHandled(ex) ? (int)HttpStatusCode.BadRequest : (int)HttpStatusCode.InternalServerError;

            context.Response.ContentType = "application/json; charset=utf-8";
            context.Response.StatusCode = status;
            await context.Response.WriteAsync(JsonSerializer.Serialize(new
            {
                code = status,
                message = safeMessage,
                success = false,
                traceId
            }), context.RequestAborted);
        }
    }

    private async Task WriteFaultLogAsync(HttpContext context, Exception ex, string traceId)
    {
        try
        {
            var module = AuditModules.ResolveFromPath(context.Request.Path);
            var rawId = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            int? userId = int.TryParse(rawId, out var id) ? id : null;

            var suffix = $"（{ex.GetType().Name}，TraceId={traceId}）";
            var head = $"{module}接口异常：{context.Request.Method} {context.Request.Path}";
            var maxHead = Math.Max(0, 200 - suffix.Length);
            if (head.Length > maxHead) head = head[..maxHead];
            var content = head + suffix;

            using var scope = _scopeFactory.CreateScope();
            var logs = scope.ServiceProvider.GetRequiredService<LogService>();
            await logs.WriteLog(userId, content, module, "失败");
        }
        catch (Exception logEx)
        {
            _logger.LogWarning(logEx, "系统故障日志落库失败（不影响主流程）");
        }
    }
}
