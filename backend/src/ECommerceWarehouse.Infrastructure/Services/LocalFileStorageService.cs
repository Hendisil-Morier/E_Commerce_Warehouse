using ECommerceWarehouse.Application.Contracts.Services;

namespace ECommerceWarehouse.Infrastructure.Services;

public class LocalFileStorageService : IFileStorageService
{
    private static readonly HashSet<string> AllowedCanonicalExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg",
        ".png",
        ".webp"
    };

    private readonly FileStorageOptions _options;

    public LocalFileStorageService(FileStorageOptions options)
    {
        _options = options;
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
        var normalizedExtension = (canonicalExtension ?? string.Empty).Trim().ToLowerInvariant();
        if (normalizedExtension == ".jpeg")
        {
            normalizedExtension = ".jpg";
        }

        if (!AllowedCanonicalExtensions.Contains(normalizedExtension))
        {
            throw new ArgumentException($"Phần mở rộng tệp không được hỗ trợ: {canonicalExtension}", nameof(canonicalExtension));
        }

        var now = DateTime.UtcNow;
        var yearSegment = now.ToString("yyyy");
        var monthSegment = now.ToString("MM");
        var randomFileName = $"{Guid.NewGuid():N}{normalizedExtension}";

        var rootFullPath = Path.GetFullPath(_options.ResolvedRootPath);
        var targetDirectory = Path.GetFullPath(Path.Combine(rootFullPath, categoryFolder, yearSegment, monthSegment));
        var destinationPath = Path.GetFullPath(Path.Combine(targetDirectory, randomFileName));

        if (!destinationPath.StartsWith(rootFullPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Đường dẫn lưu tệp không hợp lệ.");
        }

        Directory.CreateDirectory(targetDirectory);

        long writtenBytes;
        await using (var output = new FileStream(
            destinationPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 81920,
            useAsync: true))
        {
            await content.CopyToAsync(output, cancellationToken);
            writtenBytes = output.Length;
        }

        var url = $"{_options.NormalizedRequestPath}/{categoryFolder}/{yearSegment}/{monthSegment}/{randomFileName}";
        return new StoredFileResult(randomFileName, url, writtenBytes);
    }
}

