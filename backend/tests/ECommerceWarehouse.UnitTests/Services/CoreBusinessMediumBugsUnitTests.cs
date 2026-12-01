using System.Linq.Expressions;
using System.Reflection;
using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Catalog;
using ECommerceWarehouse.Application.DTOs.Common;
using ECommerceWarehouse.Application.DTOs.Customer;
using ECommerceWarehouse.Application.DTOs.Review;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Validators.Catalog;
using ECommerceWarehouse.Application.Validators.Customer;
using ECommerceWarehouse.Application.Validators.Review;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Catalog;
using ECommerceWarehouse.Domain.Entities.Customer;
using ECommerceWarehouse.Domain.Entities.Order;
using ECommerceWarehouse.Domain.Entities.Review;
using ECommerceWarehouse.Domain.Entities.Seller;
using ECommerceWarehouse.Domain.Enums;
using ECommerceWarehouse.Domain.Exceptions;
using ECommerceWarehouse.Infrastructure.Repositories;
using DomainSeller = ECommerceWarehouse.Domain.Entities.Seller.Seller;

namespace ECommerceWarehouse.UnitTests.Services;

/// <summary>
/// Kiểm thử đơn vị cho Nhóm M2:
/// - BUG-M01: Sửa nội dung/ảnh/biến thể của sản phẩm Active phải đưa về PendingReview.
/// - BUG-M04: Đổi/xóa địa chỉ mặc định phải flush pha 1 (bỏ mặc định cũ / xóa) trước pha 2 (gán mặc định mới) trong cùng transaction.
/// - BUG-M05: Đánh giá sản phẩm yêu cầu SellerOrder.Status == Delivered (không cho đánh giá đơn con Cancelled/Returned dù Order tổng Completed).
/// - BUG-M07: Bộ lọc doanh thu Dashboard loại trừ PendingPayment, Cancelled, Expired, DeliveryFailed, Returned.
/// </summary>
public class CoreBusinessMediumBugsUnitTests
{
    private sealed class StubCurrentUser(long userId) : ICurrentUser
    {
        public long? UserId => userId;
        public IReadOnlyList<string> Roles => [RoleNames.Customer];
        public long? SellerId => null;
        public bool IsAuthenticated => true;
        public bool IsInRole(string role) => Roles.Contains(role);
        public Task<long?> GetSellerIdAsync(CancellationToken cancellationToken = default) => Task.FromResult<long?>(null);
    }

    // ==================== BUG-M01 ====================

    private sealed class FakeSellerResolver(DomainSeller seller) : IApprovedSellerResolver
    {
        public Task<DomainSeller> RequireApprovedSellerAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(seller);
    }

