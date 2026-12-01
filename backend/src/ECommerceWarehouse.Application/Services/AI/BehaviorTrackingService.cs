using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.AI;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Customer;
using ECommerceWarehouse.Domain.Exceptions;
using FluentValidation;

namespace ECommerceWarehouse.Application.Services.AI;

public interface IBehaviorTrackingService
{
    Task<TrackBehaviorEventResponseDto> TrackEventAsync(
        TrackBehaviorEventRequestDto request,
        CancellationToken cancellationToken = default);

    Task<MergeGuestSessionResponseDto> MergeGuestSessionAsync(
        MergeGuestSessionRequestDto request,
        CancellationToken cancellationToken = default);

    Task<RecommendationAnalyticsSummaryDto> GetAnalyticsSummaryAsync(
        int lookbackDays = 30,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Quản lý ghi nhận sự kiện hành vi người dùng (anti-spoofing UserId, dedup chống spam,
/// validate dữ liệu) và đồng bộ an toàn lịch sử Guest Session -> Authenticated User.
/// </summary>
public sealed class BehaviorTrackingService : IBehaviorTrackingService
{
    private readonly IPersonalizationRepository _repository;
    private readonly ICurrentUser _currentUser;
    private readonly IRecommendationCacheInvalidator _cacheInvalidator;
    private readonly IValidator<TrackBehaviorEventRequestDto> _trackValidator;
    private readonly IValidator<MergeGuestSessionRequestDto> _mergeValidator;
    private readonly RecommendationOptions _options;

    public BehaviorTrackingService(
        IPersonalizationRepository repository,
        ICurrentUser currentUser,
        IRecommendationCacheInvalidator cacheInvalidator,
        IValidator<TrackBehaviorEventRequestDto> trackValidator,
        IValidator<MergeGuestSessionRequestDto> mergeValidator,
        RecommendationOptions? options = null)
    {
        _repository = repository;
        _currentUser = currentUser;
        _cacheInvalidator = cacheInvalidator;
        _trackValidator = trackValidator;
        _mergeValidator = mergeValidator;
        _options = options ?? new RecommendationOptions();
    }

    public async Task<TrackBehaviorEventResponseDto> TrackEventAsync(
        TrackBehaviorEventRequestDto request,
        CancellationToken cancellationToken = default)
    {
        await _trackValidator.ValidateAndThrowAsync(request, cancellationToken);

        // BẢO MẬT: UserId CHỈ được đọc từ JWT (ICurrentUser), tuyệt đối không nhận từ payload client.
        var userId = _currentUser.IsAuthenticated ? _currentUser.UserId : null;
        var sessionId = request.SessionId.Trim();
        var eventType = NormalizeEventType(request.EventType);
        var cleanSearch = string.IsNullOrWhiteSpace(request.SearchQuery)
            ? null
            : request.SearchQuery.Trim();
        var cleanSource = string.IsNullOrWhiteSpace(request.RecommendationSource)
            ? null
            : request.RecommendationSource.Trim().ToLowerInvariant();

        // Xác minh ProductId/CategoryId tồn tại để tránh rác DB và spam ID giả
        if (request.ProductId.HasValue && !await _repository.ActiveProductExistsAsync(request.ProductId.Value, cancellationToken))
        {
            return new TrackBehaviorEventResponseDto
            {
                Recorded = false,
                Deduplicated = false,
                EventType = eventType
            };
        }

        if (request.CategoryId.HasValue && !await _repository.ActiveCategoryExistsAsync(request.CategoryId.Value, cancellationToken))
        {
            return new TrackBehaviorEventResponseDto
            {
                Recorded = false,
                Deduplicated = false,
                EventType = eventType
            };
        }

        // Chống trùng lặp trong khoảng thời gian ngắn (ViewProduct/Search/Impression)
        var dedupWindowSeconds = eventType switch
        {
            BehaviorEventTypes.ViewProduct => Math.Clamp(_options.ViewDeduplicationSeconds, 10, 600),
            BehaviorEventTypes.Search => 20,
            BehaviorEventTypes.RecommendationImpression => 120,
            _ => 5
        };

        var sinceUtc = DateTime.UtcNow.AddSeconds(-dedupWindowSeconds);
        var isDuplicate = await _repository.HasRecentDuplicateEventAsync(
            userId,
            sessionId,
            eventType,
            request.ProductId,
            cleanSearch,
            sinceUtc,
            cancellationToken);

        if (isDuplicate)
        {
            return new TrackBehaviorEventResponseDto
            {
                Recorded = false,
                Deduplicated = true,
                EventType = eventType
            };
        }

        var entity = new UserBehaviorEvent
        {
            UserId = userId,
            SessionId = sessionId,
            EventType = eventType,
            ProductId = request.ProductId,
            CategoryId = request.CategoryId,
            SearchQuery = cleanSearch,
            RecommendationSource = cleanSource,
            MetadataJson = string.IsNullOrWhiteSpace(request.MetadataJson) ? null : request.MetadataJson.Trim(),
            CreatedAt = DateTime.UtcNow
        };

        await _repository.AddBehaviorEventAsync(entity, cancellationToken);

        // Vô hiệu hóa cache đúng 1 user/session khi có tín hiệu ảnh hưởng hồ sơ sở thích
        if (eventType != BehaviorEventTypes.RecommendationImpression)
        {
            if (userId.HasValue)
            {
                _cacheInvalidator.InvalidateUser(userId.Value);
            }
            else
            {
                _cacheInvalidator.InvalidateSession(sessionId);
            }
        }

        return new TrackBehaviorEventResponseDto
        {
            Recorded = true,
            Deduplicated = false,
            EventType = eventType
        };
    }

    public async Task<MergeGuestSessionResponseDto> MergeGuestSessionAsync(
        MergeGuestSessionRequestDto request,
        CancellationToken cancellationToken = default)
    {
        await _mergeValidator.ValidateAndThrowAsync(request, cancellationToken);

        var userId = _currentUser.UserId ?? throw BusinessException.Unauthorized();
        var sessionId = request.SessionId.Trim();
        var minCreatedAtUtc = DateTime.UtcNow.AddDays(-Math.Clamp(_options.GuestSessionMergeWindowDays, 1, 30));

        // Chỉ gộp các event ẩn danh (UserId == NULL) trong cửa sổ thời gian hợp lệ — KHÔNG BAO GIỜ chạm dữ liệu tài khoản khác
        var mergedCount = await _repository.MergeGuestSessionToUserAsync(
            sessionId,
            userId,
            minCreatedAtUtc,
            cancellationToken);

        // Đồng bộ bổ sung tối đa 10 recentProductIds từ localStorage nếu chưa có ViewProduct gần đây
        if (request.RecentProductIds is { Count: > 0 })
        {
            var dedupSince = DateTime.UtcNow.AddHours(-24);
            foreach (var pid in request.RecentProductIds.Where(id => id > 0).Distinct().Take(10))
            {
                if (!await _repository.ActiveProductExistsAsync(pid, cancellationToken))
                {
                    continue;
                }

                var exists = await _repository.HasRecentDuplicateEventAsync(
                    userId,
                    sessionId,
                    BehaviorEventTypes.ViewProduct,
                    pid,
                    null,
                    dedupSince,
                    cancellationToken);

                if (!exists)
                {
                    await _repository.AddBehaviorEventAsync(new UserBehaviorEvent
                    {
                        UserId = userId,
                        SessionId = sessionId,
                        EventType = BehaviorEventTypes.ViewProduct,
                        ProductId = pid,
                        CreatedAt = DateTime.UtcNow
                    }, cancellationToken);
                    mergedCount++;
                }
            }
        }

        _cacheInvalidator.InvalidateUser(userId);
        _cacheInvalidator.InvalidateSession(sessionId);

        return new MergeGuestSessionResponseDto
        {
            MergedEventCount = mergedCount
        };
    }

    public async Task<RecommendationAnalyticsSummaryDto> GetAnalyticsSummaryAsync(
        int lookbackDays = 30,
        CancellationToken cancellationToken = default)
    {
        var safeDays = Math.Clamp(lookbackDays, 1, 365);
        var fromUtc = DateTime.UtcNow.AddDays(-safeDays);
        var rows = await _repository.GetRecommendationAnalyticsRowsAsync(fromUtc, cancellationToken);

        var bySourceMap = new Dictionary<string, RecommendationSourceMetricDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            var source = string.IsNullOrWhiteSpace(row.Source) ? "unknown" : row.Source;
            if (!bySourceMap.TryGetValue(source, out var metric))
            {
                metric = new RecommendationSourceMetricDto { Source = source };
                bySourceMap[source] = metric;
            }

            switch (row.EventType)
            {
                case BehaviorEventTypes.RecommendationImpression:
                    metric.Impressions += row.Count;
                    break;
                case BehaviorEventTypes.ClickRecommendation:
                    metric.Clicks += row.Count;
                    break;
                case BehaviorEventTypes.AddToCart:
                    metric.AddToCarts += row.Count;
                    break;
                case BehaviorEventTypes.PurchaseFromRecommendation:
                    metric.Purchases += row.Count;
                    break;
            }
        }

        foreach (var metric in bySourceMap.Values)
        {
            metric.ClickThroughRatePercent = metric.Impressions > 0
                ? Math.Round(metric.Clicks * 100.0 / metric.Impressions, 2)
                : 0.0;
            metric.CartConversionRatePercent = metric.Clicks > 0
                ? Math.Round(metric.AddToCarts * 100.0 / metric.Clicks, 2)
                : 0.0;
        }

        var list = bySourceMap.Values
            .OrderByDescending(x => x.Clicks)
            .ThenByDescending(x => x.Impressions)
            .ToList();

        var totalImpressions = list.Sum(x => x.Impressions);
        var totalClicks = list.Sum(x => x.Clicks);

        return new RecommendationAnalyticsSummaryDto
        {
            LookbackDays = safeDays,
            TotalImpressions = totalImpressions,
            TotalClicks = totalClicks,
            TotalAddToCarts = list.Sum(x => x.AddToCarts),
            TotalPurchases = list.Sum(x => x.Purchases),
            OverallCtrPercent = totalImpressions > 0 ? Math.Round(totalClicks * 100.0 / totalImpressions, 2) : 0.0,
            BySource = list
        };
    }

    private static string NormalizeEventType(string raw)
        => BehaviorEventTypes.All.FirstOrDefault(t => t.Equals(raw.Trim(), StringComparison.OrdinalIgnoreCase))
           ?? raw.Trim();
}
