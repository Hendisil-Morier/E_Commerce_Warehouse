using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Catalog;
using ECommerceWarehouse.Application.DTOs.Common;
using ECommerceWarehouse.Application.DTOs.Identity;
using ECommerceWarehouse.Application.DTOs.Warehouse;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Validators.Catalog;
using ECommerceWarehouse.Application.Validators.Identity;
using ECommerceWarehouse.Application.Validators.Warehouse;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Identity;
using ECommerceWarehouse.Domain.Entities.Warehouse;
using ECommerceWarehouse.Domain.Exceptions;
using ECommerceWarehouse.Infrastructure.Services.AI;
using ECommerceWarehouse.WebAPI.Controllers.Seller;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;

namespace ECommerceWarehouse.UnitTests.Services;

/// <summary>
/// Kiểm thử đơn vị cho Nhóm L1:
/// - BUG-L01: appsettings.json không hardcode mật khẩu DB / JWT Secret; JWT yêu cầu secret UTF-8 >= 32 bytes.
/// - BUG-L05: GET /api/v1/inventory/availability không lộ tồn kho biến thể Draft/Inactive và ẩn TotalReserved với khách ẩn danh.
/// - BUG-L06: SellerUploadsController gắn RequestSizeLimit/RequestFormLimits; SellerMediaService kiểm tra ApprovedSeller trước khi đọc stream.
/// - BUG-L07: AiCacheHelper tự dọn KeyLocks sau khi hoàn tất single-flight (không rò rỉ bộ nhớ).
/// </summary>
public class LowSeverityGroup1UnitTests
{
    // ==================== BUG-L01 ====================

