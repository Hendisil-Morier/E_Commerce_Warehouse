namespace ECommerceWarehouse.Infrastructure.Services.AI;

/// <summary>
/// Cấu hình kết nối Google Gemini API (Free Tier) và ngưỡng bảo vệ hạn mức toàn cục.
/// </summary>
public sealed class GeminiOptions
{
    public const string SectionName = "Gemini";

    public bool Enabled { get; set; } = true;
    public string ApiKey { get; set; } = string.Empty;
    public string Model { get; set; } = "gemini-flash-lite-latest";
    public string FallbackModel { get; set; } = "gemini-flash-latest";
    public string BaseUrl { get; set; } = "https://generativelanguage.googleapis.com/v1beta";
    public int TimeoutSeconds { get; set; } = 20;
    public int MaxConcurrentRequests { get; set; } = 2;
    public int MaxRequestsPerMinuteGlobal { get; set; } = 12;
    public int MaxRequestsPerDayGlobal { get; set; } = 1000;

    public bool HasApiKey => !string.IsNullOrWhiteSpace(ApiKey);
    public string NormalizedBaseUrl => BaseUrl.TrimEnd('/');

    public string ResolveGenerateContentEndpoint(string? modelOverride = null)
    {
        var modelName = string.IsNullOrWhiteSpace(modelOverride) ? Model : modelOverride.Trim();
        return $"{NormalizedBaseUrl}/models/{modelName}:generateContent";
    }
}
