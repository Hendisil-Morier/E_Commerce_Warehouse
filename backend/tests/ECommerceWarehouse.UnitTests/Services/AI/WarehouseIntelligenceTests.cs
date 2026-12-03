using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.DTOs.AI;
using ECommerceWarehouse.Application.Services.AI;

namespace ECommerceWarehouse.UnitTests.Services.AI;

public sealed class WarehouseIntelligenceTests
{
    [Fact]
    public void StockoutForecastCalculator_ClassifiesAllRiskLevelsAndHandlesNewProducts()
    {
        var now = new DateTime(2026, 11, 28, 10, 0, 0, DateTimeKind.Utc);
        var snapshots = new List<VariantSalesStockSnapshot>
        {
            // Hết hàng
            new(1, "SKU-OUT", "SP 1", "Đen", "Shop A", now.AddDays(-60), AvailableQuantity: 0, SoldLast7Days: 14, SoldLast30Days: 60, DistinctSaleDaysLast30Days: 20),
            // Nguy cấp: bán 10/ngày, còn 20 => DOS = 2 <= 3
            new(2, "SKU-CRIT", "SP 2", "Trắng", "Shop A", now.AddDays(-60), AvailableQuantity: 20, SoldLast7Days: 70, SoldLast30Days: 300, DistinctSaleDaysLast30Days: 25),
            // Sản phẩm mới tạo 3 ngày, bán 9 cái trong 3 ngày => v = 3/ngày, còn 15 => DOS = 5 (Warning)
            new(3, "SKU-NEW", "SP 3", "Xanh", "Shop A", now.AddDays(-3), AvailableQuantity: 15, SoldLast7Days: 9, SoldLast30Days: 9, DistinctSaleDaysLast30Days: 3),
            // An toàn
            new(4, "SKU-SAFE", "SP 4", "Đỏ", "Shop A", now.AddDays(-60), AvailableQuantity: 200, SoldLast7Days: 7, SoldLast30Days: 30, DistinctSaleDaysLast30Days: 10),
            // Không có lực bán
            new(5, "SKU-SLOW", "SP 5", "Vàng", "Shop A", now.AddDays(-60), AvailableQuantity: 40, SoldLast7Days: 0, SoldLast30Days: 0, DistinctSaleDaysLast30Days: 0)
        };

        var summary = StockoutForecastCalculator.Compute(snapshots, now, leadTimeDays: 3, targetCoverDays: 14);

        Assert.Equal(1, summary.OutOfStockCount);
        Assert.Equal(1, summary.CriticalCount);
        Assert.Equal(1, summary.WarningCount);
        Assert.Equal(1, summary.SafeCount);
        Assert.Equal(1, summary.NoDemandCount);

        var outItem = summary.Items.Single(x => x.Sku == "SKU-OUT");
        Assert.Equal("OutOfStock", outItem.RiskLevel);
        Assert.Equal(0, outItem.DaysOfSupply);
        Assert.True(outItem.SuggestedRestockQty > 0);

        var critItem = summary.Items.Single(x => x.Sku == "SKU-CRIT");
        Assert.Equal("Critical", critItem.RiskLevel);
        Assert.Equal(2, critItem.DaysOfSupply);
        Assert.Equal("High", critItem.Confidence);

        var newItem = summary.Items.Single(x => x.Sku == "SKU-NEW");
        Assert.Equal(3.0, newItem.DailyVelocity);
        Assert.Equal(5, newItem.DaysOfSupply);
        Assert.Equal("Warning", newItem.RiskLevel);
        Assert.Equal("Low", newItem.Confidence);

        var slowItem = summary.Items.Single(x => x.Sku == "SKU-SLOW");
        Assert.Equal("NoDemand", slowItem.RiskLevel);
        Assert.Null(slowItem.DaysOfSupply);
        Assert.Equal(0, slowItem.SuggestedRestockQty);
    }

    [Fact]
    public void PickingRouteOptimizer_ReducesZigZagDistanceAndHandlesUnmappedLocationsSafely()
    {
        // Thứ tự gốc đi vòng vèo: F-01-04 -> A-01-01 -> F-01-01 -> A-01-04 -> KHU-LA
        var source = new IssuePickingSourceProjection(
            IssueId: 99,
            WarehouseId: 1,
            Lines:
            [
                new(1, 11, "SKU1", "BC1", "SP1", 101, "F-01-04", "Fragile", 1, 0),
                new(2, 12, "SKU2", "BC2", "SP2", 102, "A-01-01", "Standard", 2, 0),
                new(3, 13, "SKU3", "BC3", "SP3", 103, "F-01-01", "Fragile", 1, 0),
                new(4, 14, "SKU4", "BC4", "SP4", 104, "A-01-04", "Standard", 1, 0),
                new(5, 15, "SKU5", "BC5", "SP5", 105, "KHU-LA", "Standard", 1, 0)
            ]);

        var route = PickingRouteOptimizer.Optimize(source);

        Assert.Equal(5, route.Stops.Count);
        Assert.True(route.OptimizedDistance < route.OriginalDistance,
            $"Kỳ vọng quãng đường tối ưu ({route.OptimizedDistance}) nhỏ hơn gốc ({route.OriginalDistance}).");
        Assert.True(route.SavedPercent > 0);
        Assert.Contains(route.Stops, s => s.LocationCode == "KHU-LA" && s.IsUnmapped);
        Assert.Equal(new GridPoint2DDto(0, 0), route.PathWaypoints[0]);
        Assert.Equal(new GridPoint2DDto(0, 0), route.PathWaypoints[^1]);
    }
}
