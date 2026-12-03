namespace ECommerceWarehouse.Application.DTOs.AI;

// --- 6A: Dự báo hết hàng (Stockout Forecast — 0 token) ---
public sealed class StockoutForecastItemDto
{
    public long VariantId { get; set; }
    public string Sku { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public string VariantName { get; set; } = string.Empty;
    public string ShopName { get; set; } = string.Empty;
    public int AvailableQuantity { get; set; }
    public int SoldLast7Days { get; set; }
    public int SoldLast30Days { get; set; }
    public double DailyVelocity { get; set; }
    public int? DaysOfSupply { get; set; }
    public DateTime? EstimatedStockoutDate { get; set; }
    /// <summary>
    /// OutOfStock | Critical | Warning | Safe | NoDemand
    /// </summary>
    public string RiskLevel { get; set; } = "Safe";
    /// <summary>
    /// High | Medium | Low
    /// </summary>
    public string Confidence { get; set; } = "Low";
    public int SuggestedRestockQty { get; set; }
}

public sealed class StockoutForecastSummaryDto
{
    public int OutOfStockCount { get; set; }
    public int CriticalCount { get; set; }
    public int WarningCount { get; set; }
    public int SafeCount { get; set; }
    public int NoDemandCount { get; set; }
    public List<StockoutForecastItemDto> Items { get; set; } = new();
}

// --- 6B: Tối ưu lộ trình soạn hàng 2D (0 token) ---
public sealed record GridPoint2DDto(int X, int Y);

public sealed class PickingStopItemDto
{
    public long IssueDetailId { get; set; }
    public long VariantId { get; set; }
    public string Sku { get; set; } = string.Empty;
    public string Barcode { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public int PickedQuantity { get; set; }
}

public sealed class PickingRouteStopDto
{
    public int StepOrder { get; set; }
    public long LocationId { get; set; }
    public string LocationCode { get; set; } = string.Empty;
    public string StorageType { get; set; } = "Standard";
    public int X { get; set; }
    public int Y { get; set; }
    public bool IsUnmapped { get; set; }
    public List<PickingStopItemDto> Items { get; set; } = new();
}

public sealed class PickingRoute2DDto
{
    public long IssueId { get; set; }
    public long WarehouseId { get; set; }
    public int GridCols { get; set; }
    public int GridRows { get; set; }
    public GridPoint2DDto StartPoint { get; set; } = new(0, 0);
    public double OriginalDistance { get; set; }
    public double OptimizedDistance { get; set; }
    public double SavedDistance { get; set; }
    public double SavedPercent { get; set; }
    public List<PickingRouteStopDto> Stops { get; set; } = new();
    public List<GridPoint2DDto> PathWaypoints { get; set; } = new();
}
