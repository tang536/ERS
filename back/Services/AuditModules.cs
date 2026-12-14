namespace ERental.Services;

internal static class AuditModules
{
    private static readonly HashSet<string> WriteMethods = new(StringComparer.OrdinalIgnoreCase) { "POST", "PUT", "DELETE", "PATCH" };

    private static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
    {
        ["AiImage"] = "AI 生图",
        ["Auth"] = "用户登录",
        ["Check"] = "车辆盘点",
        ["Config"] = "系统配置",
        ["Customer"] = "客户管理",
        ["Log"] = "日志管理",
        ["Maintenance"] = "维保管理",
        ["Member"] = "会员管理",
        ["Order"] = "订单管理",
        ["Payment"] = "支付管理",
        ["Print"] = "打印导出",
        ["Renewal"] = "续租管理",
        ["Report"] = "统计报表",
        ["Settlement"] = "结算管理",
        ["User"] = "用户管理",
        ["Vehicle"] = "车辆管理"
    };

    public static bool IsWriteMethod(string method) => WriteMethods.Contains(method);

    public static string Resolve(string? controller) => string.IsNullOrEmpty(controller) ? "系统" : Names.GetValueOrDefault(controller, controller);

    private static string? ControllerOf(PathString path)
    {
        var seg = path.Value?.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return seg is { Length: >= 2 } && seg[0].Equals("api", StringComparison.OrdinalIgnoreCase) ? seg[1] : null;
    }

    public static string ResolveFromPath(PathString path) => Resolve(ControllerOf(path));
}
