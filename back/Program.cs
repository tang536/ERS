// 后端启动入口：按顺序装配 DI、认证授权、限流、静态资源与中间件；
// 启动阶段还会建库、升级 schema、安装数据库对象并注册后台任务。
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.RateLimiting;
using ERental.Authorization;
using ERental.Data;
using ERental.Filters;
using ERental.Services;
using ERental.Middleware;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.IdentityModel.Tokens;

PrepareUploadDirectories();

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHttpContextAccessor();

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

var erentalDb = ResolveConnectionString(builder.Configuration);
builder.Services.AddDbContext<AppDbContext>(options => options
    .UseMySQL(erentalDb)
    .AddInterceptors(new MySqlSessionTimeZoneInterceptor()));

var jwtKey = SigningKeyProvider.Resolve(builder.Configuration, builder.Environment, out var jwtKeySource);
builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:Key"] = jwtKey });
EnsureJwtKeyUsable(jwtKey);
ConfigureJwtAuthentication(builder.Services, builder.Configuration, jwtKey);

builder.Services.AddAuthorization(AuthorizationSetup.Configure);

builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, JsonAuthorizationResultHandler>();
ConfigureControllers(builder.Services);
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var corsPolicyName = ConfigureCors(builder.Services, builder.Configuration);

ConfigureForwardedHeaders(builder.Services);

ConfigureRateLimiter(builder.Services);

ConfigureHttpClients(builder.Services);

RegisterBusinessServices(builder.Services, builder.Configuration);

RegisterLanAndAiServices(builder.Services, builder.Configuration);

RegisterHostedServices(builder.Services);

var app = builder.Build();

ReportSigningKeySource(app.Logger, jwtKeySource);

RunStartupTasks(app);

ConfigurePipeline(app, corsPolicyName);

Console.WriteLine("===== 途电驿站启动成功 =====");

PrintLanEndpoints(builder.Configuration);

await app.RunAsync();

static void PrepareUploadDirectories()
{
    foreach (var sub in new[] { "maintenance", "vehicle", "handover", "contract", "avatars", "ai", "coupon", "addon" })
    {
        Directory.CreateDirectory(Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads", sub));
    }
}

static string ResolveConnectionString(IConfiguration configuration)
{
    var connectionString = configuration.GetConnectionString("DefaultConnection");
    if (string.IsNullOrWhiteSpace(connectionString))
        throw new InvalidOperationException(
            "缺少数据库连接串 ConnectionStrings:DefaultConnection。" +
            "本地开发请写在 appsettings.Development.json；生产用环境变量 ConnectionStrings__DefaultConnection 注入。");
    return connectionString;
}

static void EnsureJwtKeyUsable(string? jwtKey)
{
    if (string.IsNullOrWhiteSpace(jwtKey) || jwtKey.Length < SigningKeyProvider.MinLength)
        throw new InvalidOperationException(
            "Jwt:Key 缺失或短于 32 字符。本地开发留空即可（会自动生成 App_Data/signing.key）；" +
            "生产用环境变量 Jwt__Key 注入。");
}

static void ConfigureJwtAuthentication(IServiceCollection services, IConfiguration configuration, string jwtKey)
{
    services.AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
    })
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = configuration["Jwt:Issuer"],
            ValidAudience = configuration["Jwt:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey))
        };
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = ctx =>
            {
                var authorization = ctx.Request.Headers.Authorization.ToString();
                if (string.IsNullOrWhiteSpace(authorization)
                    && ctx.Request.Method is "GET" or "HEAD")
                {
                    var cookieToken = ctx.Request.Cookies[AuthCookie.AccessName];
                    if (!string.IsNullOrWhiteSpace(cookieToken)) ctx.Token = cookieToken;
                }
                return Task.CompletedTask;
            },
            OnTokenValidated = ctx =>
            {
                var tokenType = ctx.Principal?.FindFirst(AuthService.TokenTypeClaim)?.Value;
                if (tokenType == AuthService.TokenTypeRefresh)
                    ctx.Fail("该令牌仅用于续期，不能访问业务接口");
                return Task.CompletedTask;
            }
        };
    });
}

static void ConfigureControllers(IServiceCollection services)
{
    services.AddControllers(o =>
        {
            o.Filters.Add<XssGuardFilter>();
            o.Filters.Add<RequireAuthorizationFilter>();
            o.Filters.Add<AuditLogFilter>();
        })
        .AddJsonOptions(o =>
        {
            o.JsonSerializerOptions.ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles;
        });
}

static string ConfigureCors(IServiceCollection services, IConfiguration configuration)
{
    const string policyName = "SpaPolicy";

    var corsOrigins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
    var corsOriginPatterns = configuration.GetSection("Cors:AllowedOriginPatterns").Get<string[]>() ?? [];
    if (corsOriginPatterns.Length == 0)
    {
        corsOriginPatterns =
        [
            @"^https?://(localhost|127\.0\.0\.1|\[::1\])(:\d{1,5})?$",
            @"^https?://((10|192\.168)\.\d{1,3}\.\d{1,3}|172\.(1[6-9]|2\d|3[01])\.\d{1,3}\.\d{1,3})(:\d{1,5})?$",
        ];
    }
    var corsRegexes = corsOriginPatterns
        .Select(p => new Regex(p, RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromMilliseconds(200)))
        .ToArray();

    services.AddCors(options =>
    {
        options.AddPolicy(policyName, policy => policy
            .SetIsOriginAllowed(origin =>
                corsOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase)
                || corsRegexes.Any(r => r.IsMatch(origin)))
            .AllowAnyMethod()
            .AllowAnyHeader()
            .AllowCredentials());
    });

    return policyName;
}

