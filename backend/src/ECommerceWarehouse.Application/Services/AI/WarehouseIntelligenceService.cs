using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.AI;
using ECommerceWarehouse.Domain.Exceptions;

namespace ECommerceWarehouse.Application.Services.AI;

public sealed class WarehouseIntelligenceService : IWarehouseIntelligenceService
{
    private static readonly TimeSpan ForecastCacheTtl = TimeSpan.FromMinutes(5);

    private readonly IWarehouseAnalyticsRepository _analyticsRepository;
    private readonly IApprovedSellerResolver _approvedSellerResolver;
    private readonly IAppCache _appCache;

    public WarehouseIntelligenceService(
        IWarehouseAnalyticsRepository analyticsRepository,
        IApprovedSellerResolver approvedSellerResolver,
        IAppCache appCache)
    {
        _analyticsRepository = analyticsRepository;
        _approvedSellerResolver = approvedSellerResolver;
        _appCache = appCache;
    }

    public async Task<StockoutForecastSummaryDto> GetWarehouseStockoutForecastAsync(
        long? warehouseId = null,
        int leadTimeDays = 3,
        int targetCoverDays = 14,
        CancellationToken cancellationToken = default)
    {
        var cacheKey = $"wh:stockout:w={warehouseId?.ToString() ?? "all"}:lt={leadTimeDays}:tc={targetCoverDays}";
        return await _appCache.GetOrCreateAsync(
            cacheKey,
            ForecastCacheTtl,
            async ct =>
            {
                var snapshots = await _analyticsRepository.GetVariantSalesStockSnapshotsAsync(
                    warehouseId: warehouseId,
                    sellerId: null,
                    cancellationToken: ct);
                return StockoutForecastCalculator.Compute(snapshots, DateTime.UtcNow, leadTimeDays, targetCoverDays);
            },
            cancellationToken);
    }

    public async Task<StockoutForecastSummaryDto> GetSellerStockoutForecastAsync(
        int leadTimeDays = 3,
        int targetCoverDays = 14,
        CancellationToken cancellationToken = default)
    {
        var seller = await _approvedSellerResolver.RequireApprovedSellerAsync(cancellationToken);
        var cacheKey = $"seller:stockout:s={seller.SellerId}:lt={leadTimeDays}:tc={targetCoverDays}";
        return await _appCache.GetOrCreateAsync(
            cacheKey,
            ForecastCacheTtl,
            async ct =>
            {
                var snapshots = await _analyticsRepository.GetVariantSalesStockSnapshotsAsync(
                    warehouseId: null,
                    sellerId: seller.SellerId,
                    cancellationToken: ct);
                return StockoutForecastCalculator.Compute(snapshots, DateTime.UtcNow, leadTimeDays, targetCoverDays);
            },
            cancellationToken);
    }

    public async Task<PickingRoute2DDto> GetOptimizedPickingRouteAsync(
        long issueId,
        CancellationToken cancellationToken = default)
    {
        var issue = await _analyticsRepository.GetIssueForPickingRouteAsync(issueId, cancellationToken);
        if (issue is null)
        {
            throw new NotFoundException($"Không tìm thấy phiếu xuất #{issueId}.");
        }

        return PickingRouteOptimizer.Optimize(issue);
    }
}