    private sealed class InMemoryShopRepo(Shop shop) : IShopRepository
    {
        public Task<IReadOnlyList<Shop>> GetBySellerIdAsNoTrackingAsync(long sellerId, bool? isActive = null, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<Shop>>([shop]);
        public Task<Shop?> GetByIdAndSellerIdAsync(long shopId, long sellerId, CancellationToken cancellationToken = default)
            => Task.FromResult<Shop?>(shop.ShopId == shopId && shop.SellerId == sellerId ? shop : null);
        public Task<Shop?> GetPublicActiveByIdWithSellerAsNoTrackingAsync(long shopId, CancellationToken cancellationToken = default) => Task.FromResult<Shop?>(null);
        public Task<int> CountActiveProductsByShopIdAsync(long shopId, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<bool> ExistsShopNameForSellerAsync(long sellerId, string shopName, long? excludeShopId = null, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task AddAsync(Shop s, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void Update(Shop s) { }
    }

    private sealed class InMemoryCategoryRepo(params Category[] categories) : ICategoryRepository
    {
        private readonly List<Category> _cats = [.. categories];
        public Task<IReadOnlyList<Category>> GetActiveAsNoTrackingAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<Category>>(_cats);
        public Task<Category?> GetActiveByIdAsNoTrackingAsync(long categoryId, CancellationToken cancellationToken = default)
            => Task.FromResult(_cats.FirstOrDefault(c => c.CategoryId == categoryId && c.IsActive));
        public Task<IReadOnlyList<Category>> GetAllAsNoTrackingAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<Category>>(_cats);
        public Task<Category?> GetByIdAsync(long categoryId, CancellationToken cancellationToken = default) => Task.FromResult(_cats.FirstOrDefault(c => c.CategoryId == categoryId));
        public Task<bool> HasActiveProductsAsync(long categoryId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task AddAsync(Category category, CancellationToken cancellationToken = default) { _cats.Add(category); return Task.CompletedTask; }
    }

    private sealed class InMemoryProductRepo(Shop shop, Category cat1, Category cat2) : IProductRepository
    {
        public List<Product> Products { get; } = [];
        private long _nextVarId = 200;

        public Task<PagedResult<Product>> GetSellerPagedAsync(long sellerId, SellerProductQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Product?> GetByIdForSellerWithDetailsAsync(long productId, long sellerId, bool asNoTracking = false, CancellationToken cancellationToken = default)
        {
            var p = Products.FirstOrDefault(x => x.ProductId == productId && x.Shop.SellerId == sellerId);
            if (p != null)
            {
                p.Shop = shop;
                p.Category = p.CategoryId == cat1.CategoryId ? cat1 : cat2;
            }
            return Task.FromResult(p);
        }
        public Task<PagedResult<Product>> GetAdminPagedAsync(AdminProductQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Product?> GetByIdWithDetailsAsync(long productId, bool asNoTracking = false, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PagedResult<Product>> GetPublicPagedAsync(PublicProductQueryDto query, IReadOnlyCollection<long>? expandedCategoryIds = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Product?> GetPublicByIdWithDetailsAsync(long productId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IReadOnlyDictionary<long, int>> GetVariantAvailabilityByIdsAsync(IReadOnlyCollection<long> variantIds, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<ProductVariant?> GetVariantByIdForSellerAsync(long variantId, long sellerId, CancellationToken cancellationToken = default)
            => Task.FromResult(Products.Where(p => p.Shop.SellerId == sellerId).SelectMany(p => p.Variants).FirstOrDefault(v => v.VariantId == variantId));
        public Task<bool> ExistsSkuAsync(string sku, long? excludeVariantId = null, CancellationToken cancellationToken = default)
            => Task.FromResult(Products.SelectMany(p => p.Variants).Any(v => (!excludeVariantId.HasValue || v.VariantId != excludeVariantId.Value) && string.Equals(v.SKU, sku, StringComparison.OrdinalIgnoreCase)));
        public Task<bool> ExistsBarcodeAsync(string barcode, long? excludeVariantId = null, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task AddAsync(Product product, CancellationToken cancellationToken = default) { Products.Add(product); return Task.CompletedTask; }
        public Task AddVariantAsync(ProductVariant variant, CancellationToken cancellationToken = default)
        {
            variant.VariantId = ++_nextVarId;
            var p = Products.First(x => x.ProductId == variant.ProductId);
            variant.Product = p;
            p.Variants.Add(variant);
            return Task.CompletedTask;
        }
        public void Update(Product product) { }
        public void UpdateVariant(ProductVariant variant) { }
        public void RemoveImages(IEnumerable<ProductImage> images)
        {
            foreach (var img in images.ToList())
                foreach (var p in Products) p.Images.Remove(img);
        }
    }

    private sealed class SimpleUow : IUnitOfWork
    {
        public IGenericRepository<T> Repository<T>() where T : class => throw new NotImplementedException();
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
        public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default) => operation(cancellationToken);
        public void Dispose() { }
    }

    [Fact]
    public async Task SellerProductService_UpdateActiveProductContent_TransitionsToPendingReview()
    {
        var seller = new DomainSeller { SellerId = 1, UserId = 10, BusinessName = "Shop A", Status = SellerStatus.Approved };
        var shop = new Shop { ShopId = 10, SellerId = 1, Seller = seller, ShopName = "Flagship", IsActive = true };
        var cat1 = new Category { CategoryId = 1, CategoryName = "Điện tử", IsActive = true };
        var cat2 = new Category { CategoryId = 2, CategoryName = "Phụ kiện", IsActive = true };
        var productRepo = new InMemoryProductRepo(shop, cat1, cat2);

        var product = new Product
        {
            ProductId = 50,
            ShopId = 10,
            Shop = shop,
            CategoryId = 1,
            Category = cat1,
            ProductName = "Tai nghe chính hãng",
            Description = "Mô tả sạch",
            ProductStatus = ProductStatus.Active,
            Images = [new ProductImage { ImageId = 1, ProductId = 50, ImageUrl = "/uploads/a.png", IsPrimary = true, DisplayOrder = 0 }],
            Variants = [new ProductVariant { VariantId = 101, ProductId = 50, SKU = "TN-01", VariantName = "Đen", Price = 500_000m, IsActive = true }]
        };
        product.Variants.First().Product = product;
        productRepo.Products.Add(product);

        var service = new SellerProductService(
            productRepo,
            new InMemoryShopRepo(shop),
            new InMemoryCategoryRepo(cat1, cat2),
            new SimpleUow(),
            new FakeSellerResolver(seller),
            new SellerProductQueryValidator(),
            new CreateProductRequestValidator(),
            new UpdateProductRequestValidator(),
            new UpsertVariantRequestValidator());

        var updated = await service.UpdateProductAsync(50, new UpdateProductRequestDto
        {
            ShopId = 10,
            CategoryId = 1,
            ProductName = "Tai nghe chính hãng - Zalo 0999999999",
            Description = "Mô tả đã thay đổi lách kiểm duyệt"
        });

        Assert.Equal(nameof(ProductStatus.PendingReview), updated.ProductStatus);
    }

    [Fact]
    public async Task SellerProductService_AddAndUpdateVariantOnActiveProduct_TransitionsToPendingReview()
    {
        var seller = new DomainSeller { SellerId = 1, UserId = 10, BusinessName = "Shop A", Status = SellerStatus.Approved };
        var shop = new Shop { ShopId = 10, SellerId = 1, Seller = seller, ShopName = "Flagship", IsActive = true };
        var cat1 = new Category { CategoryId = 1, CategoryName = "Điện tử", IsActive = true };
        var cat2 = new Category { CategoryId = 2, CategoryName = "Phụ kiện", IsActive = true };
        var productRepo = new InMemoryProductRepo(shop, cat1, cat2);

        var p1 = new Product
        {
            ProductId = 51,
            ShopId = 10,
            Shop = shop,
            CategoryId = 1,
            Category = cat1,
            ProductName = "SP 1",
            ProductStatus = ProductStatus.Active,
            Images = [new ProductImage { ImageId = 1, ProductId = 51, ImageUrl = "/uploads/a.png", IsPrimary = true }],
            Variants = [new ProductVariant { VariantId = 102, ProductId = 51, SKU = "SP1-A", VariantName = "Bản A", Price = 300_000m, IsActive = true }]
        };
        p1.Variants.First().Product = p1;

        var p2 = new Product
        {
            ProductId = 52,
            ShopId = 10,
            Shop = shop,
            CategoryId = 1,
            Category = cat1,
            ProductName = "SP 2",
            ProductStatus = ProductStatus.Active,
            Images = [new ProductImage { ImageId = 2, ProductId = 52, ImageUrl = "/uploads/b.png", IsPrimary = true }],
            Variants = [new ProductVariant { VariantId = 103, ProductId = 52, SKU = "SP2-A", VariantName = "Bản A", Price = 300_000m, IsActive = true }]
        };
        p2.Variants.First().Product = p2;
        productRepo.Products.AddRange([p1, p2]);

        var service = new SellerProductService(
            productRepo,
            new InMemoryShopRepo(shop),
            new InMemoryCategoryRepo(cat1, cat2),
            new SimpleUow(),
            new FakeSellerResolver(seller),
            new SellerProductQueryValidator(),
            new CreateProductRequestValidator(),
            new UpdateProductRequestValidator(),
            new UpsertVariantRequestValidator());

        // 1. Thêm biến thể mới vào SP Active -> chuyển về PendingReview
        await service.AddVariantAsync(51, new UpsertVariantRequestDto
        {
            SKU = "SP1-B",
            VariantName = "Bản B",
            Price = 999_000m,
            IsActive = true
        });
        Assert.Equal(ProductStatus.PendingReview, p1.ProductStatus);

        // 2. Sửa giá/tên biến thể trên SP Active -> chuyển về PendingReview
        await service.UpdateVariantAsync(103, new UpsertVariantRequestDto
        {
            SKU = "SP2-A",
            VariantName = "Bản A - Đổi tên",
            Price = 1_500_000m,
            IsActive = true
        });
        Assert.Equal(ProductStatus.PendingReview, p2.ProductStatus);
    }

    // ==================== BUG-M04 ====================

    private sealed class AddressTrackingRepo : IGenericRepository<UserAddress>
    {
        public List<UserAddress> Items { get; } = [];
        public Task<UserAddress?> GetByIdAsync(long id) => Task.FromResult(Items.FirstOrDefault(a => a.AddressId == id));
        public Task<IEnumerable<UserAddress>> GetAllAsync() => Task.FromResult<IEnumerable<UserAddress>>(Items.ToList());
        public Task<IEnumerable<UserAddress>> FindAsync(Expression<Func<UserAddress, bool>> predicate)
            => Task.FromResult<IEnumerable<UserAddress>>(Items.Where(predicate.Compile()).ToList());
        public Task AddAsync(UserAddress entity)
        {
            if (entity.AddressId == 0) entity.AddressId = Items.Count == 0 ? 1 : Items.Max(x => x.AddressId) + 1;
            Items.Add(entity);
            return Task.CompletedTask;
        }
        public void Update(UserAddress entity) { }
        public void Remove(UserAddress entity) => Items.Remove(entity);
    }

    private sealed class SaveCountTrackingUow(AddressTrackingRepo repo) : IUnitOfWork
    {
        public List<int> DefaultCountsAtEachSaveInTx { get; } = [];
        private bool _inTx;

        public IGenericRepository<T> Repository<T>() where T : class => (IGenericRepository<T>)(object)repo;
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            if (_inTx)
            {
                DefaultCountsAtEachSaveInTx.Add(repo.Items.Count(a => a.IsDefault));
            }
            return Task.FromResult(1);
        }
        public async Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default)
        {
            _inTx = true;
            DefaultCountsAtEachSaveInTx.Clear();
            try
            {
                await operation(cancellationToken);
            }
            finally
            {
                _inTx = false;
            }
        }
        public void Dispose() { }
    }

    [Fact]
    public async Task UserAddressService_SwitchCreateUpdateDeleteDefault_UsesTwoPhaseFlushInTransaction()
    {
        var repo = new AddressTrackingRepo();
        repo.Items.Add(new UserAddress
        {
            AddressId = 1,
            UserId = 200,
            RecipientName = "A",
            PhoneNumber = "0912345678",
            Province = "HN",
            District = "Ba Đình",
            Ward = "Kim Mã",
            StreetAddress = "10 Kim Mã",
            IsDefault = true
        });
        var uow = new SaveCountTrackingUow(repo);
        var service = new UserAddressService(
            uow,
            new StubCurrentUser(200),
            new CreateAddressRequestValidator(),
            new UpdateAddressRequestValidator());

        // 1. CreateAddressAsync(IsDefault=true): pha 1 flush 0 default -> pha 2 flush 1 default
        await service.CreateAddressAsync(new CreateAddressRequestDto
        {
            RecipientName = "B",
            PhoneNumber = "0987654321",
            Province = "HCM",
            District = "Q1",
            Ward = "P1",
            StreetAddress = "20 Lê Lợi",
            IsDefault = true
        });
        Assert.Equal([0, 1], uow.DefaultCountsAtEachSaveInTx);

        // 2. SetDefaultAddressAsync(1): pha 1 flush 0 default -> pha 2 flush 1 default
        await service.SetDefaultAddressAsync(1);
        Assert.Equal([0, 1], uow.DefaultCountsAtEachSaveInTx);

        // 3. UpdateAddressAsync(2, IsDefault=true): pha 1 flush 0 default -> pha 2 flush 1 default
        await service.UpdateAddressAsync(2, new UpdateAddressRequestDto
        {
            RecipientName = "B Updated",
            PhoneNumber = "0987654321",
            Province = "HCM",
            District = "Q1",
            Ward = "P1",
            StreetAddress = "22 Lê Lợi",
            IsDefault = true
        });
        Assert.Equal([0, 1], uow.DefaultCountsAtEachSaveInTx);

        // 4. DeleteAddressAsync(2): pha 1 xóa bản ghi mặc định (0 default) -> pha 2 gán mặc định mới (1 default)
        await service.DeleteAddressAsync(2);
        Assert.Equal([0, 1], uow.DefaultCountsAtEachSaveInTx);
        Assert.Single(repo.Items);
        Assert.True(repo.Items[0].IsDefault);
    }

    // ==================== BUG-M05 ====================

    private sealed class StubReviewRepo : IReviewRepository
    {
        public OrderItem? Item { get; set; }
        public List<Review> Reviews { get; } = [];
        public Task<ProductReviewsSummaryDto> GetProductReviewsAsync(long productId, ReviewQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PagedResult<AdminReviewDto>> GetAdminReviewsAsync(AdminReviewQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OrderItem?> GetOrderItemWithOrderAsync(long orderItemId, CancellationToken cancellationToken = default) => Task.FromResult(Item);
        public Task<bool> ExistsForOrderItemAsync(long orderItemId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<Review?> GetByIdAsync(long reviewId, CancellationToken cancellationToken = default) => Task.FromResult(Reviews.FirstOrDefault(r => r.ReviewId == reviewId));
        public Task<ReviewDto?> GetDtoByIdAsync(long reviewId, CancellationToken cancellationToken = default)
        {
            var r = Reviews.FirstOrDefault(x => x.ReviewId == reviewId);
            return Task.FromResult<ReviewDto?>(r == null ? null : new ReviewDto { ReviewId = r.ReviewId, Rating = r.Rating, Comment = r.Comment });
        }
        public Task AddAsync(Review review, CancellationToken cancellationToken = default)
        {
            review.ReviewId = Reviews.Count + 1;
            Reviews.Add(review);
            return Task.CompletedTask;
        }
    }

    [Theory]
    [InlineData(SellerOrderStatuses.Cancelled)]
    [InlineData(SellerOrderStatuses.Returned)]
    [InlineData(SellerOrderStatuses.DeliveryFailed)]
    [InlineData(SellerOrderStatuses.Shipped)]
    public async Task ReviewService_CreateReviewAsync_NonDeliveredSellerOrderOnCompletedOrder_Throws409(string sellerOrderStatus)
    {
        var repo = new StubReviewRepo
        {
            Item = new OrderItem
            {
                OrderItemId = 901,
                SellerOrder = new SellerOrder
                {
                    SellerOrderId = 90,
                    Status = sellerOrderStatus,
                    Order = new Order { OrderId = 9, CustomerId = 300, OrderStatus = OrderStatuses.Completed }
                }
            }
        };

        var service = new ReviewService(repo, new SimpleUow(), new StubCurrentUser(300), new CreateReviewRequestValidator());

        var ex = await Assert.ThrowsAsync<BusinessException>(() =>
            service.CreateReviewAsync(new CreateReviewRequestDto { OrderItemId = 901, Rating = 5, Comment = "Tốt" }));

        Assert.Equal(409, ex.HttpStatus);
        Assert.Equal(ErrorCodes.BusinessRuleViolation, ex.Code);
        Assert.Empty(repo.Reviews);
    }

    [Fact]
    public async Task ReviewService_CreateReviewAsync_DeliveredSellerOrder_Succeeds()
    {
        var repo = new StubReviewRepo
        {
            Item = new OrderItem
            {
                OrderItemId = 902,
                SellerOrder = new SellerOrder
                {
                    SellerOrderId = 91,
                    Status = SellerOrderStatuses.Delivered,
                    Order = new Order { OrderId = 9, CustomerId = 300, OrderStatus = OrderStatuses.Processing }
                }
            }
        };

        var service = new ReviewService(repo, new SimpleUow(), new StubCurrentUser(300), new CreateReviewRequestValidator());

        var dto = await service.CreateReviewAsync(new CreateReviewRequestDto { OrderItemId = 902, Rating = 5, Comment = "Giao nhanh" });
        Assert.Equal(5, dto.Rating);
        Assert.Single(repo.Reviews);
    }

    // ==================== BUG-M07 ====================

    [Fact]
    public void DashboardRepository_FilterRevenueEligibleSellerOrders_ExcludesPendingPaymentFailedCancelledReturned()
    {
        var method = typeof(DashboardRepository).GetMethod(
            "FilterRevenueEligibleSellerOrders",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.NotNull(method);

        var pendingPaymentOrder = new Order { OrderId = 1, OrderStatus = OrderStatuses.PendingPayment };
        var expiredOrder = new Order { OrderId = 2, OrderStatus = OrderStatuses.Expired };
        var cancelledOrder = new Order { OrderId = 3, OrderStatus = OrderStatuses.Cancelled };
        var confirmedOrder = new Order { OrderId = 4, OrderStatus = OrderStatuses.Confirmed };
        var completedOrder = new Order { OrderId = 5, OrderStatus = OrderStatuses.Completed };

        var rows = new List<SellerOrder>
        {
            new() { SellerOrderId = 1, SellerId = 1, Subtotal = 100_000m, Status = SellerOrderStatuses.Pending, Order = pendingPaymentOrder },
            new() { SellerOrderId = 2, SellerId = 1, Subtotal = 200_000m, Status = SellerOrderStatuses.Cancelled, Order = expiredOrder },
            new() { SellerOrderId = 3, SellerId = 1, Subtotal = 300_000m, Status = SellerOrderStatuses.Cancelled, Order = cancelledOrder },
            new() { SellerOrderId = 4, SellerId = 1, Subtotal = 400_000m, Status = SellerOrderStatuses.DeliveryFailed, Order = confirmedOrder },
            new() { SellerOrderId = 5, SellerId = 1, Subtotal = 500_000m, Status = SellerOrderStatuses.Returned, Order = completedOrder },
            new() { SellerOrderId = 6, SellerId = 1, Subtotal = 600_000m, Status = SellerOrderStatuses.Confirmed, Order = confirmedOrder },
            new() { SellerOrderId = 7, SellerId = 1, Subtotal = 700_000m, Status = SellerOrderStatuses.Delivered, Order = completedOrder },
        }.AsQueryable();

        var filtered = (IQueryable<SellerOrder>)method!.Invoke(null, [rows])!;
        var eligible = filtered.ToList();

        Assert.Equal(2, eligible.Count);
        Assert.Equal(1_300_000m, eligible.Sum(x => x.Subtotal));
    }
}
