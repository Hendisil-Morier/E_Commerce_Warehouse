using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Customer;
using ECommerceWarehouse.Application.DTOs.Identity;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Validators.Customer;
using ECommerceWarehouse.Application.Validators.Identity;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Exceptions;
using ECommerceWarehouse.Infrastructure.Data;
using ECommerceWarehouse.Infrastructure.Repositories;
using ECommerceWarehouse.Infrastructure.UnitOfWork;
using ECommerceWarehouse.WebAPI.Extensions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace ECommerceWarehouse.UnitTests.Repositories;

/// <summary>
/// Kiểm thử tích hợp trên MySQL 8.0 thật (trong transaction rollback) cho Nhóm H1 (BUG-H01, BUG-H02):
/// 1) Refresh Token lưu SHA-256 hash trong DB, khóa dòng FOR UPDATE khi xoay vòng,
///    và replay token cũ thu hồi sạch toàn bộ token của user trong DB.
/// 2) ValidateJwtSessionAsync chặn ngay tài khoản bị khóa (IsActive=false), đồng bộ gỡ role ngay lập tức,
///    và chặn JWT cũ sau khi đổi mật khẩu thu hồi toàn bộ phiên.
/// </summary>
public class AuthSecurityIntegrationTests
{
    private sealed class StubActor(long userId, params string[] roles) : ICurrentUser
    {
        public long? UserId => userId;
        public IReadOnlyList<string> Roles => roles;
        public long? SellerId => null;
        public bool IsAuthenticated => true;
        public bool IsInRole(string role) => Roles.Contains(role);
        public Task<long?> GetSellerIdAsync(CancellationToken cancellationToken = default) => Task.FromResult<long?>(null);
    }

    private static ApplicationDbContext CreateRealMySqlContext()
    {
        var connStr = ResolveConnectionString();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseMySql(connStr, new MySqlServerVersion(new Version(8, 0, 16)))
            .Options;
        return new ApplicationDbContext(options);
    }

    private static string ResolveConnectionString()
    {
        var envConn = Environment.GetEnvironmentVariable("ECOMMERCE_TEST_CONNECTION");
        if (!string.IsNullOrWhiteSpace(envConn)) return envConn;

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var webApiDir = Path.Combine(dir.FullName, "src", "ECommerceWarehouse.WebAPI");
            if (Directory.Exists(webApiDir))
            {
                foreach (var file in new[] { "appsettings.Development.json", "appsettings.json" })
                {
                    var full = Path.Combine(webApiDir, file);
                    if (!File.Exists(full)) continue;
                    using var doc = JsonDocument.Parse(File.ReadAllText(full));
                    if (doc.RootElement.TryGetProperty("ConnectionStrings", out var cs) &&
                        cs.TryGetProperty("DefaultConnection", out var dc) &&
                        !string.IsNullOrWhiteSpace(dc.GetString()))
                    {
                        return dc.GetString()!;
                    }
                }
            }
            dir = dir.Parent;
        }

