// Cung cấp Activity và phân tích truy vết chẩn đoán (TraceId) cho ProblemDetails.
using System.Diagnostics;
// Cung cấp các loại Claim định danh danh tính người dùng trong hệ thống ASP.NET Core.
using System.Security.Claims;
// Cung cấp các thuật toán mã hóa chuỗi byte cho khóa bí mật đối xứng JWT.
using System.Text;
// Cung cấp giao diện truy xuất thông tin người dùng đang thực hiện yêu cầu.
using ECommerceWarehouse.Application.Contracts.Services;
// Cung cấp hằng số định nghĩa tên vai trò trong hệ thống (Customer, Seller, Admin...).
using ECommerceWarehouse.Domain.Constants;
// Cung cấp danh mục hằng số mã lỗi chuẩn hóa trả về trong ProblemDetails.
using ECommerceWarehouse.Domain.Exceptions;
// Cung cấp triển khai dịch vụ ICurrentUser dựa trên HttpContext.
using ECommerceWarehouse.WebAPI.Services;
// Cung cấp middleware xử lý xác thực Bearer Token của ASP.NET Core Authentication.
using Microsoft.AspNetCore.Authentication.JwtBearer;
// Cung cấp lớp mô hình chuẩn RFC 7807 ProblemDetails cho phản hồi lỗi API.
using Microsoft.AspNetCore.Mvc;
// Cung cấp khóa ký đối xứng và quy tắc kiểm tra tính hợp lệ của JWT token.
using Microsoft.IdentityModel.Tokens;

namespace ECommerceWarehouse.WebAPI.Extensions;

/// <summary>
/// Cung cấp các phương thức mở rộng đăng ký cấu hình xác thực JWT Bearer và phân quyền dựa trên chính sách (Policy-based Authorization).
/// Đã tối ưu hóa loại bỏ truy vấn cơ sở dữ liệu trên mỗi request trong OnTokenValidated.
/// </summary>
public static class AuthExtensions
{
    /// <summary>
    /// Đăng ký dịch vụ xác thực JWT Bearer, cấu hình các tham số xác thực token và định nghĩa các chính sách phân quyền cho ứng dụng.
    /// </summary>
    /// <param name="services">Tập hợp các dịch vụ Dependency Injection của ứng dụng.</param>
    /// <param name="configuration">Cấu hình hệ thống chứa các tham số JwtSettings.</param>
    /// <returns>Tập hợp dịch vụ IServiceCollection sau khi đã đăng ký.</returns>
    /// <exception cref="InvalidOperationException">Quăng ra khi thiếu cấu hình JwtSettings:Secret trong appsettings.</exception>
    public static IServiceCollection AddJwtAuthenticationAndPolicies(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, CurrentUserService>();

        var jwtSettings = configuration.GetSection("JwtSettings");
        var secretKey = jwtSettings["Secret"]
            ?? throw new InvalidOperationException("JwtSettings:Secret is not configured.");
        var signingKey = new SymmetricSecurityKey(Encoding.ASCII.GetBytes(secretKey));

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
            options.AddPolicy(RoleNames.WarehouseManager, policy => policy.RequireRole(RoleNames.WarehouseManager));
            options.AddPolicy(RoleNames.Admin, policy => policy.RequireRole(RoleNames.Admin));
        });

        return services;
    }

    /// <summary>
    /// Ghi đối tượng lỗi RFC 7807 ProblemDetails ra phản hồi HTTP khi xác thực không thành công (401) hoặc bị từ chối truy cập (403).
    /// </summary>
    /// <param name="httpContext">Ngữ cảnh HTTP hiện tại của yêu cầu.</param>
    /// <param name="status">Mã trạng thái HTTP trả về (401 hoặc 403).</param>
    /// <param name="code">Mã lỗi chuẩn hóa tương ứng với danh mục ErrorCodes.</param>
    /// <param name="title">Tiêu đề lỗi ngắn gọn.</param>
    /// <param name="detail">Mô tả chi tiết nguyên nhân lỗi gửi cho client.</param>
    /// <returns>Tác vụ bất đồng bộ ghi luồng phản hồi.</returns>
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
