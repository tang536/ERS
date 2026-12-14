using ERental.Models;
using ERental.Services;
using ERental.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using System.Text;
using ERental.Data;

namespace ERental.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = Policies.AnyAuthenticated)]
public class PrintController(PrintService svc, ReportService reportSvc, OrderService orderSvc) : ControllerBase
{
    private readonly PrintService _svc = svc;
    private readonly ReportService _reportSvc = reportSvc;
    private readonly OrderService _orderSvc = orderSvc;

    private bool IsCustomer => User.IsInRole(AuthService.RoleCustomer);
    private int CurrentUserId => int.Parse(User.FindFirst(ClaimTypes.NameIdentifier)!.Value);

    [HttpGet("order/{orderId:int}")]
    [Authorize(Policy = Policies.AdminOrReceptionOrCustomer)]
    public async Task<IActionResult> PrintOrderReceipt(int orderId)
    {
        try
        {
            if (IsCustomer)
            {
                if (await _orderSvc.GetOwnerCustomerId(orderId) != CurrentUserId)
                    return StatusCode(403, new ApiResponse<object> { Code = 403, Message = "只能打印本人订单的小票", Success = false });
            }
            var text = await _svc.OrderReceipt(orderId);
            return Ok(new { content = text });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new { message = ErrorText.Safe(ex) }); }
    }

    [HttpGet("settle/{settleId:int}")]
    [Authorize(Policy = Policies.ReceptionOrFinance)]
    public async Task<IActionResult> PrintSettleReceipt(int settleId)
    {
        try
        {
            var text = await _svc.SettleReceipt(settleId);
            return Ok(new { content = text });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new { message = ErrorText.Safe(ex) }); }
    }

    [HttpGet("export/revenue")]
    [Authorize(Policy = Policies.FinanceOnly)]
    public async Task<IActionResult> ExportReport(DateTime? from, DateTime? to)
    {
        var dashboard = await _reportSvc.GetDashboard(from, to);
        var sb = new StringBuilder();
        sb.AppendLine(from.HasValue || to.HasValue ? $"统计区间,{from?.ToString("yyyy-MM-dd") ?? "最早"} ~ {to?.ToString("yyyy-MM-dd") ?? "至今"}" : "统计区间,全部（累计口径）");
        sb.AppendLine("指标,数值");
        sb.AppendLine($"总营收,{dashboard.TotalRevenue:F2}");
        sb.AppendLine($"总订单数,{dashboard.TotalOrders}");
        sb.AppendLine($"在租车辆,{dashboard.RentedCount}");
        sb.AppendLine($"注册客户,{dashboard.TotalCustomers}");
        sb.AppendLine($"维保总费用,{dashboard.TotalMaintenanceFee:F2}");
        sb.AppendLine();
        sb.AppendLine("日期,营收");
        foreach (var kv in dashboard.MonthlyRevenue ?? new Dictionary<string, decimal>())
            sb.AppendLine($"{kv.Key},{kv.Value:F2}");

        return CsvFile(sb.ToString(), "营收报表");
    }

    [HttpGet("report-view")]
    [Authorize(Policy = Policies.ReportRead)]
    public async Task<IActionResult> PrintReport(DateTime? from = null, DateTime? to = null) => Content(await _svc.ReportHtml(from, to), "text/html; charset=utf-8");

    [HttpGet("export/orders")]
    [Authorize(Policy = Policies.AdminOrReception)]
    public async Task<IActionResult> ExportOrdersCsv(string? status, string? keyword, DateTime? dateFrom = null, DateTime? dateTo = null) => CsvFile(await _svc.OrderListCsv(status, keyword, dateFrom, dateTo), "订单明细");

    [HttpGet("export/maintenance")]
    [Authorize(Policy = Policies.AdminOnly)]
    public async Task<IActionResult> ExportMaintenanceCsv(string? status) => CsvFile(await _svc.MaintenanceListCsv(status), "维保记录");

    private FileContentResult CsvFile(string content, string name)
    {
        var bytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes(content)).ToArray();
        return File(bytes, "text/csv; charset=utf-8", $"{name}_{AppClock.Now:yyyyMMdd}.csv");
    }
}
