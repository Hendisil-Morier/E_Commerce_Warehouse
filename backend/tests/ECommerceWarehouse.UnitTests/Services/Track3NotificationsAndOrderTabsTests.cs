using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Common;
using ECommerceWarehouse.Application.DTOs.Customer;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Customer;
using ECommerceWarehouse.Domain.Exceptions;
using Microsoft.Extensions.Configuration;

namespace ECommerceWarehouse.UnitTests.Services;

public class Track3NotificationsAndOrderTabsTests
{
    private sealed class StubUnitOfWork : IUnitOfWork
    {
        public IGenericRepository<T> Repository<T>() where T : class => throw new NotImplementedException();
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
        public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default)
            => operation(cancellationToken);
        public void Dispose() { }
    }

    private sealed class StubCurrentUser : ICurrentUser
    {
        public long? UserId { get; set; } = 100;
        public IReadOnlyList<string> Roles { get; set; } = [RoleNames.Customer];
        public long? SellerId => null;
        public bool IsAuthenticated => UserId.HasValue;
        public bool IsInRole(string role) => Roles.Contains(role);
        public Task<long?> GetSellerIdAsync(CancellationToken cancellationToken = default) => Task.FromResult<long?>(null);
    }

    private sealed class InMemoryNotificationRepo : INotificationRepository
    {
        public List<Notification> Items { get; } = [];
        public Dictionary<string, List<long>> RoleUsers { get; } = new();
        public Dictionary<long, string> Emails { get; } = new();

        public Task AddAsync(Notification notification, CancellationToken cancellationToken = default)
        {
            notification.NotificationId = Items.Count + 1;
            Items.Add(notification);
            return Task.CompletedTask;
        }

        public Task AddRangeAsync(IEnumerable<Notification> notifications, CancellationToken cancellationToken = default)
        {
            foreach (var n in notifications)
            {
                n.NotificationId = Items.Count + 1;
                Items.Add(n);
            }
            return Task.CompletedTask;
        }

        public Task<PagedResult<NotificationDto>> GetPagedByUserAsync(long userId, NotificationQueryDto query, CancellationToken cancellationToken = default)
        {
            var q = Items.Where(n => n.UserId == userId);
            if (query.UnreadOnly == true) q = q.Where(n => !n.IsRead);
            var list = q.OrderByDescending(n => n.CreatedAt).Select(n => new NotificationDto
            {
                NotificationId = n.NotificationId,
                Type = n.Type,
                Title = n.Title,
                Message = n.Message,
                LinkUrl = n.LinkUrl,
                IsRead = n.IsRead,
                CreatedAt = n.CreatedAt
            }).ToList();
            return Task.FromResult(PagedResult<NotificationDto>.Create(list, query.Page, query.PageSize, list.Count));
        }

        public Task<int> GetUnreadCountAsync(long userId, CancellationToken cancellationToken = default)
            => Task.FromResult(Items.Count(n => n.UserId == userId && !n.IsRead));

        public Task<Notification?> GetByIdAsync(long notificationId, CancellationToken cancellationToken = default)
            => Task.FromResult(Items.FirstOrDefault(n => n.NotificationId == notificationId));

        public Task<int> MarkAllAsReadAsync(long userId, CancellationToken cancellationToken = default)
        {
            var unread = Items.Where(n => n.UserId == userId && !n.IsRead).ToList();
            foreach (var n in unread) n.IsRead = true;
            return Task.FromResult(unread.Count);
        }

        public Task<List<long>> GetActiveUserIdsByRolesAsync(IReadOnlyCollection<string> roleNames, CancellationToken cancellationToken = default)
        {
            var ids = roleNames
                .Where(RoleUsers.ContainsKey)
                .SelectMany(r => RoleUsers[r])
                .Distinct()
                .ToList();
            return Task.FromResult(ids);
        }

        public Task<string?> GetUserEmailByIdAsync(long userId, CancellationToken cancellationToken = default)
            => Task.FromResult(Emails.TryGetValue(userId, out var email) ? email : null);
    }

    private sealed class FailingEmailSender : IEmailSender
    {
        public int Calls { get; private set; }
        public Task SendEmailAsync(string toEmail, string subject, string htmlBody, string? plainTextBody = null, CancellationToken cancellationToken = default)
        {
            Calls++;
            throw new InvalidOperationException("SMTP down");
        }
    }

    private sealed class SpyEmailSender : IEmailSender
    {
        public List<(string To, string Subject)> Sent { get; } = [];
        public Task SendEmailAsync(string toEmail, string subject, string htmlBody, string? plainTextBody = null, CancellationToken cancellationToken = default)
        {
            Sent.Add((toEmail, subject));
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task NotificationService_CreateForUserAndRoles_UnreadCountAndMarkAllAsRead()
    {
        var repo = new InMemoryNotificationRepo();
        repo.RoleUsers[RoleNames.WarehouseStaff] = [201, 202];
        repo.RoleUsers[RoleNames.WarehouseManager] = [202, 203];
        var currentUser = new StubCurrentUser { UserId = 100 };
        var service = new NotificationService(repo, new StubUnitOfWork(), currentUser);

        await service.CreateForUserAsync(100, NotificationTypes.OrderConfirmed, "Xác nhận", "Nội dung", "/orders/1");
        await service.CreateForUserAsync(100, NotificationTypes.OrderShipped, "Xuất kho", "Nội dung", "/orders/1");
        await service.CreateForRolesAsync([RoleNames.WarehouseStaff, RoleNames.WarehouseManager], NotificationTypes.WarehouseIssueToPick, "Phiếu xuất", "Soạn hàng", "/warehouse/issues");

        var unread = await service.GetUnreadCountAsync();
        Assert.Equal(2, unread.UnreadCount);
        Assert.Equal(3, repo.Items.Count(n => n.Type == NotificationTypes.WarehouseIssueToPick));

        var marked = await service.MarkAllAsReadAsync();
        Assert.Equal(2, marked);
        Assert.Equal(0, (await service.GetUnreadCountAsync()).UnreadCount);
    }

    [Fact]
    public async Task NotificationService_MarkAsRead_OtherUserThrowsForbidden()
    {
        var repo = new InMemoryNotificationRepo();
        var currentUser = new StubCurrentUser { UserId = 100 };
        var service = new NotificationService(repo, new StubUnitOfWork(), currentUser);

        await service.CreateForUserAsync(100, NotificationTypes.OrderConfirmed, "Title", "Msg");
        currentUser.UserId = 999;

        var ex = await Assert.ThrowsAsync<BusinessException>(() => service.MarkAsReadAsync(1));
        Assert.Equal(ErrorCodes.Forbidden, ex.Code);
        Assert.Equal(403, ex.HttpStatus);
    }

    [Fact]
    public async Task NotificationService_EmailFailure_DoesNotThrowOrBreakFlow()
    {
        var repo = new InMemoryNotificationRepo();
        repo.Emails[100] = "customer@example.com";
        var failingEmail = new FailingEmailSender();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Notifications:EmailEnabled"] = "true" })
            .Build();
        var service = new NotificationService(repo, new StubUnitOfWork(), new StubCurrentUser(), failingEmail, configuration: config);

        await service.CreateForUserAsync(
            100,
            NotificationTypes.OrderDelivered,
            "Đã giao",
            "Vui lòng xác nhận",
            sendCustomerEmailIfImportant: true);

        await Task.Delay(50);
        Assert.Single(repo.Items);
        Assert.Equal(1, failingEmail.Calls);
    }

    [Fact]
    public async Task NotificationService_SendsEmailOnlyForImportantCustomerMilestones()
    {
        var repo = new InMemoryNotificationRepo();
        repo.Emails[100] = "customer@example.com";
        var spyEmail = new SpyEmailSender();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Notifications:EmailEnabled"] = "true" })
            .Build();
        var service = new NotificationService(repo, new StubUnitOfWork(), new StubCurrentUser(), spyEmail, configuration: config);

        await service.CreateForUserAsync(100, NotificationTypes.OrderPreparing, "Đang soạn", "Kho đang soạn", sendCustomerEmailIfImportant: true);
        await service.CreateForUserAsync(100, NotificationTypes.OrderConfirmed, "Đã xác nhận", "Shop đã xác nhận", sendCustomerEmailIfImportant: true);

        await Task.Delay(50);
        Assert.Single(spyEmail.Sent);
        Assert.Contains("Đã xác nhận", spyEmail.Sent[0].Subject);
    }

    private sealed class SpyRealtimePublisher : INotificationRealtimePublisher
    {
        public List<(long UserId, NotificationDto Notification)> Published { get; } = [];
        public List<(long UserId, int UnreadCount)> ReadUpdates { get; } = [];
        public bool ShouldThrow { get; set; }

        public Task PublishNotificationAsync(long userId, NotificationDto notification, CancellationToken cancellationToken = default)
        {
            if (ShouldThrow) throw new InvalidOperationException("Hub down");
            Published.Add((userId, notification));
            return Task.CompletedTask;
        }

        public Task PublishReadStateChangedAsync(long userId, int unreadCount, CancellationToken cancellationToken = default)
        {
            if (ShouldThrow) throw new InvalidOperationException("Hub down");
            ReadUpdates.Add((userId, unreadCount));
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task NotificationRealtimeBuffer_FlushesOnlyAfterCommit_AndClearsOnRollback()
    {
        var repo = new InMemoryNotificationRepo();
        repo.RoleUsers[RoleNames.Admin] = [1, 2];
        var publisher = new SpyRealtimePublisher();
        var buffer = new NotificationRealtimeBuffer(publisher);
        var currentUser = new StubCurrentUser { UserId = 1 };
        var service = new NotificationService(repo, new StubUnitOfWork(), currentUser, realtimeBuffer: buffer, realtimePublisher: publisher);

        // Chưa flush -> chưa đẩy SignalR
        await service.CreateForRolesAsync([RoleNames.Admin], NotificationTypes.AdminRefundPending, "Hoàn tiền", "Chờ duyệt", "/admin/refunds");
        Assert.Empty(publisher.Published);

        // Giả lập rollback -> xóa buffer, không đẩy thông báo ảo
        buffer.Clear();
        await buffer.FlushAsync();
        Assert.Empty(publisher.Published);

        // Tạo mới & commit (FlushAsync) -> đẩy đúng 2 Admin với NotificationId thật
        await service.CreateForRolesAsync([RoleNames.Admin], NotificationTypes.AdminProductPending, "Duyệt SP", "Có SP mới", "/admin/products");
        await buffer.FlushAsync();
        Assert.Equal(2, publisher.Published.Count);
        Assert.All(publisher.Published, p => Assert.True(p.Notification.NotificationId > 0));
        Assert.Equal(new[] { 1L, 2L }, publisher.Published.Select(p => p.UserId).OrderBy(x => x).ToArray());

        // Flush lần 2 không gửi trùng
        await buffer.FlushAsync();
        Assert.Equal(2, publisher.Published.Count);

        // Đánh dấu đọc -> đồng bộ read-state qua SignalR
        await service.MarkAsReadAsync(publisher.Published.First(p => p.UserId == 1).Notification.NotificationId);
        Assert.Single(publisher.ReadUpdates);
        Assert.Equal((1L, 1), publisher.ReadUpdates[0]);

        await service.MarkAllAsReadAsync();
        Assert.Equal(2, publisher.ReadUpdates.Count);
        Assert.Equal((1L, 0), publisher.ReadUpdates[1]);
    }

    [Fact]
    public async Task NotificationRealtimeBuffer_PublisherFailure_DoesNotThrow()
    {
        var repo = new InMemoryNotificationRepo();
        var publisher = new SpyRealtimePublisher { ShouldThrow = true };
        var buffer = new NotificationRealtimeBuffer(publisher);
        var service = new NotificationService(repo, new StubUnitOfWork(), new StubCurrentUser { UserId = 100 }, realtimeBuffer: buffer, realtimePublisher: publisher);

        await service.CreateForUserAsync(100, NotificationTypes.OrderDelivered, "Đã giao", "Nội dung", "/orders/1");
        await buffer.FlushAsync();
        Assert.Single(repo.Items);
    }

    [Theory]
    [InlineData(OrderStatuses.PendingPayment, new[] { SellerOrderStatuses.Pending }, false, OrderTabClassifier.TabPendingPayment)]
    [InlineData(OrderStatuses.Confirmed, new[] { SellerOrderStatuses.Pending, SellerOrderStatuses.Pending }, false, OrderTabClassifier.TabPending)]
    [InlineData(OrderStatuses.Processing, new[] { SellerOrderStatuses.Preparing, SellerOrderStatuses.Pending }, false, OrderTabClassifier.TabPreparing)]
    [InlineData(OrderStatuses.PartiallyShipped, new[] { SellerOrderStatuses.Shipped, SellerOrderStatuses.Preparing }, false, OrderTabClassifier.TabShipping)]
    [InlineData(OrderStatuses.PartiallyShipped, new[] { SellerOrderStatuses.Delivered, SellerOrderStatuses.DeliveryFailed }, false, OrderTabClassifier.TabShipping)]
    [InlineData(OrderStatuses.Completed, new[] { SellerOrderStatuses.Delivered, SellerOrderStatuses.Completed }, false, OrderTabClassifier.TabDelivered)]
    [InlineData(OrderStatuses.Cancelled, new[] { SellerOrderStatuses.Cancelled }, false, OrderTabClassifier.TabCancelled)]
    [InlineData(OrderStatuses.Expired, new[] { SellerOrderStatuses.Cancelled }, false, OrderTabClassifier.TabCancelled)]
    [InlineData(OrderStatuses.PartiallyShipped, new[] { SellerOrderStatuses.Delivered, SellerOrderStatuses.Returned }, true, OrderTabClassifier.TabReturns)]
    public void OrderTabClassifier_ClassifiesMultiShopOrdersCorrectly(
        string orderStatus,
        string[] sellerStatuses,
        bool hasReturnRequest,
        string expectedTab)
    {
        var actual = OrderTabClassifier.ClassifyCustomerOrder(orderStatus, sellerStatuses, hasReturnRequest);
        Assert.Equal(expectedTab, actual);
    }

    [Theory]
    [InlineData(SellerOrderStatuses.Pending, false, OrderTabClassifier.TabPending)]
    [InlineData(SellerOrderStatuses.Confirmed, false, OrderTabClassifier.TabPreparing)]
    [InlineData(SellerOrderStatuses.Preparing, false, OrderTabClassifier.TabPreparing)]
    [InlineData(SellerOrderStatuses.ReadyToShip, false, OrderTabClassifier.TabPreparing)]
    [InlineData(SellerOrderStatuses.Shipped, false, OrderTabClassifier.TabShipping)]
    [InlineData(SellerOrderStatuses.DeliveryFailed, false, OrderTabClassifier.TabShipping)]
    [InlineData(SellerOrderStatuses.Delivered, false, OrderTabClassifier.TabDelivered)]
    [InlineData(SellerOrderStatuses.Completed, false, OrderTabClassifier.TabDelivered)]
    [InlineData(SellerOrderStatuses.Cancelled, false, OrderTabClassifier.TabCancelled)]
    [InlineData(SellerOrderStatuses.Returned, false, OrderTabClassifier.TabReturns)]
    [InlineData(SellerOrderStatuses.Delivered, true, OrderTabClassifier.TabReturns)]
    public void OrderTabClassifier_ClassifiesSellerOrdersCorrectly(
        string sellerStatus,
        bool hasReturnRequest,
        string expectedTab)
    {
        var actual = OrderTabClassifier.ClassifySellerOrder(sellerStatus, hasReturnRequest);
        Assert.Equal(expectedTab, actual);
    }
}