        throw new InvalidOperationException("Không tìm thấy ConnectionStrings:DefaultConnection.");
    }

    private static ClaimsPrincipal BuildPrincipalFromJwt(string jwtString)
    {
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(jwtString);
        var claims = jwt.Claims.Select(c => c.Type switch
        {
            "nameid" => new Claim(ClaimTypes.NameIdentifier, c.Value),
            "role" => new Claim(ClaimTypes.Role, c.Value),
            _ => c
        });
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer"));
    }

    [Fact]
    public async Task RefreshReplay_LockAccount_RoleRevoke_ChangePassword_EnforcedImmediately_OnRealMySql()
    {
        await using var context = CreateRealMySqlContext();
        Assert.True(await context.Database.CanConnectAsync(), "Cần MySQL 8.0 hoạt động.");

        await using var tx = await context.Database.BeginTransactionAsync();
        try
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["JwtSettings:Secret"] = "SuperSecretTestSigningKeyForMySqlIntegrationTests123456!",
                    ["JwtSettings:Issuer"] = "TestIssuer",
                    ["JwtSettings:Audience"] = "TestAudience",
                    ["JwtSettings:AccessTokenExpirationMinutes"] = "60"
                })
                .Build();

            var uow = new UnitOfWork(context);
            var rtRepo = new RefreshTokenRepository(context);
            var authService = new AuthService(uow, config, new RefreshTokenRequestValidator(), refreshTokenRepository: rtRepo);

            var email = $"h1_{Guid.NewGuid():N}"[..20] + "@example.com";
            var reg = await authService.RegisterAsync(new RegisterRequestDto
            {
                FullName = "H1 Integration User",
                Email = email,
                PhoneNumber = "0912345678",
                Password = "Password@123"
            }, "127.0.0.1");

            // 1. BUG-H01: Token trong DB là SHA-256 hash, không phải raw token
            var dbTokens = await context.RefreshTokens.AsNoTracking()
                .Where(rt => rt.UserId == reg.UserId)
                .ToListAsync();
            Assert.Single(dbTokens);
            Assert.NotEqual(reg.RefreshToken, dbTokens[0].TokenHash);
            var expectedHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(reg.RefreshToken))).ToLowerInvariant();
            Assert.Equal(expectedHash, dbTokens[0].TokenHash);

            // Xoay vòng bình thường
            var rotated = await authService.RefreshTokenAsync(
                new RefreshTokenRequestDto { RefreshToken = reg.RefreshToken },
                "127.0.0.1");

            // Replay token cũ -> 401 VÀ thu hồi luôn token mới trong DB thật
            var replayEx = await Assert.ThrowsAsync<BusinessException>(() =>
                authService.RefreshTokenAsync(new RefreshTokenRequestDto { RefreshToken = reg.RefreshToken }, "127.0.0.1"));
            Assert.Equal(401, replayEx.HttpStatus);

            var activeAfterReplay = await context.RefreshTokens.AsNoTracking()
                .CountAsync(rt => rt.UserId == reg.UserId && rt.RevokedAt == null);
            Assert.Equal(0, activeAfterReplay);

            // 2. BUG-H02: Đăng nhập lại -> đổi mật khẩu -> JWT cũ (iat trước lúc đổi mật khẩu) bị chặn ngay
            var freshLogin = await authService.LoginAsync(new LoginRequestDto
            {
                Email = email,
                Password = "Password@123"
            }, "127.0.0.1");

            var validPrincipal = BuildPrincipalFromJwt(freshLogin.AccessToken);
            var (validBefore, _) = await AuthExtensions.ValidateJwtSessionAsync(context, validPrincipal, new DefaultHttpContext());
            Assert.True(validBefore);

            // Đổi mật khẩu (chờ >1.1s để vượt ngưỡng làm tròn giây của JWT iat)
            await Task.Delay(1150);
            var userService = new UserService(
                uow,
                new StubActor(reg.UserId, RoleNames.Customer),
                new UpdateProfileRequestValidator(),
                new ECommerceWarehouse.Application.Validators.Customer.ChangePasswordRequestValidator());
            await userService.ChangePasswordAsync(new ECommerceWarehouse.Application.DTOs.Customer.ChangePasswordRequestDto
            {
                CurrentPassword = "Password@123",
                NewPassword = "NewPassword@456",
                ConfirmPassword = "NewPassword@456"
            });

            var (validAfterPwChange, _) = await AuthExtensions.ValidateJwtSessionAsync(context, BuildPrincipalFromJwt(freshLogin.AccessToken), new DefaultHttpContext());
            Assert.False(validAfterPwChange);

            // 3. BUG-H02: Đăng nhập bằng mật khẩu mới -> khóa tài khoản -> JWT bị chặn ngay
            var loginAfterPw = await authService.LoginAsync(new LoginRequestDto
            {
                Email = email,
                Password = "NewPassword@456"
            }, "127.0.0.1");

            var userEntity = await context.Users.SingleAsync(u => u.UserId == reg.UserId);
            userEntity.IsActive = false;
            await context.SaveChangesAsync();

            var (validAfterLock, _) = await AuthExtensions.ValidateJwtSessionAsync(context, BuildPrincipalFromJwt(loginAfterPw.AccessToken), new DefaultHttpContext());
            Assert.False(validAfterLock);

            // 4. BUG-H02: Mở khóa lại, giả lập JWT còn claim Admin cũ nhưng DB chỉ có Customer -> ValidateJwtSessionAsync gỡ Admin ngay
            userEntity.IsActive = true;
            await context.SaveChangesAsync();

            var staleAdminPrincipal = BuildPrincipalFromJwt(loginAfterPw.AccessToken);
            ((ClaimsIdentity)staleAdminPrincipal.Identity!).AddClaim(new Claim(ClaimTypes.Role, RoleNames.Admin));
            Assert.True(staleAdminPrincipal.IsInRole(RoleNames.Admin));

            var (validAfterSync, _) = await AuthExtensions.ValidateJwtSessionAsync(context, staleAdminPrincipal, new DefaultHttpContext());
            Assert.True(validAfterSync);
            Assert.False(staleAdminPrincipal.IsInRole(RoleNames.Admin));
            Assert.True(staleAdminPrincipal.IsInRole(RoleNames.Customer));
        }
        finally
        {
            await tx.RollbackAsync();
        }
    }
}
