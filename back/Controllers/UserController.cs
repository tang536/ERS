using ERental.DTOs;
using ERental.Models;
using ERental.Services;
using ERental.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERental.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = Policies.AdminOnly)]
public class UserController(UserService svc) : ControllerBase
{
    private readonly UserService _svc = svc;

    private int CurrentAdminId() =>
        int.Parse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)!.Value);

    private async Task GuardAsync(string? adminPassword) =>
        await _svc.VerifyAdminPassword(CurrentAdminId(), adminPassword);

    [HttpGet]
    public async Task<IActionResult> QueryStaffAccounts() => Ok(new ApiResponse<List<UserDto>> { Data = await _svc.GetAllStaff() });

    [HttpPost]
    public async Task<IActionResult> AddStaffAccount(
        [FromBody] CreateUserDto dto,
        [FromHeader(Name = "X-Admin-Password")] string? adminPassword)
    {
        try
        {
            await GuardAsync(adminPassword);
            return Ok(new ApiResponse<UserDto> { Data = await _svc.CreateStaff(dto) });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> EditStaffAccount(
        int id, [FromBody] UpdateUserDto dto,
        [FromHeader(Name = "X-Admin-Password")] string? adminPassword)
    {
        try { await GuardAsync(adminPassword); await _svc.UpdateStaff(id, dto); return Ok(new ApiResponse<object> { Message = "更新成功" }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPost("{id:int}/reset-password")]
    public async Task<IActionResult> ResetStaffPassword(
        int id, [FromHeader(Name = "X-Admin-Password")] string? adminPassword)
    {
        try { await GuardAsync(adminPassword); return Ok(new ApiResponse<ResetPasswordResultDto> { Data = await _svc.ResetPasswordAsync(id), Message = "临时密码已生成" }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPut("{id:int}/disable")]
    public async Task<IActionResult> DisableStaffAccount(
        int id, [FromHeader(Name = "X-Admin-Password")] string? adminPassword)
    {
        try
        {
            await GuardAsync(adminPassword);
            await _svc.UpdateStaff(id, new UpdateUserDto { UserStatus = 0 });
            return Ok(new ApiResponse<object> { Message = "账号已停用" });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> DeleteStaffAccount(
        int id, [FromHeader(Name = "X-Admin-Password")] string? adminPassword)
    {
        try { await GuardAsync(adminPassword); await _svc.DeleteStaff(id); return Ok(new ApiResponse<object> { Message = "删除成功" }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }
}
