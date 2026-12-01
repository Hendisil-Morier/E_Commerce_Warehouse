using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.DTOs.AI;

namespace ECommerceWarehouse.Application.Services.AI;

/// <summary>
/// Thuật toán Dự báo hết hàng 0-token (Weighted Moving Average 7 ngày / 30 ngày).
/// </summary>
public static class StockoutForecastCalculator
{
    public const int DefaultLeadTimeDays = 3;
    public const int DefaultWarningDays = 7;
    public const int DefaultTargetCoverDays = 14;
    public const int DefaultSafetyDays = 3;

    public static StockoutForecastSummaryDto Compute(
        IReadOnlyList<VariantSalesStockSnapshot> snapshots,
        DateTime utcNow,
        int leadTimeDays = DefaultLeadTimeDays,
        int targetCoverDays = DefaultTargetCoverDays)
    {
        var safeLeadTime = Math.Clamp(leadTimeDays, 1, 30);
        var safeWarningDays = Math.Max(safeLeadTime + 4, DefaultWarningDays);
        var safeTargetCover = Math.Clamp(targetCoverDays, 7, 90);

        var items = new List<StockoutForecastItemDto>(snapshots.Count);

        foreach (var s in snapshots)
        {
            var ageDays = Math.Max(1, (int)Math.Ceiling((utcNow - s.VariantCreatedAt).TotalDays));
            var denom30 = Math.Min(30, ageDays);
            var denom7 = Math.Min(7, ageDays);

            var v7 = (double)s.SoldLast7Days / denom7;
            var v30 = (double)s.SoldLast30Days / denom30;
            var weightedVelocity = Math.Round(0.6 * v7 + 0.4 * v30, 2);

            int? daysOfSupply;
            DateTime? estimatedStockoutDate;
            string riskLevel;

            if (s.AvailableQuantity <= 0)
            {
                daysOfSupply = 0;
                estimatedStockoutDate = utcNow.Date;
                riskLevel = "OutOfStock";
            }
            else if (weightedVelocity <= 0.0001)
            {
                daysOfSupply = null;
                estimatedStockoutDate = null;
                riskLevel = "NoDemand";
            }
            else
            {
                var dos = (int)Math.Floor(s.AvailableQuantity / weightedVelocity);
                daysOfSupply = dos;
                estimatedStockoutDate = utcNow.Date.AddDays(dos);
                riskLevel = dos <= safeLeadTime
                    ? "Critical"
                    : dos <= safeWarningDays
                        ? "Warning"
                        : "Safe";
            }

            var confidence = s.DistinctSaleDaysLast30Days >= 14
                ? "High"
                : s.DistinctSaleDaysLast30Days >= 4
                    ? "Medium"
                    : "Low";

            var targetUnits = weightedVelocity > 0
                ? (int)Math.Ceiling(weightedVelocity * (safeTargetCover + DefaultSafetyDays))
                : (s.AvailableQuantity == 0 ? 10 : 0);
            var suggestedRestock = Math.Max(0, targetUnits - s.AvailableQuantity);

            items.Add(new StockoutForecastItemDto
            {
                VariantId = s.VariantId,
                Sku = s.Sku,
                ProductName = s.ProductName,
                VariantName = s.VariantName,
                ShopName = s.ShopName,
                AvailableQuantity = s.AvailableQuantity,
                SoldLast7Days = s.SoldLast7Days,
                SoldLast30Days = s.SoldLast30Days,
                DailyVelocity = weightedVelocity,
                DaysOfSupply = daysOfSupply,
                EstimatedStockoutDate = estimatedStockoutDate,
                RiskLevel = riskLevel,
                Confidence = confidence,
                SuggestedRestockQty = suggestedRestock
            });
        }

        var ordered = items
            .OrderBy(i => RiskPriority(i.RiskLevel))
            .ThenBy(i => i.DaysOfSupply ?? int.MaxValue)
            .ThenByDescending(i => i.DailyVelocity)
            .ToList();

        return new StockoutForecastSummaryDto
        {
            OutOfStockCount = ordered.Count(x => x.RiskLevel == "OutOfStock"),
            CriticalCount = ordered.Count(x => x.RiskLevel == "Critical"),
            WarningCount = ordered.Count(x => x.RiskLevel == "Warning"),
            SafeCount = ordered.Count(x => x.RiskLevel == "Safe"),
            NoDemandCount = ordered.Count(x => x.RiskLevel == "NoDemand"),
            Items = ordered
        };
    }

    private static int RiskPriority(string riskLevel) => riskLevel switch
    {
        "OutOfStock" => 0,
        "Critical" => 1,
        "Warning" => 2,
        "Safe" => 3,
        _ => 4
    };
}
