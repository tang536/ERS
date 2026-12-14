using System.Collections.Concurrent;
using ERental.Data;

namespace ERental.Services;

public class LoginIpGuard
{
    private readonly record struct FailState(int Count, DateTime? LockUntil, DateTime LastFailAt);

    private readonly ConcurrentDictionary<string, FailState> _states = new();

    private readonly Lock _gate = new();

    private const int Capacity = 4096;

    public bool IsLocked(string ip, out DateTime until)
    {
        lock (_gate)
        {
            if (_states.TryGetValue(ip, out var s) && s.LockUntil is { } u && u > AppClock.Now)
            {
                until = u;
                return true;
            }
            until = default;
            return false;
        }
    }

    public bool RegisterFailure(string ip, int maxFail, int lockMinutes, out DateTime lockUntil)
    {
        lock (_gate)
        {
            var now = AppClock.Now;
            var prev = _states.TryGetValue(ip, out var cur) ? cur : new FailState(0, null, now);
            var expired = prev.LockUntil is { } old && old <= now;
            var count = expired ? 1 : prev.Count + 1;
            var until = count >= maxFail ? now.AddMinutes(lockMinutes) : (DateTime?)null;
            _states[ip] = new FailState(count, until, now);
            TrimIfNeeded(now);
            if (until is { } u)
            {
                lockUntil = u;
                return true;
            }
            lockUntil = default;
            return false;
        }
    }

    public int Remaining(string ip, int maxFail)
    {
        lock (_gate)
        {
            var count = _states.TryGetValue(ip, out var s) ? s.Count : 0;
            return Math.Max(0, maxFail - count);
        }
    }

    public void Reset(string ip)
    {
        lock (_gate) { _states.TryRemove(ip, out _); }
    }

    private void TrimIfNeeded(DateTime now)
    {
        if (_states.Count < Capacity) return;
        foreach (var kv in _states)
        {
            var stale = kv.Value.LockUntil is { } u ? u <= now : kv.Value.LastFailAt < now.AddHours(-1);
            if (stale) _states.TryRemove(kv.Key, out _);
        }

        if (_states.Count < Capacity) return;
        var excess = _states.Count - Capacity + 1;
        foreach (var kv in _states.OrderBy(p => p.Value.LastFailAt).Take(excess))
            _states.TryRemove(kv.Key, out _);
    }
}
