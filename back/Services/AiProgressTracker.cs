using System.Collections.Concurrent;
using ERental.Data;

namespace ERental.Services;

public class AiProgressState
{
    public string State { get; set; } = "running";

    public int Percent { get; set; }

    public string Stage { get; set; } = string.Empty;

    public string? Message { get; set; }

    public DateTime UpdatedAt { get; set; } = AppClock.UtcNow;
}

public class AiProgressTracker
{
    private readonly ConcurrentDictionary<string, AiProgressState> _map = new();

    private const int MaxEntries = 512;

    private AiProgressState Entry(string jobId)
    {
        var s = _map.GetOrAdd(jobId, _ => new AiProgressState { UpdatedAt = AppClock.UtcNow });
        EvictIfNeeded();
        return s;
    }

    private void EvictIfNeeded()
    {
        if (_map.Count <= MaxEntries) return;
        var excess = _map.Count - MaxEntries + 32;
        foreach (var kv in _map.OrderBy(p => p.Value.UpdatedAt).Take(excess))
            _map.TryRemove(kv.Key, out _);
    }

    public void Begin(string jobId) { Entry(jobId); }

    public void Report(string jobId, int percent, string stage)
    {
        if (string.IsNullOrEmpty(jobId)) return;
        var s = Entry(jobId);
        s.Percent = Math.Max(s.Percent, Math.Clamp(percent, 0, 99));
        s.Stage = stage;
        s.UpdatedAt = AppClock.UtcNow;
    }

    public void Complete(string jobId, string url)
    {
        if (string.IsNullOrEmpty(jobId)) return;
        var s = Entry(jobId);
        s.State = "done";
        s.Percent = 100;
        s.Stage = "生成完成";
        s.Message = url;
        s.UpdatedAt = AppClock.UtcNow;
    }

    public void Fail(string jobId, string message)
    {
        if (string.IsNullOrEmpty(jobId)) return;
        var s = Entry(jobId);
        s.State = "error";
        s.Stage = "生成失败";
        s.Message = message;
        s.UpdatedAt = AppClock.UtcNow;
    }

    public AiProgressState? Get(string jobId)
    {
        if (string.IsNullOrEmpty(jobId)) return null;
        if (_map.TryGetValue(jobId, out var s))
        {
            if (AppClock.UtcNow - s.UpdatedAt > TimeSpan.FromMinutes(30))
            {
                _map.TryRemove(jobId, out _);
                return null;
            }
            return s;
        }
        foreach (var kv in _map)
            if (AppClock.UtcNow - kv.Value.UpdatedAt > TimeSpan.FromMinutes(30)) _map.TryRemove(kv.Key, out _);
        return null;
    }
}
