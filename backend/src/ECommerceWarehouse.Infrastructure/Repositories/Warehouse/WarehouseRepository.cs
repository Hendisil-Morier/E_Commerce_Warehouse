using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.DTOs.Common;
using ECommerceWarehouse.Application.DTOs.Warehouse;
using ECommerceWarehouse.Domain.Entities.Warehouse;
using ECommerceWarehouse.Infrastructure.Data;
using ECommerceWarehouse.Infrastructure.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ECommerceWarehouse.Infrastructure.Repositories;

public class WarehouseRepository : IWarehouseRepository
{
    private readonly ApplicationDbContext _context;

    public WarehouseRepository(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<PagedResult<WarehouseDto>> GetPagedAsync(
        WarehouseQueryDto query,
        CancellationToken cancellationToken = default)
    {
        var baseQuery = _context.Warehouses
            .AsNoTracking()
            .Include(w => w.OwnerSeller)
            .Include(w => w.Locations)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim().ToLower();
            baseQuery = baseQuery.Where(w =>
                w.WarehouseName.ToLower().Contains(search) ||
                w.Address.ToLower().Contains(search));
        }

        if (!string.IsNullOrWhiteSpace(query.WarehouseType))
        {
            baseQuery = baseQuery.Where(w => w.WarehouseType == query.WarehouseType);
        }

        if (query.IsActive.HasValue)
        {
            baseQuery = baseQuery.Where(w => w.IsActive == query.IsActive.Value);
        }

        var projected = baseQuery
            .OrderByDescending(w => w.CreatedAt)
            .Select(w => new WarehouseDto
            {
                WarehouseId = w.WarehouseId,
                WarehouseName = w.WarehouseName,
                WarehouseType = w.WarehouseType,
                OwnerSellerId = w.OwnerSellerId,
                OwnerSellerName = w.OwnerSeller != null ? w.OwnerSeller.BusinessName : null,
                Address = w.Address,
                Province = w.Province,
                Latitude = w.Latitude,
                Longitude = w.Longitude,
                IsActive = w.IsActive,
                LocationCount = w.Locations.Count,
                CreatedAt = w.CreatedAt,
                UpdatedAt = w.UpdatedAt
            });

        return await projected.ToPagedResultAsync(query, cancellationToken);
    }

    public async Task<Warehouse?> GetByIdAsync(long warehouseId, CancellationToken cancellationToken = default)
        => await _context.Warehouses
            .Include(w => w.OwnerSeller)
            .Include(w => w.Locations)
            .FirstOrDefaultAsync(w => w.WarehouseId == warehouseId, cancellationToken);

    public async Task<bool> WarehouseHasStockOrActiveReservationsAsync(long warehouseId, CancellationToken cancellationToken = default)
    {
        var hasStock = await _context.Inventories
            .AsNoTracking()
            .AnyAsync(i => i.WarehouseId == warehouseId && (i.QuantityOnHand > 0 || i.QuantityReserved > 0), cancellationToken);
        if (hasStock) return true;

        return await _context.StockReservations
            .AsNoTracking()
            .AnyAsync(r => r.WarehouseId == warehouseId && r.Status == Domain.Constants.ReservationStatuses.Active, cancellationToken);
    }

    public async Task<bool> SellerExistsAsync(long sellerId, CancellationToken cancellationToken = default)
        => await _context.Sellers.AsNoTracking().AnyAsync(s => s.SellerId == sellerId, cancellationToken);

    public async Task AddWarehouseAsync(Warehouse warehouse, CancellationToken cancellationToken = default)
        => await _context.Warehouses.AddAsync(warehouse, cancellationToken);

    public async Task<List<WarehouseLocationDto>> GetLocationsAsync(
        long warehouseId,
        CancellationToken cancellationToken = default)
        => await _context.WarehouseLocations
            .AsNoTracking()
            .Where(l => l.WarehouseId == warehouseId)
            .OrderBy(l => l.LocationCode)
            .Select(l => new WarehouseLocationDto
            {
                LocationId = l.LocationId,
                WarehouseId = l.WarehouseId,
                LocationCode = l.LocationCode,
                StorageType = l.StorageType,
                IsSellable = l.IsSellable,
                IsActive = l.IsActive
            })
            .ToListAsync(cancellationToken);

    public async Task<WarehouseLocation?> GetLocationByIdAsync(long locationId, CancellationToken cancellationToken = default)
        => await _context.WarehouseLocations
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.LocationId == locationId, cancellationToken);

    public async Task<WarehouseLocation?> GetLocationForUpdateAsync(long locationId, CancellationToken cancellationToken = default)
        => await _context.WarehouseLocations
            .FirstOrDefaultAsync(l => l.LocationId == locationId, cancellationToken);

    public Task<bool> LocationHasStockAsync(long locationId, CancellationToken cancellationToken = default)
        => _context.Inventories.AnyAsync(
            i => i.LocationId == locationId && (i.QuantityOnHand > 0 || i.QuantityReserved > 0),
            cancellationToken);

    public async Task<bool> LocationCodeExistsAsync(
        long warehouseId,
        string locationCode,
        CancellationToken cancellationToken = default)
        => await _context.WarehouseLocations
            .AsNoTracking()
            .AnyAsync(l => l.WarehouseId == warehouseId && l.LocationCode == locationCode, cancellationToken);

    public async Task AddLocationAsync(WarehouseLocation location, CancellationToken cancellationToken = default)
        => await _context.WarehouseLocations.AddAsync(location, cancellationToken);

    public async Task<(long WarehouseId, string WarehouseName, long LocationId)?> GetDefaultPlatformSellableLocationAsync(
        CancellationToken cancellationToken = default)
    {
        var location = await _context.WarehouseLocations
            .AsNoTracking()
            .Where(l =>
                l.IsActive &&
                l.IsSellable &&
                l.Warehouse.IsActive &&
                l.Warehouse.WarehouseType == Domain.Constants.WarehouseTypes.Platform)
            .OrderBy(l => l.StorageType == Domain.Constants.StorageTypes.Standard ? 0 : 1)
            .ThenBy(l => l.WarehouseId)
            .ThenBy(l => l.LocationCode)
            .ThenBy(l => l.LocationId)
            .Select(l => new
            {
                l.WarehouseId,
                l.Warehouse.WarehouseName,
                l.LocationId
            })
            .FirstOrDefaultAsync(cancellationToken);

        return location == null
            ? null
            : (location.WarehouseId, location.WarehouseName, location.LocationId);
    }
}
