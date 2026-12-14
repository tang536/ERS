using ERental.Data;
using ERental.DTOs;
using ERental.Models;
using Microsoft.EntityFrameworkCore;

namespace ERental.Services;

public class MessageService(AppDbContext db, ILogger<MessageService> logger)
{
    private readonly AppDbContext _db = db;
    private readonly ILogger<MessageService> _logger = logger;

    public async Task SendAsync(
        (string ReceiverType, int ReceiverId) receiver,
        (string RefType, string? RefId) biz,
        (string Title, string Content) body,
        (string? Level, string? Link, bool KeepReadStateOnChange) options = default)
    {
        var (receiverType, receiverId) = receiver;
        var (refType, refId) = biz;
        var (level, link, keepReadStateOnChange) = options;

        try
        {
            await UpsertAsync(receiver, biz, body, (level, link, keepReadStateOnChange, true));
        }
        catch (DbUpdateException)
        {
            foreach (var pending in _db.ChangeTracker.Entries<AppMessage>().Where(e => e.State == EntityState.Added).ToList())
                pending.State = EntityState.Detached;

            try
            {
                await UpsertAsync(receiver, biz, body, (level, link, keepReadStateOnChange, false));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "推送消息失败（{ReceiverType}/{ReceiverId}/{RefType}/{RefId}）", receiverType, receiverId, refType, refId);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "推送消息失败（{ReceiverType}/{ReceiverId}/{RefType}/{RefId}）", receiverType, receiverId, refType, refId);
        }
    }

    private async Task UpsertAsync(
        (string ReceiverType, int ReceiverId) receiver,
        (string RefType, string? RefId) biz,
        (string Title, string Content) body,
        (string? Level, string? Link, bool KeepReadStateOnChange, bool InsertIfMissing) options)
    {
        var (receiverType, receiverId) = receiver;
        var (refType, refId) = biz;
        var (title, content) = body;
        var (level, link, keepReadStateOnChange, insertIfMissing) = options;

        var key = string.IsNullOrWhiteSpace(refId) ? null : refId;

        var existing = await _db.Messages.FirstOrDefaultAsync(m =>
            m.ReceiverType == receiverType && m.ReceiverId == receiverId && m.RefType == refType && m.RefId == key);

        if (existing is null)
        {
            if (!insertIfMissing) return;
            _db.Messages.Add(AppMessage.Create(receiver, (refType, key), body, (level, link)));
        }
        else
        {
            existing.Refresh(title, content, level, link, keepReadStateOnChange);
        }

        await _db.SaveChangesAsync();
    }

    public const int MaxPageSize = 200;

    public const int DefaultPageSize = 50;

    public async Task<NotificationListDto> ListAsync(string receiverType, int receiverId, int page = 1, int pageSize = DefaultPageSize)
    {
        page = page < 1 ? 1 : page;
        pageSize = pageSize <= 0 ? DefaultPageSize : Math.Min(pageSize, MaxPageSize);

        var scope = _db.Messages.AsNoTracking().Where(m => m.ReceiverType == receiverType && m.ReceiverId == receiverId && m.DismissedAt == null);

        var rows = await scope.OrderByDescending(m => m.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize).Select(m => new
        {
            m.MessageId,
            m.RefType,
            m.RefId,
            m.Title,
            m.Content,
            m.Level,
            m.Link,
            m.IsRead,
            m.CreatedAt,
            m.ReadAt
        })
            .ToListAsync();

        var unread = await scope.CountAsync(m => !m.IsRead);
        var total = await scope.CountAsync();

        return new NotificationListDto
        {
            Items = rows.Select(m => new NotificationDto
            {
                MessageId = m.MessageId,
                Id = string.IsNullOrEmpty(m.RefId) ? m.RefType : $"{m.RefType}-{m.RefId}",
                Level = m.Level ?? "info",
                Category = NotificationCategories.Of(m.RefType),
                Title = m.Title,
                Description = m.Content,
                Time = m.CreatedAt,
                Link = m.Link,
                IsRead = m.IsRead,
                ReadTime = m.ReadAt
            }).ToList(),
            Unread = unread,
            Total = total,
            Page = page,
            PageSize = pageSize
        };
    }

    public async Task MarkReadAsync(string receiverType, int receiverId, List<int>? ids)
    {
        if (ids is { Count: 1 })
        {
            var one = await _db.Messages.FirstOrDefaultAsync(m =>
                m.MessageId == ids[0] && m.ReceiverType == receiverType && m.ReceiverId == receiverId);
            if (one is null) return;
            one.MarkRead();
            await _db.SaveChangesAsync();
            return;
        }

        var q = _db.Messages.Where(m => m.ReceiverType == receiverType && m.ReceiverId == receiverId && !m.IsRead);
        if (ids is { Count: > 0 }) q = q.Where(m => ids.Contains(m.MessageId));

        var now = AppClock.Now;
        await q.ExecuteUpdateAsync(s => s.SetProperty(m => m.IsRead, true).SetProperty(m => m.ReadAt, now));
    }

    public async Task<int> DismissAsync(string receiverType, int receiverId, List<int>? ids)
    {
        if (ids is { Count: 1 })
        {
            var one = await _db.Messages.FirstOrDefaultAsync(m =>
                m.MessageId == ids[0] && m.ReceiverType == receiverType && m.ReceiverId == receiverId);
            if (one is null || one.DismissedAt.HasValue) return 0;
            one.Dismiss();
            await _db.SaveChangesAsync();
            return 1;
        }

        var q = _db.Messages.Where(m => m.ReceiverType == receiverType && m.ReceiverId == receiverId && m.DismissedAt == null);
        if (ids is { Count: > 0 }) q = q.Where(m => ids.Contains(m.MessageId));

        var now = AppClock.Now;
        return await q.ExecuteUpdateAsync(s => s.SetProperty(m => m.DismissedAt, now));
    }
}
