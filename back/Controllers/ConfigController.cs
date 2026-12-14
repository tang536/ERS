using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using ERental.DTOs;
using ERental.Models;
using ERental.Services;
using ERental.Authorization;
using ERental.Filters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERental.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = Policies.AdminOnly)]
[SuppressMessage("Major Code Smell", "S6960:Controllers should have a single responsibility",
    Justification = "配置、数据字典、AI 生图设置都是「系统参数维护」同一职责域，且前端设置页一次打开会同时拉多组参数；按子域拆控制器只会把一个页面的请求打散到多个前缀，收益不抵契约变更成本。")]
public class ConfigController(SystemConfigService svc, ComfyConfigService comfyCfg, ComfyUiClient comfy, IHttpClientFactory httpFactory) : ControllerBase
{
    private readonly SystemConfigService _svc = svc;
    private readonly ComfyConfigService _comfyCfg = comfyCfg;
    private readonly ComfyUiClient _comfy = comfy;
    private readonly IHttpClientFactory _httpFactory = httpFactory;

    private int CurrentUserId => int.Parse(User.FindFirst(ClaimTypes.NameIdentifier)!.Value);

    [HttpGet]
    public async Task<IActionResult> ManageSystemConfig() => Ok(new ApiResponse<List<SystemConfigDto>> { Data = await _svc.GetAll() });

    [HttpPut("{key}")]
    public async Task<IActionResult> UpdateSystemConfig(string key, [FromBody] string value)
    {
        try { await _svc.Update(key, value); return Ok(new ApiResponse<object> { Message = "配置更新成功" }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpDelete("{key}")]
    public async Task<IActionResult> DeleteSystemConfig(string key)
    {
        try { await _svc.Delete(key); return Ok(new ApiResponse<object> { Message = "配置项已删除" }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpGet("dict")]
    public async Task<IActionResult> QueryDictItems() => Ok(new ApiResponse<object> { Data = await _svc.GetDict() });

    [HttpPost("dict")]
    public async Task<IActionResult> AddDictItem([FromBody] DictRequest req)
    {
        try { return Ok(new ApiResponse<object> { Data = await _svc.AddDict(req), Message = "字典项已添加" }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPut("dict/{id:int}")]
    public async Task<IActionResult> UpdateDictItem(int id, [FromBody] DictRequest req)
    {
        try { await _svc.UpdateDict(id, req); return Ok(new ApiResponse<object> { Message = "字典项已更新" }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpDelete("dict/{id:int}")]
    public async Task<IActionResult> DeleteDictItem(int id)
    {
        try { await _svc.DeleteDict(id); return Ok(new ApiResponse<object> { Message = "字典项已删除" }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPost("dict/sync")]
    public async Task<IActionResult> SyncDictItems()
    {
        try
        {
            var result = await _svc.SyncDictFromDbAsync(CurrentUserId);
            var added = result.Sum(r => r.Added);
            var detail = string.Join("、", result.Select(r => $"{r.GroupName}+{r.Added}"));
            return Ok(new ApiResponse<object>
            {
                Message = added > 0 ? $"同步完成，新增 {added} 项（{detail}）" : "数据库与字典已一致，无需更新",
                Data = result.Select(r => new { group = r.Group, groupName = r.GroupName, added = r.Added })
            });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpGet("comfyui")]
    public async Task<IActionResult> GetComfyConfig(CancellationToken ct)
    {
        var (url, source) = await _comfyCfg.GetEffectiveAsync(ct);
        var online = await _comfy.IsOnlineAsync(ct);
        return Ok(new ApiResponse<object>
        {
            Data = new { url, source, defaultUrl = _comfyCfg.DefaultUrl, online }
        });
    }

    [HttpPut("comfyui")]
    public async Task<IActionResult> SetComfyConfig([FromBody] ComfyUiUrlRequest req, CancellationToken ct)
    {
        try
        {
            var url = await _comfyCfg.SetAsync(req.Url, ct);
            return Ok(new ApiResponse<object> { Data = new { url }, Message = "ComfyUI 地址已保存，立即生效" });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex))
        {
            return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false });
        }
    }

    [HttpPost("comfyui/test")]
    [SkipAudit]
    public async Task<IActionResult> TestComfyConnection([FromBody] ComfyUiUrlRequest req, CancellationToken ct)
    {
        var url = req.Url.Trim();
        if (url.Length == 0)
            return BadRequest(new ApiResponse<object> { Code = 400, Message = "请先填写地址", Success = false });
        try
        {
            var client = _httpFactory.CreateClient("comfy-probe");
            var resp = await client.GetAsync(url.TrimEnd('/') + "/system_stats", ct);
            var ok = resp.IsSuccessStatusCode;
            return Ok(new ApiResponse<object>
            {
                Data = new { ok },
                Message = ok ? "连接成功：ComfyUI 在线" : $"ComfyUI 无响应（HTTP {(int)resp.StatusCode}）"
            });
        }
        catch (Exception ex)
        {
            return Ok(new ApiResponse<object>
            {
                Data = new { ok = false },
                Message = $"连接失败：{ErrorText.Safe(ex)}"
            });
        }
    }

    [HttpPost("reset-db")]
    public async Task<IActionResult> ResetDatabase()
    {
        try
        {
            var ip = ClientIp.Resolve(HttpContext);
            var (tables, rows) = await _svc.ResetDatabaseAsync(CurrentUserId, ip);
            return Ok(new ApiResponse<object> { Message = $"初始化完成：已清空 {tables} 张表（共 {rows} 行），管理员账号、系统配置与支付配置保留" });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }
}
