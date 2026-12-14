using ERental.Data;
using ERental.DTOs;
using ERental.Models;
using Microsoft.EntityFrameworkCore;

namespace ERental.Services;

public class VehicleService(AppDbContext db, ImageStorage images, LogService log)
{
    private const string CfgKeyDeposit = "deposit";

    private const string CfgKeyDailyRent = "daily_rent";

    private const string MsgVehicleNotFound = "车辆不存在";

    private readonly AppDbContext _db = db;
    private readonly ImageStorage _images = images;
    private readonly LogService _log = log;

    public async Task<List<VehicleDto>> GetAll(string? status = null, string? keyword = null)
    {
        var q = _db.Vehicles.AsNoTracking();
        if (!string.IsNullOrEmpty(status)) q = q.Where(v => v.VehicleStatus == status);
        if (!string.IsNullOrEmpty(keyword)) q = q.Where(v => v.VehicleNo.Contains(keyword) || v.Brand!.Contains(keyword));
        return (await q.Take(Paging.MaxUnpagedRows).ToListAsync()).Select(VehicleDto.From).ToList();
    }

    public async Task<(List<VehicleDto> Items, int Total)> GetPaged(string? status, string? keyword, string? brand, string? sortBy = null, bool sortDesc = true, int page = 0, int pageSize = 0)
    {
        var q = _db.Vehicles.AsNoTracking();
        if (!string.IsNullOrEmpty(status)) q = q.Where(v => v.VehicleStatus == status);
        if (!string.IsNullOrEmpty(brand)) q = q.Where(v => v.Brand == brand);
        if (!string.IsNullOrEmpty(keyword))
        {
            var k = keyword.Trim();
            q = q.Where(v => v.VehicleNo.Contains(k) || (v.Brand != null && v.Brand.Contains(k)));
        }

        var total = await q.CountAsync();
        var (_, _, skip, take) = Paging.Normalize(page, pageSize);
        var desc = sortDesc;
        var ordered = sortBy?.ToLowerInvariant() switch
        {
            "buytime" => desc ? q.OrderByDescending(v => v.BuyTime) : q.OrderBy(v => v.BuyTime),
            "buyprice" => desc ? q.OrderByDescending(v => v.BuyPrice) : q.OrderBy(v => v.BuyPrice),
            "dailyrent" => desc ? q.OrderByDescending(v => v.DailyRent) : q.OrderBy(v => v.DailyRent),
            CfgKeyDeposit => desc ? q.OrderByDescending(v => v.Deposit) : q.OrderBy(v => v.Deposit),
            _ => q.OrderBy(v => v.VehicleNo),
        };
        var items = take > 0 ? await ordered.Skip(skip).Take(take).ToListAsync() : await ordered.Take(Paging.MaxUnpagedRows).ToListAsync();
        return (items.Select(VehicleDto.From).ToList(), total);
    }

