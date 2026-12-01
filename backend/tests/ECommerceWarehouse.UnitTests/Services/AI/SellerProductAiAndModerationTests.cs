using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.AI;
using ECommerceWarehouse.Application.Services.AI;
using ECommerceWarehouse.Domain.Entities.Catalog;
using ECommerceWarehouse.Domain.Entities.Seller;
using ECommerceWarehouse.Domain.Enums;

namespace ECommerceWarehouse.UnitTests.Services.AI;

public sealed class SellerProductAiAndModerationTests
{
    [Fact]
    public void ModerationRuleEngine_DetectsOffPlatformPhoneLinkPriceAnomalyAndProhibitedTerms()
    {
        var product = new Product
        {
            ProductId = 10,
            ProductName = "IPHONE SIÊU CẤP REP 1:1 GIÁ RẺ",
            Description = "Liên hệ Zalo 0988123456 hoặc https://zalo.me/abc để mua ngoài sàn",
            Images = new List<ProductImage>(),
            Variants = new List<ProductVariant>
            {
                new() { VariantId = 1, SKU = "A1", VariantName = "Ốp", Price = 10_000m, IsActive = true },
                new() { VariantId = 2, SKU = "A2", VariantName = "Máy", Price = 5_000_000m, IsActive = true }
            }
        };

        var findings = ProductModerationRuleEngine.Evaluate(product);

        Assert.True(ProductModerationRuleEngine.HasCriticalFinding(findings));
        Assert.Contains(findings, f => f.Code == "MISSING_IMAGES");
        Assert.Contains(findings, f => f.Code == "PROHIBITED_ITEM");
        Assert.Contains(findings, f => f.Code == "OFF_PLATFORM_CONTACT" && f.Evidence == "0988123456");
        Assert.Contains(findings, f => f.Code == "PRICE_ANOMALY");
    }

    [Fact]
    public async Task AdminModerationAiService_ShortCircuitsAtZeroTokensOnCriticalRuleFinding()
    {
        var badProduct = new Product
        {
            ProductId = 55,
            CategoryId = 1,
            ProductName = "Sản phẩm vi phạm",
            Description = "Nhắn trực tiếp 0912345678 giảm giá 50%",
            ProductStatus = ProductStatus.PendingReview,
            CreatedAt = DateTime.UtcNow.AddDays(-1),
            UpdatedAt = DateTime.UtcNow,
            Shop = new Shop { ShopId = 1, ShopName = "Test Shop" },
            Category = new Category { CategoryId = 1, CategoryName = "Điện tử" },
            Images = new List<ProductImage> { new() { ImageId = 1, ImageUrl = "/uploads/a.jpg" } },
            Variants = new List<ProductVariant> { new() { VariantId = 1, SKU = "S1", VariantName = "Đen", Price = 200_000m, IsActive = true } }
        };

        var fakeAi = new CountingAiService();
        var cache = new InMemoryTestCache();
        var service = new AdminProductModerationAiService(
            new FakeProductRepo(badProduct),
            new FakeCategoryRepo([new Category { CategoryId = 1, CategoryName = "Điện tử", IsActive = true }]),
            fakeAi,
            cache);

        var result = await service.CheckProductAsync(55, new AdminProductModerationRequestDto { ForceAiCheck = false });

        Assert.Equal(0, fakeAi.CallCount);
        Assert.Equal("RuleOnly", result.Source);
        Assert.Equal("High", result.RiskLevel);
        Assert.Equal("Reject", result.RecommendedAction);
        Assert.False(string.IsNullOrWhiteSpace(result.SuggestedRejectReason));

        // Gọi lại lần 2 khi UpdatedAt chưa đổi -> ăn cache
        var cachedResult = await service.CheckProductAsync(55);
        Assert.True(cachedResult.FromCache);
    }

    private sealed class CountingAiService : IAiService
    {
        public int CallCount { get; private set; }
        public bool IsConfigured => true;

