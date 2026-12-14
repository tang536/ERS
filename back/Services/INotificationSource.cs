namespace ERental.Services;

public interface INotificationSource
{
    Task SyncAsync(string receiverType, int receiverId);
}
