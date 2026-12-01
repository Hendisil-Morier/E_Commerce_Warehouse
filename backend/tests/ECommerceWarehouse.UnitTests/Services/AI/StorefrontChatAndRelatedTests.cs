using System.Text.Json;
using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.AI;
using ECommerceWarehouse.Application.Services.AI;
using ECommerceWarehouse.Application.Validators.AI;
using ECommerceWarehouse.Domain.Entities.Catalog;

namespace ECommerceWarehouse.UnitTests.Services.AI;

public sealed class StorefrontChatAndRelatedTests
{
    [Fact]
    public async Task StorefrontChat_GreetingUsesFastPathAtZeroTokens()
    {
        var ai = new ScriptedAiService();
        var service = new StorefrontChatService(
            ai,
            new FakeCatalogQueryRepo(),
            new FakeCategoryRepo(),
            new SimpleTestCache(),
            new StorefrontChatRequestValidator());

        var res = await service.HandleChatAsync(new StorefrontChatRequestDto { Message = "Xin chào!" });

        Assert.Equal(0, ai.CallCount);
        Assert.Equal("Greeting", res.Intent);
        Assert.NotEmpty(res.QuickReplies);
    }

    [Fact]
    public async Task StorefrontChat_ServerSideHydrationFiltersOutHallucinatedProductIds()
    {
        var realCandidate = new CatalogCandidateProjection(
            ProductId: 101,
            ProductName: "Tai nghe Bluetooth Modu Air",
            Description: "Chống ồn chủ động",
            ShopId: 1,
            ShopName: "Modu Official",
            CategoryId: 2,
            ParentCategoryId: null,
            CategoryName: "Điện tử",
            PrimaryImageUrl: "/uploads/air.jpg",
            MinPrice: 390_000m,
            MaxPrice: 450_000m,
            TotalAvailableQuantity: 15,
            CreatedAt: DateTime.UtcNow);

        var ai = new ScriptedAiService(
            // Call 1: Intent Extraction
            """{"intent":"SearchProduct","keywords":["tai nghe"],"categoryId":2,"maxPrice":500000,"inStockOnly":true,"sortBy":"relevance"}""",
            // Call 2: Grounded Answer cố tình chèn ID bịa 999999 cùng với ID thật 101
            """{"reply":"Mình gợi ý mẫu Tai nghe Bluetooth Modu Air đang còn hàng.","recommendedProductIds":[101, 999999],"quickReplies":["Xem thêm mẫu khác"]}""");

        var repo = new FakeCatalogQueryRepo(searchResults: [realCandidate]);
        var service = new StorefrontChatService(
            ai, repo, new FakeCategoryRepo(), new SimpleTestCache(), new StorefrontChatRequestValidator());

        var res = await service.HandleChatAsync(new StorefrontChatRequestDto
        {
            Message = "Tìm tai nghe bluetooth dưới 500k còn hàng"
        });

        Assert.Equal(2, ai.CallCount);
        Assert.Single(res.Products);
        Assert.Equal(101, res.Products[0].ProductId);
        Assert.Equal(390_000m, res.Products[0].MinPrice);
        Assert.True(res.Products[0].InStock);
    }

    [Fact]
    public async Task RelatedProducts_CombinesCoOccurrenceContentScoreAndAppliesShopDiversityCap()
    {
        var anchor = new CatalogProductAnchorProjection(
            ProductId: 1,
            ProductName: "Bàn phím cơ Keychron K2",
            ShopId: 10,
            CategoryId: 5,
            ParentCategoryId: 1,
            MinPrice: 1_500_000m,
            MaxPrice: 1_800_000m);

        var now = DateTime.UtcNow;
        var candidates = new List<CatalogCandidateProjection>
        {
            // 4 sản phẩm cùng Shop 10 (kiểm tra diversity cap tối đa 3 SP cùng shop trước khi sang shop khác)
            new(2, "Bàn phím cơ Keychron K6", null, 10, "Shop A", 5, 1, "Bàn phím", null, 1_600_000m, 1_600_000m, 10, now),
            new(3, "Bàn phím cơ Keychron K8", null, 10, "Shop A", 5, 1, "Bàn phím", null, 1_700_000m, 1_700_000m, 10, now),
            new(4, "Keycap bàn phím cơ PBT", null, 10, "Shop A", 5, 1, "Bàn phím", null, 450_000m, 450_000m, 10, now),
            new(5, "Kê tay gỗ bàn phím cơ", null, 10, "Shop A", 5, 1, "Bàn phím", null, 350_000m, 350_000m, 10, now),
            // 1 sản phẩm ở Shop 20 được mua kèm nhiều
            new(6, "Chuột không dây Logitech MX", null, 20, "Shop B", 6, 1, "Chuột", null, 1_400_000m, 1_400_000m, 8, now)
        };

        var coStats = new CoOccurrenceStatsProjection(
            AnchorOrderCount: 10,
            CoOrderCountsByProductId: new Dictionary<long, int> { [6] = 6 },
            TotalOrderCountsByProductId: new Dictionary<long, int> { [6] = 10 });

        var repo = new FakeCatalogQueryRepo(anchor: anchor, contentCandidates: candidates, coStats: coStats);
        var service = new ProductRecommendationService(repo, new SimpleTestCache());

        var related = await service.GetRelatedProductsAsync(1, limit: 4);

        Assert.Equal(4, related.Count);
        Assert.DoesNotContain(related, x => x.ProductId == 1);
        Assert.Equal(6, related[0].ProductId);
        Assert.Equal("Thường được mua cùng", related[0].MatchReason);
        Assert.True(related.Count(x => x.ShopId == 10) <= 3);
    }

