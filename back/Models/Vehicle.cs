using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using ERental.Services;

namespace ERental.Models;

[Table("vehicle")]
public class Vehicle
{
    [Key]
    [Column("vehicle_id")]
    public int VehicleId { get; init; }

    [Required, MaxLength(20)]
    [Column("vehicle_no")]
    public string VehicleNo { get; private set; } = string.Empty;

    [MaxLength(30)]
    [Column("frame_number")]
    public string? FrameNumber { get; private set; }

    [MaxLength(20)]
    [Column("brand")]
    public string? Brand { get; private set; }

    [Column("buy_time")]
    public DateTime? BuyTime { get; private set; }

    [Column("buy_price", TypeName = "decimal(10,2)")]
    public decimal? BuyPrice { get; private set; }

    [ConcurrencyCheck]
    [MaxLength(10)]
    [Column("vehicle_status")]
    public string VehicleStatus { get; private set; } = "空闲";

    [MaxLength(100)]
    [Column("qr_code")]
    public string? QrCode { get; private set; }

    [Column("daily_rent", TypeName = "decimal(10,2)")]
    public decimal? DailyRent { get; private set; }

    [Column("deposit", TypeName = "decimal(10,2)")]
    public decimal? Deposit { get; private set; }

    [MaxLength(255)]
    [Column("image_url")]
    public string? ImageUrl { get; private set; }

    private readonly List<RentalOrder> _rentalOrders = [];
    [JsonIgnore] public IReadOnlyCollection<RentalOrder> RentalOrders => _rentalOrders;
    private readonly List<MaintenanceOrder> _maintenanceOrders = [];
    [JsonIgnore] public IReadOnlyCollection<MaintenanceOrder> MaintenanceOrders => _maintenanceOrders;
    public static Vehicle Create(
        (string VehicleNo, string? FrameNumber, string? Brand) basic,
        (DateTime? BuyTime, decimal? BuyPrice) purchase,
        (decimal? DailyRent, decimal? Deposit) pricing,
        (string VehicleStatus, string? ImageUrl) state)
    {
        var (vehicleNo, frameNumber, brand) = basic;
        var (buyTime, buyPrice) = purchase;
        var (dailyRent, deposit) = pricing;
        var (vehicleStatus, imageUrl) = state;

        if (string.IsNullOrWhiteSpace(vehicleNo)) throw new BusinessException("车辆编号不能为空");
        if (string.IsNullOrWhiteSpace(vehicleStatus)) throw new BusinessException("车辆状态不能为空");
        if (buyPrice is < 0 || dailyRent is < 0 || deposit is < 0) throw new BusinessException("车辆购置价、日租金与押金不能为负数");

        return new Vehicle
        {
            VehicleNo = vehicleNo.Trim(),
            FrameNumber = Normalize(frameNumber),
            Brand = Normalize(brand),
            BuyTime = buyTime,
            BuyPrice = buyPrice,
            VehicleStatus = vehicleStatus,
            DailyRent = dailyRent,
            Deposit = deposit,
            ImageUrl = Normalize(imageUrl),
        };
    }

    public void ApplyProfile(string vehicleNo, string? frameNumber, string? brand, DateTime? buyTime, decimal? buyPrice, decimal? dailyRent, decimal? deposit)
    {
        VehicleNo = vehicleNo.Trim();
        FrameNumber = Normalize(frameNumber);
        Brand = Normalize(brand);
        if (buyTime is not null) BuyTime = buyTime;
        BuyPrice = buyPrice;
        DailyRent = dailyRent;
        Deposit = deposit;
    }

    public void ChangeStatus(string status) => VehicleStatus = status;

    public void SetBrand(string? brand) => Brand = Normalize(brand);

    public void SetDailyRent(decimal? dailyRent) => DailyRent = dailyRent;

    public void SetDeposit(decimal? deposit) => Deposit = deposit;

    public void SetImage(string? url) => ImageUrl = Normalize(url);

    public void AssignQrCode(string qrCode) => QrCode = qrCode;

    private static string? Normalize(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
