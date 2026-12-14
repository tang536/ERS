using ERental.Models;

namespace ERental.Authorization;

public static class RolePermissionMap
{
    public static readonly IReadOnlyDictionary<string, string[]> Grants =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            [RoleNames.Admin] = new[]
            {
                "dashboard:view", "order:view", "order:create", "order:cancel", "order:renew",
                "settle:create", "payment:refund", "customer:manage", "vehicle:manage", "vehicle:status",
                "check:manage", "vehicle:scrap", "maintenance:report", "maintenance:handle",
                "report:view", "report:export", "user:manage", "config:manage", "log:view", "account:deactivate"
            },
            [RoleNames.Reception] = new[]
            {
                "dashboard:view", "order:view", "order:create", "order:cancel", "order:renew",
                "settle:create", "customer:manage", "vehicle:status", "maintenance:report"
            },
            [RoleNames.Finance] = new[]
            {
                "dashboard:view", "payment:refund", "report:view", "report:export"
            },
        };

    public static IReadOnlyList<string> CodesOf(string? roleName) =>
        roleName is not null && Grants.TryGetValue(roleName, out var codes) ? codes : [];

    public static bool Has(string? roleName, string permissionCode) =>
        CodesOf(roleName).Contains(permissionCode, StringComparer.OrdinalIgnoreCase);

    public static void Link(Role role, IEnumerable<Permission> permissions)
    {
        var byCode = permissions
            .Where(p => !string.IsNullOrWhiteSpace(p.PermissionCode))
            .GroupBy(p => p.PermissionCode!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var granted = new List<Permission>();
        foreach (var code in CodesOf(role.RoleName))
        {
            if (!byCode.TryGetValue(code, out var permission)) continue;
            granted.Add(permission);
        }
        role.ReplacePermissions(granted);
        foreach (var permission in granted) permission.LinkRole(role);
    }
}
