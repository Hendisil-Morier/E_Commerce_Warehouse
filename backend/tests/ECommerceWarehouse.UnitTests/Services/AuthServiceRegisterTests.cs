using System.Linq.Expressions;
using System.Security.Cryptography;
using System.Text;
using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.DTOs.Identity;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Validators.Identity;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Identity;
using ECommerceWarehouse.Domain.Exceptions;
using Microsoft.Extensions.Configuration;

namespace ECommerceWarehouse.UnitTests.Services;

/// <summary>
/// Kiểm thử đơn vị cho BUG-C08:
/// Chặn đăng ký mật khẩu rỗng/trắng/null/quá ngắn/quá dài, FullName rỗng/null,
/// và đảm bảo LoginAsync trả 400 thay vì 500 khi mật khẩu null.
/// </summary>
public class AuthServiceRegisterTests
{
    private sealed class InMemoryRepo<T> : IGenericRepository<T> where T : class
    {
        private readonly Action<T, long>? _assignId;
        private long _nextId = 1;
        public List<T> Items { get; } = [];

        public InMemoryRepo(Action<T, long>? assignId = null) => _assignId = assignId;

        public Task<T?> GetByIdAsync(long id) => Task.FromResult<T?>(null);
        public Task<IEnumerable<T>> GetAllAsync() => Task.FromResult<IEnumerable<T>>(Items.ToList());
        public Task<IEnumerable<T>> FindAsync(Expression<Func<T, bool>> predicate)
            => Task.FromResult<IEnumerable<T>>(Items.Where(predicate.Compile()).ToList());

        public Task AddAsync(T entity)
        {
            _assignId?.Invoke(entity, _nextId++);
            Items.Add(entity);
            return Task.CompletedTask;
        }

        public void Update(T entity) { }
        public void Remove(T entity) => Items.Remove(entity);
    }

    private sealed class SpyUnitOfWork : IUnitOfWork
    {
        private readonly Dictionary<Type, object> _repos = new();
        public int TransactionCalls { get; private set; }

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
            TransactionCalls++;
            await operation(cancellationToken);
        }