    public async Task<Dictionary<string, int>> GetStatusCountsAsync(string? keyword, string? brand)
    {
        var q = _db.Vehicles.AsQueryable();
        if (!string.IsNullOrEmpty(brand)) q = q.Where(v => v.Brand == brand);
        if (!string.IsNullOrEmpty(keyword))
        {
            var k = keyword.Trim();
            q = q.Where(v => v.VehicleNo.Contains(k) || (v.Brand != null && v.Brand.Contains(k)));
        }
        return await q.GroupBy(v => v.VehicleStatus).Select(g => new { Status = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Status ?? "", x => x.Count);
    }

    public async Task<VehicleDto> GetById(int id)
    {
        var v = await _db.Vehicles.FindAsync(id) ?? throw new BusinessException(MsgVehicleNotFound);
        return VehicleDto.From(v);
    }

    public async Task<VehicleDto> Create(VehicleSaveDto d)
    {
        ValidateProfile(d);
        var v = d.ToEntity();
        if (await _db.Vehicles.AnyAsync(x => x.VehicleNo == v.VehicleNo)) throw new BusinessException("车辆编号已存在，请重新输入");
        if (!string.IsNullOrWhiteSpace(v.FrameNumber) && await _db.Vehicles.AnyAsync(x => x.FrameNumber == v.FrameNumber)) throw new BusinessException("车架号已存在，请重新输入");

        _db.Vehicles.Add(v);
        await _db.SaveChangesAsync();

        v.AssignQrCode(BuildQrCode(v.VehicleId));
        await _db.SaveChangesAsync();
        return VehicleDto.From(v);
    }

    public async Task<BatchVehicleResultDto> CreateBatch(List<VehicleSaveDto> items)
    {
        var result = new BatchVehicleResultDto { Total = items.Count };
        var seenNos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenFrames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var (existingNos, existingFrames) = await CollectExistingKeysAsync();

        var pending = new List<(BatchVehicleItemResult Item, Vehicle Entity)>();

        for (var i = 0; i < items.Count; i++)
        {
            var item = new BatchVehicleItemResult { Index = i, VehicleNo = items[i]?.VehicleNo };
            var vehicle = TryPrepareBatchVehicle(items[i], seenNos, seenFrames, existingNos, existingFrames, item);
            if (vehicle != null) pending.Add((item, vehicle));
            result.Items.Add(item);
        }

        if (pending.Count > 0) await SaveBatchAsync(pending);

        result.SuccessCount = result.Items.Count(x => x.Success);
        return result;
    }

    private async Task<(HashSet<string> Nos, HashSet<string> Frames)> CollectExistingKeysAsync()
    {
        var existing = await _db.Vehicles.AsNoTracking().Select(v => new { v.VehicleNo, v.FrameNumber }).ToListAsync();
        var nos = existing.Select(x => x.VehicleNo).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var frames = existing.Where(x => !string.IsNullOrWhiteSpace(x.FrameNumber)).Select(x => x.FrameNumber!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (nos, frames);
    }

    private Vehicle? TryPrepareBatchVehicle(VehicleSaveDto? dto, HashSet<string> seenNos, HashSet<string> seenFrames, HashSet<string> existingNos, HashSet<string> existingFrames, BatchVehicleItemResult item)
    {
        try
        {
            var v = BuildBatchVehicle(dto, seenNos, seenFrames, existingNos, existingFrames);
            _db.Vehicles.Add(v);
            return v;
        }
        catch (Exception ex)
        {
            item.Success = false;
            item.Error = ErrorText.Safe(ex);
            return null;
        }
    }

    private static Vehicle BuildBatchVehicle(VehicleSaveDto? dto, HashSet<string> seenNos, HashSet<string> seenFrames, HashSet<string> existingNos, HashSet<string> existingFrames)
    {
        if (dto == null) throw new BusinessException("车辆数据为空");
        ValidateProfile(dto);
        var v = dto.ToEntity();
        if (v.VehicleStatus == VehicleStatuses.Rented) v.ChangeStatus(VehicleStatuses.Idle);

        EnsureNotRepeatedInBatch(v.VehicleNo, seenNos, "本批次内车辆编号重复：");
        EnsureNotRepeatedInBatch(v.FrameNumber, seenFrames, "本批次内车架号重复：");

        if (existingNos.Contains(v.VehicleNo)) throw new BusinessException("车辆编号已存在，请重新输入");
        if (!string.IsNullOrWhiteSpace(v.FrameNumber) && existingFrames.Contains(v.FrameNumber)) throw new BusinessException("车架号已存在，请重新输入");
        return v;
    }

    private static void EnsureNotRepeatedInBatch(string? value, HashSet<string> seen, string messagePrefix)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        if (seen.Add(value)) return;
        throw new BusinessException($"{messagePrefix}{value}");
    }

    private async Task SaveBatchAsync(List<(BatchVehicleItemResult Item, Vehicle Entity)> pending)
    {
        await using var tx = await _db.Database.BeginTransactionAsync();
        try
        {
            await _db.SaveChangesAsync();
            AssignBatchQrCodes(pending);
            await _db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync();
            MarkBatchFailed(pending, ErrorText.Safe(ex));
            _db.ChangeTracker.Clear();
        }
    }

    private static void AssignBatchQrCodes(List<(BatchVehicleItemResult Item, Vehicle Entity)> pending)
    {
        foreach (var (item, v) in pending)
        {
            v.AssignQrCode(BuildQrCode(v.VehicleId));
            item.VehicleId = v.VehicleId;
            item.Success = true;
        }
    }

    private static void MarkBatchFailed(List<(BatchVehicleItemResult Item, Vehicle Entity)> pending, string error)
    {
        foreach (var (item, _) in pending)
        {
            item.Success = false;
            item.VehicleId = null;
            item.Error = error;
        }
    }

    public async Task Update(int id, VehicleSaveDto d, int? operatorId = null)
    {
        var exist = await _db.Vehicles.FindAsync(id) ?? throw new BusinessException(MsgVehicleNotFound);
        ValidateProfile(d);

        if (await _db.Vehicles.AnyAsync(x => x.VehicleNo == d.VehicleNo && x.VehicleId != id)) throw new BusinessException("车辆编号已存在，请重新输入");
        if (!string.IsNullOrWhiteSpace(d.FrameNumber) && await _db.Vehicles.AnyAsync(x => x.FrameNumber == d.FrameNumber && x.VehicleId != id)) throw new BusinessException("车架号已存在，请重新输入");
        if (exist.VehicleStatus == "在租" && d.VehicleStatus != "在租") throw new BusinessException($"车辆 {exist.VehicleNo} 正在租赁中，请先完成归还结算再修改状态");
        if (d.VehicleStatus == VehicleStatuses.Rented && exist.VehicleStatus != VehicleStatuses.Rented) throw new BusinessException("「在租」状态由开单流程自动生成，不能手工设置；如需出租请在「创建租赁订单」中开单");

        var before = exist.VehicleStatus;
        exist.ApplyProfile(d.VehicleNo, d.FrameNumber, d.Brand, d.BuyTime, d.BuyPrice, d.DailyRent, d.Deposit);
        exist.ChangeStatus(d.VehicleStatus);
        if (!string.IsNullOrWhiteSpace(d.ImageUrl)) exist.SetImage(d.ImageUrl);
        if (string.IsNullOrWhiteSpace(exist.QrCode)) exist.AssignQrCode(BuildQrCode(exist.VehicleId));
        await _db.SaveChangesAsync();

        if (before != exist.VehicleStatus) await _log.WriteLog(operatorId, $"变更车辆状态（档案编辑）：{exist.VehicleNo}（{before} → {exist.VehicleStatus}）", "车辆管理", "成功");
    }

    public async Task<BatchVehicleResultDto> UpdateBatch(BatchVehicleUpdateDto dto, int? operatorId = null)
    {
        var result = new BatchVehicleResultDto { Total = dto.Ids.Count };

        foreach (var id in dto.Ids.Distinct())
        {
            var item = new BatchVehicleItemResult { Index = id, VehicleId = id };
            try
            {
                await ApplyBatchUpdateAsync(id, dto, operatorId, item);
            }
            catch (Exception ex)
            {
                item.Success = false;
                item.Error = ex.Message;
            }
            result.Items.Add(item);
        }

        await _db.SaveChangesAsync();
        result.SuccessCount = result.Items.Count(x => x.Success);
        return result;
    }

    private async Task ApplyBatchUpdateAsync(int id, BatchVehicleUpdateDto dto, int? operatorId, BatchVehicleItemResult item)
    {
        var v = await _db.Vehicles.FindAsync(id) ?? throw new BusinessException(MsgVehicleNotFound);
        item.VehicleNo = v.VehicleNo;

        ValidateBatchStatusChange(v, dto);
        ValidateBatchFields(dto);

        var before = v.VehicleStatus;
        if (dto.ApplyStatus) v.ChangeStatus(dto.VehicleStatus!);
        if (dto.ApplyBrand) v.SetBrand(dto.Brand);
        if (dto.ApplyDailyRent) v.SetDailyRent(dto.DailyRent);
        if (dto.ApplyDeposit) v.SetDeposit(dto.Deposit);
        if (!string.IsNullOrWhiteSpace(v.ImageUrl)) v.SetImage(v.ImageUrl);
        if (string.IsNullOrWhiteSpace(v.QrCode)) v.AssignQrCode(BuildQrCode(v.VehicleId));

        await LogBatchStatusChangeAsync(v, dto, before, operatorId);

        item.Success = true;
    }

    private static void ValidateBatchStatusChange(Vehicle v, BatchVehicleUpdateDto dto)
    {
        if (!dto.ApplyStatus) return;

        if (!VehicleStatuses.IsValid(dto.VehicleStatus!)) throw new BusinessException(VehicleStatuses.InvalidMessage());
        if (v.VehicleStatus == "在租" && dto.VehicleStatus != "在租") throw new BusinessException("车辆正在租赁中，请先完成归还结算再修改状态");
        if (dto.VehicleStatus == VehicleStatuses.Rented) throw new BusinessException("「在租」状态由开单流程自动生成，不能手工设置");
        if (v.VehicleStatus == "报废" && dto.VehicleStatus != "报废") throw new BusinessException("车辆已报废，不可再恢复为可租赁状态");
    }

    private static void ValidateBatchFields(BatchVehicleUpdateDto dto)
    {
        if (dto is { ApplyDailyRent: true, DailyRent: < 0 }) throw new BusinessException("日租金不能为负数");
        if (dto is { ApplyDeposit: true, Deposit: < 0 }) throw new BusinessException("押金不能为负数");
        if (dto.ApplyBrand && string.IsNullOrWhiteSpace(dto.Brand)) throw new BusinessException("品牌不能为空");
    }

    private async Task LogBatchStatusChangeAsync(Vehicle v, BatchVehicleUpdateDto dto, string before, int? operatorId)
    {
        if (!dto.ApplyStatus || before == v.VehicleStatus) return;
        await _log.WriteLog(operatorId, $"变更车辆状态（批量编辑）：{v.VehicleNo}（{before} → {v.VehicleStatus}）", "车辆管理", "成功");
    }

    public async Task<string?> SetImage(int id, IFormFile? file)
    {
        var v = await _db.Vehicles.FindAsync(id) ?? throw new BusinessException(MsgVehicleNotFound);
        var oldUrl = v.ImageUrl;
        var url = file is { Length: > 0 } ? await _images.SaveAsync(file, "vehicle") : null;
        v.SetImage(url);

        await _db.SaveChangesAsync();
        if (!string.Equals(oldUrl, v.ImageUrl, StringComparison.OrdinalIgnoreCase)) _images.Delete(oldUrl);
        return v.ImageUrl;
    }

    public async Task SetImageUrl(int id, string? url)
    {
        var v = await _db.Vehicles.FindAsync(id) ?? throw new BusinessException(MsgVehicleNotFound);
        var oldUrl = v.ImageUrl;
        var trimmed = url?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(trimmed) && !trimmed.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase)) throw new BusinessException("车辆图片只支持本站已上传的图片（/uploads/ 路径）");
        v.SetImage(trimmed);

