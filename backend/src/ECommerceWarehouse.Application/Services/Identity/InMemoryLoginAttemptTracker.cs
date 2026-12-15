using System.Collections.Concurrent;
using ECommerceWarehouse.Application.Contracts.Services;

namespace ECommerceWarehouse.Application.Services;

/// <summary>
/// Bộ đếm đăng nhập sai an toàn luồng (in-memory): khóa tạm 5 phút sau 5 lần nhập sai liên tiếp trong 15 phút.
/// </summary>
public sealed class InMemoryLoginAttemptTracker : ILoginAttemptTracker
{
    private const int MaxFailedAttempts = 5;
    private const int PruneThreshold = 2048;
    private static readonly TimeSpan FailureWindow = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);

    private sealed class AttemptState
    {
        public int FailedCount;
        public DateTime WindowStartUtc;
        public DateTime? LockedUntilUtc;
    }

    private readonly ConcurrentDictionary<string, AttemptState> _states = new(StringComparer.OrdinalIgnoreCase);

    private void PruneExpiredIfNeeded(DateTime now)
    {
        if (_states.Count < PruneThreshold) return;

        foreach (var kvp in _states)
        {
            var isExpired = false;
            lock (kvp.Value)
            {
                var notLocked = !kvp.Value.LockedUntilUtc.HasValue || kvp.Value.LockedUntilUtc.Value <= now;
                isExpired = notLocked && (now - kvp.Value.WindowStartUtc > FailureWindow);
            }

            if (isExpired)
            {
                _states.TryRemove(kvp.Key, out _);
            }
        }
    }

    public bool IsLockedOut(string accountKey, out TimeSpan retryAfter)
    {
        retryAfter = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(accountKey) || !_states.TryGetValue(accountKey, out var state))
        {
            return false;
        }

        var now = DateTime.UtcNow;
        lock (state)
        {
            if (state.LockedUntilUtc.HasValue && state.LockedUntilUtc.Value > now)
            {
                retryAfter = state.LockedUntilUtc.Value - now;
                return true;
            }

            if (state.LockedUntilUtc.HasValue && state.LockedUntilUtc.Value <= now)
            {
                state.FailedCount = 0;
                state.LockedUntilUtc = null;
                state.WindowStartUtc = now;
            }

            return false;
        }
    }

    public void RecordFailure(string accountKey)
    {
        if (string.IsNullOrWhiteSpace(accountKey)) return;

        var now = DateTime.UtcNow;
        PruneExpiredIfNeeded(now);
        var state = _states.GetOrAdd(accountKey, _ => new AttemptState { WindowStartUtc = now });

        lock (state)
        {
            if (state.LockedUntilUtc.HasValue && state.LockedUntilUtc.Value > now)
            {
                return;
            }

            if (now - state.WindowStartUtc > FailureWindow)
            {
                state.FailedCount = 0;
                state.WindowStartUtc = now;
                state.LockedUntilUtc = null;
            }

            state.FailedCount++;
            if (state.FailedCount >= MaxFailedAttempts)
            {
                state.LockedUntilUtc = now.Add(LockoutDuration);
            }
        }
    }

    public void Reset(string accountKey)
    {
        if (string.IsNullOrWhiteSpace(accountKey)) return;
        _states.TryRemove(accountKey, out _);
    }
}
