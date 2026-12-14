using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using ERental.Data;
using ERental.DTOs;
using ERental.Models;
using ERental.Services;
using ERental.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;

namespace ERental.Controllers;

[ApiController]
[Route("api/[controller]")]
[SuppressMessage("Major Code Smell", "S6960:Controllers should have a single responsibility",
    Justification = "员工登录与顾客登录共用 api/auth 前缀，前端登录页/注册页与需求 4.2 接口清单都按这个路径对接；拆成两个控制器必须改路由前缀，对外契约会断。")]
public class AuthController(AuthService auth, SystemConfigService cfg, SliderCaptchaService sliderCaptcha, IWebHostEnvironment env, AppDbContext db, ImageStorage images) : ControllerBase
{
    private const string UserTypeStaff = "staff";

    private static readonly string[] AvatarImageExt = [".jpg", ".jpeg", ".png", ".webp"];

    private readonly AuthService _auth = auth;
    private readonly SystemConfigService _cfg = cfg;
    private readonly SliderCaptchaService _sliderCaptcha = sliderCaptcha;
    private readonly IWebHostEnvironment _env = env;
    private readonly AppDbContext _db = db;
    private readonly ImageStorage _images = images;

    [AllowAnonymous]
    [HttpGet("options")]
    public async Task<IActionResult> Options() => Ok(new ApiResponse<object> { Data = await _cfg.GetPublic() });

    [AllowAnonymous]
    [HttpGet("slider-captcha")]
    [EnableRateLimiting(RateLimitPolicies.Captcha)]
    public IActionResult GetSliderCaptcha()
    {
        var challenge = _sliderCaptcha.Create(ClientIp.Resolve(HttpContext));
        return Ok(new ApiResponse<object>
        {
            Data = new
            {
                id = challenge.Id,
                background = challenge.BackgroundDataUrl,
                piece = challenge.PieceDataUrl,
                width = challenge.Width,
                height = challenge.Height,
                pieceCanvas = challenge.PieceCanvas,
                pieceY = challenge.PieceY,
                maxOffset = challenge.MaxOffset,
                expiresIn = challenge.ExpiresInSeconds
            }
        });
    }

    [AllowAnonymous]
    [HttpPost("slider-captcha/verify")]
    [EnableRateLimiting(RateLimitPolicies.Captcha)]
    public IActionResult VerifySliderCaptcha([FromBody] SliderVerifyDto dto)
    {
        var ticket = _sliderCaptcha.Verify(dto.Id, dto.Offset, ClientIp.Resolve(HttpContext));
        if (string.IsNullOrWhiteSpace(ticket))
            return BadRequest(new ApiResponse<object> { Code = 400, Message = "拼图未对齐，请重新拖动滑块", Success = false });

        return Ok(new ApiResponse<object>
        {
            Message = "验证通过",
            Data = new { ticket, expiresIn = SliderCaptchaService.TicketExpiresInSeconds }
        });
    }

    [AllowAnonymous]
    [HttpGet("slider-captcha/peek")]
    public IActionResult PeekSliderCaptcha([FromQuery] string id)
    {
        if (!_env.IsDevelopment()) return NotFound();
        var offset = _sliderCaptcha.Peek(id);
        return offset is null
            ? NotFound(new ApiResponse<object> { Code = 404, Message = "验证码不存在或已过期", Success = false })
            : Ok(new ApiResponse<object> { Data = new { offset } });
    }

