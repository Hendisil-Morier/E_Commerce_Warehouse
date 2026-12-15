using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.DTOs.Dashboard;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Order;
using ECommerceWarehouse.Domain.Enums;
using ECommerceWarehouse.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace ECommerceWarehouse.Infrastructure.Repositories;

public class DashboardRepository : IDashboardRepository
{
    private readonly ApplicationDbContext _context;

    public DashboardRepository(ApplicationDbContext context)
    {
        _context = context;
    }

    public static IQueryable<SellerOrder> FilterRevenueEligibleSellerOrders(IQueryable<SellerOrder> query)
        => query.Where(so =>
            so.Order.OrderStatus != OrderStatuses.PendingPayment &&
            so.Order.OrderStatus != OrderStatuses.Cancelled &&
            so.Order.OrderStatus != OrderStatuses.Expired &&
            so.Status != SellerOrderStatuses.Cancelled &&
            so.Status != SellerOrderStatuses.DeliveryFailed &&
            so.Status != SellerOrderStatuses.Returned);

    public async Task<AdminDashboardDto> GetAdminDashboardAsync(CancellationToken cancellationToken = default)
    {
        var totalUsers = await _context.Users.CountAsync(cancellationToken);
        var totalSellers = await _context.Sellers.CountAsync(cancellationToken);
        var pendingSellers = await _context.Sellers.CountAsync(s => s.Status == SellerStatus.Pending, cancellationToken);
        var totalProducts = await _context.Products.CountAsync(cancellationToken);
        var pendingProducts = await _context.Products.CountAsync(p => p.ProductStatus == ProductStatus.PendingReview, cancellationToken);
        var totalOrders = await _context.Orders.CountAsync(cancellationToken);
        var activeOrders = await _context.Orders.CountAsync(
            o => o.OrderStatus != OrderStatuses.Cancelled
              && o.OrderStatus != OrderStatuses.Expired
              && o.OrderStatus != OrderStatuses.Completed,
            cancellationToken);

        var totalRevenue = await FilterRevenueEligibleSellerOrders(_context.SellerOrders)
            .SumAsync(so => (decimal?)(so.Subtotal > so.ShopDiscountAmount ? so.Subtotal - so.ShopDiscountAmount : 0m), cancellationToken) ?? 0m;

        var pendingRefunds = await _context.Refunds.CountAsync(r => r.RefundStatus == RefundStatuses.Pending, cancellationToken);
        var pendingRefundAmount = await _context.Refunds
            .Where(r => r.RefundStatus == RefundStatuses.Pending)
            .SumAsync(r => (decimal?)r.Amount, cancellationToken) ?? 0m;

        return new AdminDashboardDto
        {
            TotalUsers = totalUsers,
            TotalSellers = totalSellers,
            PendingSellers = pendingSellers,
            TotalProducts = totalProducts,
            PendingProducts = pendingProducts,
            TotalOrders = totalOrders,
            ActiveOrders = activeOrders,
            TotalRevenue = totalRevenue,
            PendingRefunds = pendingRefunds,
            PendingRefundAmount = pendingRefundAmount
        };
    }

