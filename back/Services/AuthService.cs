using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using ERental.Authorization;
using ERental.Data;
using ERental.DTOs;
using ERental.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace ERental.Services;

public class AuthService(AppDbContext db, IConfiguration config, SessionRegistry sessions, LoginIpGuard ipGuard, IHttpContextAccessor http, SliderCaptchaService? sliderCaptcha = null, OpsExtService? ops = null)
{
    private const string UserTypeCustomer = "customer";

    private const string MsgAccountNotFound = "账号不存在";

    private readonly AppDbContext _db = db;
    private readonly IConfiguration _config = config;
    private readonly SessionRegistry _sessions = sessions;
    private readonly LoginIpGuard _ipGuard = ipGuard;
    private readonly IHttpContextAccessor _http = http;

    private readonly SliderCaptchaService? _sliderCaptcha = sliderCaptcha;

    private const string RoleAdmin = "管理员";
    private const string RoleReception = "前台";
    private const string RoleFinance = "财务";
    public const string RoleCustomer = "顾客";

    private static readonly string DummyPasswordHash = BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString("N"), workFactor: 11);

    private const string TokenTypeAccess = "access";

    public const string TokenTypeRefresh = "refresh";

    public const string TokenTypeClaim = "token_type";

    public async Task<LoginResponseDto> StaffLogin(StaffLoginDto dto, string? clientIp = null)
    {
        var ip = string.IsNullOrWhiteSpace(clientIp) ? "unknown" : clientIp;

        VerifySliderTicket(dto.SliderTicket, ip);

        var (maxFail, lockMinutes) = await LoadLoginGuardAsync();

        if (_ipGuard.IsLocked(ip, out var lockTo)) throw new BusinessException($"当前网络登录失败次数过多，已被暂时封锁，请于 {lockTo:HH:mm} 后重试");

        var candidates = await _db.SystemUsers.Include(u => u.Role).Where(u => u.LoginAccount == dto.LoginAccount).ToListAsync();
        var user = candidates.FirstOrDefault(u => string.Equals(u.LoginAccount, dto.LoginAccount, StringComparison.Ordinal));
        if (user == null)
        {
            _ = BCrypt.Net.BCrypt.Verify(dto.Password, DummyPasswordHash);

            var notFoundLocked = _ipGuard.RegisterFailure(ip, maxFail, lockMinutes, out _);
            await WriteLog(null, $"登录失败：账号不存在（{dto.LoginAccount}，IP {ip}）", "用户登录", "失败");
            if (notFoundLocked) throw new BusinessException($"账号或密码错误，当前网络已被封锁{lockMinutes}分钟，请稍后再试");
            throw new BusinessException($"账号或密码错误，当前网络还剩 {_ipGuard.Remaining(ip, maxFail)} 次机会");
        }

        if (!BCrypt.Net.BCrypt.Verify(dto.Password, user.LoginPwd))
        {
            user.RecordLoginFailure();
            await _db.SaveChangesAsync();

            var locked = _ipGuard.RegisterFailure(ip, maxFail, lockMinutes, out _);
            if (locked)
            {
                await WriteLog(user.UserId, $"登录失败次数过多，IP {ip} 已被封锁{lockMinutes}分钟（账号 {user.LoginAccount}）", "用户登录", "失败");
                throw new BusinessException($"账号或密码错误，当前网络已被封锁{lockMinutes}分钟，请稍后再试");
            }
            var left = _ipGuard.Remaining(ip, maxFail);
            await WriteLog(user.UserId,
                $"登录失败：密码错误，当前网络还剩 {left} 次机会（{user.LoginAccount}，IP {ip}）", "用户登录", "失败");
            throw new BusinessException($"账号或密码错误，当前网络还剩 {left} 次机会");
        }

        if (user.UserStatus == 0)
        {
            await WriteLog(user.UserId, $"登录失败：账号已被禁用（{user.LoginAccount}）", "用户登录", "失败");
            throw new BusinessException("账号已被禁用，请联系管理员");
        }
        if (user.LockUntil.HasValue && user.LockUntil > AppClock.Now) throw new BusinessException($"账号已锁定，请于 {user.LockUntil:HH:mm} 后重试");
        if (user.MustChangePassword && user.PwdResetExpire.HasValue && user.PwdResetExpire < AppClock.Now)
            throw new BusinessException("临时密码已过期，请联系管理员重新生成");

        var actualRole = user.Role?.RoleName ?? RoleReception;
        var expectedRole = MapRoleType(dto.RoleType);
        if (expectedRole != null && actualRole != expectedRole)
        {
            await WriteLog(user.UserId, $"登录失败：角色不匹配（账号 {user.LoginAccount} 实际为「{actualRole}」，却在「{expectedRole}」入口登录）", "用户登录", "失败");
            throw new BusinessException($"该账号是「{actualRole}」账号，请在对应的登录入口登录");
        }

        user.RecordLoginSuccess();
        await _db.SaveChangesAsync();
        _ipGuard.Reset(ip);
        await WriteLog(user.UserId, $"登录成功（{user.LoginAccount}，IP {ip}）", "用户登录", "成功");

        var roleName = user.Role?.RoleName ?? RoleReception;
        var refreshJti = Guid.NewGuid().ToString("N");
        var sid = await _sessions.IssueAsync(user.UserType, user.UserId, refreshJti);
        var token = GenerateJwt(user.UserId, user.LoginAccount, user.UserType, roleName, sid, mustChangePassword: user.MustChangePassword);
        return new LoginResponseDto
        {
            Token = token,
            LoginAccount = user.LoginAccount,
            RefreshToken = GenerateJwt(user.UserId, user.LoginAccount, user.UserType, roleName, sid, TokenTypeRefresh, RefreshLifetime(), refreshJti, user.MustChangePassword),
            UserType = user.UserType,
            RoleName = roleName,
            PermissionCodes = await LoadPermissionCodesAsync(user.Role),
            UserName = user.UserName ?? user.LoginAccount,
            UserId = user.UserId,
            AvatarUrl = user.AvatarUrl,
            ProfileCompleted = true,
            MustChangePassword = user.MustChangePassword,
            PasswordResetExpire = user.PwdResetExpire
        };
    }

    private async Task<(int MaxFail, int LockMinutes)> LoadLoginGuardAsync()
    {
        var configs = await _db.SystemConfigs.ToListAsync();
        return (ConfigValue.Int(configs, "max_login_fail", 5), ConfigValue.Int(configs, "lock_minutes", 10));
    }

    private static string? MapRoleType(string? roleType) => roleType?.Trim().ToLowerInvariant() switch
    {
        "admin" => RoleAdmin,
        "reception" => RoleReception,
        "finance" => RoleFinance,
        _ => null
    };

    private async Task<IReadOnlyList<string>> LoadPermissionCodesAsync(Role? role)
    {
        if (role is null) return [];
        var permissions = await _db.Permissions.AsNoTracking().ToListAsync();
        RolePermissionMap.Link(role, permissions);
        return role.Permissions
            .Select(p => p.PermissionCode)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c!)
            .ToList();
    }

    public async Task<LoginResponseDto> CustomerLogin(CustomerLoginDto dto, string? clientIp = null)
    {
        var ip = string.IsNullOrWhiteSpace(clientIp) ? "unknown" : clientIp;

        VerifySliderTicket(dto.SliderTicket, ip);
        if (string.IsNullOrWhiteSpace(dto.Account)) throw new BusinessException("请输入用户名");

        var account = dto.Account.Trim();

        var guardKey = $"customer|{account.ToLowerInvariant()}|{ip}";
        var (maxFail, lockMinutes) = await LoadLoginGuardAsync();
        if (_ipGuard.IsLocked(guardKey, out var lockTo))
            throw new BusinessException($"该账号在当前网络登录失败次数过多，请于 {lockTo:HH:mm} 后重试");

        var cCandidates = await _db.Customers.Where(c => c.LoginAccount == account).ToListAsync();
        var customer = cCandidates.FirstOrDefault(c => string.Equals(c.LoginAccount, account, StringComparison.Ordinal));
        if (customer == null)
        {
            _ = BCrypt.Net.BCrypt.Verify(dto.Password, DummyPasswordHash);
            var locked = _ipGuard.RegisterFailure(guardKey, maxFail, lockMinutes, out _);
            await WriteLog(null, $"顾客登录失败：用户名未注册（{account}，IP {ip}）", "用户登录", "失败");
            if (locked) throw new BusinessException($"用户名或密码错误，当前网络已被封锁{lockMinutes}分钟，请稍后再试");
            throw new BusinessException($"用户名或密码错误，当前网络还剩 {_ipGuard.Remaining(guardKey, maxFail)} 次机会");
        }
        if (customer.AccountStatus == "已注销") throw new BusinessException("该账号已注销，如需继续租车请重新注册或联系门店");
        if (string.IsNullOrEmpty(customer.LoginPassword) || !BCrypt.Net.BCrypt.Verify(dto.Password, customer.LoginPassword))
        {
            var locked = _ipGuard.RegisterFailure(guardKey, maxFail, lockMinutes, out _);
            if (locked)
            {
                await WriteLog(null, $"顾客登录失败次数过多，IP {ip} 已对该账号封锁{lockMinutes}分钟（{account}）", "用户登录", "失败");
                throw new BusinessException($"用户名或密码错误，当前网络已被封锁{lockMinutes}分钟，请稍后再试");
            }
            var left = _ipGuard.Remaining(guardKey, maxFail);
            await WriteLog(null, $"顾客登录失败：密码错误，当前网络还剩 {left} 次机会（{account}，IP {ip}）", "用户登录", "失败");
            throw new BusinessException($"用户名或密码错误，当前网络还剩 {left} 次机会");
        }
        _ipGuard.Reset(guardKey);
        await WriteLog(null, $"顾客登录成功（{account}，IP {ip}）", "用户登录", "成功");

        var refreshJti = Guid.NewGuid().ToString("N");
        var sid = await _sessions.IssueAsync(UserTypeCustomer, customer.CustomerId, refreshJti);
        var token = GenerateJwt(customer.CustomerId, customer.LoginAccount ?? account, UserTypeCustomer, RoleCustomer, sid);
        return new LoginResponseDto
        {
            Token = token,
            LoginAccount = customer.LoginAccount ?? account,
            RefreshToken = GenerateJwt(customer.CustomerId, customer.LoginAccount ?? account, UserTypeCustomer, RoleCustomer, sid, TokenTypeRefresh, RefreshLifetime(), refreshJti),
            UserType = UserTypeCustomer,
            RoleName = RoleCustomer,
            MemberLevel = customer.MemberLevel,
            UserName = customer.FullName,
            UserId = customer.CustomerId,
            AvatarUrl = customer.AvatarUrl,
            ProfileCompleted = customer.ProfileCompleted
        };
    }

    public async Task<Customer> CustomerRegister(CustomerRegisterDto dto)
    {
        var account = dto.LoginAccount.Trim();
        if (!Validators.IsLoginAccount(account)) throw new BusinessException("用户名需为 3-20 位字母、数字、下划线或中文");
        if (!Validators.IsStrongPassword(dto.Password)) throw new BusinessException(Validators.PasswordRuleHint);

        if (await _db.Customers.AnyAsync(c => c.LoginAccount == account)) throw new BusinessException("该用户名已被注册");

        var customer = Customer.Register(account, null, BCrypt.Net.BCrypt.HashPassword(dto.Password));
        _db.Customers.Add(customer);
        await _db.SaveChangesAsync();
        if (ops is not null && !string.IsNullOrWhiteSpace(dto.ReferralCode))
        {
            try { await ops.BindReferralAsync(customer.CustomerId, dto.ReferralCode); }
            catch {  }
        }
        await WriteLog(null, $"顾客注册成功（{account}，顾客ID {customer.CustomerId}）", "用户登录", "成功", customer.CustomerId);
        return customer;
    }

    public async Task<Customer> UpdateCustomerProfile(int customerId, CustomerProfileDto dto)
    {
        var customer = await _db.Customers.FindAsync(customerId) ?? throw new BusinessException("客户不存在");
        if (!string.IsNullOrWhiteSpace(dto.IdCard))
        {
            var idCard = dto.IdCard.Trim();
            if (!Validators.IsIdCard(idCard)) throw new BusinessException("身份证号格式不正确");
            if (await _db.Customers.AnyAsync(c => c.IdCard == idCard && c.CustomerId != customerId)) throw new BusinessException("该身份证号已被其他账号使用");
        }
        if (!string.IsNullOrWhiteSpace(dto.ContactPhone) && !Validators.IsPhone(dto.ContactPhone.Trim())) throw new BusinessException("手机号格式不正确");

        customer.UpdateProfile(dto.FullName, dto.IdCard, dto.ContactPhone);
        customer.BumpVersion();
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessException("您的资料刚被门店工作人员更新，请刷新后重试");
        }
        customer.SetMemberDiscount(await MemberDiscountLookup.OfLevelAsync(_db, customer.MemberLevel));
        return customer;
    }

    public async Task ChangeStaffPassword(int userId, ChangePasswordDto dto)
    {
        var oldPwd = dto.OldPassword;
        var newPwd = dto.NewPassword;
        if (string.IsNullOrEmpty(oldPwd)) throw new BusinessException("请输入原密码");
        if (string.IsNullOrEmpty(newPwd)) throw new BusinessException("请输入新密码");

        var user = await _db.SystemUsers.FindAsync(userId) ?? throw new BusinessException(MsgAccountNotFound);
        if (user.UserStatus == 0) throw new BusinessException("账号已停用");
        if (!BCrypt.Net.BCrypt.Verify(oldPwd, user.LoginPwd))
        {
            await WriteLog(user.UserId, $"员工修改密码失败：原密码错误（{user.LoginAccount}）", "用户登录", "失败");
            throw new BusinessException("原密码不正确");
        }
        if (!Validators.IsStrongPassword(newPwd)) throw new BusinessException(Validators.PasswordRuleHint);
        if (BCrypt.Net.BCrypt.Verify(newPwd, user.LoginPwd)) throw new BusinessException("新密码不能与原密码相同");

        user.CompletePasswordChange(BCrypt.Net.BCrypt.HashPassword(newPwd));
        await _db.SaveChangesAsync();
        await WriteLog(user.UserId, $"员工修改登录密码成功（{user.LoginAccount}）", "用户登录", "成功");
        await _sessions.RevokeAllAsync(user.UserType, userId, "密码已修改，请用新密码重新登录");
    }

    public async Task ChangeCustomerPassword(int customerId, ChangePasswordDto dto)
    {
        var oldPwd = dto.OldPassword;
        var newPwd = dto.NewPassword;
        if (string.IsNullOrEmpty(oldPwd)) throw new BusinessException("请输入原密码");
        if (string.IsNullOrEmpty(newPwd)) throw new BusinessException("请输入新密码");

        var customer = await _db.Customers.FindAsync(customerId) ?? throw new BusinessException(MsgAccountNotFound);
        if (customer.AccountStatus == "已注销") throw new BusinessException("该账号已注销");
        if (string.IsNullOrEmpty(customer.LoginPassword) || !BCrypt.Net.BCrypt.Verify(oldPwd, customer.LoginPassword))
        {
            await WriteLog(null, $"顾客修改密码失败：原密码错误（{customer.LoginAccount}）", "用户登录", "失败");
            throw new BusinessException("原密码不正确");
        }
        if (!Validators.IsStrongPassword(newPwd)) throw new BusinessException(Validators.PasswordRuleHint);
        if (BCrypt.Net.BCrypt.Verify(newPwd, customer.LoginPassword)) throw new BusinessException("新密码不能与原密码相同");

        customer.SetPasswordHash(BCrypt.Net.BCrypt.HashPassword(newPwd));
        customer.BumpVersion();
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessException("该账号档案刚被工作人员操作，请刷新后重试");
        }
        await WriteLog(null, $"顾客修改登录密码成功（{customer.LoginAccount}）", "用户登录", "成功");
        await _sessions.RevokeAllAsync(UserTypeCustomer, customerId, "密码已修改，请用新密码重新登录");
    }

    public async Task Deactivate(int userId, string userType, string password)
    {
        if (string.IsNullOrWhiteSpace(password)) throw new BusinessException("请输入当前账号密码以确认注销");

        if (userType == UserTypeCustomer)
        {
            await DeactivateCustomerAsync(userId, password);
            return;
        }

        await DeactivateStaffAsync(userId, password);
    }

    private async Task DeactivateCustomerAsync(int userId, string password)
    {
        var customer = await _db.Customers.FindAsync(userId) ?? throw new BusinessException(MsgAccountNotFound);
        if (customer.AccountStatus == "已注销") throw new BusinessException("该账号已注销");
        EnsurePasswordMatches(customer.LoginPassword, password);

        await EnsureNoUnfinishedOrdersAsync(userId);

        var oldAccount = customer.LoginAccount ?? customer.FullName;
        customer.DeactivateAccount();
        customer.BumpVersion();
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessException("该账号档案刚被工作人员操作，请刷新后重试");
        }
        await WriteLog(null, $"顾客自助注销账号：{oldAccount}（身份信息已匿名化释放）", "系统管理", "成功");
        await _sessions.RevokeAllAsync(UserTypeCustomer, userId, "账号已注销，登录状态已失效");
    }

    private async Task DeactivateStaffAsync(int userId, string password)
    {
        var user = await _db.SystemUsers.Include(u => u.Role).FirstOrDefaultAsync(u => u.UserId == userId) ?? throw new BusinessException(MsgAccountNotFound);
        if (user.Role?.RoleName != RoleAdmin) throw new BusinessException("自助注销仅对「管理员」与「顾客」开放，前台/财务账号请联系管理员处理");
        if (user.UserStatus == 0) throw new BusinessException("账号已处于停用状态");
        if (!BCrypt.Net.BCrypt.Verify(password, user.LoginPwd)) throw new BusinessException("密码错误，无法注销");

        await EnsureNotLastAdminAsync();

        user.Deactivate();
        await _db.SaveChangesAsync();
        await WriteLog(user.UserId, $"管理员自助注销账号：{user.LoginAccount}", "系统管理", "成功");
        await _sessions.RevokeAllAsync(user.UserType, user.UserId, "账号已停用，登录状态已失效");
    }

    private static void EnsurePasswordMatches(string? passwordHash, string password)
    {
        if (string.IsNullOrEmpty(passwordHash) || !BCrypt.Net.BCrypt.Verify(password, passwordHash))
            throw new BusinessException("密码错误，无法注销");
    }

    private async Task EnsureNoUnfinishedOrdersAsync(int customerId)
    {
        var unfinished = await _db.RentalOrders
            .Where(o => o.CustomerId == customerId && o.OrderStatus != "已完成" && o.OrderStatus != "已完结" && o.OrderStatus != "已取消")
            .Select(o => o.OrderNo)
            .ToListAsync();
        if (unfinished.Count > 0)
            throw new BusinessException($"您还有 {unfinished.Count} 笔未完结订单（{string.Join("、", unfinished.Take(3))}），请先完成归还结算再注销");
    }

    private async Task EnsureNotLastAdminAsync()
    {
        var adminCount = await _db.SystemUsers.CountAsync(u => u.UserStatus != 0 && u.Role!.RoleName == RoleAdmin);
        if (adminCount <= 1) throw new BusinessException("当前账号是系统中最后一名管理员，注销后将无人可管理系统，请先新增其他管理员");
    }

    public async Task VerifyStaffPassword(int userId, string? password)
    {
        if (string.IsNullOrWhiteSpace(password)) throw new BusinessException("请输入当前管理员的登录密码以确认本次操作");
        var user = await _db.SystemUsers.FirstOrDefaultAsync(u => u.UserId == userId) ?? throw new BusinessException(MsgAccountNotFound);
        if (string.IsNullOrEmpty(user.LoginPwd) || !BCrypt.Net.BCrypt.Verify(password, user.LoginPwd))
        {
            await WriteLog(userId, $"关键操作二次校验失败：密码错误（{user.LoginAccount}）", "车辆管理", "失败");
            throw new BusinessException("密码不正确，无法执行该操作");
        }
    }

    public async Task Logout(string userType, int userId, string? sessionToken) => await _sessions.RevokeAsync(userType, userId, sessionToken);

    private async Task WriteLog(int? userId, string content, string module, string result, int? customerId = null)
    {
        _db.SystemLogs.Add(SystemLog.Create(userId, customerId, content, module, result, ResolveClientIp()));
        await _db.SaveChangesAsync();
    }

    private string? ResolveClientIp() => ClientIp.Resolve(_http.HttpContext);

    private string GenerateJwt(int userId, string account, string userType, string role, string sessionToken, string tokenType = TokenTypeAccess, TimeSpan? lifetime = null, string? refreshJti = null, bool mustChangePassword = false)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_config["Jwt:Key"]!));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        List<Claim> claims =
        [
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new(ClaimTypes.Name, account),
            new("user_type", userType),
            new(ClaimTypes.Role, role),
            new(Middleware.SingleSessionMiddleware.SessionClaim, sessionToken),
            new(TokenTypeClaim, tokenType)
        ];
        if (!string.IsNullOrEmpty(refreshJti)) claims.Add(new(JwtRegisteredClaimNames.Jti, refreshJti));
        if (mustChangePassword) claims.Add(new("must_change", "1"));

        var token = new JwtSecurityToken(
            issuer: _config["Jwt:Issuer"],
            audience: _config["Jwt:Audience"],
            claims: claims,
            expires: AppClock.Now.Add(lifetime ?? AccessLifetime()),
            signingCredentials: creds
        );
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public const int AccessTokenMinutes = 120;

    public const int RefreshTokenDays = 7;

    private TimeSpan AccessLifetime() => TimeSpan.FromMinutes(ReadLifetime("Jwt:ExpireMinutes", AccessTokenMinutes));

    private TimeSpan RefreshLifetime() => TimeSpan.FromDays(ReadLifetime("Jwt:RefreshExpireDays", 7));

    private double ReadLifetime(string key, double fallback) =>
        double.TryParse(_config[key], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : fallback;

    public async Task<LoginResponseDto> RefreshAsync(string refreshToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken)) throw new BusinessException("登录状态已失效，请重新登录");

        var principal = ValidateRefreshToken(refreshToken);
        var rawId = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        var account = principal.FindFirst(ClaimTypes.Name)?.Value ?? string.Empty;
        var userType = principal.FindFirst("user_type")?.Value ?? "staff";
        var sid = principal.FindFirst(Middleware.SingleSessionMiddleware.SessionClaim)?.Value;
        var refreshJti = principal.FindFirst(JwtRegisteredClaimNames.Jti)?.Value;

        if (!int.TryParse(rawId, out var userId) || string.IsNullOrEmpty(sid)) throw new BusinessException("登录状态已失效，请重新登录");
        if (string.IsNullOrEmpty(refreshJti)) throw new BusinessException("登录状态已失效，请重新登录");

        var (sessionOk, revokedReason) = await _sessions.CheckRefreshAsync(userType, userId, sid, refreshJti);
        if (!sessionOk) throw new BusinessException(revokedReason ?? "该账号已在其他设备登录，当前登录已被下线");

        var newJti = Guid.NewGuid().ToString("N");
        await _sessions.RotateRefreshAsync(userType, userId, sid, refreshJti, newJti);

        if (userType == UserTypeCustomer)
        {
            var customer = await _db.Customers.FirstOrDefaultAsync(c => c.CustomerId == userId) ?? throw new BusinessException("账号不存在，请重新登录");
            if (customer.AccountStatus == "已注销") throw new BusinessException("该账号已注销，请重新登录");

            return new LoginResponseDto
            {
                Token = GenerateJwt(userId, customer.LoginAccount ?? account, UserTypeCustomer, RoleCustomer, sid),
                RefreshToken = GenerateJwt(userId, customer.LoginAccount ?? account, UserTypeCustomer, RoleCustomer, sid, TokenTypeRefresh, RefreshLifetime(), newJti),
                UserType = UserTypeCustomer,
                RoleName = RoleCustomer,
                LoginAccount = customer.LoginAccount ?? account,
                UserName = string.IsNullOrEmpty(customer.FullName) ? account : customer.FullName,
                UserId = userId,
                AvatarUrl = customer.AvatarUrl,
                MemberLevel = customer.MemberLevel,
                ProfileCompleted = customer.ProfileCompleted
            };
        }

        var user = await _db.SystemUsers.Include(u => u.Role).FirstOrDefaultAsync(u => u.UserId == userId) ?? throw new BusinessException("账号不存在，请重新登录");
        if (user.UserStatus != 1) throw new BusinessException("该账号已被停用，请重新登录");

        var roleName = user.Role?.RoleName ?? RoleReception;
        return new LoginResponseDto
        {
            Token = GenerateJwt(userId, user.LoginAccount, user.UserType, roleName, sid, mustChangePassword: user.MustChangePassword),
            RefreshToken = GenerateJwt(userId, user.LoginAccount, user.UserType, roleName, sid, TokenTypeRefresh, RefreshLifetime(), newJti, user.MustChangePassword),
            UserType = user.UserType,
            RoleName = roleName,
            LoginAccount = user.LoginAccount,
            PermissionCodes = await LoadPermissionCodesAsync(user.Role),
            UserName = user.UserName ?? user.LoginAccount,
            UserId = userId,
            AvatarUrl = user.AvatarUrl,
            ProfileCompleted = true,
            MustChangePassword = user.MustChangePassword,
            PasswordResetExpire = user.PwdResetExpire
        };
    }

    private ClaimsPrincipal ValidateRefreshToken(string refreshToken)
    {
        var handler = new JwtSecurityTokenHandler();
        if (!handler.CanReadToken(refreshToken)) throw new BusinessException("登录状态已失效，请重新登录");

        var validation = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = _config["Jwt:Issuer"],
            ValidAudience = _config["Jwt:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_config["Jwt:Key"]!))
        };

        ClaimsPrincipal principal;
        try
        {
            principal = handler.ValidateToken(refreshToken, validation, out _);
        }
        catch (Exception ex) when (ex is SecurityTokenException or ArgumentException)
        {
            throw new BusinessException("登录状态已失效，请重新登录");
        }

        return principal.FindFirst(TokenTypeClaim)?.Value == TokenTypeRefresh
            ? principal
            : throw new BusinessException("该令牌不能用于续期，请重新登录");
    }

    private void VerifySliderTicket(string? ticket, string ip)
    {
        if (_sliderCaptcha is null) return;
        if (string.IsNullOrWhiteSpace(ticket))
            throw new BusinessException("请先完成滑动验证");
        if (!_sliderCaptcha.ConsumeTicket(ticket, ip))
            throw new BusinessException("滑动验证已失效，请重新验证");
    }
}
