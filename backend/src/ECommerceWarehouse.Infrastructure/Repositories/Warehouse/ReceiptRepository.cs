using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.DTOs.Common;
using ECommerceWarehouse.Application.DTOs.Warehouse;
using ECommerceWarehouse.Domain.Entities.Warehouse;
using ECommerceWarehouse.Infrastructure.Data;
using ECommerceWarehouse.Infrastructure.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ECommerceWarehouse.Infrastructure.Repositories;

public class ReceiptRepository : IReceiptRepository
{
    private readonly ApplicationDbContext _context;

    public ReceiptRepository(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<PagedResult<ReceiptDto>> GetPagedAsync(
        ReceiptQueryDto query,
        CancellationToken cancellationToken = default)
    {
        var baseQuery = _context.InventoryReceipts
            .AsNoTracking()
            .Include(r => r.Warehouse)
            .Include(r => r.SenderSeller)
            .Include(r => r.CreatedByUser)
            .Include(r => r.ConfirmedByUser)
            .Include(r => r.Details)
            .AsQueryable();

        if (query.WarehouseId.HasValue)
        {
            baseQuery = baseQuery.Where(r => r.WarehouseId == query.WarehouseId.Value);
        }

        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            baseQuery = baseQuery.Where(r => r.Status == query.Status);
        }

        if (!string.IsNullOrWhiteSpace(query.ReceiptType))
        {
            baseQuery = baseQuery.Where(r => r.ReceiptType == query.ReceiptType);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim().ToLower();
            baseQuery = baseQuery.Where(r =>
                r.ReceiptCode.ToLower().Contains(search) ||
                (r.Note != null && r.Note.ToLower().Contains(search)));
        }

        var projected = baseQuery
            .OrderByDescending(r => r.CreatedAt)
            .Select(r => new ReceiptDto
            {
                ReceiptId = r.ReceiptId,
                ReceiptCode = r.ReceiptCode,
                WarehouseId = r.WarehouseId,
                WarehouseName = r.Warehouse.WarehouseName,
                ReceiptType = r.ReceiptType,
                Status = r.Status,
                SenderSellerId = r.SenderSellerId,
                SenderSellerName = r.SenderSeller != null ? r.SenderSeller.BusinessName : null,
                Note = r.Note,
                CreatedBy = r.CreatedBy,
                CreatedByName = r.CreatedByUser.FullName,
                ConfirmedBy = r.ConfirmedBy,
                ConfirmedByName = r.ConfirmedByUser != null ? r.ConfirmedByUser.FullName : null,
                CreatedAt = r.CreatedAt,
                ConfirmedAt = r.ConfirmedAt,
                TotalLines = r.Details.Count,
                TotalQuantity = r.Details.Sum(d => d.Quantity)
            });

        return await projected.ToPagedResultAsync(query, cancellationToken);
    }

    public async Task<InventoryReceipt?> GetByIdWithDetailsAsync(
        long receiptId,
        CancellationToken cancellationToken = default)
        => await _context.InventoryReceipts
            .Include(r => r.Warehouse)
            .Include(r => r.SenderSeller)
            .Include(r => r.CreatedByUser)
            .Include(r => r.ConfirmedByUser)
            .Include(r => r.Details)
                .ThenInclude(d => d.Variant)
                    .ThenInclude(v => v.Product)
            .Include(r => r.Details)
                .ThenInclude(d => d.Location)
            .FirstOrDefaultAsync(r => r.ReceiptId == receiptId, cancellationToken);

