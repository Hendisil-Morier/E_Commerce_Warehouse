using System.Diagnostics;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.RateLimiting;
using ECommerceWarehouse.Domain.Exceptions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ECommerceWarehouse.WebAPI.Extensions;

/// <summary>
/// Cấu hình Rate Limit lớp 1 (Per-User / Per-IP) tích hợp sẵn của ASP.NET Core .NET 9
/// cho các endpoint AI để bảo vệ hạn mức Gemini Free Tier.
/// </summary>
public static class RateLimitingExtensions
{
    public const string AiSellerPolicy = "ai-seller";
    public const string AiAdminPolicy = "ai-admin";
    public const string AiChatPolicy = "ai-chat";
    public const string BehaviorTrackingPolicy = "behavior-tracking";
    public const string RecommendationsPolicy = "recommendations";
    public const string AuthLoginPolicy = "auth-login";
    public const string AuthRegisterPolicy = "auth-register";
    public const string AuthRefreshPolicy = "auth-refresh";
    public const string ForgotPasswordPolicy = "ForgotPasswordPolicy";
    public const string FileUploadPolicy = "file-upload";
    public const string AuthSensitivePolicy = "auth-sensitive";
    public const string PaymentWebhookPolicy = "payment-webhook";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static IServiceCollection AddAiRateLimiting(this IServiceCollection services)
    {
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            options.AddPolicy(AiSellerPolicy, context =>
                RateLimitPartition.GetSlidingWindowLimiter(
                    partitionKey: GetPartitionKey(context, "seller"),
                    factory: _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = 5,
                        Window = TimeSpan.FromMinutes(1),
                        SegmentsPerWindow = 4,
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0
                    }));

