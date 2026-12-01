using System.Linq.Expressions;
using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.DTOs.Customer;
using ECommerceWarehouse.Application.DTOs.Identity;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Validators.Customer;
using ECommerceWarehouse.Application.Validators.Identity;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Identity;
using ECommerceWarehouse.Domain.Exceptions;
using ECommerceWarehouse.WebAPI.Middlewares;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;

namespace ECommerceWarehouse.UnitTests.Services;

/// <summary>
/// Kiểm thử đơn vị cho Nhóm M1:
/// - BUG-M06: AvatarUrl chặn URI scheme độc hại (javascript:, data:, vbscript:, protocol-relative, path traversal).
/// - BUG-M14: SecurityHeadersMiddleware gắn đủ 5 HTTP security headers; LoginAsync không lộ ACCOUNT_LOCKED khi sai mật khẩu.
/// </summary>
public class SecurityMediumBugsUnitTests
{
    private sealed class InMemoryRepo<T> : IGenericRepository<T> where T : class
    {
        public List<T> Items { get; } = [];
        public Task<T?> GetByIdAsync(long id) => Task.FromResult<T?>(null);
        public Task<IEnumerable<T>> GetAllAsync() => Task.FromResult<IEnumerable<T>>(Items.ToList());
        public Task<IEnumerable<T>> FindAsync(Expression<Func<T, bool>> predicate)
            => Task.FromResult<IEnumerable<T>>(Items.Where(predicate.Compile()).ToList());
        public Task AddAsync(T entity) { Items.Add(entity); return Task.CompletedTask; }
        public void Update(T entity) { }
        public void Remove(T entity) => Items.Remove(entity);
    }

    private sealed class StubUnitOfWork : IUnitOfWork
    {
        private readonly Dictionary<Type, object> _repos = new();
        public void Register<T>(InMemoryRepo<T> repo) where T : class => _repos[typeof(T)] = repo;
        public IGenericRepository<T> Repository<T>() where T : class
        {
            if (_repos.TryGetValue(typeof(T), out var repo)) return (IGenericRepository<T>)repo;
            var created = new InMemoryRepo<T>();
            _repos[typeof(T)] = created;
            return created;
        }
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
        public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default)
            => operation(cancellationToken);
        public void Dispose() { }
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

    // ==================== BUG-M06 ====================

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("JAVASCRIPT:alert(document.cookie)")]
    [InlineData("data:text/html,<script>alert(1)</script>")]
    [InlineData("vbscript:msgbox(1)")]
    [InlineData("//evil.example.com/avatar.png")]
    [InlineData("/uploads/../appsettings.json")]
    [InlineData("ftp://evil.example.com/avatar.png")]
    public void UpdateProfileRequestValidator_RejectsUnsafeAvatarUrlSchemes(string unsafeAvatarUrl)
    {
        var validator = new UpdateProfileRequestValidator();
        var result = validator.Validate(new UpdateProfileRequestDto
        {
            FullName = "Nguyễn Văn A",
            AvatarUrl = unsafeAvatarUrl
        });

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(UpdateProfileRequestDto.AvatarUrl));
    }

    [Theory]
    [InlineData("https://cdn.example.com/avatars/user1.jpg")]
    [InlineData("http://localhost:5000/uploads/avatars/user1.png")]
    [InlineData("/uploads/avatars/user1.webp")]
    [InlineData(null)]
    [InlineData("")]
    public void UpdateProfileRequestValidator_AllowsSafeAvatarUrls(string? safeAvatarUrl)
    {
        var validator = new UpdateProfileRequestValidator();
        var result = validator.Validate(new UpdateProfileRequestDto
        {
            FullName = "Nguyễn Văn A",
            AvatarUrl = safeAvatarUrl
        });

        Assert.True(result.IsValid);
    }

    // ==================== BUG-M14 (Auth Account-Locked Enumeration) ====================

    [Fact]
    public async Task LoginAsync_LockedAccountWithWrongPassword_Returns401InvalidCredentialsNot403()
    {
        var users = new InMemoryRepo<User>();
        var lockedUser = new User
        {
            UserId = 99,
            Username = "locked_m14",
            FullName = "Locked User",
            Email = "locked_m14@example.com",
            IsActive = false
        };
        lockedUser.PasswordHash = new PasswordHasher<User>().HashPassword(lockedUser, "CorrectPass@123");
        users.Items.Add(lockedUser);

        var uow = new StubUnitOfWork();
        uow.Register(users);

        var auth = new AuthService(uow, BuildJwtConfig(), new RefreshTokenRequestValidator());

        // Sai mật khẩu trên tài khoản bị khóa -> PHẢI trả 401 INVALID_CREDENTIALS (không lộ tài khoản đang bị khóa)
        var wrongPassEx = await Assert.ThrowsAsync<BusinessException>(() =>
            auth.LoginAsync(new LoginRequestDto { Email = "locked_m14@example.com", Password = "WrongPassword!" }, "127.0.0.1"));
        Assert.Equal(401, wrongPassEx.HttpStatus);
        Assert.Equal(ErrorCodes.InvalidCredentials, wrongPassEx.Code);

        // Đúng mật khẩu trên tài khoản bị khóa -> mới trả 403 ACCOUNT_LOCKED
        var rightPassEx = await Assert.ThrowsAsync<BusinessException>(() =>
            auth.LoginAsync(new LoginRequestDto { Email = "locked_m14@example.com", Password = "CorrectPass@123" }, "127.0.0.1"));
        Assert.Equal(403, rightPassEx.HttpStatus);
        Assert.Equal(ErrorCodes.AccountLocked, rightPassEx.Code);
    }

    // ==================== BUG-M14 (HTTP Security Headers) ====================

    [Fact]
    public async Task SecurityHeadersMiddleware_AppliesAllFiveSecurityHeadersOnApiRequests()
    {
        var middlewareType = typeof(GlobalExceptionMiddleware).Assembly
            .GetType("ECommerceWarehouse.WebAPI.Middlewares.SecurityHeadersMiddleware");
        Assert.NotNull(middlewareType);

        RequestDelegate next = _ => Task.CompletedTask;
        var middleware = Activator.CreateInstance(middlewareType!, next)!;
        var invokeMethod = middlewareType!.GetMethod("InvokeAsync");
        Assert.NotNull(invokeMethod);

        // 1. API endpoint nhận đủ cả 5 security headers
        var apiCtx = new DefaultHttpContext();
        apiCtx.Request.Path = "/api/v1/products";
        await (Task)invokeMethod!.Invoke(middleware, [apiCtx])!;

        Assert.Equal("nosniff", apiCtx.Response.Headers["X-Content-Type-Options"].ToString());
        Assert.Equal("DENY", apiCtx.Response.Headers["X-Frame-Options"].ToString());
        Assert.Equal("strict-origin-when-cross-origin", apiCtx.Response.Headers["Referrer-Policy"].ToString());
        Assert.Contains("camera=()", apiCtx.Response.Headers["Permissions-Policy"].ToString());
        Assert.Contains("default-src 'none'", apiCtx.Response.Headers["Content-Security-Policy"].ToString());

        // 2. SwaggerUI endpoint không bị CSP cứng chặn script/style
        var swaggerCtx = new DefaultHttpContext();
        swaggerCtx.Request.Path = "/swagger/index.html";
        await (Task)invokeMethod.Invoke(middleware, [swaggerCtx])!;

        Assert.Equal("nosniff", swaggerCtx.Response.Headers["X-Content-Type-Options"].ToString());
        Assert.False(swaggerCtx.Response.Headers.ContainsKey("Content-Security-Policy"));
    }
}