    [Fact]
    public void AppSettingsJson_DoesNotContainHardcodedDbPasswordOrJwtSecret()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        string? appSettingsPath = null;
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "ECommerceWarehouse.WebAPI", "appsettings.json");
            if (File.Exists(candidate))
            {
                appSettingsPath = candidate;
                break;
            }
            dir = dir.Parent;
        }

        Assert.NotNull(appSettingsPath);
        using var doc = JsonDocument.Parse(File.ReadAllText(appSettingsPath!));

        var conn = doc.RootElement.GetProperty("ConnectionStrings").GetProperty("DefaultConnection").GetString() ?? "";
        var secret = doc.RootElement.GetProperty("JwtSettings").GetProperty("Secret").GetString() ?? "";

        Assert.True(string.IsNullOrWhiteSpace(conn), "appsettings.json không được hardcode ConnectionStrings:DefaultConnection có mật khẩu.");
        Assert.True(string.IsNullOrWhiteSpace(secret), "appsettings.json không được hardcode JwtSettings:Secret.");
    }

    private sealed class InMemoryRepo<T> : IGenericRepository<T> where T : class
    {
        public List<T> Items { get; } = [];
        public Task<T?> GetByIdAsync(long id) => Task.FromResult<T?>(null);
        public Task<IEnumerable<T>> GetAllAsync() => Task.FromResult<IEnumerable<T>>(Items.ToList());
        public Task<IEnumerable<T>> FindAsync(Expression<Func<T, bool>> predicate) => Task.FromResult<IEnumerable<T>>(Items.Where(predicate.Compile()).ToList());
        public Task AddAsync(T entity) { Items.Add(entity); return Task.CompletedTask; }
        public void Update(T entity) { }
        public void Remove(T entity) => Items.Remove(entity);
    }

    private sealed class SimpleUow : IUnitOfWork
    {
        private readonly Dictionary<Type, object> _repos = new();
        public void Register<T>(InMemoryRepo<T> repo) where T : class => _repos[typeof(T)] = repo;
        public IGenericRepository<T> Repository<T>() where T : class
        {
            if (_repos.TryGetValue(typeof(T), out var r)) return (IGenericRepository<T>)r;
            var created = new InMemoryRepo<T>();
            _repos[typeof(T)] = created;
            return created;
        }
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
        public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default) => operation(cancellationToken);
        public void Dispose() { }
    }

    [Fact]
    public async Task AuthService_RejectsShortJwtSecretUnder32Bytes()
    {
        var users = new InMemoryRepo<User>();
        var u = new User { UserId = 1, Email = "a@b.com", FullName = "A", IsActive = true };
        u.PasswordHash = new PasswordHasher<User>().HashPassword(u, "Pass@123");
        users.Items.Add(u);

        var uow = new SimpleUow();
        uow.Register(users);

        var shortConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["JwtSettings:Secret"] = "too-short-secret",
                ["JwtSettings:Issuer"] = "Test",
                ["JwtSettings:Audience"] = "Test",
                ["JwtSettings:AccessTokenExpirationMinutes"] = "60"
            })
            .Build();

        var auth = new AuthService(uow, shortConfig, new RefreshTokenRequestValidator());
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            auth.LoginAsync(new LoginRequestDto { Email = "a@b.com", Password = "Pass@123" }, "127.0.0.1"));
    }

    // ==================== BUG-L05 ====================

    private sealed class StubActor(long? userId, params string[] roles) : ICurrentUser
    {
        public long? UserId => userId;
        public IReadOnlyList<string> Roles => roles;
        public long? SellerId => null;
        public bool IsAuthenticated => userId.HasValue;
        public bool IsInRole(string role) => Roles.Contains(role);
        public Task<long?> GetSellerIdAsync(CancellationToken cancellationToken = default) => Task.FromResult<long?>(null);
    }

    private sealed class StubInventoryRepo(VariantAvailabilityDto availability, bool isPublic = true) : IInventoryRepository
    {
        public Task<Inventory?> GetByLocationAndVariantAsync(long locationId, long variantId, CancellationToken cancellationToken = default) => Task.FromResult<Inventory?>(null);
        public Task<Inventory?> GetByIdAsync(long inventoryId, CancellationToken cancellationToken = default) => Task.FromResult<Inventory?>(null);
        public Task<WarehouseLocation?> GetLocationByIdAsync(long locationId, CancellationToken cancellationToken = default) => Task.FromResult<WarehouseLocation?>(null);
        public Task AddInventoryAsync(Inventory inventory, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task AddStockMovementAsync(StockMovement movement, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<int> TryReserveAtomicAsync(long inventoryId, int quantity, CancellationToken cancellationToken = default) => Task.FromResult(1);
        public Task<PagedResult<InventoryItemDto>> GetPagedInventoryAsync(InventoryQueryDto query, long? restrictedSellerId = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> IsVariantPubliclyAvailableAsync(long variantId, CancellationToken cancellationToken = default) => Task.FromResult(isPublic);
        public Task<VariantAvailabilityDto> GetVariantAvailabilityAsync(long variantId, CancellationToken cancellationToken = default) => Task.FromResult(availability);
        public Task<PagedResult<StockMovementDto>> GetPagedMovementsAsync(StockMovementQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<StockReconciliationItemDto>> GetReconciliationDiscrepanciesAsync(CancellationToken cancellationToken = default) => Task.FromResult<List<StockReconciliationItemDto>>([]);
    }

    [Fact]
    public async Task InventoryLedgerService_GetVariantAvailabilityAsync_HidesTotalReservedForAnonymous()
    {
        var raw = new VariantAvailabilityDto { VariantId = 10, TotalOnHand = 50, TotalReserved = 12, AvailableQuantity = 38 };
        var service = new InventoryLedgerService(
            new StubInventoryRepo(raw, isPublic: true),
            new SimpleUow(),
            new StubActor(null),
            new InventoryQueryValidator(),
            new StockMovementQueryValidator());

        var dto = await service.GetVariantAvailabilityAsync(10);

        Assert.Equal(38, dto.AvailableQuantity);
        Assert.Equal(0, dto.TotalReserved);
        Assert.Equal(38, dto.TotalOnHand);

        // Biến thể Draft/Inactive không lộ tồn kho cho khách ẩn danh
        var privateService = new InventoryLedgerService(
            new StubInventoryRepo(raw, isPublic: false),
            new SimpleUow(),
            new StubActor(null),
            new InventoryQueryValidator(),
            new StockMovementQueryValidator());

        var hiddenDto = await privateService.GetVariantAvailabilityAsync(10);
        Assert.Equal(0, hiddenDto.AvailableQuantity);
        Assert.Equal(0, hiddenDto.TotalOnHand);
        Assert.Equal(0, hiddenDto.TotalReserved);

        // Quản lý kho vẫn xem đầy đủ OnHand/Reserved kể cả biến thể chưa public
        var managerService = new InventoryLedgerService(
            new StubInventoryRepo(raw, isPublic: false),
            new SimpleUow(),
            new StubActor(1, RoleNames.WarehouseManager),
            new InventoryQueryValidator(),
            new StockMovementQueryValidator());

        var internalDto = await managerService.GetVariantAvailabilityAsync(10);
        Assert.Equal(50, internalDto.TotalOnHand);
        Assert.Equal(12, internalDto.TotalReserved);
        Assert.Equal(38, internalDto.AvailableQuantity);
    }

    // ==================== BUG-L06 ====================

    [Fact]
    public void SellerUploadsController_UploadImage_HasRequestSizeAndFormLimitsAttributes()
    {
        var method = typeof(SellerUploadsController).GetMethod(nameof(SellerUploadsController.UploadImage));
        Assert.NotNull(method);

        var sizeLimit = method!.GetCustomAttribute<RequestSizeLimitAttribute>();
        var formLimits = method.GetCustomAttribute<RequestFormLimitsAttribute>();

        Assert.NotNull(sizeLimit);
        Assert.NotNull(formLimits);
    }

    private sealed class RejectingSellerResolver : IApprovedSellerResolver
    {
        public Task<ECommerceWarehouse.Domain.Entities.Seller.Seller> RequireApprovedSellerAsync(CancellationToken cancellationToken = default)
            => throw BusinessException.SellerNotApproved("Chưa được duyệt.");
    }

    private sealed class NoopStorage : IFileStorageService
    {
        public Task<StoredFileResult> SaveProductImageAsync(Stream content, string extension, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task DeleteIfExistsAsync(string relativeUrl, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FailIfReadNonSeekableStream : Stream
    {
        public bool WasRead { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) { WasRead = true; throw new InvalidOperationException("Không được đọc stream trước khi kiểm tra ApprovedSeller!"); }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) { WasRead = true; throw new InvalidOperationException("Không được đọc stream trước khi kiểm tra ApprovedSeller!"); }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public async Task SellerMediaService_UploadProductImageAsync_RejectsUnapprovedSellerBeforeReadingStream()
    {
        var opts = new FileStorageOptions { MaxImageSizeBytes = 5 * 1024 * 1024 };
        var service = new SellerMediaService(
            new RejectingSellerResolver(),
            new NoopStorage(),
            new UploadImageInputValidator(opts),
            opts);

        await using var stream = new FailIfReadNonSeekableStream();
        var ex = await Assert.ThrowsAsync<BusinessException>(() =>
            service.UploadProductImageAsync(new UploadImageInput
            {
                FileName = "test.png",
                ContentType = "image/png",
                SizeBytes = 100,
                Content = stream
            }));

        Assert.Equal(ErrorCodes.SellerNotApproved, ex.Code);
        Assert.False(stream.WasRead);
    }

    // ==================== BUG-L07 ====================

    [Fact]
    public async Task AiCacheHelper_RunSingleFlightAsync_CleansUpIdleLocksAfterCompletion()
    {
        var prefix = $"l07-test-{Guid.NewGuid():N}-";
        var tasks = Enumerable.Range(0, 15).Select(i =>
            AiCacheHelper.RunSingleFlightAsync($"{prefix}{i}", async () =>
            {
                await Task.Delay(5);
                return i;
            }, CancellationToken.None));

        await Task.WhenAll(tasks);

        var keyLocksField = typeof(AiCacheHelper).GetField("KeyLocks", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(keyLocksField);
        var dict = (System.Collections.IDictionary)keyLocksField!.GetValue(null)!;

        var leakedCount = 0;
        foreach (var k in dict.Keys)
        {
            if (k is string s && s.StartsWith(prefix, StringComparison.Ordinal))
            {
                leakedCount++;
            }
        }

        Assert.Equal(0, leakedCount);
    }

    private sealed class CountingAnalyticsRepo : IWarehouseAnalyticsRepository
    {
        public int SnapshotCalls { get; private set; }

        public Task<IReadOnlyList<VariantSalesStockSnapshot>> GetVariantSalesStockSnapshotsAsync(long? warehouseId, long? sellerId, CancellationToken cancellationToken = default)
        {
            SnapshotCalls++;
            return Task.FromResult<IReadOnlyList<VariantSalesStockSnapshot>>([]);
        }

        public Task<IssuePickingSourceProjection?> GetIssueForPickingRouteAsync(long issueId, CancellationToken cancellationToken = default)
            => Task.FromResult<IssuePickingSourceProjection?>(null);
    }

    private sealed class SimpleAppCache : IAppCache
    {
        private readonly Dictionary<string, object> _store = new();
        public bool TryGetValue<T>(string key, out T? value)
        {
            if (_store.TryGetValue(key, out var raw) && raw is T typed) { value = typed; return true; }
            value = default;
            return false;
        }
        public void Set<T>(string key, T value, TimeSpan ttl) { if (value is not null) _store[key] = value; }
        public async Task<T> GetOrCreateAsync<T>(string key, TimeSpan ttl, Func<CancellationToken, Task<T>> factory, CancellationToken cancellationToken = default)
        {
            if (TryGetValue<T>(key, out var existing) && existing is not null) return existing;
            var created = await factory(cancellationToken);
            Set(key, created, ttl);
            return created;
        }
        public void Remove(string key) => _store.Remove(key);
    }

    [Fact]
    public async Task WarehouseIntelligenceService_CachesStockoutForecastServerSide()
    {
        var repo = new CountingAnalyticsRepo();
        var cache = new SimpleAppCache();
        var service = new ECommerceWarehouse.Application.Services.AI.WarehouseIntelligenceService(
            repo,
            new RejectingSellerResolver(),
            cache);

        await service.GetWarehouseStockoutForecastAsync(warehouseId: 1);
        await service.GetWarehouseStockoutForecastAsync(warehouseId: 1);

        Assert.Equal(1, repo.SnapshotCalls);
    }
}