static void ConfigureForwardedHeaders(IServiceCollection services)
{
    services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        options.KnownProxies.Add(IPAddress.Loopback);
        options.KnownProxies.Add(IPAddress.IPv6Loopback);
    });
}

static void ConfigureRateLimiter(IServiceCollection services)
{
    services.AddRateLimiter(options =>
    {
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

        options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
            RateLimitPartition.GetTokenBucketLimiter(
                ClientIp.ResolveOrUnknown(ctx),
                _ => new TokenBucketRateLimiterOptions
                {
                    TokenLimit = 120,
                    TokensPerPeriod = 40,
                    ReplenishmentPeriod = TimeSpan.FromSeconds(1),
                    QueueLimit = 0,
                    AutoReplenishment = true
                }));

        options.AddPolicy(RateLimitPolicies.Auth, ctx =>
            RateLimitPartition.GetFixedWindowLimiter(
                ClientIp.ResolveOrUnknown(ctx),
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 10,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                    AutoReplenishment = true
                }));

        options.AddPolicy(RateLimitPolicies.Captcha, ctx =>
            RateLimitPartition.GetFixedWindowLimiter(
                ClientIp.ResolveOrUnknown(ctx),
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 30,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                    AutoReplenishment = true
                }));

        options.AddPolicy(RateLimitPolicies.PayStatus, ctx =>
            RateLimitPartition.GetFixedWindowLimiter(
                ClientIp.ResolveOrUnknown(ctx),
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 30,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                    AutoReplenishment = true
                }));

        options.OnRejected = async (ctx, token) =>
        {
            ctx.HttpContext.Response.ContentType = "application/json; charset=utf-8";
            ctx.HttpContext.Response.Headers.RetryAfter = "60";
            await ctx.HttpContext.Response.WriteAsync(JsonSerializer.Serialize(new
            {
                code = StatusCodes.Status429TooManyRequests,
                message = "操作过于频繁，请稍后再试",
                success = false
            }), token);
        };
    });
}

static void ConfigureHttpClients(IServiceCollection services)
{
    services.AddHttpClient();

    services.AddHttpClient("comfy-probe", c => c.Timeout = TimeSpan.FromSeconds(6))
        .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { UseProxy = false });
}

static void RegisterBusinessServices(IServiceCollection services, IConfiguration configuration)
{
    services.AddScoped<ImageStorage>();
    services.AddMemoryCache();
    services.AddSingleton<RedisState>();
    services.AddSingleton<LoginIpGuard>();
    services.AddSingleton<SliderCaptchaService>();
    services.AddScoped<SessionRegistry>();
    services.AddScoped<PayNotifyDeduplicator>();
    services.AddScoped<DbLockService>();
    services.AddScoped<AuthService>();
    services.AddScoped<SystemStartupService>();
    services.AddScoped<UserService>();
    services.AddScoped<CustomerService>();
    services.AddScoped<VehicleService>();
    services.AddScoped<OrderService>();
    services.AddScoped<OrderActivityService>();
    services.AddScoped<CreditPolicy>();
    services.AddScoped<EvidenceArchiveService>();
    services.AddScoped<PaymentService>();
    services.AddScoped<PaymentReconcileService>();
    services.AddScoped<SupplementService>();
    services.AddScoped<SettlementService>();
    services.AddScoped<MaintenanceService>();
    services.AddScoped<OpsCenterService>();
    services.AddScoped<OpsExtService>();
    services.AddScoped<ReportService>();
    services.AddScoped<INotificationSource>(sp => sp.GetRequiredService<ReportService>());
    services.AddScoped<SystemConfigService>();
    services.AddScoped<LogService>();
    services.AddScoped<LogArchiveService>();
    services.AddScoped<BackupService>();
    services.AddScoped<RenewalService>();
    services.AddScoped<CheckService>();
    services.AddScoped<PrintService>();
    services.AddScoped<MemberService>();
    services.AddScoped<CouponService>();
    services.AddScoped<AddonService>();
    services.AddScoped<PointService>();
    services.AddScoped<ShiftService>();
    services.AddScoped<OrderChangeService>();
    services.AddScoped<ContractService>();

    services.AddSingleton<SecretProvider>();
    services.AddScoped<PayConfigService>();

    services.AddScoped<HealthService>();

    services.AddScoped<BalanceService>();

    services.Configure<ERental.Options.AlipayOptions>(configuration.GetSection("Alipay"));
    services.AddScoped<AlipayService>();
    services.AddScoped<WechatPayService>();
    services.AddScoped<BankPayService>();
    services.AddScoped<MessageService>();
}