    public async Task<InventoryReceipt?> GetByIdWithDetailsForUpdateAsync(
        long receiptId,
        CancellationToken cancellationToken = default)
    {
        var receipt = await _context.InventoryReceipts
            .FromSqlInterpolated($"SELECT * FROM InventoryReceipts WHERE ReceiptId = {receiptId} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);

        if (receipt == null) return null;

        await _context.Entry(receipt)
            .Collection(r => r.Details)
            .LoadAsync(cancellationToken);

        if (receipt.SenderSellerId.HasValue)
        {
            await _context.Entry(receipt)
                .Reference(r => r.SenderSeller)
                .LoadAsync(cancellationToken);
        }

        return receipt;
    }

    public async Task<ReceiptDto?> GetDtoByIdAsync(long receiptId, CancellationToken cancellationToken = default)
    {
        var receipt = await _context.InventoryReceipts
            .AsNoTracking()
            .Include(r => r.Warehouse)
            .Include(r => r.SenderSeller)
            .Include(r => r.CreatedByUser)
            .Include(r => r.ConfirmedByUser)
            .Include(r => r.Details)
                .ThenInclude(d => d.Variant)
                    .ThenInclude(v => v.Product)
            .Include(r => r.Details)
                .ThenInclude(d => d.Location)
            .FirstOrDefaultAsync(r => r.ReceiptId == receiptId, cancellationToken);

        if (receipt == null) return null;

        return new ReceiptDto
        {
            ReceiptId = receipt.ReceiptId,
            ReceiptCode = receipt.ReceiptCode,
            WarehouseId = receipt.WarehouseId,
            WarehouseName = receipt.Warehouse.WarehouseName,
            ReceiptType = receipt.ReceiptType,
            Status = receipt.Status,
            SenderSellerId = receipt.SenderSellerId,
            SenderSellerName = receipt.SenderSeller?.BusinessName,
            Note = receipt.Note,
            CreatedBy = receipt.CreatedBy,
            CreatedByName = receipt.CreatedByUser.FullName,
            ConfirmedBy = receipt.ConfirmedBy,
            ConfirmedByName = receipt.ConfirmedByUser?.FullName,
            CreatedAt = receipt.CreatedAt,
            ConfirmedAt = receipt.ConfirmedAt,
            TotalLines = receipt.Details.Count,
            TotalQuantity = receipt.Details.Sum(d => d.Quantity),
            Details = receipt.Details.Select(d => new ReceiptDetailDto
            {
                ReceiptDetailId = d.ReceiptDetailId,
                VariantId = d.VariantId,
                SKU = d.Variant.SKU,
                ProductName = d.Variant.Product.ProductName,
                VariantName = d.Variant.VariantName,
                LocationId = d.LocationId,
                LocationCode = d.Location.LocationCode,
                Quantity = d.Quantity,
                UnitCost = d.UnitCost
            }).ToList()
        };
    }

    public async Task<bool> VariantExistsAsync(long variantId, CancellationToken cancellationToken = default)
        => await _context.ProductVariants.AsNoTracking().AnyAsync(v => v.VariantId == variantId, cancellationToken);

    public async Task<long?> GetVariantSellerIdAsync(long variantId, CancellationToken cancellationToken = default)
        => await _context.ProductVariants
            .AsNoTracking()
            .Where(v => v.VariantId == variantId)
            .Select(v => (long?)v.Product.Shop.SellerId)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<bool> TransferExistsAsync(long transferId, CancellationToken cancellationToken = default)
        => await _context.StockTransfers.AsNoTracking().AnyAsync(t => t.TransferId == transferId, cancellationToken);

    public async Task<bool> ReturnRequestExistsAsync(long returnRequestId, CancellationToken cancellationToken = default)
        => await _context.ReturnRequests.AsNoTracking().AnyAsync(r => r.ReturnRequestId == returnRequestId, cancellationToken);

    public async Task<List<ReceiptCatalogVariantOptionDto>> GetCatalogVariantOptionsAsync(
        string? search = null,
        long? sellerId = null,
        CancellationToken cancellationToken = default)
    {
        var query = _context.ProductVariants
            .AsNoTracking()
            .Where(v =>
                v.IsActive &&
                v.Product.Shop.Seller.Status == Domain.Enums.SellerStatus.Approved);

        if (sellerId.HasValue)
        {
            var sid = sellerId.Value;
            query = query.Where(v => v.Product.Shop.SellerId == sid);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var kw = search.Trim().ToLower();
            query = query.Where(v =>
                v.SKU.ToLower().Contains(kw) ||
                (v.Barcode != null && v.Barcode.ToLower().Contains(kw)) ||
                v.Product.ProductName.ToLower().Contains(kw) ||
                v.VariantName.ToLower().Contains(kw) ||
                v.Product.Shop.ShopName.ToLower().Contains(kw) ||
                v.Product.Shop.Seller.BusinessName.ToLower().Contains(kw));
        }

        var items = await query
            .OrderByDescending(v => v.ProductId)
            .ThenBy(v => v.VariantId)
            .Take(500)
            .Select(v => new ReceiptCatalogVariantOptionDto
            {
                VariantId = v.VariantId,
                ProductId = v.ProductId,
                SKU = v.SKU,
                Barcode = v.Barcode,
                ProductName = v.Product.ProductName,
                VariantName = v.VariantName,
                ProductStatus = v.Product.ProductStatus.ToString(),
                SellerId = v.Product.Shop.SellerId,
                SellerBusinessName = v.Product.Shop.Seller.BusinessName,
                ShopName = v.Product.Shop.ShopName,
                AvailableQuantity = 0
            })
            .ToListAsync(cancellationToken);

        if (items.Count == 0)
        {
            return items;
        }

        var variantIds = items.Select(i => i.VariantId).Distinct().ToList();
        var availabilityRows = await _context.VariantAvailabilities
            .AsNoTracking()
            .Where(va => variantIds.Contains(va.VariantId))
            .GroupBy(va => va.VariantId)
            .Select(g => new
            {
                VariantId = g.Key,
                Available = g.Sum(x => x.Available)
            })
            .ToListAsync(cancellationToken);

        var availMap = availabilityRows.ToDictionary(
            r => r.VariantId,
            r => (int)Math.Clamp(r.Available, 0m, int.MaxValue));

        foreach (var item in items)
        {
            if (availMap.TryGetValue(item.VariantId, out var qty))
            {
                item.AvailableQuantity = qty;
            }
        }

        return items;
    }

    public async Task AddAsync(InventoryReceipt receipt, CancellationToken cancellationToken = default)
        => await _context.InventoryReceipts.AddAsync(receipt, cancellationToken);

    public void Update(InventoryReceipt receipt)
        => _context.InventoryReceipts.Update(receipt);
}
