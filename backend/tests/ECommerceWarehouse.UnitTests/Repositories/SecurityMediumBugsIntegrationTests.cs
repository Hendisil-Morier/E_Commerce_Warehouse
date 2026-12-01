using System.Text.Json;
using ECommerceWarehouse.Application.DTOs.Identity;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Validators.Identity;
using ECommerceWarehouse.Domain.Entities.Identity;
using ECommerceWarehouse.Domain.Exceptions;
using ECommerceWarehouse.Infrastructure.Data;
using ECommerceWarehouse.Infrastructure.UnitOfWork;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace ECommerceWarehouse.UnitTests.Repositories;

/// <summary>
/// Kiểm thử tích hợp trên MySQL 8.0 thật (trong transaction rollback) cho BUG-M14:
/// Tài khoản bị khóa (IsActive = false) khi đăng nhập sai mật khẩu phải trả 401 INVALID_CREDENTIALS,
/// chỉ trả 403 ACCOUNT_LOCKED khi đúng mật khẩu.
/// </summary>
public class SecurityMediumBugsIntegrationTests
{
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

    private static IConfiguration BuildJwtConfig() => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["JwtSettings:Secret"] = "SuperSecretTestSigningKeyForUnitTests1234567890!",
            ["JwtSettings:Issuer"] = "TestIssuer",
            ["JwtSettings:Audience"] = "TestAudience",
            ["JwtSettings:AccessTokenExpirationMinutes"] = "60"
        })
        .Build();

    [Fact]
    public async Task LockedAccount_WrongPasswordReturns401_CorrectPasswordReturns403_OnRealMySql()
    {
        await using var context = CreateRealMySqlContext();
        Assert.True(await context.Database.CanConnectAsync(), "Cần MySQL 8.0 hoạt động.");

        await using var tx = await context.Database.BeginTransactionAsync();
        try
        {
            var unique = Guid.NewGuid().ToString("N")[..8];
            var user = new User
            {
                Username = $"lockm14_{unique}",
                FullName = "Locked User M14",
                Email = $"lockm14_{unique}@example.com",
                IsActive = false,
                CreatedAt = DateTime.UtcNow
            };
            user.PasswordHash = new PasswordHasher<User>().HashPassword(user, "RealSecret@123");
            context.Users.Add(user);
            await context.SaveChangesAsync();

            var auth = new AuthService(
                new UnitOfWork(context),
                BuildJwtConfig(),
                new RefreshTokenRequestValidator());

            var wrongEx = await Assert.ThrowsAsync<BusinessException>(() =>
                auth.LoginAsync(new LoginRequestDto { Email = user.Email, Password = "WrongPassword!" }, "127.0.0.1"));
            Assert.Equal(401, wrongEx.HttpStatus);
            Assert.Equal(ErrorCodes.InvalidCredentials, wrongEx.Code);

            var rightEx = await Assert.ThrowsAsync<BusinessException>(() =>
                auth.LoginAsync(new LoginRequestDto { Email = user.Email, Password = "RealSecret@123" }, "127.0.0.1"));
            Assert.Equal(403, rightEx.HttpStatus);
            Assert.Equal(ErrorCodes.AccountLocked, rightEx.Code);
        }
        finally
        {
            await tx.RollbackAsync();
        }
    }
}
