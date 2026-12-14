using System.Diagnostics.CodeAnalysis;
using ERental.DTOs;
using ERental.Models;
using ERental.Services;
using ERental.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERental.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = Policies.AnyAuthenticated)]
[SuppressMessage("Major Code Smell", "S6960:Controllers should have a single responsibility",
    Justification = "报表与结算是同一条财务链路的读/写两端（报表读结算结果、结算写报表依据），且都只对管理员开放；拆分会让同一权限策略在多个控制器上重复声明。")]
public class ReportController(ReportService svc, SettlementService settleSvc, ILogger<ReportController> logger) : ControllerBase
{
    private readonly ReportService _svc = svc;
    private readonly SettlementService _settleSvc = settleSvc;
    private readonly ILogger<ReportController> _logger = logger;

    [HttpGet("dashboard")]
    [Authorize(Policy = Policies.AnyStaff)]
    public async Task<IActionResult> Dashboard()
    {
        try
        {
            var data = await DbConcurrency.RetryTransientAsync(() => _svc.GetDashboard(), _logger, "首页看板");
            return Ok(new ApiResponse<VisualReport> { Data = data });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "首页看板查询失败（{ExType}）", ex.GetType().Name);
            return StatusCode(500, new ApiResponse<VisualReport> { Code = 500, Success = false, Message = ErrorText.Safe(ex), Data = null });
        }
    }

    [HttpGet("summary")]
    [Authorize(Policy = Policies.ReportRead)]
    public async Task<IActionResult> QueryReport(DateTime? from, DateTime? to)
    {
        try
        {
            var data = await DbConcurrency.RetryTransientAsync(() => _svc.GetDashboard(from, to), _logger, "报表汇总");
            return Ok(new ApiResponse<VisualReport> { Data = data });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "报表汇总查询失败（{ExType}）", ex.GetType().Name);
            return StatusCode(500, new ApiResponse<VisualReport> { Code = 500, Success = false, Message = ErrorText.Safe(ex), Data = null });
        }
    }

    [HttpGet("vehicles")]
    [Authorize(Policy = Policies.ReportRead)]
    public async Task<IActionResult> QueryVehicleReport(string? keyword, string? status, DateTime? from, DateTime? to)
    {
        try
        {
            return Ok(new ApiResponse<VehicleStatDto> { Data = await _svc.GetVehicleStatsAsync(from, to, keyword, status) });
        }
        catch (Exception ex)
        {
            return Ok(new ApiResponse<VehicleStatDto> { Code = 500, Success = false, Message = ErrorText.Safe(ex), Data = null });
        }
    }

    [HttpGet("maintenance")]
    [Authorize(Policy = Policies.ReportRead)]
    public async Task<IActionResult> QueryMaintenanceReport(DateTime? from, DateTime? to)
    {
        try
        {
            return Ok(new ApiResponse<MaintenanceStatDto> { Data = await _svc.GetMaintenanceStatsAsync(from, to) });
        }
        catch (Exception ex)
        {
            return Ok(new ApiResponse<MaintenanceStatDto> { Code = 500, Success = false, Message = ErrorText.Safe(ex), Data = null });
        }
    }

    [HttpGet("damage-cost")]
    [Authorize(Policy = Policies.ReportRead)]
    public async Task<IActionResult> QueryDamageCost(DateTime? from, DateTime? to)
    {
        try
        {
            return Ok(new ApiResponse<DamageCostDto> { Data = await _svc.GetDamageCostAsync(from, to) });
        }
        catch (Exception ex)
        {
            return Ok(new ApiResponse<DamageCostDto> { Code = 500, Success = false, Message = ErrorText.Safe(ex), Data = null });
        }
    }

    [HttpGet("finance/drill")]
    [Authorize(Policy = Policies.FinanceOnly)]
    public async Task<IActionResult> DrillFinanceReport(string dim = "time", DateTime? from = null, DateTime? to = null)
    {
        try
        {
            return Ok(new ApiResponse<FinanceDrillDto> { Data = await _svc.GetFinanceDrillAsync(from, to, dim) });
        }
        catch (Exception ex)
        {
            return Ok(new ApiResponse<FinanceDrillDto>
            {
                Code = 500,
                Success = false,
                Message = ErrorText.Safe(ex),
                Data = null
            });
        }
    }

    [HttpGet("reconcile")]
    [Authorize(Policy = Policies.FinanceOnly)]
    public async Task<IActionResult> ReconcileFinance(DateTime from, DateTime to)
    {
        try { return Ok(new ApiResponse<object> { Data = await _settleSvc.Reconcile(from, to) }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }
}
