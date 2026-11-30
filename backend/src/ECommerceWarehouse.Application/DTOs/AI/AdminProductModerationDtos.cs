namespace ECommerceWarehouse.Application.DTOs.AI;

public sealed class AdminProductModerationRequestDto
{
    /// <summary>
    /// Nếu true sẽ luôn chạy thêm Tầng 2 (Gemini Semantic Check) ngay cả khi Tầng 1 đã phát hiện lỗi Critical.
    /// </summary>
    public bool ForceAiCheck { get; set; }
}

public sealed class ModerationFindingDto
{
    public string Code { get; set; } = string.Empty;
    /// <summary>
    /// Info | Warning | Critical
    /// </summary>
    public string Severity { get; set; } = "Info";
    /// <summary>
    /// Rule | AI
    /// </summary>
    public string Detector { get; set; } = "Rule";
    public string Message { get; set; } = string.Empty;
    public string? Evidence { get; set; }
}

public sealed class ProductModerationAiResultDto
{
    public long ProductId { get; set; }
    public DateTime EvaluatedUpdatedAt { get; set; }
    /// <summary>
    /// RuleOnly | HybridRuleAndAi
    /// </summary>
    public string Source { get; set; } = "RuleOnly";
    /// <summary>
    /// Low | Medium | High
    /// </summary>
    public string RiskLevel { get; set; } = "Low";
    public int RiskScore { get; set; }
    /// <summary>
    /// Approve | ManualReview | Reject
    /// </summary>
    public string RecommendedAction { get; set; } = "Approve";
    public string Summary { get; set; } = string.Empty;
    public List<ModerationFindingDto> Findings { get; set; } = new();
    public string? SuggestedRejectReason { get; set; }
    public bool FromCache { get; set; }
}
