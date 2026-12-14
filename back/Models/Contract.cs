using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ERental.Models;

[Table("contract")]
public class Contract
{
    public const string StatusSigned = "已签署";

    [Key]
    [Column("contract_id")]
    public int ContractId { get; init; }

    [Required, MaxLength(40)]
    [Column("contract_no")]
    public string ContractNo { get; private set; } = string.Empty;

    [Column("order_id")]
    public int OrderId { get; private set; }

    [ForeignKey(nameof(OrderId))]
    public RentalOrder? RentalOrder { get; init; }

    [Column("customer_id")]
    public int CustomerId { get; private set; }

    [MaxLength(20)]
    [Column("version")]
    public string Version { get; private set; } = "v1";

    [MaxLength(64)]
    [Column("content_hash")]
    public string ContentHash { get; private set; } = string.Empty;

    [Column("content", TypeName = "text")]
    public string Content { get; private set; } = string.Empty;

    [MaxLength(255)]
    [Column("signature_url")]
    public string? SignatureUrl { get; private set; }

    [Column("sign_time")]
    public DateTime SignTime { get; private set; }

    [MaxLength(45)]
    [Column("sign_ip")]
    public string? SignIp { get; private set; }

    [MaxLength(10)]
    [Column("status")]
    public string Status { get; private set; } = StatusSigned;

    public static Contract Sign(string contractNo, int orderId, int customerId, string version,
        string content, string contentHash, string signatureUrl, string? signIp, DateTime signTime) => new()
        {
            ContractNo = contractNo,
            OrderId = orderId,
            CustomerId = customerId,
            Version = version,
            Content = content,
            ContentHash = contentHash,
            SignatureUrl = signatureUrl,
            SignTime = signTime,
            SignIp = signIp,
            Status = StatusSigned,
        };
}
