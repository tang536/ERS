namespace ERental.Services;

public static class AuthCookie
{
    public const string AccessName = "erental_access";
    public const string RefreshName = "erental_refresh";
    public const string RefreshPath = "/api/auth";

    public static CookieOptions Access(HttpRequest request) => new()
    {
        HttpOnly = true,
        Secure = request.IsHttps,
        SameSite = SameSiteMode.Strict,
        Path = "/",
        MaxAge = TimeSpan.FromMinutes(AuthService.AccessTokenMinutes),
    };

    public static CookieOptions Refresh(HttpRequest request) => new()
    {
        HttpOnly = true,
        Secure = request.IsHttps,
        SameSite = SameSiteMode.Strict,
        Path = RefreshPath,
        MaxAge = TimeSpan.FromDays(AuthService.RefreshTokenDays),
    };

    public static void Clear(HttpResponse response)
    {
        response.Cookies.Delete(AccessName, new CookieOptions { Path = "/" });
        response.Cookies.Delete(RefreshName, new CookieOptions { Path = RefreshPath });
    }
}
