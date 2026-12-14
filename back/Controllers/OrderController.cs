using System.Security.Claims;
using ERental.DTOs;
using ERental.Models;
using ERental.Services;
using ERental.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERental.Controllers;

[ApiController]
[Route("api/[controller]")]
public class OrderController(OrderService svc, SettlementService settlement, OrderActivityService activity) : ControllerBase
{
    private readonly OrderService _svc = svc;
    private readonly SettlementService _settlement = settlement;
    private readonly OrderActivityService _activity = activity;

    private bool IsCustomer => User.IsInRole(AuthService.RoleCustomer);
    private int CurrentUserId => int.Parse(User.FindFirst(ClaimTypes.NameIdentifier)!.Value);

    [HttpGet]
    [Authorize(Policy = Policies.OrderRead)]
    public async Task<IActionResult> QueryOrderInfo(string? status, string? keyword, DateTime? dateFrom = null, DateTime? dateTo = null, string? sortBy = null, bool sortDesc = true, int page = 0, int pageSize = 0)
    {
        var customerId = IsCustomer ? CurrentUserId : (int?)null;
        if (pageSize > 0)
        {
            var (rows, total) = await _svc.GetPaged((status, keyword, customerId, dateFrom, dateTo, sortBy, sortDesc, page, pageSize));
            var (p, size, _, _) = Paging.Normalize(page, pageSize);
            return Ok(new ApiResponse<PagedResult<OrderDto>> { Data = new PagedResult<OrderDto>(rows, total, p, size) });
        }
        return Ok(new ApiResponse<List<OrderDto>>
        {
            Data = await _svc.GetAll((status, keyword, customerId, dateFrom, dateTo, sortBy, sortDesc)),
        });
    }

    [HttpGet("wait-return")]
    [Authorize(Policy = Policies.AdminOrReception)]
    public Task<IActionResult> GetWaitReturnOrder(string? keyword, DateTime? dateFrom = null, DateTime? dateTo = null, string? sortBy = null, bool sortDesc = true, int page = 0, int pageSize = 0) => QueryOrderInfo("已支付", keyword, dateFrom, dateTo, sortBy, sortDesc, page, pageSize);

