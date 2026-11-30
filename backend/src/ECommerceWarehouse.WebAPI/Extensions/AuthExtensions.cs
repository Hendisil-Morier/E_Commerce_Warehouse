using System.Diagnostics;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Exceptions;
using ECommerceWarehouse.Infrastructure.Data;
using ECommerceWarehouse.WebAPI.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace ECommerceWarehouse.WebAPI.Extensions;

public static class AuthExtensions
{
    public static IServiceCollection AddJwtAuthenticationAndPolicies(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, CurrentUserService>();

        var jwtSettings = configuration.GetSection("JwtSettings");
        var secretKey = jwtSettings["Secret"];
        if (string.IsNullOrWhiteSpace(secretKey) || Encoding.UTF8.GetByteCount(secretKey) < 32)
        {
            throw new InvalidOperationException("JwtSettings:Secret phải được cấu hình và có tối thiểu 32 bytes (UTF-8).");
        }
        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secretKey));

        services
            .AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
            })
            .AddJwtBearer(options =>
            {
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwtSettings["Issuer"],
                    ValidateAudience = true,
                    ValidAudience = jwtSettings["Audience"],
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = signingKey,
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.Zero
                };

                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        var accessToken = context.Request.Query["access_token"];
                        var path = context.HttpContext.Request.Path;
                        if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs"))
                        {
                            context.Token = accessToken;
                        }
                        return Task.CompletedTask;
                    },
                    OnTokenValidated = async context =>
                    {
                        if (context.Principal == null)
                        {
                            context.Fail("Thiếu thông tin người dùng trong token.");
                            return;
                        }

                        var dbContext = context.HttpContext.RequestServices
                            .GetRequiredService<ApplicationDbContext>();

                        var (isValid, failureReason) = await ValidateJwtSessionAsync(
                            dbContext,
                            context.Principal,
                            context.HttpContext,
                            context.HttpContext.RequestAborted);

                        if (!isValid)
                        {
                            context.Fail(failureReason ?? "Phiên đăng nhập không còn hợp lệ.");
                        }
                    },
                    OnChallenge = async context =>
                    {
                        context.HandleResponse();
                        await WriteAuthProblemAsync(
                            context.HttpContext,
                            StatusCodes.Status401Unauthorized,
                            ErrorCodes.Unauthorized,
                            "Chưa xác thực",
                            "Phiên đăng nhập đã hết hạn hoặc bạn chưa đăng nhập.");
                    },
                    OnForbidden = async context =>
                    {
                        await WriteAuthProblemAsync(
                            context.HttpContext,
                            StatusCodes.Status403Forbidden,
                            ErrorCodes.Forbidden,
                            "Không có quyền truy cập",
                            "Bạn không có quyền thực hiện thao tác này.");
                    }
                };
            });

        services.AddAuthorization(options =>
        {
            options.AddPolicy(RoleNames.Customer, policy => policy.RequireRole(RoleNames.Customer));
            options.AddPolicy(RoleNames.Seller, policy => policy.RequireRole(RoleNames.Seller));
            options.AddPolicy(RoleNames.WarehouseStaff, policy => policy.RequireRole(RoleNames.WarehouseStaff));
            options.AddPolicy(RoleNames.WarehouseManager, policy => policy.RequireRole(RoleNames.WarehouseManager));
            options.AddPolicy(RoleNames.Admin, policy => policy.RequireRole(RoleNames.Admin));
        });

        return services;
    }

    /// <summary>
    /// Xác thực trạng thái phiên JWT trực tiếp từ DB (BUG-H02):
    /// 1) Chặn ngay tài khoản bị khóa (IsActive = false) hoặc đã xóa.
    /// 2) Đồng bộ lại ClaimTypes.Role theo UserRoles hiện hành trong DB.
    /// 3) Chặn JWT cũ nếu toàn bộ phiên đã bị thu hồi sau thời điểm phát hành token (đổi mật khẩu/đổi quyền/khóa).
    /// </summary>
    public static async Task<(bool IsValid, string? FailureReason)> ValidateJwtSessionAsync(
        ApplicationDbContext dbContext,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        CancellationToken cancellationToken = default)
    {
        var rawUserId = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!long.TryParse(rawUserId, out var userId))
        {
            return (false, "Token không chứa định danh người dùng hợp lệ.");
        }

        var now = DateTime.UtcNow;
        var userState = await dbContext.Users
            .AsNoTracking()
            .Where(u => u.UserId == userId)
            .Select(u => new
            {
                u.IsActive,
                SellerId = u.Seller != null ? (long?)u.Seller.SellerId : null,
                Roles = u.UserRoles.Select(ur => ur.Role.RoleName).ToList(),
                HasActiveRefreshToken = dbContext.RefreshTokens.Any(rt =>
                    rt.UserId == userId && rt.RevokedAt == null && rt.ExpiresAt > now),
                LatestUnreplacedRevokedAt = dbContext.RefreshTokens
                    .Where(rt => rt.UserId == userId && rt.RevokedAt != null && rt.ReplacedByHash == null)
                    .Max(rt => (DateTime?)rt.RevokedAt)
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (userState == null || !userState.IsActive)
        {
            return (false, "Tài khoản đã bị khóa hoặc không tồn tại.");
        }

        var rawIat = principal.FindFirstValue(JwtRegisteredClaimNames.Iat);
        if (!userState.HasActiveRefreshToken &&
            userState.LatestUnreplacedRevokedAt.HasValue &&
            long.TryParse(rawIat, out var iatSeconds))
        {
            var tokenIssuedAtUtc = DateTimeOffset.FromUnixTimeSeconds(iatSeconds).UtcDateTime;
            if (userState.LatestUnreplacedRevokedAt.Value > tokenIssuedAtUtc.AddSeconds(1))
            {
                return (false, "Phiên đăng nhập đã bị thu hồi sau khi thay đổi bảo mật. Vui lòng đăng nhập lại.");
            }
        }

        if (principal.Identity is ClaimsIdentity identity)
        {
            var existingRoleClaims = identity.FindAll(ClaimTypes.Role)
                .Concat(identity.FindAll("role"))
                .ToList();
            foreach (var claim in existingRoleClaims)
            {
                identity.RemoveClaim(claim);
            }

            var currentRoles = userState.Roles.Count > 0 ? userState.Roles : [RoleNames.Customer];
            foreach (var role in currentRoles.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                identity.AddClaim(new Claim(ClaimTypes.Role, role));
            }
        }

        httpContext.Items[CurrentUserService.SellerIdHttpContextItemKey] = userState.SellerId;
        return (true, null);
    }

    private static async Task WriteAuthProblemAsync(
        HttpContext httpContext,
        int status,
        string code,
        string title,
        string detail)
    {
        if (httpContext.Response.HasStarted)
        {
            return;
        }

        httpContext.Response.StatusCode = status;
        httpContext.Response.ContentType = "application/problem+json; charset=utf-8";

        var problem = new ProblemDetails
        {
            Type = $"https://httpstatuses.com/{status}",
            Title = title,
            Status = status,
            Detail = detail
        };

        problem.Extensions["code"] = code;
        problem.Extensions["traceId"] = Activity.Current?.Id ?? httpContext.TraceIdentifier;

        await httpContext.Response.WriteAsJsonAsync(problem);
    }
}

