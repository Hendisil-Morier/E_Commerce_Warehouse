using System.Collections.Concurrent;
using ECommerceWarehouse.Application.Contracts.Services;

namespace ECommerceWarehouse.Infrastructure.Services.AI;

/// <summary>
/// Quản lý version token cho cache cá nhân hóa theo từng UserId và SessionId.
/// Invalidate O(1) đúng 1 user/session mà không xóa cache của người dùng khác.
/// </summary>
public sealed class RecommendationCacheInvalidator : IRecommendationCacheInvalidator
{
    private const int MaxSessionEntries = 5000;
    private static readonly TimeSpan SessionTtl = TimeSpan.FromHours(2);

    private readonly ConcurrentDictionary<long, long> _userVersions = new();
    private readonly ConcurrentDictionary<string, (long Version, DateTime LastAccessUtc)> _sessionVersions = new(StringComparer.Ordinal);

    public string GetUserVersion(long userId)
        => _userVersions.GetOrAdd(userId, 1L).ToString();

    public string GetSessionVersion(string sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId)) return "0";
        var key = sessionId.Trim();
        var now = DateTime.UtcNow;
        if (_sessionVersions.TryGetValue(key, out var existing))
        {
            return existing.Version.ToString();
        }

        // Không chèn entry cho session mới chưa từng invalidate để tránh phình bộ nhớ vô hạn từ traffic ẩn danh
        return "1";
    }

    public void InvalidateUser(long userId)
    {
        if (userId <= 0) return;
        _userVersions.AddOrUpdate(userId, 2L, (_, current) => current + 1L);
    }

    public void InvalidateSession(string sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId)) return;
        var key = sessionId.Trim();
        var now = DateTime.UtcNow;
        PruneSessionsIfNeeded(now);
        _sessionVersions.AddOrUpdate(
            key,
            _ => (2L, now),
            (_, current) => (current.Version + 1L, now));
    }

    private void PruneSessionsIfNeeded(DateTime now)
    {
        if (_sessionVersions.Count < MaxSessionEntries) return;

        foreach (var kvp in _sessionVersions)
        {
            if (now - kvp.Value.LastAccessUtc > SessionTtl)
            {
                _sessionVersions.TryRemove(kvp.Key, out _);
            }
        }
    }
}
