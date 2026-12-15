using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.DTOs.Common;
using ECommerceWarehouse.Application.DTOs.Review;
using ECommerceWarehouse.Domain.Entities.Order;
using ECommerceWarehouse.Domain.Entities.Review;
using ECommerceWarehouse.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace ECommerceWarehouse.Infrastructure.Repositories;

public class ReviewRepository : IReviewRepository
{
    private readonly ApplicationDbContext _context;

    public ReviewRepository(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<ProductReviewsSummaryDto> GetProductReviewsAsync(
        long productId,
        ReviewQueryDto query,
        CancellationToken cancellationToken = default)
    {
        var q = _context.Reviews
            .AsNoTracking()
            .Where(r => r.IsVisible && r.OrderItem.Variant.ProductId == productId);

        var totalCount = await q.CountAsync(cancellationToken);
        var avg = totalCount > 0
            ? Math.Round(await q.AverageAsync(r => (double)r.Rating, cancellationToken), 2)
            : 0d;

        var items = await q
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.ReviewId)
            .Skip((query.NormalizedPage - 1) * query.NormalizedPageSize)
            .Take(query.NormalizedPageSize)
            .Select(r => new ReviewDto
            {
                ReviewId = r.ReviewId,
                CustomerId = r.CustomerId,
                CustomerName = r.Customer.FullName ?? r.Customer.Username ?? $"Khách #{r.CustomerId}",
                OrderItemId = r.OrderItemId,
                VariantId = r.OrderItem.VariantId,
                SKU = r.OrderItem.SKUSnapshot,
                Rating = r.Rating,
                Comment = r.Comment,
                IsVisible = r.IsVisible,
                CreatedAt = r.CreatedAt,
                ImageUrls = r.Images.OrderBy(i => i.DisplayOrder).Select(i => i.ImageUrl).ToList()
            })
            .ToListAsync(cancellationToken);

        return new ProductReviewsSummaryDto
        {
            AverageRating = avg,
            TotalReviews = totalCount,
            Reviews = PagedResult<ReviewDto>.Create(items, query.NormalizedPage, query.NormalizedPageSize, totalCount)
        };
    }

    public async Task<PagedResult<AdminReviewDto>> GetAdminReviewsAsync(
        AdminReviewQueryDto query,
        CancellationToken cancellationToken = default)
    {
        var q = _context.Reviews.AsNoTracking().AsQueryable();

        if (query.ProductId.HasValue && query.ProductId.Value > 0)
        {
            q = q.Where(r => r.OrderItem.Variant.ProductId == query.ProductId.Value);
        }

        if (query.Rating.HasValue && query.Rating.Value >= 1 && query.Rating.Value <= 5)
        {
            q = q.Where(r => r.Rating == query.Rating.Value);
        }

        if (query.IsVisible.HasValue)
        {
            q = q.Where(r => r.IsVisible == query.IsVisible.Value);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            q = q.Where(r =>
                (r.Comment != null && r.Comment.Contains(term)) ||
                r.OrderItem.ProductNameSnapshot.Contains(term) ||
                r.OrderItem.SKUSnapshot.Contains(term) ||
                (r.Customer.FullName != null && r.Customer.FullName.Contains(term)));
        }

        var totalCount = await q.CountAsync(cancellationToken);

        var items = await q
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.ReviewId)
            .Skip((query.NormalizedPage - 1) * query.NormalizedPageSize)
            .Take(query.NormalizedPageSize)
            .Select(r => new AdminReviewDto
            {
                ReviewId = r.ReviewId,
                CustomerId = r.CustomerId,
                CustomerName = r.Customer.FullName ?? r.Customer.Username ?? $"Khách #{r.CustomerId}",
                OrderItemId = r.OrderItemId,
                VariantId = r.OrderItem.VariantId,
                SKU = r.OrderItem.SKUSnapshot,
                ProductId = r.OrderItem.Variant.ProductId,
                ProductName = r.OrderItem.ProductNameSnapshot,
                ShopName = r.OrderItem.Variant.Product.Shop.ShopName,
                Rating = r.Rating,
                Comment = r.Comment,
                IsVisible = r.IsVisible,
                CreatedAt = r.CreatedAt,
                ImageUrls = r.Images.OrderBy(i => i.DisplayOrder).Select(i => i.ImageUrl).ToList()
            })
            .ToListAsync(cancellationToken);

        return PagedResult<AdminReviewDto>.Create(items, query.NormalizedPage, query.NormalizedPageSize, totalCount);
    }

    public async Task<OrderItem?> GetOrderItemWithOrderAsync(long orderItemId, CancellationToken cancellationToken = default)
        => await _context.OrderItems
            .Include(oi => oi.SellerOrder)
                .ThenInclude(so => so.Order)
            .Include(oi => oi.SellerOrder)
                .ThenInclude(so => so.Seller)
            .FirstOrDefaultAsync(oi => oi.OrderItemId == orderItemId, cancellationToken);

    public Task<bool> ExistsForOrderItemAsync(long orderItemId, CancellationToken cancellationToken = default)
        => _context.Reviews.AnyAsync(r => r.OrderItemId == orderItemId, cancellationToken);

    public Task<Review?> GetByIdAsync(long reviewId, CancellationToken cancellationToken = default)
        => _context.Reviews.FirstOrDefaultAsync(r => r.ReviewId == reviewId, cancellationToken);

    public async Task<ReviewDto?> GetDtoByIdAsync(long reviewId, CancellationToken cancellationToken = default)
        => await _context.Reviews
            .AsNoTracking()
            .Where(r => r.ReviewId == reviewId)
            .Select(r => new ReviewDto
            {
                ReviewId = r.ReviewId,
                CustomerId = r.CustomerId,
                CustomerName = r.Customer.FullName ?? r.Customer.Username ?? $"Khách #{r.CustomerId}",
                OrderItemId = r.OrderItemId,
                VariantId = r.OrderItem.VariantId,
                SKU = r.OrderItem.SKUSnapshot,
                Rating = r.Rating,
                Comment = r.Comment,
                IsVisible = r.IsVisible,
                CreatedAt = r.CreatedAt,
                ImageUrls = r.Images.OrderBy(i => i.DisplayOrder).Select(i => i.ImageUrl).ToList()
            })
            .FirstOrDefaultAsync(cancellationToken);

    public async Task AddAsync(Review review, CancellationToken cancellationToken = default)
        => await _context.Reviews.AddAsync(review, cancellationToken);
}
