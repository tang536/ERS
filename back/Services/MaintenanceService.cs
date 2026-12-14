using System.Data;
using ERental.Data;
using ERental.DTOs;
using ERental.Models;
using Microsoft.EntityFrameworkCore;

namespace ERental.Services;

public class MaintenanceService(AppDbContext db, ImageStorage images, LogService logs, ILogger<MaintenanceService> logger)
{
    private readonly AppDbContext _db = db;
    private readonly ImageStorage _images = images;
    private readonly LogService _logs = logs;
    private readonly ILogger<MaintenanceService> _logger = logger;

    public async Task<string> SaveImage(IFormFile? file) => await _images.SaveAsync(file, "maintenance");

    public async Task<List<MaintenanceOrderDto>> GetAll(string? status = null)
    {
        var q = _db.MaintenanceOrders.AsNoTracking().AsQueryable();
        if (!string.IsNullOrEmpty(status)) q = q.Where(m => m.Status == status);

        return await q.OrderByDescending(m => m.CreateTime).Take(Paging.MaxUnpagedRows).Select(m => new MaintenanceOrderDto
        {
            WorkOrderId = m.WorkOrderId,
            WorkOrderNo = m.WorkOrderNo,
            VehicleId = m.VehicleId,
            VehicleNo = m.Vehicle != null ? m.Vehicle.VehicleNo : "",
            Brand = m.Vehicle != null ? m.Vehicle.Brand : null,
            FaultType = m.FaultType,
            FaultDescription = m.FaultDescription,
            MaintainFee = m.MaintainFee,
            Status = m.Status,
            CreateTime = m.CreateTime,
            FinishTime = m.FinishTime,
            OperatorId = m.OperatorId,
            FaultImage = m.FaultImage
        })
            .ToListAsync();
    }

    public async Task<MaintenanceOrderDto> Create(CreateMaintenanceRequest req, int? operatorId)
    {
        var v = await _db.Vehicles.AsNoTracking().FirstOrDefaultAsync(x => x.VehicleId == req.VehicleId) ?? throw new BusinessException("车辆不存在，请重新选择");

        if (v.VehicleStatus == "报废") throw new BusinessException($"车辆 {v.VehicleNo} 已报废，不能创建维保工单");
        if (v.VehicleStatus == "在租") throw new BusinessException($"车辆 {v.VehicleNo} 正在租赁中，请先完成归还结算再送修");

        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await DbRowLock.PrepareAsync(_db);

            if (!await VehicleStateGuard.TryEnterMaintenanceAsync(_db, req.VehicleId))
            {
                var latest = await _db.Vehicles.AsNoTracking().FirstOrDefaultAsync(x => x.VehicleId == req.VehicleId);
                var why = latest == null ? "已被删除" : latest.VehicleStatus switch
                {
                    "在租" => "刚被顾客租走，请先完成归还结算",
                    "报废" => "刚被报废",
                    _ => "状态已变更"
                };
                throw new BusinessException($"车辆 {v.VehicleNo} {why}，请重新选择");
            }

            var m = MaintenanceOrder.Report(await NextWorkOrderNoAsync(), req.VehicleId, req.FaultType, req.FaultDescription, req.FaultImage, operatorId);

            _db.MaintenanceOrders.Add(m);
            await _db.SaveChangesAsync();
            await tx.CommitAsync();

            return new MaintenanceOrderDto
            {
                WorkOrderId = m.WorkOrderId,
                WorkOrderNo = m.WorkOrderNo,
                VehicleId = m.VehicleId,
                VehicleNo = v.VehicleNo,
                Brand = v.Brand,
                FaultType = m.FaultType,
                FaultDescription = m.FaultDescription,
                MaintainFee = m.MaintainFee,
                Status = m.Status,
                CreateTime = m.CreateTime,
                OperatorId = m.OperatorId,
                FaultImage = m.FaultImage
            };
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
    }

