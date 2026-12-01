using System.Net;
using System.Text;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Domain.Exceptions;
using ECommerceWarehouse.Infrastructure.Services.AI;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;

namespace ECommerceWarehouse.UnitTests.Services.AI;

public sealed class GeminiAiServiceAndQuotaTests
{
    private sealed record SamplePayload(string Title, int Score);

    [Fact]
    public async Task GenerateStructuredAsync_ParsesJsonAndHitsCacheOnSecondCall()
    {
        var callCount = 0;
        var handler = new FakeHttpMessageHandler((req, _) =>
        {
            callCount++;
            Assert.Equal("test-key", req.Headers.GetValues("x-goog-api-key").Single());

            var geminiJson = """
            {
              "candidates": [{
                "content": {
                  "parts": [{ "text": "{\"title\":\"Áo thun nam\",\"score\":92}" }]
                }
              }],
              "usageMetadata": { "promptTokenCount": 50, "candidatesTokenCount": 25 }
            }
            """;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(geminiJson, Encoding.UTF8, "application/json")
            });
        });

        using var httpClient = new HttpClient(handler);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var options = new GeminiOptions { Enabled = true, ApiKey = "test-key", Model = "gemini-2.5-flash" };
        using var guard = new AiQuotaGuard(options);
        var service = new GeminiAiService(httpClient, options, cache, guard, NullLogger<GeminiAiService>.Instance);

        var request = new AiStructuredRequest
        {
            Feature = "test_feature",
            SystemInstruction = "sys",
            UserPrompt = "prompt",
            ResponseSchemaJson = """{"type":"OBJECT"}""",
            CacheKey = "  Áo   Thun Nam  ",
            CacheTtl = TimeSpan.FromMinutes(10)
        };

        var first = await service.GenerateStructuredAsync<SamplePayload>(request);
        var second = await service.GenerateStructuredAsync<SamplePayload>(request with { CacheKey = "áo thun nam" });

        Assert.Equal(1, callCount);
        Assert.False(first.FromCache);
        Assert.Equal("Áo thun nam", first.Data.Title);
        Assert.Equal(92, first.Data.Score);
        Assert.Equal(50, first.PromptTokens);
        Assert.Equal(25, first.OutputTokens);

        Assert.True(second.FromCache);
        Assert.Equal("Áo thun nam", second.Data.Title);
    }

    [Fact]
    public async Task GenerateStructuredAsync_RetriesOnceOnServiceUnavailable()
    {
        var attempt = 0;
        var handler = new FakeHttpMessageHandler((_, _) =>
        {
            attempt++;
            if (attempt == 1)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                {
                    Content = new StringContent("busy")
                });
            }

            var okBody = """
            {
              "candidates": [{ "content": { "parts": [{ "text": "{\"title\":\"OK\",\"score\":80}" }] } }]
            }
            """;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(okBody, Encoding.UTF8, "application/json")
            });
        });

        using var httpClient = new HttpClient(handler);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var options = new GeminiOptions { Enabled = true, ApiKey = "test-key" };
        using var guard = new AiQuotaGuard(options);
        var service = new GeminiAiService(httpClient, options, cache, guard, NullLogger<GeminiAiService>.Instance);

        var res = await service.GenerateStructuredAsync<SamplePayload>(new AiStructuredRequest
        {
            Feature = "retry_test",
            SystemInstruction = "sys",
            UserPrompt = "hi",
            ResponseSchemaJson = """{"type":"OBJECT"}"""
        });

        Assert.Equal(2, attempt);
        Assert.Equal("OK", res.Data.Title);
    }

    [Fact]
    public async Task GenerateStructuredAsync_ThrowsFeatureDisabledWhenApiKeyMissing()
    {
        using var httpClient = new HttpClient(new FakeHttpMessageHandler((_, _) =>
            throw new InvalidOperationException("Should not call HTTP")));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var options = new GeminiOptions { Enabled = true, ApiKey = "" };
        using var guard = new AiQuotaGuard(options);
        var service = new GeminiAiService(httpClient, options, cache, guard, NullLogger<GeminiAiService>.Instance);

        var ex = await Assert.ThrowsAsync<BusinessException>(() =>
            service.GenerateStructuredAsync<SamplePayload>(new AiStructuredRequest
            {
                Feature = "missing_key",
                SystemInstruction = "sys",
                UserPrompt = "hi",
                ResponseSchemaJson = """{"type":"OBJECT"}"""
            }));

        Assert.Equal(ErrorCodes.AiFeatureDisabled, ex.Code);
        Assert.Equal(503, ex.HttpStatus);
    }

    [Fact]
    public async Task AiQuotaGuard_RejectsWhenMinuteQuotaExceeded()
    {
        var options = new GeminiOptions
        {
            MaxConcurrentRequests = 4,
            MaxRequestsPerMinuteGlobal = 2,
            MaxRequestsPerDayGlobal = 100
        };
        using var guard = new AiQuotaGuard(options);

        using (await guard.AcquireAsync()) { }
        using (await guard.AcquireAsync()) { }

        var ex = await Assert.ThrowsAsync<BusinessException>(() => guard.AcquireAsync());
        Assert.Equal(ErrorCodes.AiRateLimited, ex.Code);
        Assert.Equal(429, ex.HttpStatus);
    }

    [Fact]
    public void GeminiOptions_ResolvesGenerativeLanguageEndpointForPrimaryAndFallbackModels()
    {
        var options = new GeminiOptions
        {
            ApiKey = "AQ.ExampleKey",
            Model = "gemini-flash-lite-latest",
            FallbackModel = "gemini-flash-latest"
        };

        Assert.Equal(
            "https://generativelanguage.googleapis.com/v1beta/models/gemini-flash-lite-latest:generateContent",
            options.ResolveGenerateContentEndpoint());

        Assert.Equal(
            "https://generativelanguage.googleapis.com/v1beta/models/gemini-flash-latest:generateContent",
            options.ResolveGenerateContentEndpoint(options.FallbackModel));
    }

    private sealed class FakeHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _responder;

        public FakeHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => _responder(request, cancellationToken);
    }
}
