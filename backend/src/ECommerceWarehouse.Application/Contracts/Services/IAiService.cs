namespace ECommerceWarehouse.Application.Contracts.Services;

/// <summary>
/// Cổng gọi dịch vụ AI tạo sinh (LLM) trừu tượng cho tầng Application.
/// Cài đặt cụ thể (Gemini Free Tier + Rate Limit + Cache) nằm tại tầng Infrastructure.
/// </summary>
public interface IAiService
{
    bool IsConfigured { get; }

    Task<AiStructuredResult<T>> GenerateStructuredAsync<T>(
        AiStructuredRequest request,
        CancellationToken cancellationToken = default) where T : class;

    Task<AiTextResult> GenerateTextAsync(
        AiTextRequest request,
        CancellationToken cancellationToken = default);
}

public sealed record AiStructuredRequest
{
    public required string Feature { get; init; }
    public required string SystemInstruction { get; init; }
    public required string UserPrompt { get; init; }
    /// <summary>
    /// Lược đồ JSON theo đặc tả OpenAPI/Gemini responseSchema để ép model trả về JSON hợp lệ.
    /// </summary>
    public required string ResponseSchemaJson { get; init; }
    public double Temperature { get; init; } = 0.2;
    public int MaxOutputTokens { get; init; } = 1024;
    public string? CacheKey { get; init; }
    public TimeSpan? CacheTtl { get; init; }
    public bool BypassCache { get; init; }
}

public sealed record AiTextRequest
{
    public required string Feature { get; init; }
    public required string SystemInstruction { get; init; }
    public required string UserPrompt { get; init; }
    public double Temperature { get; init; } = 0.4;
    public int MaxOutputTokens { get; init; } = 1024;
    public string? CacheKey { get; init; }
    public TimeSpan? CacheTtl { get; init; }
    public bool BypassCache { get; init; }
}

public sealed record AiStructuredResult<T>(
    T Data,
    bool FromCache,
    int PromptTokens,
    int OutputTokens,
    long LatencyMs) where T : class;

public sealed record AiTextResult(
    string Text,
    bool FromCache,
    int PromptTokens,
    int OutputTokens,
    long LatencyMs);