static void RegisterLanAndAiServices(IServiceCollection services, IConfiguration configuration)
{
    services.Configure<ERental.Options.LanOptions>(configuration.GetSection("Lan"));

    services.Configure<ERental.Options.AiImageOptions>(configuration.GetSection("AiImage"));
    services.AddScoped<ComfyConfigService>();
    services.AddSingleton<AiProgressTracker>();
    services.AddHttpClient<ComfyUiClient>();
    services.AddScoped<AiImageService>();
}

static void RegisterHostedServices(IServiceCollection services)
{
    services.AddHostedService<PendingOrderCleanupService>();
    services.AddHostedService<BackupSchedulerService>();
    services.AddHostedService<BackupVerifySchedulerService>();
    services.AddHostedService<LogRetentionSchedulerService>();
    services.AddHostedService<PaymentReconcileSchedulerService>();
    services.AddHostedService<OrderReminderBackgroundService>();
}

static void ReportSigningKeySource(ILogger logger, string source)
{
    if (source.StartsWith("新生成", StringComparison.Ordinal))
        logger.LogWarning("JWT 签名密钥{Source}。请勿提交该文件；生产环境建议用环境变量 Jwt__Key 注入。", source);
    else
        logger.LogInformation("JWT 签名密钥来源：{Source}", source);
}

static void RunStartupTasks(WebApplication app)
{
    using var scope = app.Services.CreateScope();
    var startup = scope.ServiceProvider.GetRequiredService<SystemStartupService>();
    startup.Startup();
}

static void ConfigurePipeline(WebApplication app, string corsPolicyName)
{
    app.UseMiddleware<ExceptionMiddleware>();

    app.UseForwardedHeaders();

    app.Use(async (ctx, next) =>
    {
        ctx.Response.Headers.Append("X-Content-Type-Options", "nosniff");
        ctx.Response.Headers.Append("X-Frame-Options", "SAMEORIGIN");
        ctx.Response.Headers.Append("Referrer-Policy", "no-referrer");
        ctx.Response.Headers.Append("Permissions-Policy", "geolocation=(), microphone=(), camera=()");
        if (!ctx.Request.Path.StartsWithSegments("/swagger"))
        {
            ctx.Response.Headers.Append(
                "Content-Security-Policy",
                "default-src 'self'; base-uri 'self'; object-src 'none'; frame-ancestors 'self'; "
                + "img-src 'self' data: blob:; style-src 'self' 'unsafe-inline'; "
                + "script-src 'self'; connect-src 'self' ws: wss:; font-src 'self' data:; form-action 'self';");
        }
        if (ctx.Request.Path.StartsWithSegments("/api"))
            ctx.Response.Headers.CacheControl = "no-store";
        await next();
    });

    var uploadsRoot = Path.Combine(app.Environment.ContentRootPath, "wwwroot", "uploads");
    foreach (var publicDir in new[] { "vehicle", "avatars", "coupon", "addon" })
    {
        var physicalPath = Path.Combine(uploadsRoot, publicDir);
        if (!Directory.Exists(physicalPath)) continue;
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = new PhysicalFileProvider(physicalPath),
            RequestPath = $"/uploads/{publicDir}",
            OnPrepareResponse = staticCtx =>
            {
                staticCtx.Context.Response.Headers.CacheControl = "public, max-age=86400";
            }
        });
    }

    if (!app.Environment.IsDevelopment())
    {
        app.UseHttpsRedirection();
    }

    app.UseCors(corsPolicyName);

    app.UseMiddleware<RedisRateLimitMiddleware>();
    app.UseRateLimiter();

    app.UseAuthentication();
    app.UseMiddleware<SingleSessionMiddleware>();
    app.UseAuthorization();
    app.MapControllers();

    app.MapGet("/health/live", () => TypedResults.Json(new
    {
        status = HealthService.Healthy,
        checkedAt = AppClock.Now
    })).AllowAnonymous();

    app.MapGet("/health", async (HealthService health, CancellationToken ct) =>
    {
        var report = await health.CheckAsync(ct);
        var status = report.Status == HealthService.Unhealthy ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status200OK;
        return TypedResults.Json(report, statusCode: status);
    }).AllowAnonymous();

    if (app.Environment.IsDevelopment())
    {
        app.UseSwagger();
        app.UseSwaggerUI();
    }
}

static void PrintLanEndpoints(IConfiguration configuration)
{
    var lanIp = NetworkHelper.ResolveLanIp();
    if (string.IsNullOrWhiteSpace(lanIp)) return;

    var lanCfg = configuration.GetSection("Lan").Get<ERental.Options.LanOptions>() ?? new();
    var frontScheme = string.Equals(lanCfg.FrontScheme.Trim(), "http", StringComparison.OrdinalIgnoreCase)
        ? "http" : "https";
    Console.WriteLine($"[局域网] 前端     {frontScheme}://{lanIp}:{lanCfg.CustomerPort}");
    Console.WriteLine($"[局域网] 接口文档 http://{lanIp}:5105/swagger");
}
