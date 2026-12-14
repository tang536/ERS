namespace ERental.Data;

internal static class AppClock
{
    internal static Func<DateTime>? TestOverride { get; set; }

    public static DateTime Now => TestOverride?.Invoke() ?? DateTime.Now;

    public static DateTime Today => Now.Date;

    public static DateTime UtcNow => TestOverride?.Invoke().ToUniversalTime() ?? DateTime.UtcNow;
}