    public async Task Complete(int id, decimal fee)
    {
        if (fee < 0) throw new BusinessException("维修费不能为负数");

        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await DbRowLock.PrepareAsync(_db);

            var m = await DbRowLock.LockWorkOrderAsync(_db, id) ?? throw new BusinessException("工单不存在");
            m.Complete(fee, AppClock.Now);
            await _db.SaveChangesAsync();

            await VehicleStateGuard.TryReleaseAfterMaintenanceAsync(_db, m.VehicleId, id);

            await tx.CommitAsync();

            try
            {
                await _logs.WriteLog(null,
                    $"工单 {m.WorkOrderNo}（{m.FaultType}）完工，维修费 ¥{fee:0.00}，车辆 ID {m.VehicleId}",
                    "维保审计", "成功");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "工单 {WorkOrderNo} 完工审计写入失败", m.WorkOrderNo);
            }
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
    }

    public async Task Update(int id, UpdateMaintenanceRequest req)
    {
        var m = await _db.MaintenanceOrders.AsNoTracking().FirstOrDefaultAsync(x => x.WorkOrderId == id) ?? throw new BusinessException("工单不存在");
        if (m.Status == "已完成") throw new BusinessException("已完成的工单不可编辑");

        var faultDesc = (req.FaultDescription ?? "").Trim();
        if (string.IsNullOrWhiteSpace(faultDesc)) throw new BusinessException("故障描述不能为空");
        var faultType = string.IsNullOrWhiteSpace(req.FaultType) ? "其他" : req.FaultType.Trim();
        var faultImage = string.IsNullOrWhiteSpace(req.FaultImage) ? null : req.FaultImage.Trim();

        var changed = await _db.Database.ExecuteSqlAsync($@"
            UPDATE maintenance_order
               SET fault_type = {faultType},
                   fault_description = {faultDesc},
                   fault_image = {faultImage}
             WHERE work_order_id = {id} AND status <> '已完成'");
        if (changed == 0) throw new BusinessException("该工单已不可编辑");
    }

    public async Task Withdraw(int id)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await DbRowLock.PrepareAsync(_db);

            var m = await DbRowLock.LockWorkOrderAsync(_db, id) ?? throw new BusinessException("工单不存在");
            m.Withdraw();
            await _db.SaveChangesAsync();

            await VehicleStateGuard.TryReleaseAfterMaintenanceAsync(_db, m.VehicleId, id);

            await tx.CommitAsync();
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
    }

    public async Task<List<ScrapRecordDto>> GetScraps() =>
        await _db.ScrapRecords.AsNoTracking().OrderByDescending(s => s.ScrapTime).Take(Paging.MaxUnpagedRows).Select(s => new ScrapRecordDto
        {
            ScrapId = s.ScrapId,
            VehicleId = s.VehicleId,
            VehicleNo = s.Vehicle != null ? s.Vehicle.VehicleNo : "",
            Brand = s.Vehicle != null ? s.Vehicle.Brand : null,
            ScrapReason = s.ScrapReason,
            ScrapTime = s.ScrapTime,
            OperatorId = s.OperatorId
        })
            .ToListAsync();

    public async Task ScrapVehicle(int vehicleId, string reason, int operatorId)
    {
        var v = await _db.Vehicles.AsNoTracking().FirstOrDefaultAsync(x => x.VehicleId == vehicleId) ?? throw new BusinessException("车辆不存在");
        if (v.VehicleStatus == "报废") throw new BusinessException($"车辆 {v.VehicleNo} 已处于报废状态");
        if (v.VehicleStatus == "在租") throw new BusinessException($"车辆 {v.VehicleNo} 正在租赁中，请先完成归还结算");

        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await DbRowLock.PrepareAsync(_db);

            if (!await VehicleStateGuard.TryScrapAsync(_db, vehicleId))
            {
                var latest = await _db.Vehicles.AsNoTracking().FirstOrDefaultAsync(x => x.VehicleId == vehicleId);
                var why = latest == null ? "已被删除" : latest.VehicleStatus switch
                {
                    "在租" => "刚被顾客租走，请先完成归还结算",
                    "报废" => "已处于报废状态",
                    _ => "状态已变更"
                };
                throw new BusinessException($"车辆 {v.VehicleNo} {why}，请刷新后重试");
            }

            _db.ScrapRecords.Add(ScrapRecord.Create(vehicleId, reason, operatorId, AppClock.Now));
            await _db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
    }

    private async Task<string> NextWorkOrderNoAsync()
    {
        for (var i = 0; i < 5; i++)
        {
            var no = "WB" + AppClock.Now.ToString("yyyyMMddHHmmssfff");
            if (!await _db.MaintenanceOrders.AnyAsync(x => x.WorkOrderNo == no)) return no;
            await Task.Delay(2);
        }
        return "WB" + Guid.NewGuid().ToString("N")[..17];
    }
}
