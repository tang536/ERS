using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using ERental.Services;
using ERental.Data;

namespace ERental.Models;

[Table("message")]
public class AppMessage
{
    private const string TypeCustomer = "customer";
    private const string TypeStaff = "staff";
    private const int MaxRefType = 20;
    private const int MaxRefId = 60;
    private const int MaxTitle = 120;
    private const int MaxContent = 500;
    private const int MaxLevel = 10;
    private const int MaxLink = 120;

    [Key]
    [Column("message_id")]
    public int MessageId { get; init; }

    [Required, MaxLength(10)]
    [Column("receiver_type")]
    public string ReceiverType { get; init; } = string.Empty;

    [Column("receiver_id")]
    public int ReceiverId { get; init; }

    [Required, MaxLength(MaxRefType)]
    [Column("ref_type")]
    public string RefType { get; init; } = string.Empty;

    [MaxLength(MaxRefId)]
    [Column("ref_id")]
    public string? RefId { get; init; }

    [MaxLength(MaxTitle)]
    [Column("title")]
    public string Title { get; private set; } = string.Empty;

    [MaxLength(MaxContent)]
    [Column("content")]
    public string Content { get; private set; } = string.Empty;

    [MaxLength(MaxLevel)]
    [Column("level")]
    public string? Level { get; private set; }

    [MaxLength(MaxLink)]
    [Column("link")]
    public string? Link { get; private set; }

    [Column("is_read")]
    public bool IsRead { get; private set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; private set; } = AppClock.Now;

    [Column("read_at")]
    public DateTime? ReadAt { get; private set; }

    [Column("dismissed_at")]
    public DateTime? DismissedAt { get; private set; }

    public static AppMessage Create(
        (string ReceiverType, int ReceiverId) receiver,
        (string RefType, string? RefId) biz,
        (string Title, string Content) body,
        (string? Level, string? Link) options = default)
    {
        var (receiverType, receiverId) = receiver;
        var (refType, refId) = biz;
        var (title, content) = body;
        var (level, link) = options;

        if (receiverType is not (TypeCustomer or TypeStaff)) throw new BusinessException("接收人类型只能是 customer 或 staff");
        if (receiverId <= 0) throw new BusinessException("接收人 ID 无效");
        if (string.IsNullOrWhiteSpace(refType) || refType.Length > MaxRefType)
            throw new BusinessException("消息业务类型无效");
        if ((refId?.Length ?? 0) > MaxRefId) throw new BusinessException("消息业务 ID 过长");
        if ((level?.Length ?? 0) > MaxLevel) throw new BusinessException("消息级别值过长");
        if ((link?.Length ?? 0) > MaxLink) throw new BusinessException("消息跳转链接过长");

        return new AppMessage
        {
            ReceiverType = receiverType,
            ReceiverId = receiverId,
            RefType = refType,
            RefId = string.IsNullOrWhiteSpace(refId) ? null : refId,
            Title = Clip(title, MaxTitle),
            Content = Clip(content, MaxContent),
            Level = string.IsNullOrWhiteSpace(level) ? null : level,
            Link = string.IsNullOrWhiteSpace(link) ? null : link,
        };
    }

    public void Refresh(string title, string content, string? level, string? link, bool keepReadState = false)
    {
        var contentChanged = !string.Equals(Title, Clip(title, MaxTitle), StringComparison.Ordinal)
                          || !string.Equals(Content, Clip(content, MaxContent), StringComparison.Ordinal);

        Title = Clip(title, MaxTitle);
        Content = Clip(content, MaxContent);
        Level = string.IsNullOrWhiteSpace(level) ? null : level;
        Link = string.IsNullOrWhiteSpace(link) ? null : link;

        if (keepReadState || !contentChanged) return;

        IsRead = false;
        ReadAt = null;
        CreatedAt = AppClock.Now;
    }

    public void MarkRead(DateTime? at = null)
    {
        if (IsRead) return;
        IsRead = true;
        ReadAt = at ?? AppClock.Now;
    }

    public void Dismiss(DateTime? at = null)
    {
        if (DismissedAt.HasValue) return;
        DismissedAt = at ?? AppClock.Now;
    }

    private static string Clip(string? text, int max)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        if (text.Length <= max) return text;
        var cut = max;
        if (char.IsHighSurrogate(text[cut - 1])) cut--;
        return text[..cut];
    }
}
