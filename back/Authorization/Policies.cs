using Microsoft.AspNetCore.Authorization;

namespace ERental.Authorization;

public static class RoleNames
{
    public const string Admin = "管理员";
    public const string Reception = "前台";
    public const string Finance = "财务";
    public const string Customer = "顾客";
}

public static class Policies
{
    public const string AdminOnly = "AdminOnly";

    public const string AdminOrReception = "AdminOrReception";

    public const string ReportRead = "ReportRead";

    public const string SettleRead = "SettleRead";

    public const string AnyStaff = "AnyStaff";

    public const string AdminOrCustomer = "AdminOrCustomer";

    public const string ReceptionOnly = "ReceptionOnly";

    public const string OrderRead = "OrderRead";

    public const string ReceptionOrFinance = "ReceptionOrFinance";

    public const string FinanceOnly = "FinanceOnly";

    public const string CustomerOnly = "CustomerOnly";

    public const string AdminOrReceptionOrCustomer = "AdminOrReceptionOrCustomer";

    public const string AnyRole = "AnyRole";

    public const string AnyAuthenticated = "AnyAuthenticated";
}

public static class AuthorizationSetup
{
    public static void Configure(AuthorizationOptions options)
    {
        options.AddPolicy(Policies.AdminOnly, p => p.RequireRole(RoleNames.Admin));
        options.AddPolicy(Policies.AdminOrReception, p => p.RequireRole(RoleNames.Admin, RoleNames.Reception));
        options.AddPolicy(Policies.ReportRead, p => p.RequireRole(RoleNames.Admin, RoleNames.Finance));
        options.AddPolicy(Policies.SettleRead, p => p.RequireRole(RoleNames.Admin, RoleNames.Reception, RoleNames.Finance));
        options.AddPolicy(Policies.AnyStaff, p => p.RequireRole(RoleNames.Admin, RoleNames.Reception, RoleNames.Finance));
        options.AddPolicy(Policies.AdminOrCustomer, p => p.RequireRole(RoleNames.Admin, RoleNames.Customer));
        options.AddPolicy(Policies.ReceptionOnly, p => p.RequireRole(RoleNames.Reception));
        options.AddPolicy(Policies.OrderRead, p => p.RequireRole(RoleNames.Admin, RoleNames.Reception, RoleNames.Finance, RoleNames.Customer));
        options.AddPolicy(Policies.ReceptionOrFinance, p => p.RequireRole(RoleNames.Reception, RoleNames.Finance));
        options.AddPolicy(Policies.FinanceOnly, p => p.RequireRole(RoleNames.Admin, RoleNames.Finance));
        options.AddPolicy(Policies.CustomerOnly, p => p.RequireRole(RoleNames.Customer));
        options.AddPolicy(Policies.AdminOrReceptionOrCustomer, p => p.RequireRole(RoleNames.Admin, RoleNames.Reception, RoleNames.Customer));
        options.AddPolicy(Policies.AnyRole, p => p.RequireRole(RoleNames.Admin, RoleNames.Reception, RoleNames.Finance, RoleNames.Customer));
        options.AddPolicy(Policies.AnyAuthenticated, p => p.RequireAuthenticatedUser());
    }
}