        public void Dispose() { }
    }

    private static (AuthService Service, InMemoryRepo<User> Users, InMemoryRepo<UserRole> UserRoles, InMemoryRepo<RefreshToken> RefreshTokens, SpyUnitOfWork Uow) CreateSut()
    {
        var users = new InMemoryRepo<User>((u, id) => u.UserId = id);
        var roles = new InMemoryRepo<Role>();
        var userRoles = new InMemoryRepo<UserRole>();
        var refreshTokens = new InMemoryRepo<RefreshToken>();
        var emailOtps = new InMemoryRepo<EmailVerificationOtp>();

        roles.Items.Add(new Role { RoleId = 1, RoleName = RoleNames.Customer });
        var otpHash = Convert.ToHexString(
            HMACSHA256.HashData(
                Encoding.UTF8.GetBytes("SuperSecretTestSigningKeyForUnitTests1234567890!"),
                Encoding.UTF8.GetBytes("123456")))
            .ToLowerInvariant();
        emailOtps.Items.Add(new EmailVerificationOtp
        {
            OtpId = 1,
            Email = "validuser.c08@example.com",
            OtpHash = otpHash,
            ExpiresAt = DateTime.UtcNow.AddMinutes(5),
            CreatedAt = DateTime.UtcNow,
            IsUsed = false
        });

        var uow = new SpyUnitOfWork();
        uow.Register(users);
        uow.Register(roles);
        uow.Register(userRoles);
        uow.Register(refreshTokens);
        uow.Register(emailOtps);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["JwtSettings:Secret"] = "SuperSecretTestSigningKeyForUnitTests1234567890!",
                ["JwtSettings:Issuer"] = "TestIssuer",
                ["JwtSettings:Audience"] = "TestAudience",
                ["JwtSettings:AccessTokenExpirationMinutes"] = "60"
            })
            .Build();

        var service = new AuthService(uow, config, new RefreshTokenRequestValidator());
        return (service, users, userRoles, refreshTokens, uow);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("12345")]
    public async Task RegisterAsync_RejectsInvalidPassword_With400ValidationError(string? password)
    {
        var (service, users, _, _, _) = CreateSut();

        var ex = await Assert.ThrowsAsync<BusinessException>(() => service.RegisterAsync(new RegisterRequestDto
        {
            FullName = "Nguyễn Văn Test",
            Email = "invalidpass@example.com",
            PhoneNumber = "0912345678",
            Password = password!
        }, "127.0.0.1"));

        Assert.Equal(ErrorCodes.ValidationError, ex.Code);
        Assert.Equal(400, ex.HttpStatus);
        Assert.Empty(users.Items);
    }

    [Fact]
    public async Task RegisterAsync_RejectsTooLongPassword_With400ValidationError()
    {
        var (service, users, _, _, _) = CreateSut();

        var ex = await Assert.ThrowsAsync<BusinessException>(() => service.RegisterAsync(new RegisterRequestDto
        {
            FullName = "Nguyễn Văn Test",
            Email = "longpass@example.com",
            PhoneNumber = "0912345678",
            Password = new string('a', 129)
        }, "127.0.0.1"));

        Assert.Equal(ErrorCodes.ValidationError, ex.Code);
        Assert.Equal(400, ex.HttpStatus);
        Assert.Empty(users.Items);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task RegisterAsync_RejectsBlankOrNullFullName_With400ValidationError(string? fullName)
    {
        var (service, users, _, _, _) = CreateSut();

        var ex = await Assert.ThrowsAsync<BusinessException>(() => service.RegisterAsync(new RegisterRequestDto
        {
            FullName = fullName!,
            Email = "blankname@example.com",
            PhoneNumber = "0912345678",
            Password = "Password@123"
        }, "127.0.0.1"));

        Assert.Equal(ErrorCodes.ValidationError, ex.Code);
        Assert.Equal(400, ex.HttpStatus);
        Assert.Empty(users.Items);
    }

    [Fact]
    public async Task LoginAsync_NullPassword_Returns400ValidationErrorInsteadOf500()
    {
        var (service, users, _, _, _) = CreateSut();
        users.Items.Add(new User
        {
            UserId = 1,
            FullName = "Existing User",
            Email = "exist@example.com",
            PasswordHash = "fake-hash",
            IsActive = true
        });

        var ex = await Assert.ThrowsAsync<BusinessException>(() => service.LoginAsync(new LoginRequestDto
        {
            Email = "exist@example.com",
            Password = null!
        }, "127.0.0.1"));

        Assert.Equal(ErrorCodes.ValidationError, ex.Code);
        Assert.Equal(400, ex.HttpStatus);
    }

    [Fact]
    public async Task RegisterAsync_ValidPayload_ExecutesInTransactionAndCreatesUserRoleAndRefreshToken()
    {
        var (service, users, userRoles, refreshTokens, uow) = CreateSut();

        var result = await service.RegisterAsync(new RegisterRequestDto
        {
            FullName = "  Nguyễn Văn Hợp Lệ  ",
            Username = "validuser_c08",
            Email = "ValidUser.C08@example.com",
            Otp = "123456",
            PhoneNumber = "0912345678",
            Password = "StrongPassword123"
        }, "127.0.0.1");

        Assert.NotNull(result);
        Assert.NotEmpty(result.AccessToken);
        Assert.NotEmpty(result.RefreshToken);
        Assert.Contains(RoleNames.Customer, result.Roles);
        Assert.Single(users.Items);
        Assert.Equal("Nguyễn Văn Hợp Lệ", users.Items[0].FullName);
        Assert.Single(userRoles.Items);
        Assert.Single(refreshTokens.Items);
        Assert.Equal(1, uow.TransactionCalls);
    }
}
