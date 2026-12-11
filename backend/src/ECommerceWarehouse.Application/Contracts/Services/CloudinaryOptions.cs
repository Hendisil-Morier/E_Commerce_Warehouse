namespace ECommerceWarehouse.Application.Contracts.Services;

/// <summary>
/// Cấu hình lưu trữ ảnh trên Cloudinary (dùng khi deploy production trên nền tảng ổ đĩa tạm như Render).
/// Nếu để trống CloudName/ApiKey/ApiSecret, hệ thống tự động fallback về LocalFileStorageService.
/// </summary>
public class CloudinaryOptions
{
    public const string SectionName = "Cloudinary";

    public string CloudName { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public string ApiSecret { get; set; } = string.Empty;
    public string Folder { get; set; } = "ecommerce-warehouse";
    public int TimeoutSeconds { get; set; } = 30;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(CloudName) &&
        !string.IsNullOrWhiteSpace(ApiKey) &&
        !string.IsNullOrWhiteSpace(ApiSecret);
}