    public async Task<SellerDashboardDto> GetSellerDashboardAsync(
        long sellerId,
        int lowStockThreshold,
        CancellationToken cancellationToken = default)
    {
        var totalProducts = await _context.Products.CountAsync(p => p.Shop.SellerId == sellerId, cancellationToken);
        var approvedProducts = await _context.Products.CountAsync(
            p => p.Shop.SellerId == sellerId && p.ProductStatus == ProductStatus.Active,
            cancellationToken);
        var pendingProducts = await _context.Products.CountAsync(
            p => p.Shop.SellerId == sellerId && p.ProductStatus == ProductStatus.PendingReview,
            cancellationToken);

        var totalOrders = await _context.SellerOrders.CountAsync(so => so.SellerId == sellerId, cancellationToken);
        var pendingOrders = await _context.SellerOrders.CountAsync(
            so => so.SellerId == sellerId && so.Status == SellerOrderStatuses.Pending,
            cancellationToken);
        var completedOrders = await _context.SellerOrders.CountAsync(
            so => so.SellerId == sellerId && (so.Status == SellerOrderStatuses.Delivered || so.Status == SellerOrderStatuses.Completed),
            cancellationToken);

        var totalRevenue = await FilterRevenueEligibleSellerOrders(
                _context.SellerOrders.Where(so => so.SellerId == sellerId))
            .SumAsync(so => (decimal?)(so.Subtotal > so.ShopDiscountAmount ? so.Subtotal - so.ShopDiscountAmount : 0m), cancellationToken) ?? 0m;

        var openReturns = await _context.ReturnRequests.CountAsync(
            rr => rr.SellerOrder.SellerId == sellerId
               && (rr.Status == ReturnStatuses.Requested
                || rr.Status == ReturnStatuses.Approved
                || rr.Status == ReturnStatuses.ItemsReceived
                || rr.Status == ReturnStatuses.Inspected),
            cancellationToken);

        var lowStockVariantCount = await _context.ProductVariants
            .Where(v => v.Product.Shop.SellerId == sellerId)
            .Select(v => new
            {
                v.VariantId,
                Available = _context.Inventories
                    .Where(i => i.VariantId == v.VariantId && i.Location.IsSellable && i.Location.IsActive && i.Location.Warehouse.IsActive)
                    .Sum(i => (int?)(i.QuantityOnHand - i.QuantityReserved)) ?? 0
            })
            .CountAsync(x => x.Available <= lowStockThreshold, cancellationToken);

        return new SellerDashboardDto
        {
            TotalProducts = totalProducts,
            ApprovedProducts = approvedProducts,
            PendingProducts = pendingProducts,
            TotalOrders = totalOrders,
            PendingOrders = pendingOrders,
            CompletedOrders = completedOrders,
            TotalRevenue = totalRevenue,
            OpenReturns = openReturns,
            LowStockVariantCount = lowStockVariantCount
        };
    }

    public async Task<WarehouseDashboardDto> GetWarehouseDashboardAsync(
        int lowStockThreshold,
        CancellationToken cancellationToken = default)
    {
        var totalWarehouses = await _context.Warehouses.CountAsync(w => w.IsActive, cancellationToken);
        var totalLocations = await _context.WarehouseLocations.CountAsync(l => l.IsActive, cancellationToken);
        var draftReceipts = await _context.InventoryReceipts.CountAsync(r => r.Status == ReceiptStatuses.Draft, cancellationToken);
        var pendingIssues = await _context.InventoryIssues.CountAsync(
            i => i.Status != IssueStatuses.Dispatched && i.Status != IssueStatuses.Cancelled,
            cancellationToken);
        var pendingStockCounts = await _context.StockCounts.CountAsync(
            c => c.Status == StockCountStatuses.Draft
              || c.Status == StockCountStatuses.Counting
              || c.Status == StockCountStatuses.PendingApproval,
            cancellationToken);
        var inTransitTransfers = await _context.StockTransfers.CountAsync(
            t => t.Status == StockTransferStatuses.InTransit,
            cancellationToken);

        var lowStockItems = await _context.Inventories
            .AsNoTracking()
            .Where(i => i.Location.IsSellable && i.Location.IsActive && i.Location.Warehouse.IsActive && (i.QuantityOnHand - i.QuantityReserved) <= lowStockThreshold)
            .OrderBy(i => i.QuantityOnHand - i.QuantityReserved)
            .Take(20)
            .Select(i => new LowStockAlertItemDto
            {
                WarehouseId = i.WarehouseId,
                WarehouseName = i.Location.Warehouse.WarehouseName,
                LocationId = i.LocationId,
                LocationCode = i.Location.LocationCode,
                VariantId = i.VariantId,
                SKU = i.Variant.SKU,
                ProductName = i.Variant.Product.ProductName,
                QuantityOnHand = i.QuantityOnHand,
                QuantityReserved = i.QuantityReserved,
                AvailableQuantity = i.QuantityOnHand - i.QuantityReserved
            })
            .ToListAsync(cancellationToken);

        return new WarehouseDashboardDto
        {
            TotalWarehouses = totalWarehouses,
            TotalLocations = totalLocations,
            DraftReceipts = draftReceipts,
            PendingIssues = pendingIssues,
            PendingStockCounts = pendingStockCounts,
            InTransitTransfers = inTransitTransfers,
            LowStockItems = lowStockItems
        };
    }