        await _db.SaveChangesAsync();
        if (!string.Equals(oldUrl, trimmed, StringComparison.OrdinalIgnoreCase))
        {
            _images.Delete(oldUrl);
        }
    }

    public async Task<List<PopularVehicleDto>> GetPopular(int days = 30, int limit = 6)
    {
        days = Math.Clamp(days, 1, 365);
        limit = Math.Clamp(limit, 1, Paging.MaxPageSize);
        var since = AppClock.Now.AddDays(-days);
        var ranked = await _db.RentalOrders.AsNoTracking().Where(o => o.CreateTime >= since && o.OrderStatus != "已取消").GroupBy(o => o.VehicleId).Select(g => new { VehicleId = g.Key, OrderCount = g.Count() }).OrderByDescending(x => x.OrderCount).Take(limit).ToListAsync();

        var ids = ranked.Select(x => x.VehicleId).ToList();
        var vehicles = await _db.Vehicles.AsNoTracking().Where(v => ids.Contains(v.VehicleId)).ToListAsync();

        if (vehicles.Count == 0)
            vehicles = await _db.Vehicles.AsNoTracking().Where(v => v.VehicleStatus == VehicleStatuses.Idle).OrderBy(v => v.VehicleNo).Take(limit).ToListAsync();

        var cfgs = await _db.SystemConfigs.Where(c => c.ConfigKey == CfgKeyDailyRent || c.ConfigKey == CfgKeyDeposit).ToListAsync();
        var globalRent = ConfigValue.Decimal(cfgs, CfgKeyDailyRent, PricingResolver.FallbackDailyRent);
        var globalDeposit = ConfigValue.Decimal(cfgs, CfgKeyDeposit, PricingResolver.FallbackDeposit);

        return [.. vehicles.Select(v=>new PopularVehicleDto
        {
            VehicleId=v.VehicleId,
            VehicleNo=v.VehicleNo,
            Brand=v.Brand,
            ImageUrl=v.ImageUrl,
            VehicleStatus=v.VehicleStatus,
            DailyRent=v.DailyRent??globalRent,
            HourlyRent=PricingResolver.HourlyRent(v.DailyRent??globalRent),
            Deposit=v.Deposit??globalDeposit,
            OrderCount=ranked.FirstOrDefault(x=>x.VehicleId==v.VehicleId)?.OrderCount??0
        })
        .OrderByDescending(x=>x.OrderCount)
        .ThenBy(x=>x.VehicleNo)];
    }

    public async Task<List<PopularVehicleDto>> GetCatalog(string? keyword = null)
    {
        var q = _db.Vehicles.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var k = keyword.Trim();
            q = q.Where(v => v.VehicleNo.Contains(k) || v.Brand!.Contains(k));
        }
        var vehicles = await q.OrderBy(v => v.VehicleNo).Take(Paging.MaxUnpagedRows).ToListAsync();

        var since = AppClock.Now.AddDays(-30);
        var counts = await _db.RentalOrders.AsNoTracking().Where(o => o.CreateTime >= since && o.OrderStatus != "已取消").GroupBy(o => o.VehicleId).Select(g => new { VehicleId = g.Key, OrderCount = g.Count() }).ToDictionaryAsync(x => x.VehicleId, x => x.OrderCount);

        var cfgs = await _db.SystemConfigs.Where(c => c.ConfigKey == CfgKeyDailyRent || c.ConfigKey == CfgKeyDeposit).ToListAsync();
        var globalRent = ConfigValue.Decimal(cfgs, CfgKeyDailyRent, PricingResolver.FallbackDailyRent);
        var globalDeposit = ConfigValue.Decimal(cfgs, CfgKeyDeposit, PricingResolver.FallbackDeposit);

        return [.. vehicles.Select(v=>new PopularVehicleDto
        {
            VehicleId=v.VehicleId,
            VehicleNo=v.VehicleNo,
            Brand=v.Brand,
            ImageUrl=v.ImageUrl,
            VehicleStatus=v.VehicleStatus,
            DailyRent=v.DailyRent??globalRent,
            HourlyRent=PricingResolver.HourlyRent(v.DailyRent??globalRent),
            Deposit=v.Deposit??globalDeposit,
            OrderCount=counts.GetValueOrDefault(v.VehicleId)
        })];
    }

    public async Task Delete(int id)
    {
        var v = await _db.Vehicles.FindAsync(id) ?? throw new BusinessException(MsgVehicleNotFound);
        if (v.VehicleStatus == "在租") throw new BusinessException($"车辆 {v.VehicleNo} 正在租赁中，禁止删除");
        if (v.VehicleStatus == "报废") throw new BusinessException($"车辆 {v.VehicleNo} 已报废，档案需永久留存，不可删除");
        if (await _db.RentalOrders.AnyAsync(o => o.VehicleId == id) || await _db.MaintenanceOrders.AnyAsync(m => m.VehicleId == id) || await _db.ScrapRecords.AnyAsync(s => s.VehicleId == id) || await _db.CarCheckLists.AnyAsync(c => c.VehicleId == id)) throw new BusinessException($"车辆 {v.VehicleNo} 存在关联业务记录，档案需留存，不可删除");

        _images.Delete(v.ImageUrl);
        _db.Vehicles.Remove(v);
        await _db.SaveChangesAsync();
    }

    public async Task UpdateStatus(int id, string status, int? operatorId = null)
    {
        var v = await _db.Vehicles.AsNoTracking().FirstOrDefaultAsync(x => x.VehicleId == id) ?? throw new BusinessException(MsgVehicleNotFound);
        if (!VehicleStatuses.IsValid(status)) throw new BusinessException(VehicleStatuses.InvalidMessage());
        if (v.VehicleStatus == "在租" && status != "在租") throw new BusinessException($"车辆 {v.VehicleNo} 正在租赁中，请先完成归还结算再修改状态");
        if (status == VehicleStatuses.Rented && v.VehicleStatus != VehicleStatuses.Rented) throw new BusinessException("「在租」状态由开单流程自动生成，不能手工设置；如需出租请在「创建租赁订单」中开单");
        if (v.VehicleStatus == "报废" && status != "报废") throw new BusinessException($"车辆 {v.VehicleNo} 已报废，不可再恢复为可租赁状态");

        var before = v.VehicleStatus;
        if (before != status)
        {
            var ok = status switch
            {
                VehicleStatuses.Idle => await VehicleStateGuard.TryForceIdleAsync(_db, id),
                VehicleStatuses.Maintenance => await VehicleStateGuard.TryEnterMaintenanceAsync(_db, id),
                VehicleStatuses.Scrapped => await VehicleStateGuard.TryScrapAsync(_db, id),
                _ => false
            };
            if (!ok) throw new BusinessException($"车辆 {v.VehicleNo} 的状态刚被其他操作变更，请刷新后重试");
        }

        await _log.WriteLog(operatorId, $"手动变更车辆状态：{v.VehicleNo}（{before} → {status}）", "车辆管理", "成功");
    }

    private static void ValidateProfile(VehicleSaveDto v)
    {
        if (string.IsNullOrWhiteSpace(v.VehicleNo)) throw new BusinessException("请填写车辆编号");
        if (v.VehicleNo.Length > 20) throw new BusinessException("车辆编号不能超过 20 个字符");
        if (v.VehicleNo.Any(char.IsWhiteSpace)) throw new BusinessException("车辆编号不能包含空格");

        if (!string.IsNullOrWhiteSpace(v.FrameNumber))
        {
            if (v.FrameNumber.Length > 30) throw new BusinessException("车架号不能超过 30 个字符");
            if (!v.FrameNumber.All(ch => char.IsLetterOrDigit(ch) || ch == '-')) throw new BusinessException("车架号只能包含字母、数字或短横线");
        }

        if (!VehicleStatuses.IsValid(v.VehicleStatus)) throw new BusinessException(VehicleStatuses.InvalidMessage());

        if (v.BuyPrice is < 0) throw new BusinessException("购入价不能为负数");

        if (v.DailyRent is < 0) throw new BusinessException("日租金不能为负数");
        if (v.Deposit is < 0) throw new BusinessException("押金不能为负数");
    }

    public async Task<VehicleQrDetailDto> GetByQrCode(string? code)
    {
        var token = ParseQrCode(code);
        if (string.IsNullOrWhiteSpace(token)) throw new BusinessException("二维码内容无法识别，请扫描本系统生成的车辆二维码（或直接输入车辆编号）");

        Vehicle? v = null;
        if (int.TryParse(token, out var id)) v = await _db.Vehicles.AsNoTracking().FirstOrDefaultAsync(x => x.VehicleId == id);
        v ??= await _db.Vehicles.AsNoTracking().FirstOrDefaultAsync(x => x.VehicleNo == token);

        if (v == null) throw new BusinessException($"未找到车辆编号「{token}」对应的车辆档案");

        var orders = await _db.RentalOrders.AsNoTracking().Where(o => o.VehicleId == v.VehicleId).OrderByDescending(o => o.LeaseStart).Take(Paging.MaxUnpagedRows).Select(o => new VehicleOrderBriefDto
        {
            OrderId = o.OrderId,
            OrderNo = o.OrderNo,
            CustomerName = o.Customer != null ? o.Customer.FullName : null,
            ContactPhone = o.Customer != null ? o.Customer.ContactPhone : null,
            LeaseStart = o.LeaseStart,
            LeaseEnd = o.LeaseEnd,
            ActualReturn = o.ActualReturn,
            OrderStatus = o.OrderStatus,
            TotalRent = o.TotalRent,
            Deposit = o.Deposit
        })
            .ToListAsync();

        var current = orders.FirstOrDefault(o => !IsClosed(o.OrderStatus));

        return new VehicleQrDetailDto
        {
            VehicleId = v.VehicleId,
            VehicleNo = v.VehicleNo,
            Brand = v.Brand,
            FrameNumber = v.FrameNumber,
            VehicleStatus = v.VehicleStatus,
            BuyTime = v.BuyTime,
            BuyPrice = v.BuyPrice,
            DailyRent = v.DailyRent,
            Deposit = v.Deposit,
            QrCode = string.IsNullOrWhiteSpace(v.QrCode) ? BuildQrCode(v.VehicleId) : v.QrCode,
            Rented = current != null,
            CurrentOrder = current,
            Orders = orders
        };
    }

    public async Task<List<VehicleOrderBriefDto>> GetOrderHistory(int vehicleId)
    {
        var v = await _db.Vehicles.AsNoTracking().FirstOrDefaultAsync(x => x.VehicleId == vehicleId) ?? throw new BusinessException(MsgVehicleNotFound);
        return (await GetByQrCode(BuildQrCode(v.VehicleId))).Orders;
    }

    public async Task<VehicleArchiveDto> GetArchiveAsync(int vehicleId)
    {
        var v = await _db.Vehicles.AsNoTracking().FirstOrDefaultAsync(x => x.VehicleId == vehicleId) ?? throw new BusinessException(MsgVehicleNotFound);

        var orders = await _db.RentalOrders.AsNoTracking().Where(o => o.VehicleId == vehicleId)
            .OrderByDescending(o => o.LeaseStart).Take(Paging.MaxUnpagedRows)
            .Select(o => new { o.OrderId, o.OrderNo, o.CustomerId, CustomerName = o.Customer!.FullName, o.LeaseStart, o.LeaseEnd, o.TotalRent, o.OrderStatus })
            .ToListAsync();

        var maints = await _db.MaintenanceOrders.AsNoTracking().Where(m => m.VehicleId == vehicleId)
            .OrderByDescending(m => m.CreateTime).Take(Paging.MaxUnpagedRows)
            .Select(m => new { m.WorkOrderNo, m.FaultType, m.FaultDescription, m.MaintainFee, m.Status, m.CreateTime, m.FinishTime })
            .ToListAsync();

        var checks = await _db.CarCheckLists.AsNoTracking().Where(c => c.VehicleId == vehicleId)
            .OrderByDescending(c => c.CheckDate).Take(Paging.MaxUnpagedRows)
            .Select(c => new { c.CheckNo, c.CheckDate, c.SystemStatus, c.ActualStatus, c.IsMatch, c.DifferenceDesc })
            .ToListAsync();

        var scraps = await _db.ScrapRecords.AsNoTracking().Where(s => s.VehicleId == vehicleId)
            .OrderByDescending(s => s.ScrapTime).Take(20)
            .Select(s => new { s.ScrapReason, s.ScrapTime }).ToListAsync();

        var handovers = await _db.OrderHandovers.AsNoTracking()
            .Where(h => _db.RentalOrders.Any(o => o.OrderId == h.OrderId && o.VehicleId == vehicleId))
            .OrderByDescending(h => h.CreateTime).Take(Paging.MaxUnpagedRows)
            .Select(h => new { h.Phase, h.BatteryLevel, h.ConditionNote, h.CreateTime, h.PhotoPaths, h.OrderId })
            .ToListAsync();

        var events = new List<VehicleArchiveEventDto>();
        events.AddRange(orders.Select(o => new VehicleArchiveEventDto
        {
            Time = o.LeaseStart,
            Type = "租赁",
            Title = $"{o.OrderNo} · {o.CustomerName}",
            Detail = $"{o.LeaseStart:yyyy-MM-dd HH:mm} → {o.LeaseEnd:yyyy-MM-dd HH:mm}",
            Amount = o.TotalRent,
            Status = o.OrderStatus,
        }));
        events.AddRange(maints.Select(m => new VehicleArchiveEventDto
        {
            Time = m.FinishTime ?? m.CreateTime,
            Type = "维保",
            Title = $"{m.WorkOrderNo} · {m.FaultType ?? "维修"}",
            Detail = m.FaultDescription,
            Amount = m.MaintainFee,
            Status = m.Status,
        }));
        events.AddRange(checks.Select(c => new VehicleArchiveEventDto
        {
            Time = c.CheckDate,
            Type = "盘点",
            Title = $"{c.CheckNo} · {(c.IsMatch ? "账实一致" : "账实不符")}",
            Detail = c.IsMatch ? $"系统/实际均为 {c.SystemStatus}" : $"系统 {c.SystemStatus} → 实际 {c.ActualStatus}；{c.DifferenceDesc}",
            Status = c.IsMatch ? "一致" : "差异",
        }));
        events.AddRange(handovers.Select(h => new VehicleArchiveEventDto
        {
            Time = h.CreateTime,
            Type = "验车",
            Title = $"{h.Phase}验车 · 订单 #{h.OrderId}",
            Detail = $"电量 {h.BatteryLevel?.ToString() ?? "—"}%{(string.IsNullOrWhiteSpace(h.ConditionNote) ? "" : "；" + h.ConditionNote)}{(string.IsNullOrWhiteSpace(h.PhotoPaths) ? "" : "；照片 " + h.PhotoPaths.Split(',', StringSplitOptions.RemoveEmptyEntries).Length + " 张")}",
            Status = h.Phase,
        }));
        events.AddRange(scraps.Select(s => new VehicleArchiveEventDto
        {
            Time = s.ScrapTime,
            Type = "报废",
            Title = "车辆报废",
            Detail = s.ScrapReason,
            Status = "报废",
        }));

        return new VehicleArchiveDto
        {
            VehicleId = v.VehicleId,
            VehicleNo = v.VehicleNo,
            Brand = v.Brand,
            VehicleStatus = v.VehicleStatus,
            ImageUrl = v.ImageUrl,
            FrameNumber = v.FrameNumber,
            BuyTime = v.BuyTime,
            BuyPrice = v.BuyPrice,
            DailyRent = v.DailyRent,
            Deposit = v.Deposit,
            OrderCount = orders.Count,
            TotalRevenue = Math.Round(orders.Where(o => o.OrderStatus is "已完结" or "租赁中" or "已支付").Sum(o => o.TotalRent), 2),
            MaintenanceCost = Math.Round(maints.Sum(m => m.MaintainFee), 2),
            Events = [.. events.OrderByDescending(e => e.Time).Take(Paging.MaxUnpagedRows)],
        };
    }

    private static bool IsClosed(string status) => status is "已完成" or "已完结" or "已取消";

    private static string BuildQrCode(int vehicleId) => $"ERENTAL:VEHICLE:{vehicleId}";

    private static string ParseQrCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return string.Empty;
        var s = code.Trim();

        const string prefix = "ERENTAL:VEHICLE:";
        if (s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) s = s[prefix.Length..];

        return s.Trim();
    }
}