    private sealed class ScriptedAiService(params string[] jsonResponses) : IAiService
    {
        private readonly Queue<string> _queue = new(jsonResponses);
        public int CallCount { get; private set; }
        public bool IsConfigured => true;

        public Task<AiStructuredResult<T>> GenerateStructuredAsync<T>(AiStructuredRequest request, CancellationToken cancellationToken = default) where T : class
        {
            CallCount++;
            var json = _queue.Dequeue();
            var parsed = JsonSerializer.Deserialize<T>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            return Task.FromResult(new AiStructuredResult<T>(parsed, false, 10, 10, 5));
        }

        public Task<AiTextResult> GenerateTextAsync(AiTextRequest request, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
    }

    private sealed class FakeCategoryRepo : ICategoryRepository
    {
        private static readonly IReadOnlyList<Category> Cats = [new Category { CategoryId = 2, CategoryName = "Điện tử", IsActive = true }];
        public Task<IReadOnlyList<Category>> GetActiveAsNoTrackingAsync(CancellationToken cancellationToken = default) => Task.FromResult(Cats);
        public Task<Category?> GetActiveByIdAsNoTrackingAsync(long categoryId, CancellationToken cancellationToken = default) => Task.FromResult(Cats.FirstOrDefault(c => c.CategoryId == categoryId));
        public Task<IReadOnlyList<Category>> GetAllAsNoTrackingAsync(CancellationToken cancellationToken = default) => Task.FromResult(Cats);
        public Task<Category?> GetByIdAsync(long categoryId, CancellationToken cancellationToken = default) => Task.FromResult(Cats.FirstOrDefault(c => c.CategoryId == categoryId));
        public Task<bool> HasActiveProductsAsync(long categoryId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task AddAsync(Category category, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FakeCatalogQueryRepo(
        IReadOnlyList<CatalogCandidateProjection>? searchResults = null,
        CatalogProductAnchorProjection? anchor = null,
        IReadOnlyList<CatalogCandidateProjection>? contentCandidates = null,
        CoOccurrenceStatsProjection? coStats = null) : IAiCatalogQueryRepository
    {
        public Task<IReadOnlyList<CatalogCandidateProjection>> SearchActiveProductsAsync(CatalogSearchCriteria criteria, CancellationToken cancellationToken = default)
            => Task.FromResult(searchResults ?? Array.Empty<CatalogCandidateProjection>());
        public Task<IReadOnlyList<CatalogCandidateProjection>> GetActiveProductsByIdsAsync(IReadOnlyCollection<long> productIds, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<CatalogCandidateProjection>>((searchResults ?? Array.Empty<CatalogCandidateProjection>()).Where(p => productIds.Contains(p.ProductId)).ToList());
        public Task<CatalogProductAnchorProjection?> GetActiveProductAnchorAsync(long productId, CancellationToken cancellationToken = default)
            => Task.FromResult(anchor);
        public Task<CoOccurrenceStatsProjection> GetProductCoOccurrenceAsync(long productId, int lookbackDays = 180, int maxNeighbors = 25, CancellationToken cancellationToken = default)
            => Task.FromResult(coStats ?? new CoOccurrenceStatsProjection(0, new Dictionary<long, int>(), new Dictionary<long, int>()));
        public Task<IReadOnlyList<CatalogCandidateProjection>> GetContentRelatedCandidatesAsync(long excludeProductId, long categoryId, long? parentCategoryId, long shopId, int maxCandidates = 60, CancellationToken cancellationToken = default)
            => Task.FromResult(contentCandidates ?? Array.Empty<CatalogCandidateProjection>());
    }

    private sealed class SimpleTestCache : IAppCache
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
}
