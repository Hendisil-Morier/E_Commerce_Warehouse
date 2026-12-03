using System.Text.Json;
using ECommerceWarehouse.Application.DTOs.Identity;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Validators.Identity;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Exceptions;
using ECommerceWarehouse.Infrastructure.Data;
using ECommerceWarehouse.Infrastructure.UnitOfWork;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace ECommerceWarehouse.UnitTests.Repositories;

/// <summary>
/// Kiểm thử tích hợp trên MySQL 8.0 thật (trong transaction rollback) cho BUG-C08:
/// Từ chối đăng ký mật khẩu rỗng (0 dòng ghi vào Users) và xác nhận đăng ký hợp lệ tạo đủ User + UserRole + RefreshToken.
/// </summary>
public class AuthRegisterIntegrationTests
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

    [Fact]
    public async Task RegisterAsync_RejectsEmptyPassword_AndAllowsValidRegistrationAndLogin_OnRealMySql()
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

            var authService = new AuthService(new UnitOfWork(context), config, new RefreshTokenRequestValidator());
            var badEmail = $"c08_empty_{Guid.NewGuid():N}"[..24] + "@example.com";

            var ex = await Assert.ThrowsAsync<BusinessException>(() => authService.RegisterAsync(new RegisterRequestDto
            {
                FullName = "Empty Pass User",
                Email = badEmail,
                PhoneNumber = "0912345678",
                Password = ""
            }, "127.0.0.1"));
            Assert.Equal(ErrorCodes.ValidationError, ex.Code);
            Assert.Equal(400, ex.HttpStatus);
            Assert.False(await context.Users.AsNoTracking().AnyAsync(u => u.Email == badEmail));

            var goodEmail = $"c08_ok_{Guid.NewGuid():N}"[..24] + "@example.com";
            var registered = await authService.RegisterAsync(new RegisterRequestDto
            {
                FullName = "Valid C08 User",
                Email = goodEmail,
                PhoneNumber = "0912345678",
                Password = "Password@123"
            }, "127.0.0.1");

            Assert.Contains(RoleNames.Customer, registered.Roles);
            var createdUser = await context.Users.AsNoTracking().SingleAsync(u => u.Email == goodEmail);
            Assert.True(await context.UserRoles.AsNoTracking().AnyAsync(ur => ur.UserId == createdUser.UserId));
            Assert.True(await context.RefreshTokens.AsNoTracking().AnyAsync(rt => rt.UserId == createdUser.UserId));

            var loggedIn = await authService.LoginAsync(new LoginRequestDto
            {
                Email = goodEmail,
                Password = "Password@123"
            }, "127.0.0.1");
            Assert.Equal(goodEmail, loggedIn.Email);
        }
        finally
        {
            await tx.RollbackAsync();
        }
    }
}
