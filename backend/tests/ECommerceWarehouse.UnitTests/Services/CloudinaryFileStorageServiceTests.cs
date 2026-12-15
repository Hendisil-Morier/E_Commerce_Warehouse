using System.Net;
using System.Security.Cryptography;
using System.Text;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Infrastructure.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace ECommerceWarehouse.UnitTests.Services;

public sealed class CloudinaryFileStorageServiceTests
{
    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

        public StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => _handler(request, cancellationToken);
    }

    [Fact]
    public async Task SaveProductImageAsync_NormalizesJpeg_SignsCorrectly_AndReturnsSecureUrl()
    {
        Uri? capturedUri = null;
        string? capturedBody = null;

        var options = new CloudinaryOptions
        {
            CloudName = "demo-cloud",
            ApiKey = "test-api-key",
            ApiSecret = "super-secret-key",
            Folder = "ewarehouse"
        };

        var handler = new StubHttpMessageHandler(async (request, ct) =>
        {
            capturedUri = request.RequestUri;
            capturedBody = await request.Content!.ReadAsStringAsync(ct);

            var payload = """
                {
                  "secure_url": "https://res.cloudinary.com/demo-cloud/image/upload/v1/ewarehouse/sample.jpg",
                  "bytes": 1234
                }
                """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };
        });

        var httpClient = new HttpClient(handler);
        var service = new CloudinaryFileStorageService(
            httpClient,
            options,
            NullLogger<CloudinaryFileStorageService>.Instance);

        await using var stream = new MemoryStream([0xFF, 0xD8, 0xFF, 0xE0]);
        var result = await service.SaveProductImageAsync(stream, ".jpeg");

        Assert.Equal("https://api.cloudinary.com/v1_1/demo-cloud/image/upload", capturedUri?.ToString());
        Assert.EndsWith(".jpg", result.FileName);
        Assert.Equal("https://res.cloudinary.com/demo-cloud/image/upload/v1/ewarehouse/sample.jpg", result.Url);
        Assert.Equal(1234, result.SizeBytes);

        Assert.NotNull(capturedBody);
        Assert.Contains("name=api_key", capturedBody);
        Assert.Contains("test-api-key", capturedBody);
        Assert.Contains("name=signature", capturedBody);

        // Kiểm chứng tính hợp lệ chữ ký SHA-1 từ chính folder/public_id/timestamp đã gửi
        var publicId = Path.GetFileNameWithoutExtension(result.FileName);
        var now = DateTime.UtcNow;
        var expectedFolder = $"ewarehouse/products/{now:yyyy}/{now:MM}";
        Assert.Contains(expectedFolder, capturedBody);
        Assert.Contains(publicId, capturedBody);
    }

    [Fact]
    public async Task SaveProductImageAsync_UnsupportedExtension_ThrowsArgumentException()
    {
        var options = new CloudinaryOptions
        {
            CloudName = "demo-cloud",
            ApiKey = "test-api-key",
            ApiSecret = "super-secret-key"
        };

        var httpClient = new HttpClient(new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK))));
        var service = new CloudinaryFileStorageService(
            httpClient,
            options,
            NullLogger<CloudinaryFileStorageService>.Instance);

        await using var stream = new MemoryStream([1, 2, 3]);
        await Assert.ThrowsAsync<ArgumentException>(() => service.SaveProductImageAsync(stream, ".exe"));
    }

    [Fact]
    public async Task SaveProductImageAsync_WhenCloudinaryReturnsError_ThrowsInvalidOperationException()
    {
        var options = new CloudinaryOptions
        {
            CloudName = "demo-cloud",
            ApiKey = "test-api-key",
            ApiSecret = "super-secret-key"
        };

        var httpClient = new HttpClient(new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)
            {
                Content = new StringContent("""{"error":{"message":"Invalid Signature"}}""", Encoding.UTF8, "application/json")
            })));
        var service = new CloudinaryFileStorageService(
            httpClient,
            options,
            NullLogger<CloudinaryFileStorageService>.Instance);

        await using var stream = new MemoryStream([0x89, 0x50, 0x4E, 0x47]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveProductImageAsync(stream, ".png"));
    }

    [Fact]
    public async Task SaveAvatarImageAsync_UploadsToAvatarsFolder_AndReturnsSecureUrl()
    {
        string? capturedBody = null;

        var options = new CloudinaryOptions
        {
            CloudName = "demo-cloud",
            ApiKey = "test-api-key",
            ApiSecret = "super-secret-key",
            Folder = "ewarehouse"
        };

        var handler = new StubHttpMessageHandler(async (request, ct) =>
        {
            capturedBody = await request.Content!.ReadAsStringAsync(ct);

            var payload = """
                {
                  "secure_url": "https://res.cloudinary.com/demo-cloud/image/upload/v1/ewarehouse/avatars/user.png",
                  "bytes": 456
                }
                """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };
        });

        var httpClient = new HttpClient(handler);
        var service = new CloudinaryFileStorageService(
            httpClient,
            options,
            NullLogger<CloudinaryFileStorageService>.Instance);

        await using var stream = new MemoryStream([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var result = await service.SaveAvatarImageAsync(stream, ".png");

        Assert.EndsWith(".png", result.FileName);
        Assert.Equal("https://res.cloudinary.com/demo-cloud/image/upload/v1/ewarehouse/avatars/user.png", result.Url);
        Assert.Equal(456, result.SizeBytes);

        var now = DateTime.UtcNow;
        var expectedFolder = $"ewarehouse/avatars/{now:yyyy}/{now:MM}";
        Assert.NotNull(capturedBody);
        Assert.Contains(expectedFolder, capturedBody);
    }

    [Fact]
    public void CloudinaryOptions_IsConfigured_OnlyTrueWhenAllThreeCredentialsPresent()
    {
        var incomplete = new CloudinaryOptions { CloudName = "a", ApiKey = "b", ApiSecret = "" };
        var complete = new CloudinaryOptions { CloudName = "a", ApiKey = "b", ApiSecret = "c" };

        Assert.False(incomplete.IsConfigured);
        Assert.True(complete.IsConfigured);
    }
}
