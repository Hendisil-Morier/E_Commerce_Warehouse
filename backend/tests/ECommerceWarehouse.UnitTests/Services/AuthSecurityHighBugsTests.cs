using System.Linq.Expressions;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Admin;
using ECommerceWarehouse.Application.DTOs.Common;
using ECommerceWarehouse.Application.DTOs.Customer;
using ECommerceWarehouse.Application.DTOs.Identity;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Validators.Admin;
using ECommerceWarehouse.Application.Validators.Customer;
using ECommerceWarehouse.Application.Validators.Identity;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Identity;
using ECommerceWarehouse.Domain.Exceptions;
using ECommerceWarehouse.WebAPI.Controllers.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;

namespace ECommerceWarehouse.UnitTests.Services;

/// <summary>
/// Kiểm thử đơn vị cho Nhóm H1: BUG-H01 (Refresh Token Hash & Replay/Concurrency),
/// BUG-H02 (Revoke session khi đổi role/mật khẩu), BUG-H14 (Rate Limiting & Lockout).
/// </summary>
public class AuthSecurityHighBugsTests
{
    private static string ComputeSha256Hex(string raw)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw))).ToLowerInvariant();

    private sealed class InMemoryRepo<T> : IGenericRepository<T> where T : class
    {
        private readonly Func<T, long>? _idSelector;
        private readonly Action<T, long>? _assignId;
        private long _nextId = 1;
        public List<T> Items { get; } = [];
        public int FindDelayMs { get; set; }

        public InMemoryRepo(Func<T, long>? idSelector = null, Action<T, long>? assignId = null)
        {
            _idSelector = idSelector;
            _assignId = assignId;
        }

        public Task<T?> GetByIdAsync(long id)
            => Task.FromResult(_idSelector == null ? null : Items.FirstOrDefault(x => _idSelector(x) == id));

        public Task<IEnumerable<T>> GetAllAsync() => Task.FromResult<IEnumerable<T>>(Items.ToList());

        public async Task<IEnumerable<T>> FindAsync(Expression<Func<T, bool>> predicate)
        {
            if (FindDelayMs > 0) await Task.Delay(FindDelayMs);
            return Items.Where(predicate.Compile()).ToList();
        }

        public Task AddAsync(T entity)
        {
            _assignId?.Invoke(entity, _nextId++);
            Items.Add(entity);
            return Task.CompletedTask;
        }

        public void Update(T entity) { }
        public void Remove(T entity) => Items.Remove(entity);
    }

    private sealed class SerializedUnitOfWork : IUnitOfWork
    {
        private readonly Dictionary<Type, object> _repos = new();
        private readonly SemaphoreSlim _txLock = new(1, 1);

        public void Register<T>(InMemoryRepo<T> repo) where T : class => _repos[typeof(T)] = repo;

        public IGenericRepository<T> Repository<T>() where T : class
        {
            if (_repos.TryGetValue(typeof(T), out var repo)) return (IGenericRepository<T>)repo;
            var created = new InMemoryRepo<T>();
            _repos[typeof(T)] = created;
            return created;
        }

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);

        public async Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default)
        {
            await _txLock.WaitAsync(cancellationToken);
            try
            {
                await operation(cancellationToken);
            }
            finally
            {
                _txLock.Release();
            }
        }

        public void Dispose() => _txLock.Dispose();
    }

    private static IConfiguration BuildJwtConfig() => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["JwtSettings:Secret"] = "SuperSecretTestSigningKeyForUnitTests1234567890!",
            ["JwtSettings:Issuer"] = "TestIssuer",
            ["JwtSettings:Audience"] = "TestAudience",
            ["JwtSettings:AccessTokenExpirationMinutes"] = "60"
        })
        .Build();

    private static (AuthService Service, InMemoryRepo<User> Users, InMemoryRepo<RefreshToken> Tokens, SerializedUnitOfWork Uow) CreateAuthSut(int tokenFindDelayMs = 0)
    {
        var users = new InMemoryRepo<User>(u => u.UserId, (u, id) => u.UserId = id);
        var roles = new InMemoryRepo<Role>(r => r.RoleId);
        var userRoles = new InMemoryRepo<UserRole>();
        var tokens = new InMemoryRepo<RefreshToken>(rt => rt.RefreshTokenId, (rt, id) => rt.RefreshTokenId = id)
        {
            FindDelayMs = tokenFindDelayMs
        };

        roles.Items.Add(new Role { RoleId = 1, RoleName = RoleNames.Customer });

        var user = new User
        {
            UserId = 10,
            Username = "h1user",
            FullName = "H1 Test User",
            Email = "h1user@example.com",
            IsActive = true
        };
        user.PasswordHash = new PasswordHasher<User>().HashPassword(user, "ValidPass@123");
        users.Items.Add(user);
        userRoles.Items.Add(new UserRole { UserId = 10, RoleId = 1 });

        var uow = new SerializedUnitOfWork();
        uow.Register(users);
        uow.Register(roles);
        uow.Register(userRoles);
        uow.Register(tokens);

        var service = new AuthService(uow, BuildJwtConfig(), new RefreshTokenRequestValidator());
        return (service, users, tokens, uow);
    }

    // ==================== BUG-H01 ====================

    [Fact]
    public async Task LoginAsync_StoresSha256HashInDb_NotPlaintextRefreshToken()
    {
        var (service, _, tokens, uow) = CreateAuthSut();
        using var _ = uow;

        var res = await service.LoginAsync(new LoginRequestDto
        {
            Email = "h1user@example.com",
            Password = "ValidPass@123"
        }, "127.0.0.1");

        var stored = Assert.Single(tokens.Items);
        Assert.NotEqual(res.RefreshToken, stored.TokenHash);
        Assert.Equal(ComputeSha256Hex(res.RefreshToken), stored.TokenHash);
    }

    [Fact]
    public async Task RefreshTokenAsync_ReplayOfRevokedToken_RevokesAllActiveTokensOfUser()
    {
        var (service, _, tokens, uow) = CreateAuthSut();
        using var _ = uow;

        var login = await service.LoginAsync(new LoginRequestDto
        {
            Email = "h1user@example.com",
            Password = "ValidPass@123"
        }, "127.0.0.1");

        var rotated = await service.RefreshTokenAsync(
            new RefreshTokenRequestDto { RefreshToken = login.RefreshToken },
            "127.0.0.1");

        // Replay token cũ đã xoay vòng -> phải báo 401 VÀ thu hồi luôn token mới (rotated)
        var replayEx = await Assert.ThrowsAsync<BusinessException>(() =>
            service.RefreshTokenAsync(new RefreshTokenRequestDto { RefreshToken = login.RefreshToken }, "127.0.0.1"));
        Assert.Equal(ErrorCodes.InvalidRefreshToken, replayEx.Code);
        Assert.Equal(401, replayEx.HttpStatus);

        Assert.All(tokens.Items.Where(t => t.UserId == 10), t => Assert.NotNull(t.RevokedAt));

        // Token mới cũng không thể dùng tiếp sau khi phát hiện replay
        var afterReplayEx = await Assert.ThrowsAsync<BusinessException>(() =>
            service.RefreshTokenAsync(new RefreshTokenRequestDto { RefreshToken = rotated.RefreshToken }, "127.0.0.1"));
        Assert.Equal(401, afterReplayEx.HttpStatus);
    }

    [Fact]
    public async Task RefreshTokenAsync_ConcurrentRefreshWithSameToken_AllowsOnlyOne()
    {
        var (service, _, _, uow) = CreateAuthSut(tokenFindDelayMs: 30);
        using var _ = uow;

        var login = await service.LoginAsync(new LoginRequestDto
        {
            Email = "h1user@example.com",
            Password = "ValidPass@123"
        }, "127.0.0.1");

        var succeeded = 0;
        var unauthorized = 0;

        async Task TryRefresh()
        {
            try
            {
                await service.RefreshTokenAsync(new RefreshTokenRequestDto { RefreshToken = login.RefreshToken }, "127.0.0.1");
                Interlocked.Increment(ref succeeded);
            }
            catch (BusinessException ex) when (ex.HttpStatus == 401)
            {
                Interlocked.Increment(ref unauthorized);
            }
        }

        await Task.WhenAll(TryRefresh(), TryRefresh());

        Assert.Equal(1, succeeded);
        Assert.Equal(1, unauthorized);
    }

    // ==================== BUG-H02 ====================

    private sealed class StubAdminUserRepo : IUserRepository
    {
        public List<User> Users { get; } = [];
        public List<Role> Roles { get; } = [];
        public List<long> RevokedUserIds { get; } = [];

        public Task<User?> GetByIdWithRolesAsync(long userId, CancellationToken cancellationToken = default)
            => Task.FromResult(Users.FirstOrDefault(u => u.UserId == userId));
        public Task<User?> GetByIdWithDetailsAsync(long userId, CancellationToken cancellationToken = default)
            => Task.FromResult(Users.FirstOrDefault(u => u.UserId == userId));
        public Task<PagedResult<User>> GetPagedAsync(AdminUserQueryDto query, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<List<Role>> GetAllRolesAsync(CancellationToken cancellationToken = default) => Task.FromResult(Roles);
        public Task<int> GetAddressCountAsync(long userId, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task AddUserRoleAsync(UserRole userRole, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void RemoveUserRoles(IEnumerable<UserRole> userRoles) { }
        public Task RevokeAllRefreshTokensAsync(long userId, DateTime revokedAt, CancellationToken cancellationToken = default)
        {
            RevokedUserIds.Add(userId);
            return Task.CompletedTask;
        }
        public void Update(User user) { }
    }

    private sealed class StubActor(long userId, params string[] roles) : ICurrentUser
    {
        public long? UserId => userId;
        public IReadOnlyList<string> Roles => roles;
        public long? SellerId => null;
        public bool IsAuthenticated => true;
        public bool IsInRole(string role) => Roles.Contains(role);
        public Task<long?> GetSellerIdAsync(CancellationToken cancellationToken = default) => Task.FromResult<long?>(null);
    }

    [Fact]
    public async Task AdminUserService_UpdateUserRolesAsync_RevokesAllRefreshTokens()
    {
        var userRepo = new StubAdminUserRepo();
        var customerRole = new Role { RoleId = 1, RoleName = RoleNames.Customer };
        var sellerRole = new Role { RoleId = 2, RoleName = RoleNames.Seller };
        userRepo.Roles.AddRange([customerRole, sellerRole]);
        userRepo.Users.Add(new User
        {
            UserId = 20,
            FullName = "Target User",
            Email = "target@example.com",
            IsActive = true,
            UserRoles = [new UserRole { UserId = 20, RoleId = 2, Role = sellerRole }]
        });

        using var uow = new SerializedUnitOfWork();
        var adminService = new AdminUserService(
            userRepo,
            uow,
            new StubActor(1, RoleNames.Admin),
            new AdminUserQueryValidator(),
            new UpdateUserStatusRequestValidator(),
            new UpdateUserRolesRequestValidator());

        await adminService.UpdateUserRolesAsync(20, new UpdateUserRolesRequestDto { Roles = [RoleNames.Customer] });

        Assert.Contains(20L, userRepo.RevokedUserIds);
    }

    [Fact]
    public async Task UserService_ChangePasswordAsync_RevokesAllActiveRefreshTokens()
    {
        var users = new InMemoryRepo<User>(u => u.UserId);
        var tokens = new InMemoryRepo<RefreshToken>(rt => rt.RefreshTokenId);

        var user = new User { UserId = 100, FullName = "User 100", Email = "u100@example.com", IsActive = true };
        user.PasswordHash = new PasswordHasher<User>().HashPassword(user, "OldPass@123");
        users.Items.Add(user);

        var activeToken = new RefreshToken
        {
            RefreshTokenId = 1,
            UserId = 100,
            TokenHash = ComputeSha256Hex("existing-session-token"),
            ExpiresAt = DateTime.UtcNow.AddDays(5),
            CreatedAt = DateTime.UtcNow.AddMinutes(-10),
            RevokedAt = null
        };
        tokens.Items.Add(activeToken);

        using var uow = new SerializedUnitOfWork();
        uow.Register(users);
        uow.Register(tokens);

        var userService = new UserService(
            uow,
            new StubActor(100, RoleNames.Customer),
            new UpdateProfileRequestValidator(),
            new ECommerceWarehouse.Application.Validators.Customer.ChangePasswordRequestValidator());

        await userService.ChangePasswordAsync(new ECommerceWarehouse.Application.DTOs.Customer.ChangePasswordRequestDto
        {
            CurrentPassword = "OldPass@123",
            NewPassword = "NewPass@456",
            ConfirmPassword = "NewPass@456"
        });

        Assert.NotNull(activeToken.RevokedAt);
    }

    // ==================== BUG-H14 ====================

    [Fact]
    public async Task LoginAsync_FiveConsecutiveWrongPasswords_LocksAccountTemporarily()
    {
        var (service, _, _, uow) = CreateAuthSut();
        using var _ = uow;

        for (var i = 0; i < 5; i++)
        {
            var ex = await Assert.ThrowsAsync<BusinessException>(() => service.LoginAsync(new LoginRequestDto
            {
                Email = "h1user@example.com",
                Password = "WrongPassword!"
            }, "127.0.0.1"));
            Assert.Equal(401, ex.HttpStatus);
        }

        // Lần thứ 6 kể cả nhập ĐÚNG mật khẩu vẫn phải bị khóa tạm 429 ACCOUNT_LOCKED
        var lockedEx = await Assert.ThrowsAsync<BusinessException>(() => service.LoginAsync(new LoginRequestDto
        {
            Email = "h1user@example.com",
            Password = "ValidPass@123"
        }, "127.0.0.1"));
        Assert.Equal(ErrorCodes.AccountLocked, lockedEx.Code);
        Assert.Equal(429, lockedEx.HttpStatus);
    }

    [Fact]
    public void AuthController_AuthEndpoints_HaveEnableRateLimitingAttributes()
    {
        var controllerType = typeof(AuthController);
        foreach (var methodName in new[] { nameof(AuthController.Login), nameof(AuthController.Register), nameof(AuthController.Refresh) })
        {
            var method = controllerType.GetMethod(methodName);
            Assert.NotNull(method);
            var attr = method!.GetCustomAttribute<EnableRateLimitingAttribute>();
            Assert.NotNull(attr);
            Assert.False(string.IsNullOrWhiteSpace(attr!.PolicyName));
        }
    }
}
