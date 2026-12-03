using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using ECommerceWarehouse.Application;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Domain.Exceptions;
using ECommerceWarehouse.Infrastructure;
using ECommerceWarehouse.Infrastructure.Data.Seed;
using ECommerceWarehouse.Infrastructure.Services.AI;
using ECommerceWarehouse.WebAPI.Extensions;
using ECommerceWarehouse.WebAPI.Middlewares;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    })
    .ConfigureApiBehaviorOptions(options =>
    {
        options.InvalidModelStateResponseFactory = context =>
        {
            var errors = context.ModelState
                .Where(kvp => kvp.Value?.Errors.Count > 0)
                .ToDictionary(
                    kvp => string.IsNullOrEmpty(kvp.Key)
                        ? "general"
                        : char.ToLowerInvariant(kvp.Key[0]) + kvp.Key[1..],
                    kvp => kvp.Value!.Errors.Select(e => e.ErrorMessage).ToArray());

            var problem = new ProblemDetails
            {
                Type = "https://httpstatuses.com/400",
                Title = "Dữ liệu chưa hợp lệ",
                Status = StatusCodes.Status400BadRequest,
                Detail = "Dữ liệu chưa hợp lệ, vui lòng kiểm tra lại."
            };
            problem.Extensions["code"] = ErrorCodes.ValidationError;
            problem.Extensions["traceId"] = Activity.Current?.Id ?? context.HttpContext.TraceIdentifier;
            problem.Extensions["errors"] = errors;

            return new BadRequestObjectResult(problem)
            {
                ContentTypes = { "application/problem+json; charset=utf-8" }
            };
        };
    });

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSignalR();

// Cấu hình Swagger với nút Authorize cho JWT Bearer
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "E-Commerce Warehouse API",
        Version = "v1",
        Description = "Tài liệu API hệ sinh thái sàn thương mại điện tử kết nối kho vận E-Warehouse"
    });

    // Cấu hình Authorize Bearer JWT
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Nhập token JWT theo định dạng: Bearer {your_token} hoặc dán chuỗi token vào bên dưới."
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            Array.Empty<string>()
        }
    });
});

// Đăng ký Application (FluentValidation Validators, Application Services...)
builder.Services.AddApplication();

// Đăng ký Infrastructure (DbContext, UnitOfWork, Repositories, AuthService, Storage...)
builder.Services.AddInfrastructure(builder.Configuration, builder.Environment.ContentRootPath, builder.Environment.IsDevelopment());
builder.Services.AddHostedService<ECommerceWarehouse.WebAPI.BackgroundServices.OrderExpirationBackgroundService>();
builder.Services.AddHostedService<ECommerceWarehouse.WebAPI.BackgroundServices.OrderAutoCompleteBackgroundService>();

// Đăng ký MemoryCache, Typed HttpClient cho GeminiAiService và Rate Limiter cho các endpoint AI
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient<IAiService, GeminiAiService>((sp, client) =>
{
    var geminiOptions = sp.GetRequiredService<GeminiOptions>();
    client.Timeout = TimeSpan.FromSeconds(Math.Clamp(geminiOptions.TimeoutSeconds, 5, 60));
});
builder.Services.AddAiRateLimiting();

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, cancellationToken) =>
    {
        context.HttpContext.Response.ContentType = "application/problem+json; charset=utf-8";
        var problem = new ProblemDetails
        {
            Type = "https://httpstatuses.com/429",
            Title = "Quá nhiều yêu cầu",
            Status = StatusCodes.Status429TooManyRequests,
            Detail = "Bạn đã gửi quá nhiều yêu cầu đặt lại mật khẩu. Vui lòng thử lại sau ít phút."
        };
        problem.Extensions["code"] = ErrorCodes.OtpResendTooSoon;
        problem.Extensions["traceId"] = Activity.Current?.Id ?? context.HttpContext.TraceIdentifier;
        await context.HttpContext.Response.WriteAsync(
            JsonSerializer.Serialize(problem, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }),
            cancellationToken);
    };

    options.AddPolicy("ForgotPasswordPolicy", httpContext =>
    {
        var ip = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: ip,
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            });
    });
});

// Đăng ký JWT Bearer Authentication, Role Policies và ICurrentUser
builder.Services.AddJwtAuthenticationAndPolicies(builder.Configuration);

// Cấu hình CORS cho React Frontend
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFrontend", policy =>
    {
        policy
            .SetIsOriginAllowed(origin =>
                Uri.TryCreate(origin, UriKind.Absolute, out var uri) &&
                (uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                 uri.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)))
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});

var app = builder.Build();

// Tự động seed dữ liệu mẫu nếu CSDL sẵn sàng
try
{
    await DataSeeder.SeedAsync(app.Services);
}
catch (Exception ex)
{
    var startupLogger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
    startupLogger.LogWarning("[Startup] Chưa thể kết nối tới MySQL khi khởi động ({Message}). Ứng dụng vẫn tiếp tục chạy; vui lòng kiểm tra container/dịch vụ MySQL.", ex.Message);
}

// Chỉ bật Swagger/SwaggerUI ở môi trường Development, đặt trước UseAuthentication
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "E-Commerce Warehouse API v1");
        options.RoutePrefix = "swagger";
    });

    // Điều hướng trang gốc "/" sang "/swagger" để tiện kiểm tra
    app.MapGet("/", () => Results.Redirect("/swagger"));
}

// Middleware gắn HTTP Security Headers và xử lý lỗi toàn cục (ProblemDetails + code + traceId)
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseMiddleware<GlobalExceptionMiddleware>();

// CORS phải được áp dụng trước Authorization và StaticFiles
app.UseCors("AllowFrontend");

// Phục vụ file tĩnh an toàn chỉ cho thư mục ảnh upload đã cấu hình
var fileStorageOptions = app.Services.GetRequiredService<FileStorageOptions>();
Directory.CreateDirectory(fileStorageOptions.ResolvedRootPath);
var imageContentTypeProvider = new FileExtensionContentTypeProvider(
    new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".png"] = "image/png",
        [".webp"] = "image/webp"
    });

app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(fileStorageOptions.ResolvedRootPath),
    RequestPath = fileStorageOptions.NormalizedRequestPath,
    ContentTypeProvider = imageContentTypeProvider,
    ServeUnknownFileTypes = false,
    OnPrepareResponse = ctx =>
    {
        ctx.Context.Response.Headers.XContentTypeOptions = "nosniff";
        ctx.Context.Response.Headers.CacheControl = "public,max-age=604800";
    }
});

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseRateLimiter();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.MapControllers();
app.MapHub<ECommerceWarehouse.WebAPI.Hubs.ChatHub>("/hubs/chat");

app.Run();
