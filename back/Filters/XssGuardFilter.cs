using ERental.Services;
using Microsoft.AspNetCore.Mvc.Filters;

namespace ERental.Filters;

public sealed class XssGuardFilter(ILogger<XssGuardFilter> logger) : IActionFilter
{
    private readonly ILogger<XssGuardFilter> _logger = logger;

    public void OnActionExecuting(ActionExecutingContext context)
    {
        var changed = 0;
        foreach (var key in context.ActionArguments.Keys.ToList())
        {
            var arg = context.ActionArguments[key];

            if (arg is string raw)
            {
                var cleaned = InputSanitizer.Clean(raw);
                if (!ReferenceEquals(cleaned, raw))
                {
                    context.ActionArguments[key] = cleaned;
                    changed++;
                }
                continue;
            }

            changed += InputSanitizer.SanitizeObject(arg);
        }

        if (changed > 0)
        {
            _logger.LogWarning("入参含 HTML 标签或脚本伪协议，已剥离 {Count} 处：{Method} {Path}", changed, context.HttpContext.Request.Method, context.HttpContext.Request.Path);
        }
    }

    public void OnActionExecuted(ActionExecutedContext context) { }
}
