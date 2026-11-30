using System.Collections.Concurrent;
using ECommerceWarehouse.Application.Contracts.Services;

namespace ECommerceWarehouse.Infrastructure.Services.AI;

/// <summary>
/// Quản lý version token cho cache cá nhân hóa theo từng UserId và SessionId.
/// Invalidate O(1) đúng 1 user/session mà không xóa cache của người dùng khác.
/// </summary>
public sealed class RecommendationCacheInvalidator : IRecommendationCacheInvalidator
{
    private readonly ConcurrentDictionary<long, long> _userVersions = new();
    private readonly ConcurrentDictionary<string, long> _sessionVersions = new(StringComparer.Ordinal);

    public string GetUserVersion(long userId)
        => _userVersions.GetOrAdd(userId, 1L).ToString();

    public string GetSessionVersion(string sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId)) return "0";
        return _sessionVersions.GetOrAdd(sessionId.Trim(), 1L).ToString();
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
        _sessionVersions.AddOrUpdate(key, 2L, (_, current) => current + 1L);
    }
}
