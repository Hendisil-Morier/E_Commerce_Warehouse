using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Domain.Exceptions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace ECommerceWarehouse.Infrastructure.Services.AI;

/// <summary>
/// Cài đặt IAiService kết nối trực tiếp Google Gemini REST API (Free Tier) với Structured JSON Output,
/// Cache SHA-256 chống stampede, Quota Guard lớp 2 và retry có kiểm soát.
/// </summary>
public sealed class GeminiAiService : IAiService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly HttpClient _httpClient;
    private readonly GeminiOptions _options;
    private readonly IMemoryCache _cache;
    private readonly AiQuotaGuard _quotaGuard;
    private readonly ILogger<GeminiAiService> _logger;

    public GeminiAiService(
        HttpClient httpClient,
        GeminiOptions options,
        IMemoryCache cache,
        AiQuotaGuard quotaGuard,
        ILogger<GeminiAiService> logger)
    {
        _httpClient = httpClient;
        _options = options;
        _cache = cache;
        _quotaGuard = quotaGuard;
        _logger = logger;
    }

    public bool IsConfigured => _options.Enabled && _options.HasApiKey;

    public async Task<AiStructuredResult<T>> GenerateStructuredAsync<T>(
        AiStructuredRequest request,
        CancellationToken cancellationToken = default) where T : class
    {
        EnsureEnabledAndConfigured();

        var fullCacheKey = !string.IsNullOrWhiteSpace(request.CacheKey)
            ? AiCacheHelper.BuildCacheKey(request.Feature, _options.Model, request.CacheKey)
            : null;

        if (!request.BypassCache && fullCacheKey is not null &&
            _cache.TryGetValue<T>(fullCacheKey, out var cached) && cached is not null)
        {
            _logger.LogInformation(
                "[AI] Feature={Feature} Model={Model} CacheHit=true LatencyMs=0",
                request.Feature, _options.Model);
            return new AiStructuredResult<T>(cached, FromCache: true, PromptTokens: 0, OutputTokens: 0, LatencyMs: 0);
        }

        async Task<AiStructuredResult<T>> ExecuteAsync()
        {
            if (!request.BypassCache && fullCacheKey is not null &&
                _cache.TryGetValue<T>(fullCacheKey, out var cachedSecond) && cachedSecond is not null)
            {
                return new AiStructuredResult<T>(cachedSecond, FromCache: true, 0, 0, 0);
            }

            var sw = Stopwatch.StartNew();
            var raw = await CallGeminiRawAsync(
                feature: request.Feature,
                systemInstruction: request.SystemInstruction,
                userPrompt: request.UserPrompt,
                temperature: request.Temperature,
                maxOutputTokens: request.MaxOutputTokens,
                responseMimeType: "application/json",
                responseSchemaJson: request.ResponseSchemaJson,
                cancellationToken: cancellationToken);
            sw.Stop();

            var cleanedJson = StripCodeFences(raw.Text);
            T? parsed;
            try
            {
                parsed = JsonSerializer.Deserialize<T>(cleanedJson, JsonOptions);
            }
            catch (JsonException ex)
            {
                _logger.LogWarning(ex,
                    "[AI] Feature={Feature} JSON parse failed. RawLength={Length}",
                    request.Feature, cleanedJson.Length);
                throw BusinessException.AiInvalidResponse(
                    "Trợ lý AI trả về định dạng JSON chưa chuẩn, vui lòng thử lại.", ex);
            }

            if (parsed is null)
            {
                throw BusinessException.AiInvalidResponse("Trợ lý AI trả về kết quả rỗng.");
            }

            if (fullCacheKey is not null && request.CacheTtl is { } ttl && ttl > TimeSpan.Zero)
            {
                _cache.Set(fullCacheKey, parsed, new MemoryCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = ttl
                });
            }

            _logger.LogInformation(
                "[AI] Feature={Feature} Model={Model} CacheHit=false LatencyMs={LatencyMs} PromptTokens={PromptTokens} OutputTokens={OutputTokens}",
                request.Feature, _options.Model, sw.ElapsedMilliseconds, raw.PromptTokens, raw.OutputTokens);

            return new AiStructuredResult<T>(
                parsed,
                FromCache: false,
                raw.PromptTokens,
                raw.OutputTokens,
                sw.ElapsedMilliseconds);
        }

        if (fullCacheKey is not null && !request.BypassCache)
        {
            return await AiCacheHelper.RunSingleFlightAsync(fullCacheKey, ExecuteAsync, cancellationToken);
        }

        return await ExecuteAsync();
    }

    public async Task<AiTextResult> GenerateTextAsync(
        AiTextRequest request,
        CancellationToken cancellationToken = default)
    {
        EnsureEnabledAndConfigured();

        var fullCacheKey = !string.IsNullOrWhiteSpace(request.CacheKey)
            ? AiCacheHelper.BuildCacheKey(request.Feature, _options.Model, request.CacheKey)
            : null;

        if (!request.BypassCache && fullCacheKey is not null &&
            _cache.TryGetValue<string>(fullCacheKey, out var cached) && cached is not null)
        {
            return new AiTextResult(cached, FromCache: true, 0, 0, 0);
        }

        var sw = Stopwatch.StartNew();
        var raw = await CallGeminiRawAsync(
            feature: request.Feature,
            systemInstruction: request.SystemInstruction,
            userPrompt: request.UserPrompt,
            temperature: request.Temperature,
            maxOutputTokens: request.MaxOutputTokens,
            responseMimeType: null,
            responseSchemaJson: null,
            cancellationToken: cancellationToken);
        sw.Stop();

        if (fullCacheKey is not null && request.CacheTtl is { } ttl && ttl > TimeSpan.Zero)
        {
            _cache.Set(fullCacheKey, raw.Text, new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = ttl
            });
        }

        _logger.LogInformation(
            "[AI] Feature={Feature} Model={Model} CacheHit=false LatencyMs={LatencyMs} PromptTokens={PromptTokens} OutputTokens={OutputTokens}",
            request.Feature, _options.Model, sw.ElapsedMilliseconds, raw.PromptTokens, raw.OutputTokens);

        return new AiTextResult(raw.Text, FromCache: false, raw.PromptTokens, raw.OutputTokens, sw.ElapsedMilliseconds);
    }

    private void EnsureEnabledAndConfigured()
    {
        if (!_options.Enabled)
        {
            throw BusinessException.AiFeatureDisabled("Tính năng AI hiện đang tạm tắt trên hệ thống.");
        }

        if (!_options.HasApiKey)
        {
            throw BusinessException.AiFeatureDisabled(
                "Chưa cấu hình Gemini API Key. Vui lòng nạp User Secret \"Gemini:ApiKey\" ở Backend.");
        }
    }

    private async Task<GeminiRawResponse> CallGeminiRawAsync(
        string feature,
        string systemInstruction,
        string userPrompt,
        double temperature,
        int maxOutputTokens,
        string? responseMimeType,
        string? responseSchemaJson,
        CancellationToken cancellationToken)
    {
        using var lease = await _quotaGuard.AcquireAsync(cancellationToken);

        var payloadJson = BuildRequestPayload(
            systemInstruction,
            userPrompt,
            temperature,
            maxOutputTokens,
            responseMimeType,
            responseSchemaJson);

        var currentModel = _options.Model;
        const int maxAttempts = 2;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            var endpoint = _options.ResolveGenerateContentEndpoint(currentModel);
            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new StringContent(payloadJson, Encoding.UTF8, "application/json")
            };
            httpRequest.Headers.TryAddWithoutValidation("x-goog-api-key", _options.ApiKey);

            HttpResponseMessage response;
            try
            {
                response = await _httpClient.SendAsync(httpRequest, cancellationToken);
            }
            catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "[AI] Feature={Feature} Model={Model} Timeout khi gọi Gemini (attempt {Attempt})", feature, currentModel, attempt);
                if (attempt < maxAttempts)
                {
                    if (!string.IsNullOrWhiteSpace(_options.FallbackModel) && !string.Equals(currentModel, _options.FallbackModel, StringComparison.OrdinalIgnoreCase))
                    {
                        currentModel = _options.FallbackModel;
                    }
                    await Task.Delay(TimeSpan.FromMilliseconds(900), cancellationToken);
                    continue;
                }
                throw BusinessException.AiServiceUnavailable("Trợ lý AI phản hồi quá chậm, vui lòng thử lại sau.", ex);
            }
            catch (HttpRequestException ex)
            {
                _logger.LogWarning(ex, "[AI] Feature={Feature} Model={Model} Lỗi mạng khi gọi Gemini (attempt {Attempt})", feature, currentModel, attempt);
                throw BusinessException.AiServiceUnavailable("Không thể kết nối đến dịch vụ Gemini AI.", ex);
            }

            using (response)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken);

                if (response.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    _logger.LogWarning("[AI] Feature={Feature} Model={Model} Gemini trả về 429 (attempt {Attempt})", feature, currentModel, attempt);
                    if (attempt < maxAttempts)
                    {
                        await Task.Delay(TimeSpan.FromMilliseconds(1200), cancellationToken);
                        continue;
                    }
                    throw BusinessException.AiRateLimited(
                        "Gemini Free Tier đang chạm giới hạn yêu cầu, vui lòng thử lại sau ít giây.");
                }

                if (response.StatusCode is HttpStatusCode.ServiceUnavailable or HttpStatusCode.BadGateway or HttpStatusCode.GatewayTimeout or HttpStatusCode.NotFound)
                {
                    _logger.LogWarning("[AI] Feature={Feature} Model={Model} Gemini trả về {Status} (attempt {Attempt})",
                        feature, currentModel, (int)response.StatusCode, attempt);
                    if (attempt < maxAttempts)
                    {
                        if (!string.IsNullOrWhiteSpace(_options.FallbackModel) && !string.Equals(currentModel, _options.FallbackModel, StringComparison.OrdinalIgnoreCase))
                        {
                            currentModel = _options.FallbackModel;
                        }
                        await Task.Delay(TimeSpan.FromMilliseconds(1000), cancellationToken);
                        continue;
                    }
                    throw BusinessException.AiServiceUnavailable("Dịch vụ Gemini tạm thời quá tải, vui lòng thử lại sau.");
                }

                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogError(
                        "[AI] Feature={Feature} Gemini lỗi HTTP {Status}. BodyPreview={Preview}",
                        feature, (int)response.StatusCode, body.Length > 300 ? body[..300] : body);
                    throw BusinessException.AiServiceUnavailable("Dịch vụ AI gặp lỗi cấu hình hoặc từ chối yêu cầu.");
                }

                return ExtractCandidateResponse(body);
            }
        }

        throw BusinessException.AiServiceUnavailable();
    }

    private static string BuildRequestPayload(
        string systemInstruction,
        string userPrompt,
        double temperature,
        int maxOutputTokens,
        string? responseMimeType,
        string? responseSchemaJson)
    {
        var generationConfig = new JsonObject
        {
            ["temperature"] = temperature,
            ["maxOutputTokens"] = maxOutputTokens
        };

        if (!string.IsNullOrWhiteSpace(responseMimeType))
        {
            generationConfig["responseMimeType"] = responseMimeType;
        }

        if (!string.IsNullOrWhiteSpace(responseSchemaJson))
        {
            generationConfig["responseSchema"] = JsonNode.Parse(responseSchemaJson);
        }

        var root = new JsonObject
        {
            ["systemInstruction"] = new JsonObject
            {
                ["parts"] = new JsonArray
                {
                    new JsonObject { ["text"] = systemInstruction }
                }
            },
            ["contents"] = new JsonArray
            {
                new JsonObject
                {
                    ["role"] = "user",
                    ["parts"] = new JsonArray
                    {
                        new JsonObject { ["text"] = userPrompt }
                    }
                }
            },
            ["generationConfig"] = generationConfig
        };

        return root.ToJsonString();
    }

    private static GeminiRawResponse ExtractCandidateResponse(string responseBody)
    {
        using var doc = JsonDocument.Parse(responseBody);
        var root = doc.RootElement;

        var promptTokens = 0;
        var outputTokens = 0;
        if (root.TryGetProperty("usageMetadata", out var usage))
        {
            if (usage.TryGetProperty("promptTokenCount", out var pt) && pt.TryGetInt32(out var pVal))
            {
                promptTokens = pVal;
            }
            if (usage.TryGetProperty("candidatesTokenCount", out var ot) && ot.TryGetInt32(out var oVal))
            {
                outputTokens = oVal;
            }
        }

        if (!root.TryGetProperty("candidates", out var candidates) ||
            candidates.ValueKind != JsonValueKind.Array ||
            candidates.GetArrayLength() == 0)
        {
            throw BusinessException.AiInvalidResponse("Gemini không trả về nội dung ứng viên hợp lệ.");
        }

        var firstCandidate = candidates[0];
        if (!firstCandidate.TryGetProperty("content", out var content) ||
            !content.TryGetProperty("parts", out var parts) ||
            parts.ValueKind != JsonValueKind.Array ||
            parts.GetArrayLength() == 0)
        {
            throw BusinessException.AiInvalidResponse("Phản hồi Gemini thiếu phần nội dung văn bản.");
        }

        var sb = new StringBuilder();
        foreach (var part in parts.EnumerateArray())
        {
            if (part.TryGetProperty("thought", out var thoughtProp) && thoughtProp.ValueKind == JsonValueKind.True)
            {
                continue;
            }
            if (part.TryGetProperty("text", out var textProp) && textProp.ValueKind == JsonValueKind.String)
            {
                sb.Append(textProp.GetString());
            }
        }

        var text = sb.ToString().Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            throw BusinessException.AiInvalidResponse("Gemini trả về chuỗi nội dung rỗng.");
        }

        return new GeminiRawResponse(text, promptTokens, outputTokens);
    }

    private static string StripCodeFences(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNewLine = trimmed.IndexOf('\n');
            if (firstNewLine >= 0)
            {
                trimmed = trimmed[(firstNewLine + 1)..];
            }
            if (trimmed.EndsWith("```", StringComparison.Ordinal))
            {
                trimmed = trimmed[..^3];
            }
        }
        return trimmed.Trim();
    }

    private sealed record GeminiRawResponse(string Text, int PromptTokens, int OutputTokens);
}
