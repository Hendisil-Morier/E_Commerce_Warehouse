using System.Reflection;
using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Common;
using ECommerceWarehouse.Application.DTOs.Seller;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Validators.Seller;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Identity;
using ECommerceWarehouse.Domain.Enums;
using ECommerceWarehouse.Domain.Exceptions;
using ECommerceWarehouse.WebAPI.Controllers.Warehouse;
using Microsoft.AspNetCore.Authorization;
using DomainSeller = ECommerceWarehouse.Domain.Entities.Seller.Seller;

namespace ECommerceWarehouse.UnitTests.Services;

/// <summary>
/// Kiểm thử đơn vị cho Nhóm H5:
/// - BUG-H09: Seller bị Suspended không được cập nhật hồ sơ, xác nhận/hủy đơn hay duyệt/từ chối trả hàng.
/// - BUG-H13: WarehouseIntelligenceController.GetOptimizedPickingRoute cho phép cả WarehouseStaff và WarehouseManager.
/// </summary>
public class SellerAndRbacHighBugsUnitTests
{
    private sealed class StubUnitOfWork : IUnitOfWork
    {
        public IGenericRepository<T> Repository<T>() where T : class => throw new NotImplementedException();
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
        public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default)
            => operation(cancellationToken);
        public void Dispose() { }
    }

    private sealed class StubCurrentUser(long userId, long? sellerId, params string[] roles) : ICurrentUser
    {
        public long? UserId => userId;
        public IReadOnlyList<string> Roles => roles;
        public long? SellerId => sellerId;
        public bool IsAuthenticated => true;
        public bool IsInRole(string role) => Roles.Contains(role);
        public Task<long?> GetSellerIdAsync(CancellationToken cancellationToken = default) => Task.FromResult(SellerId);
    }

    private sealed class InMemorySellerRepo(DomainSeller seller) : ISellerRepository
    {
        public Task<DomainSeller?> GetByUserIdWithUserAsync(long userId, CancellationToken cancellationToken = default)
            => Task.FromResult<DomainSeller?>(seller.UserId == userId ? seller : null);

        public Task<DomainSeller?> GetByUserIdWithUserAsNoTrackingAsync(long userId, CancellationToken cancellationToken = default)
            => GetByUserIdWithUserAsync(userId, cancellationToken);

        public Task<DomainSeller?> GetByIdWithUserAsync(long sellerId, CancellationToken cancellationToken = default)
            => Task.FromResult<DomainSeller?>(seller.SellerId == sellerId ? seller : null);

        public Task<PagedResult<DomainSeller>> GetPagedAsync(SellerListQueryDto query, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task AddAsync(DomainSeller entity, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void Update(DomainSeller entity) { }
    }

    // ==================== BUG-H09 ====================

    [Theory]
    [InlineData(SellerStatus.Suspended)]
    [InlineData(SellerStatus.Rejected)]
    [InlineData(SellerStatus.Pending)]
    public async Task SellerService_UpdateMySellerAsync_WhenNotApproved_Throws409SellerNotApproved(SellerStatus status)
    {
        var seller = new DomainSeller
        {
            SellerId = 10,
            UserId = 100,
            BusinessName = "Shop Gốc",
            Status = status,
            User = new User { UserId = 100, Username = "seller100", Email = "seller100@example.com", FullName = "Seller 100" }
        };

        var service = new SellerService(
            new InMemorySellerRepo(seller),
            new StubUnitOfWork(),
            new StubCurrentUser(100, 10, RoleNames.Seller),
            new RegisterSellerRequestValidator(),
            new RejectSellerRequestValidator(),
            new SuspendSellerRequestValidator(),
            new SellerListQueryValidator());

        var ex = await Assert.ThrowsAsync<BusinessException>(() =>
            service.UpdateMySellerAsync(new UpdateSellerProfileRequestDto
            {
                BusinessName = "Shop Đã Sửa Chui",
                TaxCode = "0123456789",
                Description = "Cập nhật khi bị đình chỉ"
            }));

        Assert.Equal(ErrorCodes.SellerNotApproved, ex.Code);
        Assert.Equal(409, ex.HttpStatus);
        Assert.Equal("Shop Gốc", seller.BusinessName);
    }

    // ==================== BUG-H13 ====================

    [Fact]
    public void WarehouseIntelligenceController_GetOptimizedPickingRoute_AllowsWarehouseStaffAndManager()
    {
        var method = typeof(WarehouseIntelligenceController)
            .GetMethod(nameof(WarehouseIntelligenceController.GetOptimizedPickingRoute));
        Assert.NotNull(method);

        var authorize = method!.GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(authorize);

        var allowedRoles = (authorize!.Roles ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        Assert.Contains(RoleNames.WarehouseStaff, allowedRoles);
        Assert.Contains(RoleNames.WarehouseManager, allowedRoles);

        // Endpoint dự báo hết hàng toàn kho vẫn giữ giới hạn WarehouseManager
        var forecastMethod = typeof(WarehouseIntelligenceController)
            .GetMethod(nameof(WarehouseIntelligenceController.GetWarehouseStockoutForecast));
        Assert.NotNull(forecastMethod);
        var forecastAuth = forecastMethod!.GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(forecastAuth);
        Assert.Equal(RoleNames.WarehouseManager, forecastAuth!.Policy);
    }
}