        public Task<AiStructuredResult<T>> GenerateStructuredAsync<T>(AiStructuredRequest request, CancellationToken cancellationToken = default) where T : class
        {
            CallCount++;
            throw new InvalidOperationException("Should not be called when short-circuited.");
        }

        public Task<AiTextResult> GenerateTextAsync(AiTextRequest request, CancellationToken cancellationToken = default)
        {
            CallCount++;
            throw new InvalidOperationException();
        }
    }

    private sealed class InMemoryTestCache : IAppCache
    {
        private readonly Dictionary<string, object> _store = new();
        public bool TryGetValue<T>(string key, out T? value)
        {
            if (_store.TryGetValue(key, out var raw) && raw is T typed) { value = typed; return true; }
            value = default;
            return false;
        }
        public void Set<T>(string key, T value, TimeSpan ttl) => _store[key] = value!;
        public void Remove(string key) => _store.Remove(key);
        public async Task<T> GetOrCreateAsync<T>(string key, TimeSpan ttl, Func<CancellationToken, Task<T>> factory, CancellationToken cancellationToken = default)
        {
            if (TryGetValue<T>(key, out var existing) && existing is not null) return existing;
            var created = await factory(cancellationToken);
            Set(key, created, ttl);
            return created;
        }
    }

    private sealed class FakeCategoryRepo(IReadOnlyList<Category> list) : ICategoryRepository
    {
        public Task<IReadOnlyList<Category>> GetActiveAsNoTrackingAsync(CancellationToken cancellationToken = default) => Task.FromResult(list);
        public Task<Category?> GetActiveByIdAsNoTrackingAsync(long categoryId, CancellationToken cancellationToken = default)
            => Task.FromResult(list.FirstOrDefault(c => c.CategoryId == categoryId));
        public Task<IReadOnlyList<Category>> GetAllAsNoTrackingAsync(CancellationToken cancellationToken = default) => Task.FromResult(list);
        public Task<Category?> GetByIdAsync(long categoryId, CancellationToken cancellationToken = default)
            => Task.FromResult(list.FirstOrDefault(c => c.CategoryId == categoryId));
        public Task<bool> HasActiveProductsAsync(long categoryId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task AddAsync(Category category, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FakeProductRepo(Product product) : IProductRepository
    {
        public Task<Product?> GetByIdWithDetailsAsync(long productId, bool asNoTracking = false, CancellationToken cancellationToken = default)
            => Task.FromResult<Product?>(product.ProductId == productId ? product : null);
        public Task<Application.DTOs.Common.PagedResult<Product>> GetSellerPagedAsync(long sellerId, Application.DTOs.Catalog.SellerProductQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Product?> GetByIdForSellerWithDetailsAsync(long productId, long sellerId, bool asNoTracking = false, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Application.DTOs.Common.PagedResult<Product>> GetAdminPagedAsync(Application.DTOs.Catalog.AdminProductQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Application.DTOs.Common.PagedResult<Product>> GetPublicPagedAsync(Application.DTOs.Catalog.PublicProductQueryDto query, IReadOnlyCollection<long>? expandedCategoryIds = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Product?> GetPublicByIdWithDetailsAsync(long productId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IReadOnlyDictionary<long, int>> GetVariantAvailabilityByIdsAsync(IReadOnlyCollection<long> variantIds, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<ProductVariant?> GetVariantByIdForSellerAsync(long variantId, long sellerId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> ExistsSkuAsync(string sku, long? excludeVariantId = null, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<bool> ExistsBarcodeAsync(string barcode, long? excludeVariantId = null, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task AddAsync(Product p, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task AddVariantAsync(ProductVariant variant, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public void Update(Product p) => throw new NotImplementedException();
        public void UpdateVariant(ProductVariant variant) => throw new NotImplementedException();
        public void RemoveImages(IEnumerable<ProductImage> images) => throw new NotImplementedException();
    }
}