    [HttpGet("calendar")]
    [Authorize(Policy = Policies.AnyStaff)]
    public async Task<IActionResult> GetVehicleCalendar(DateTime? from = null, DateTime? to = null, int? vehicleId = null)
    {
        try
        {
            return Ok(new ApiResponse<VehicleCalendarResultDto> { Data = await _activity.GetCalendarAsync(from, to, vehicleId) });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex))
        {
            return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false });
        }
    }

    [HttpGet("{id:int}/timeline")]
    [Authorize(Policy = Policies.OrderRead)]
    public async Task<IActionResult> GetOrderTimeline(int id)
    {
        try
        {
            if (IsCustomer && await _svc.GetOwnerCustomerId(id) != CurrentUserId)
                return StatusCode(403, new ApiResponse<object> { Code = 403, Message = "无权查看该订单", Success = false });
            return Ok(new ApiResponse<OrderTimelineDto> { Data = await _activity.GetTimelineAsync(id) });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex))
        {
            return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false });
        }
    }

    [HttpGet("{id:int}")]
    [Authorize(Policy = Policies.OrderRead)]
    public async Task<IActionResult> QueryOrderInfoById(int id)
    {
        try
        {
            if (IsCustomer && await _svc.GetOwnerCustomerId(id) != CurrentUserId)
                return StatusCode(403, new ApiResponse<object> { Code = 403, Message = "无权查看该订单", Success = false });
            return Ok(new ApiResponse<OrderDto> { Data = await _svc.GetById(id) });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPost]
    [Authorize(Policy = Policies.ReceptionOnly)]
    public async Task<IActionResult> ConfirmOrderAndPay([FromBody] CreateOrderDto dto)
    {
        try
        {
            var order = await _svc.Create(dto, CurrentUserId);
            return Ok(new ApiResponse<OrderCreatedDto> { Data = order, Message = "订单创建成功" });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPost("staff")]
    [Authorize(Policy = Policies.ReceptionOnly)]
    public Task<IActionResult> CreateStaffOrder([FromBody] CreateOrderDto dto) => ConfirmOrderAndPay(dto);

    [HttpPost("online")]
    [Authorize(Policy = Policies.CustomerOnly)]
    public async Task<IActionResult> CreateOnlineOrder([FromBody] OnlineOrderDto dto)
    {
        try
        {
            var order = await _svc.CreateOnline(CurrentUserId, dto);
            return Ok(new ApiResponse<OrderCreatedDto> { Data = order, Message = "线上下单成功，可打印小票" });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpGet("available-vehicles")]
    [Authorize(Policy = Policies.CustomerOnly)]
    public async Task<IActionResult> SelectCarAndLeaseTime() => Ok(new ApiResponse<List<RentableVehicleDto>> { Data = await _svc.GetRentableVehicles() });

    [HttpGet("estimate")]
    [Authorize(Policy = Policies.CustomerOnly)]
    public async Task<IActionResult> GetOrderEstimate(DateTime leaseStart, DateTime leaseEnd, int? vehicleId)
    {
        try { return Ok(new ApiResponse<RentEstimateDto> { Data = await _svc.Estimate(CurrentUserId, leaseStart, leaseEnd, vehicleId) }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpGet("staff-estimate")]
    [Authorize(Policy = Policies.AdminOrReception)]
    public async Task<IActionResult> StaffGetOrderEstimate(int customerId, DateTime leaseStart, DateTime leaseEnd, int? vehicleId)
    {
        try { return Ok(new ApiResponse<RentEstimateDto> { Data = await _svc.Estimate(customerId, leaseStart, leaseEnd, vehicleId) }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPut("{id:int}/cancel")]
    [Authorize(Policy = Policies.ReceptionOnly)]
    public async Task<IActionResult> CancelOrder(int id, [FromBody] string reason)
    {
        try { await _svc.Cancel(id, reason); return Ok(new ApiResponse<object> { Message = "订单已取消" }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPost("{id:int}/cancel-pending")]
    [Authorize(Policy = Policies.CustomerOnly)]
    public async Task<IActionResult> CancelPendingOrder(int id)
    {
        try
        {
            await _svc.CancelByCustomer(id, CurrentUserId);
            return Ok(new ApiResponse<object> { Message = "订单已取消，车辆已释放" });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPost("{id:int}/early-return")]
    [Authorize(Policy = Policies.CustomerOnly)]
    public async Task<IActionResult> RequestEarlyReturn(int id)
    {
        try
        {
            await _svc.RequestEarlyReturn(id, CurrentUserId);
            return Ok(new ApiResponse<object> { Message = "还车申请已提交，请等待门店审核" });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPost("{id:int}/early-return/review")]
    [Authorize(Policy = Policies.ReceptionOnly)]
    public async Task<IActionResult> ReviewEarlyReturn(int id, [FromBody] EarlyReturnReviewDto dto)
    {
        try
        {
            if (!dto.Approve)
            {
                await _svc.ReviewEarlyReturn(id, false, dto.RejectReason);
                return Ok(new ApiResponse<object> { Message = "已驳回该还车申请" });
            }

            if (dto.DamageFee < 0)
                return BadRequest(new ApiResponse<object> { Code = 400, Message = "损坏费不能为负数", Success = false });
            if (!await _svc.HasPendingEarlyReturn(id))
                return BadRequest(new ApiResponse<object>
                {
                    Code = 400,
                    Message = "该订单没有待审核的还车申请；如需直接收车结算，请走「归还结算」",
                    Success = false
                });

            var opId = int.Parse(User.FindFirst(ClaimTypes.NameIdentifier)!.Value);
            var result = await _settlement.Settle(new SettleOrderDto
            {
                OrderId = id,
                DamageFee = dto.DamageFee,
                Remark = dto.Remark,
                SupplementPayMethod = SupplementPayMethods.CustomerChoice,
            }, opId);

            return Ok(new ApiResponse<SettleResultDto> { Data = result.Record, Message = result.Message });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPost("{id:int}/pickup")]
    [Authorize(Policy = Policies.ReceptionOnly)]
    public async Task<IActionResult> PickupOrder(int id)
    {
        try { return Ok(new ApiResponse<object> { Message = await _svc.Pickup(id, CurrentUserId) }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpGet("warnings")]
    [Authorize(Policy = Policies.AdminOrReception)]
    public async Task<IActionResult> GetOrderWarnings(int warnDays = 3) => Ok(new ApiResponse<OrderWarningListDto> { Data = await _svc.GetWarnings(warnDays) });
}
