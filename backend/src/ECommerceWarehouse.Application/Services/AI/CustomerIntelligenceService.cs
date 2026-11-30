using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.DTOs.AI;

namespace ECommerceWarehouse.Application.Services.AI;

public interface ICustomerIntelligenceService
{
    Task<CustomerIntelligenceOverviewDto> GetCustomerIntelligenceOverviewAsync(
        int lookbackDays = 365,
        int maxCustomers = 100,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Phân tích Customer Intelligence 0-token dựa trên dữ liệu đơn hàng & hành vi thực tế:
/// - Customer Segmentation (New, High Value, Frequent Buyers, Price Sensitive, Category Enthusiasts, Inactive).
/// - Next Purchase Prediction (danh mục kế tiếp + chu kỳ ước lượng nếu khách có >= 2 đơn).
/// - Rule-based Churn Risk Scoring (0..100).
/// </summary>
public sealed class CustomerIntelligenceService : ICustomerIntelligenceService
{
    private readonly IPersonalizationRepository _repository;

    public CustomerIntelligenceService(IPersonalizationRepository repository)
    {
        _repository = repository;
    }

    public async Task<CustomerIntelligenceOverviewDto> GetCustomerIntelligenceOverviewAsync(
        int lookbackDays = 365,
        int maxCustomers = 100,
        CancellationToken cancellationToken = default)
    {
        var safeDays = Math.Clamp(lookbackDays, 30, 730);
        var safeLimit = Math.Clamp(maxCustomers, 1, 250);
        var rows = await _repository.GetCustomerIntelligenceRowsAsync(safeDays, safeLimit, cancellationToken);

        if (rows.Count == 0)
        {
            return new CustomerIntelligenceOverviewDto();
        }

        var now = DateTime.UtcNow;
        var buyers = rows.Where(r => r.ValidOrderCount > 0).ToList();
        var avgSpendAmongBuyers = buyers.Count > 0 ? buyers.Average(b => b.TotalSpent) : 0m;
        var avgAovAmongBuyers = buyers.Count > 0 ? buyers.Average(b => b.TotalSpent / b.ValidOrderCount) : 0m;

        var items = new List<CustomerIntelligenceItemDto>(rows.Count);
        var segmentCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var row in rows)
        {
            var daysSinceLastOrder = row.LastOrderAt.HasValue
                ? Math.Max(0, (int)(now - row.LastOrderAt.Value).TotalDays)
                : (int?)null;
            var daysSinceRegister = Math.Max(0, (int)(now - row.RegisteredAt).TotalDays);

            var segment = ClassifySegment(row, daysSinceLastOrder, daysSinceRegister, avgSpendAmongBuyers, avgAovAmongBuyers);
            segmentCounts[segment] = segmentCounts.GetValueOrDefault(segment, 0) + 1;

            var (churnScore, churnLevel) = ComputeChurnRisk(row, daysSinceLastOrder, daysSinceRegister);
            var (nextCategory, estimatedDays, note) = PredictNextPurchase(row, daysSinceLastOrder);

            items.Add(new CustomerIntelligenceItemDto
            {
                UserId = row.UserId,
                FullName = row.FullName,
                Segment = segment,
                ValidOrderCount = row.ValidOrderCount,
                TotalSpent = Math.Round(row.TotalSpent, 0),
                LastOrderAt = row.LastOrderAt,
                DaysSinceLastOrder = daysSinceLastOrder,
                ChurnRiskScore = Math.Round(churnScore, 1),
                ChurnRiskLevel = churnLevel,
                PredictedNextCategory = nextCategory,
                EstimatedNextPurchaseDays = estimatedDays,
                PredictionNote = note
            });
        }

        return new CustomerIntelligenceOverviewDto
        {
            TotalEvaluatedCustomers = items.Count,
            SegmentCounts = segmentCounts,
            HighChurnRiskCount = items.Count(x => x.ChurnRiskLevel == "High"),
            Customers = items
                .OrderByDescending(x => x.ChurnRiskScore)
                .ThenByDescending(x => x.TotalSpent)
                .ToList()
        };
    }

    public static string ClassifySegment(
        CustomerIntelligenceRawRow row,
        int? daysSinceLastOrder,
        int daysSinceRegister,
        decimal avgSpendAmongBuyers,
        decimal avgAovAmongBuyers)
    {
        if (row.ValidOrderCount == 0)
        {
            return daysSinceRegister <= 30 ? "New Customers" : "Inactive Customers";
        }

        if (daysSinceLastOrder is > 90 && row.RecentBehaviorCount == 0)
        {
            return "Inactive Customers";
        }

        if (avgSpendAmongBuyers > 0 && row.TotalSpent >= Math.Max(5_000_000m, avgSpendAmongBuyers * 1.6m))
        {
            return "High Value Customers";
        }

        if (row.ValidOrderCount >= 4)
        {
            return "Frequent Buyers";
        }

        // Category Enthusiasts: >= 70% sản phẩm mua tập trung ở 1 danh mục khi có >= 2 lượt mua
        if (row.PurchasedCategoryIds.Count >= 2)
        {
            var topCatCount = row.PurchasedCategoryIds
                .GroupBy(id => id)
                .Max(g => g.Count());
            if ((double)topCatCount / row.PurchasedCategoryIds.Count >= 0.70)
            {
                return "Category Enthusiasts";
            }
        }

        var userAov = row.TotalSpent / row.ValidOrderCount;
        if (avgAovAmongBuyers > 0 && userAov <= avgAovAmongBuyers * 0.65m)
        {
            return "Price Sensitive Customers";
        }

        return daysSinceRegister <= 45 && row.ValidOrderCount <= 1
            ? "New Customers"
            : "Category Enthusiasts";
    }

    public static (double Score, string Level) ComputeChurnRisk(
        CustomerIntelligenceRawRow row,
        int? daysSinceLastOrder,
        int daysSinceRegister)
    {
        double score;
        if (row.ValidOrderCount == 0)
        {
            score = daysSinceRegister > 60 ? 75.0 : daysSinceRegister > 30 ? 50.0 : 20.0;
        }
        else
        {
            var recency = daysSinceLastOrder ?? 0;
            // Tính chu kỳ trung bình của chính khách nếu có >= 2 đơn
            var avgGap = ComputeAverageOrderGapDays(row.OrderDates);
            if (avgGap is > 0)
            {
                var ratio = recency / Math.Max(7.0, avgGap.Value);
                score = Math.Clamp(ratio * 35.0, 5.0, 95.0);
            }
            else
            {
                score = recency switch
                {
                    >= 120 => 88.0,
                    >= 60 => 65.0,
                    >= 30 => 40.0,
                    _ => 15.0
                };
            }
        }

        // Hoạt động duyệt web gần đây giúp giảm nguy cơ rời bỏ
        if (row.RecentBehaviorCount >= 5) score -= 18.0;
        else if (row.RecentBehaviorCount >= 1) score -= 8.0;

        score = Math.Clamp(score, 0.0, 100.0);
        var level = score >= 70.0 ? "High" : score >= 40.0 ? "Medium" : "Low";
        return (score, level);
    }

    private static (string? NextCategory, int? EstimatedDays, string Note) PredictNextPurchase(
        CustomerIntelligenceRawRow row,
        int? daysSinceLastOrder)
    {
        if (row.ValidOrderCount == 0)
        {
            return (null, null, "Chưa đủ lịch sử đơn hàng để ước lượng chu kỳ mua tiếp theo.");
        }

        var topCategory = row.PurchasedCategoryNames
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .GroupBy(n => n)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key)
            .FirstOrDefault();

        var avgGap = ComputeAverageOrderGapDays(row.OrderDates);
        if (!avgGap.HasValue)
        {
            return (topCategory, null, "Ước tính mang tính tham khảo dựa trên 1 đơn hàng gần nhất (cần thêm dữ liệu chu kỳ).");
        }

        var remaining = Math.Max(1, (int)Math.Round(avgGap.Value - (daysSinceLastOrder ?? 0)));
        return (
            topCategory,
            remaining,
            $"Ước lượng tham khảo dựa trên chu kỳ mua trung bình ~{Math.Round(avgGap.Value)} ngày ({row.ValidOrderCount} đơn hợp lệ).");
    }

    private static double? ComputeAverageOrderGapDays(IReadOnlyList<DateTime> orderDates)
    {
        if (orderDates.Count < 2) return null;
        var sorted = orderDates.OrderBy(d => d).ToList();
        var gaps = new List<double>(sorted.Count - 1);
        for (var i = 1; i < sorted.Count; i++)
        {
            var days = (sorted[i] - sorted[i - 1]).TotalDays;
            if (days >= 0.5)
            {
                gaps.Add(days);
            }
        }

        return gaps.Count > 0 ? gaps.Average() : null;
    }
}