    [AllowAnonymous]
    [HttpPost("refresh")]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    public async Task<IActionResult> Refresh([FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RefreshTokenDto? dto)
    {
        try
        {
            var refreshToken = dto?.RefreshToken;
            if (string.IsNullOrWhiteSpace(refreshToken))
                refreshToken = Request.Cookies[AuthCookie.RefreshName];
            if (string.IsNullOrWhiteSpace(refreshToken))
                return Unauthorized(new ApiResponse<object> { Code = 401, Message = "缺少续期令牌，请重新登录", Success = false });

            var data = await _auth.RefreshAsync(refreshToken);
            WriteAuthCookies(data);
            return Ok(new ApiResponse<LoginResponseDto> { Data = data });
        }
        catch (BusinessException ex)
        {
            AuthCookie.Clear(Response);
            return Unauthorized(new ApiResponse<object> { Code = 401, Message = ex.Message, Success = false });
        }
    }

    [AllowAnonymous]
    [HttpPost("staff-login")]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    public async Task<IActionResult> StaffLogin([FromBody] StaffLoginDto dto)
    {
        var ip = ClientIp.Resolve(HttpContext);
        try
        {
            var data = await _auth.StaffLogin(dto, ip);
            WriteAuthCookies(data);
            return Ok(new ApiResponse<LoginResponseDto> { Data = data });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [AllowAnonymous]
    [HttpPost("customer-login")]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    public async Task<IActionResult> CustomerLogin([FromBody] CustomerLoginDto dto)
    {
        try
        {
            var data = await _auth.CustomerLogin(dto, ClientIp.Resolve(HttpContext));
            WriteAuthCookies(data);
            return Ok(new ApiResponse<LoginResponseDto> { Data = data });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [AllowAnonymous]
    [HttpPost("customer-register")]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    public async Task<IActionResult> RegisterCustomer([FromBody] CustomerRegisterDto dto)
    {
        try
        {
            var c = await _auth.CustomerRegister(dto);
            return Ok(new ApiResponse<object> { Message = "注册成功", Data = new { c.CustomerId, c.LoginAccount, c.FullName } });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPost("customer-profile")]
    [Authorize(Policy = Policies.CustomerOnly)]
    public async Task<IActionResult> UpdateCustomerProfile([FromBody] CustomerProfileDto dto)
    {
        try
        {
            var id = int.Parse(User.FindFirst(ClaimTypes.NameIdentifier)!.Value);
            var c = await _auth.UpdateCustomerProfile(id, dto);
            return Ok(new ApiResponse<object>
            {
                Message = "资料已保存",
                Data = new { c.CustomerId, c.FullName, c.IdCard, c.ContactPhone, c.ProfileCompleted }
            });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPost("staff-change-password")]
    [Authorize(Policy = Policies.AnyAuthenticated)]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    public async Task<IActionResult> ChangeStaffPassword([FromBody] ChangePasswordDto dto)
    {
        try
        {
            if (User.FindFirst("user_type")?.Value == "customer")
                return BadRequest(new ApiResponse<object> { Code = 400, Message = "该接口仅用于员工账号", Success = false });
            var id = int.Parse(User.FindFirst(ClaimTypes.NameIdentifier)!.Value);
            await _auth.ChangeStaffPassword(id, dto);
            return Ok(new ApiResponse<object> { Message = "密码已修改，请用新密码重新登录" });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPost("customer-change-password")]
    [Authorize(Policy = Policies.CustomerOnly)]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    public async Task<IActionResult> ChangeCustomerPassword([FromBody] ChangePasswordDto dto)
    {
        try
        {
            var id = int.Parse(User.FindFirst(ClaimTypes.NameIdentifier)!.Value);
            await _auth.ChangeCustomerPassword(id, dto);
            return Ok(new ApiResponse<object> { Message = "密码已修改，下次登录请使用新密码" });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPost("logout")]
    [Authorize(Policy = Policies.AnyAuthenticated)]
    public async Task<IActionResult> Logout()
    {
        var id = int.Parse(User.FindFirst(ClaimTypes.NameIdentifier)!.Value);
        var userType = User.FindFirst("user_type")?.Value ?? UserTypeStaff;
        await _auth.Logout(userType, id, User.FindFirst(Middleware.SingleSessionMiddleware.SessionClaim)?.Value);
        AuthCookie.Clear(Response);
        return Ok(new ApiResponse<object> { Message = "已退出登录" });
    }

    [HttpPost("deactivate")]
    [Authorize(Policy = Policies.AdminOrCustomer)]
    public async Task<IActionResult> DeactivateAccount([FromBody] DeactivateAccountDto dto)
    {
        try
        {
            var id = int.Parse(User.FindFirst(ClaimTypes.NameIdentifier)!.Value);
            var userType = User.FindFirst("user_type")?.Value ?? UserTypeStaff;
            await _auth.Deactivate(id, userType, dto.Password);
            return Ok(new ApiResponse<object> { Message = "账号已注销" });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPost("avatar")]
    [Authorize(Policy = Policies.AnyAuthenticated)]
    [RequestSizeLimit(12 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 12 * 1024 * 1024)]
    public async Task<IActionResult> UploadAvatar(IFormFile file)
    {
        if (file.Length == 0) return BadRequest(new ApiResponse<object> { Code = 400, Message = "请选择图片文件", Success = false });

        const long maxAvatarBytes = 10 * 1024 * 1024;
        if (file.Length > maxAvatarBytes) return BadRequest(new ApiResponse<object> { Code = 400, Message = "头像不能超过 10MB；系统不压缩原图，请直接上传原文件", Success = false });

        try
        {
            await ImageStorage.ValidateImageAsync(file, AvatarImageExt);
        }
        catch (BusinessException ex)
        {
            return BadRequest(new ApiResponse<object> { Code = 400, Message = ex.Message, Success = false });
        }

        var userId = int.Parse(User.FindFirst(ClaimTypes.NameIdentifier)!.Value);
        var userType = User.FindFirst("user_type")?.Value ?? UserTypeStaff;
        var isCustomer = userType == "customer";
        var prefix = isCustomer ? "cust" : UserTypeStaff;

        string url;
        try
        {
            url = await _images.SaveAsync(file, "avatars", prefix, maxAvatarBytes);
        }
        catch (BusinessException ex)
        {
            return BadRequest(new ApiResponse<object> { Code = 400, Message = ex.Message, Success = false });
        }

        string? oldUrl;
        try
        {
            if (isCustomer)
            {
                var customer = await _db.Customers.FindAsync(userId)
                    ?? throw new BusinessException("账号不存在，请重新登录");
                oldUrl = customer.AvatarUrl;
                customer.SetAvatar(url);
            }
            else
            {
                var user = await _db.SystemUsers.FindAsync(userId)
                    ?? throw new BusinessException("账号不存在，请重新登录");
                oldUrl = user.AvatarUrl;
                user.SetAvatar(url);
            }
            await _db.SaveChangesAsync();
        }
        catch
        {
            _images.Delete(url);
            throw;
        }

        if (!string.Equals(oldUrl, url, StringComparison.OrdinalIgnoreCase)) _images.Delete(oldUrl);
        foreach (var oldExt in AvatarImageExt)
            _images.Delete($"/uploads/avatars/{prefix}_{userId}{oldExt}");

        return Ok(new ApiResponse<object> { Data = new { url }, Message = "头像已更新（原图未压缩）" });
    }

    private void WriteAuthCookies(LoginResponseDto data)
    {
        if (!string.IsNullOrWhiteSpace(data.Token))
            Response.Cookies.Append(AuthCookie.AccessName, data.Token, AuthCookie.Access(Request));
        if (!string.IsNullOrWhiteSpace(data.RefreshToken))
            Response.Cookies.Append(AuthCookie.RefreshName, data.RefreshToken, AuthCookie.Refresh(Request));
    }
}
