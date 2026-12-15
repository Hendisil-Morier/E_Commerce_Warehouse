using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ECommerceWarehouse.Application.Contracts.Services;
using Microsoft.Extensions.Logging;

namespace ECommerceWarehouse.Infrastructure.Services;

/// <summary>
/// Lưu trữ ảnh sản phẩm và ảnh bằng chứng lên Cloudinary bằng Signed Upload REST API.
/// Trả về URL HTTPS vĩnh viễn để tránh mất tệp trên môi trường ổ đĩa tạm (ephemeral disk).
/// </summary>
public class CloudinaryFileStorageService : IFileStorageService
{
    private static readonly HashSet<string> AllowedCanonicalExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg",
        ".png",
        ".webp"
    };

    private readonly HttpClient _httpClient;
    private readonly CloudinaryOptions _options;
    private readonly ILogger<CloudinaryFileStorageService> _logger;

    public CloudinaryFileStorageService(
        HttpClient httpClient,
        CloudinaryOptions options,
        ILogger<CloudinaryFileStorageService> logger)
    {
        _httpClient = httpClient;
        _options = options;
        _logger = logger;
    }

    public Task<StoredFileResult> SaveProductImageAsync(
        Stream content,
        string canonicalExtension,
        CancellationToken cancellationToken = default)
        => SaveImageToCategoryAsync(content, canonicalExtension, "products", cancellationToken);

    public Task<StoredFileResult> SaveAvatarImageAsync(
        Stream content,
        string canonicalExtension,
        CancellationToken cancellationToken = default)
        => SaveImageToCategoryAsync(content, canonicalExtension, "avatars", cancellationToken);

    private async Task<StoredFileResult> SaveImageToCategoryAsync(
        Stream content,
        string canonicalExtension,
        string categoryFolder,
        CancellationToken cancellationToken = default)
    {
        var normalizedExtension = NormalizeExtension(canonicalExtension);
        if (!AllowedCanonicalExtensions.Contains(normalizedExtension))
        {
            throw new ArgumentException($"Phần mở rộng tệp không được hỗ trợ: {canonicalExtension}", nameof(canonicalExtension));
        }

        if (!_options.IsConfigured)
        {
            throw new InvalidOperationException("Cloudinary chưa được cấu hình đầy đủ (CloudName, ApiKey, ApiSecret).");
        }

        var now = DateTime.UtcNow;
        var yearSegment = now.ToString("yyyy");
        var monthSegment = now.ToString("MM");
        var baseFolder = string.IsNullOrWhiteSpace(_options.Folder)
            ? "ecommerce-warehouse"
            : _options.Folder.Trim().Trim('/');
        var folder = $"{baseFolder}/{categoryFolder}/{yearSegment}/{monthSegment}";
        var publicId = Guid.NewGuid().ToString("N");
        var randomFileName = $"{publicId}{normalizedExtension}";
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();

        var signature = ComputeSignature(folder, publicId, timestamp, _options.ApiSecret);

        await using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);
        var bytes = buffer.ToArray();

        using var form = new MultipartFormDataContent();
        using var fileContent = new ByteArrayContent(bytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(GetContentType(normalizedExtension));

        form.Add(fileContent, "file", randomFileName);
        form.Add(new StringContent(_options.ApiKey), "api_key");
        form.Add(new StringContent(timestamp), "timestamp");
        form.Add(new StringContent(folder), "folder");
        form.Add(new StringContent(publicId), "public_id");
        form.Add(new StringContent(signature), "signature");

        var uploadUrl = $"https://api.cloudinary.com/v1_1/{Uri.EscapeDataString(_options.CloudName)}/image/upload";
        using var response = await _httpClient.PostAsync(uploadUrl, form, cancellationToken);
        var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogError(
                "Cloudinary upload thất bại với HTTP {StatusCode}: {Body}",
                (int)response.StatusCode,
                responseBody);
            throw new InvalidOperationException("Không thể tải ảnh lên dịch vụ lưu trữ Cloudinary.");
        }

        using var doc = JsonDocument.Parse(responseBody);
        var root = doc.RootElement;

        var secureUrl = root.TryGetProperty("secure_url", out var secureUrlProp)
            ? secureUrlProp.GetString()
            : null;
        var fallbackUrl = root.TryGetProperty("url", out var urlProp)
            ? urlProp.GetString()
            : null;
        var resolvedUrl = !string.IsNullOrWhiteSpace(secureUrl) ? secureUrl : fallbackUrl;

        if (string.IsNullOrWhiteSpace(resolvedUrl))
        {
            _logger.LogError("Phản hồi Cloudinary không chứa secure_url/url hợp lệ: {Body}", responseBody);
            throw new InvalidOperationException("Phản hồi từ dịch vụ lưu trữ ảnh không hợp lệ.");
        }

        var storedBytes = root.TryGetProperty("bytes", out var bytesProp) && bytesProp.TryGetInt64(out var parsedBytes)
            ? parsedBytes
            : bytes.LongLength;

        return new StoredFileResult(randomFileName, resolvedUrl, storedBytes);
    }

    private static string NormalizeExtension(string extension)
    {
        var trimmed = (extension ?? string.Empty).Trim().ToLowerInvariant();
        return trimmed == ".jpeg" ? ".jpg" : trimmed;
    }

    private static string GetContentType(string normalizedExtension) => normalizedExtension switch
    {
        ".png" => "image/png",
        ".webp" => "image/webp",
        _ => "image/jpeg"
    };

    private static string ComputeSignature(string folder, string publicId, string timestamp, string apiSecret)
    {
        // Tham số ký phải sắp xếp theo thứ tự bảng chữ cái: folder, public_id, timestamp
        var toSign = $"folder={folder}&public_id={publicId}&timestamp={timestamp}{apiSecret}";
        var hash = SHA1.HashData(Encoding.UTF8.GetBytes(toSign));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