    public async Task<TimeSeriesAnalyticsDto> GetTimeSeriesAnalyticsAsync(
        int days,
        long? sellerId = null,
        CancellationToken cancellationToken = default)
    {
        var endDate = DateTime.UtcNow.Date;
        var startDate = endDate.AddDays(-(days - 1));

        var soQuery = _context.SellerOrders
            .AsNoTracking()
            .Where(so => so.CreatedAt >= startDate);

        if (sellerId.HasValue)
        {
            soQuery = soQuery.Where(so => so.SellerId == sellerId.Value);
        }

        var ordersRaw = await soQuery
            .Select(so => new
            {
                so.SellerOrderId,
                Date = so.CreatedAt.Date,
                so.Subtotal,
                so.ShopDiscountAmount,
                so.Status,
                OrderStatus = so.Order.OrderStatus
            })
            .ToListAsync(cancellationToken);

        var returnsQuery = _context.ReturnRequests
            .AsNoTracking()
            .Where(r => r.CreatedAt >= startDate && r.Status != ReturnStatuses.Cancelled);

        if (sellerId.HasValue)
        {
            returnsQuery = returnsQuery.Where(r => r.SellerOrder.SellerId == sellerId.Value);
        }

        var returnsRaw = await returnsQuery
            .Select(r => r.CreatedAt.Date)
            .ToListAsync(cancellationToken);

        var returnByDate = returnsRaw
            .GroupBy(d => d)
            .ToDictionary(g => g.Key, g => g.Count());

        var ordersByDate = ordersRaw
            .GroupBy(o => o.Date)
            .ToDictionary(g => g.Key, g => g.ToList());

        var series = new List<DailyAnalyticsPointDto>(days);
        decimal totalRevenue = 0m;
        int totalOrders = 0;
        int cancelledOrders = 0;
        int totalReturns = returnsRaw.Count;

        for (var i = 0; i < days; i++)
        {
            var day = startDate.AddDays(i);
            ordersByDate.TryGetValue(day, out var dayOrders);
            dayOrders ??= [];

            var dayRev = dayOrders
                .Where(o =>
                    o.OrderStatus != OrderStatuses.PendingPayment &&
                    o.OrderStatus != OrderStatuses.Cancelled &&
                    o.OrderStatus != OrderStatuses.Expired &&
                    o.Status != SellerOrderStatuses.Cancelled &&
                    o.Status != SellerOrderStatuses.DeliveryFailed &&
                    o.Status != SellerOrderStatuses.Returned)
                .Sum(o => Math.Max(0m, o.Subtotal - o.ShopDiscountAmount));

            var dayCancelled = dayOrders.Count(o =>
                o.Status == SellerOrderStatuses.Cancelled ||
                o.OrderStatus == OrderStatuses.Cancelled ||
                o.OrderStatus == OrderStatuses.Expired);

            var dayReturns = returnByDate.GetValueOrDefault(day, 0);

            totalRevenue += dayRev;
            totalOrders += dayOrders.Count;
            cancelledOrders += dayCancelled;

            series.Add(new DailyAnalyticsPointDto
            {
                Date = day.ToString("yyyy-MM-dd"),
                Revenue = dayRev,
                OrderCount = dayOrders.Count,
                CancelledCount = dayCancelled,
                ReturnCount = dayReturns
            });
        }

        var itemsQuery = FilterRevenueEligibleSellerOrders(soQuery)
            .SelectMany(so => so.Items)
            .Select(oi => new
            {
                oi.Variant.ProductId,
                oi.ProductNameSnapshot,
                oi.SKUSnapshot,
                oi.Quantity,
                LineRevenue = oi.UnitPrice * oi.Quantity
            });

        var itemsRaw = await itemsQuery.ToListAsync(cancellationToken);
        var topProducts = itemsRaw
            .GroupBy(x => new { x.ProductId, x.SKUSnapshot })
            .Select(g => new TopSellingProductDto
            {
                ProductId = g.Key.ProductId,
                ProductName = g.First().ProductNameSnapshot,
                SKU = g.Key.SKUSnapshot,
                QuantitySold = g.Sum(x => x.Quantity),
                Revenue = g.Sum(x => x.LineRevenue)
            })
            .OrderByDescending(x => x.Revenue)
            .ThenByDescending(x => x.QuantitySold)
            .Take(10)
            .ToList();

        return new TimeSeriesAnalyticsDto
        {
            PeriodDays = days,
            TotalRevenue = totalRevenue,
            TotalOrders = totalOrders,
            CancelledOrders = cancelledOrders,
            ReturnRequestsCount = totalReturns,
            CancellationRatePercent = totalOrders > 0 ? Math.Round((double)cancelledOrders / totalOrders * 100.0, 2) : 0d,
            ReturnRatePercent = totalOrders > 0 ? Math.Round((double)totalReturns / totalOrders * 100.0, 2) : 0d,
            Series = series,
            TopProducts = topProducts
        };
    }
}
