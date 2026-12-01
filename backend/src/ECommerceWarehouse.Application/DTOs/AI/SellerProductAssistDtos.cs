namespace ECommerceWarehouse.Application.DTOs.AI;

public sealed class SellerProductAssistRequestDto
{
    public long ShopId { get; set; }
    public long CategoryId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? Keywords { get; set; }
    public decimal? ReferencePrice { get; set; }
    /// <summary>
    /// Giọng văn: Professional | Friendly | Concise
    /// </summary>
    public string Tone { get; set; } = "Professional";
    public List<string>? ExistingVariantNames { get; set; }
    public bool ForceRegenerate { get; set; }
}

public sealed class SellerProductAssistResponseDto
{
    public string Description { get; set; } = string.Empty;
    public List<string> Highlights { get; set; } = new();
    public List<SuggestedVariantDto> SuggestedVariants { get; set; } = new();
    public bool FromCache { get; set; }
}

public sealed class SuggestedVariantDto
{
    public string VariantName { get; set; } = string.Empty;
    public string SuggestedSku { get; set; } = string.Empty;
    public decimal? SuggestedPrice { get; set; }
    public int? EstimatedWeightGrams { get; set; }
    public bool IsSkuConflict { get; set; }
}