            options.AddPolicy(AiAdminPolicy, context =>
                RateLimitPartition.GetSlidingWindowLimiter(
                    partitionKey: GetPartitionKey(context, "admin"),
                    factory: _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = 10,
                        Window = TimeSpan.FromMinutes(1),
                        SegmentsPerWindow = 4,
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0
                    }));

            options.AddPolicy(AiChatPolicy, context =>
                RateLimitPartition.GetSlidingWindowLimiter(
                    partitionKey: GetPartitionKey(context, "chat"),
                    factory: _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = 8,
                        Window = TimeSpan.FromMinutes(1),
                        SegmentsPerWindow = 4,
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0
                    }));

            options.AddPolicy(BehaviorTrackingPolicy, context =>
                RateLimitPartition.GetSlidingWindowLimiter(
                    partitionKey: GetPartitionKey(context, "events"),
                    factory: _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = 60,
                        Window = TimeSpan.FromMinutes(1),
                        SegmentsPerWindow = 4,
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0
                    }));

            options.AddPolicy(RecommendationsPolicy, context =>
                RateLimitPartition.GetSlidingWindowLimiter(
                    partitionKey: GetPartitionKey(context, "recommendations"),
                    factory: _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = 60,
                        Window = TimeSpan.FromMinutes(1),
                        SegmentsPerWindow = 4,
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0
                    }));

            options.AddPolicy(AuthLoginPolicy, context =>
                RateLimitPartition.GetSlidingWindowLimiter(
                    partitionKey: GetIpPartitionKey(context, "auth-login"),
                    factory: _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = 10,
                        Window = TimeSpan.FromMinutes(1),
                        SegmentsPerWindow = 4,
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0
                    }));

            options.AddPolicy(AuthRegisterPolicy, context =>
                RateLimitPartition.GetSlidingWindowLimiter(
                    partitionKey: GetIpPartitionKey(context, "auth-register"),
                    factory: _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = 5,
                        Window = TimeSpan.FromMinutes(1),
                        SegmentsPerWindow = 4,
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0
                    }));

            options.AddPolicy(AuthRefreshPolicy, context =>
                RateLimitPartition.GetSlidingWindowLimiter(
                    partitionKey: GetIpPartitionKey(context, "auth-refresh"),
                    factory: _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = 20,
                        Window = TimeSpan.FromMinutes(1),
                        SegmentsPerWindow = 4,
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0
                    }));

            options.AddPolicy(ForgotPasswordPolicy, context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: GetIpPartitionKey(context, "forgot-password"),
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 10,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    }));

            options.AddPolicy(FileUploadPolicy, context =>
                RateLimitPartition.GetSlidingWindowLimiter(
                    partitionKey: GetPartitionKey(context, "upload"),
                    factory: _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = 15,
                        Window = TimeSpan.FromMinutes(1),
                        SegmentsPerWindow = 4,
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0
                    }));

            options.AddPolicy(AuthSensitivePolicy, context =>
                RateLimitPartition.GetSlidingWindowLimiter(
                    partitionKey: GetPartitionKey(context, "auth-sensitive"),
                    factory: _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = 10,
                        Window = TimeSpan.FromMinutes(1),
                        SegmentsPerWindow = 4,
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0
                    }));

            options.AddPolicy(PaymentWebhookPolicy, context =>
                RateLimitPartition.GetSlidingWindowLimiter(
                    partitionKey: GetIpPartitionKey(context, "payment-webhook"),
                    factory: _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = 60,
                        Window = TimeSpan.FromMinutes(1),
                        SegmentsPerWindow = 4,
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0
                    }));

            options.OnRejected = async (context, cancellationToken) =>
            {
                var httpContext = context.HttpContext;
                if (httpContext.Response.HasStarted)
                {
                    return;
                }

                var retryAfterSeconds = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
                    ? Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
                    : 15;

                httpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                httpContext.Response.ContentType = "application/problem+json; charset=utf-8";
                httpContext.Response.Headers.RetryAfter = retryAfterSeconds.ToString();

                var isOtpPath =
                    httpContext.Request.Path.StartsWithSegments("/api/v1/auth/forgot-password", StringComparison.OrdinalIgnoreCase) ||
                    httpContext.Request.Path.StartsWithSegments("/api/v1/auth/register/send-otp", StringComparison.OrdinalIgnoreCase);
                var isAuthPath = httpContext.Request.Path.StartsWithSegments("/api/v1/auth", StringComparison.OrdinalIgnoreCase);
                var problem = new ProblemDetails
                {
                    Type = "https://httpstatuses.com/429",
                    Title = "Quá nhiều yêu cầu",
                    Status = StatusCodes.Status429TooManyRequests,
                    Detail = isOtpPath
                        ? $"Bạn đã gửi quá nhiều yêu cầu mã OTP. Vui lòng thử lại sau {retryAfterSeconds} giây."
                        : isAuthPath
                            ? $"Bạn đang gửi quá nhiều yêu cầu xác thực, vui lòng thử lại sau {retryAfterSeconds} giây."
                            : $"Bạn đang thao tác AI quá nhanh, vui lòng thử lại sau {retryAfterSeconds} giây."
                };
                problem.Extensions["code"] = isOtpPath
                    ? ErrorCodes.OtpResendTooSoon
                    : isAuthPath
                        ? "RATE_LIMIT_EXCEEDED"
                        : ErrorCodes.AiRateLimited;
                problem.Extensions["traceId"] = Activity.Current?.Id ?? httpContext.TraceIdentifier;
                problem.Extensions["retryAfterSeconds"] = retryAfterSeconds;

                var payload = JsonSerializer.Serialize(problem, JsonOptions);
                await httpContext.Response.WriteAsync(payload, cancellationToken);
            };
        });

        return services;
    }

    private static string GetIpPartitionKey(HttpContext context, string scope)
    {
        var ip = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return $"{scope}:ip:{ip}";
    }

    private static string GetPartitionKey(HttpContext context, string scope)
    {
        var userId = context.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!string.IsNullOrWhiteSpace(userId))
        {
            return $"{scope}:u:{userId}";
        }

        var ip = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return $"{scope}:ip:{ip}";
    }
}
