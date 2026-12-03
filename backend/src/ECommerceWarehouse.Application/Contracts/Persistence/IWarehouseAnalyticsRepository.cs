namespace ECommerceWarehouse.Application.Contracts.Persistence;

public interface IWarehouseAnalyticsRepository
{
    Task<IReadOnlyList<VariantSalesStockSnapshot>> GetVariantSalesStockSnapshotsAsync(
        long? warehouseId = null,
        long? sellerId = null,
        CancellationToken cancellationToken = default);

    Task<IssuePickingSourceProjection?> GetIssueForPickingRouteAsync(
        long issueId,
        CancellationToken cancellationToken = default);
}

public sealed record VariantSalesStockSnapshot(
    long VariantId,
    string Sku,
    string ProductName,
    string VariantName,
    string ShopName,
    DateTime VariantCreatedAt,
    int AvailableQuantity,
    int SoldLast7Days,
    int SoldLast30Days,
    int DistinctSaleDaysLast30Days);

public sealed record IssuePickingSourceProjection(
    long IssueId,
    long WarehouseId,
    IReadOnlyList<IssuePickingLineSource> Lines);

public sealed record IssuePickingLineSource(
    long IssueDetailId,
    long VariantId,
    string Sku,
    string Barcode,
    string ProductName,
    long LocationId,
    string LocationCode,
    string StorageType,
    int Quantity,
    int PickedQuantity);
