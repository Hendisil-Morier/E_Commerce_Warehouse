namespace ECommerceWarehouse.WebAPI.Middlewares;

/// <summary>
/// Middleware gắn các HTTP Security Headers chuẩn cho toàn bộ phản hồi WebAPI.
/// Bỏ qua CSP cứng trên nhánh /swagger để không ảnh hưởng SwaggerUI ở Development.
/// </summary>
public class SecurityHeadersMiddleware
{
    private readonly RequestDelegate _next;

    public SecurityHeadersMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public Task InvokeAsync(HttpContext context)
    {
        var headers = context.Response.Headers;

        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";

        var path = context.Request.Path;
        if (!path.StartsWithSegments("/swagger", StringComparison.OrdinalIgnoreCase))
        {
            headers.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";
        }

        return _next(context);
    }
}
