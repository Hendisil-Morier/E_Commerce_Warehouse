namespace ECommerceWarehouse.Application.DTOs.AI;

public sealed class RelatedProductItemDto
{
    public long ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public long ShopId { get; set; }
    public string ShopName { get; set; } = string.Empty;
    public long CategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public string? PrimaryImageUrl { get; set; }
    public decimal? MinPrice { get; set; }
    public decimal? MaxPrice { get; set; }
    public bool InStock { get; set; }
    public int TotalAvailableQuantity { get; set; }
    public string MatchReason { get; set; } = string.Empty;
    public double Score { get; set; }
}
