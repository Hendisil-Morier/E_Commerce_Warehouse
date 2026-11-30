namespace ECommerceWarehouse.Domain.Entities.Review;

public class ReviewImage
{
    public long ReviewImageId { get; set; }
    public long ReviewId { get; set; }
    public string ImageUrl { get; set; } = null!;
    public int DisplayOrder { get; set; }

    public Review Review { get; set; } = null!;
}

public class ReturnRequestImage
{
    public long ReturnImageId { get; set; }
    public long ReturnRequestId { get; set; }
    public string ImageUrl { get; set; } = null!;
    public int DisplayOrder { get; set; }

    public ReturnRequest ReturnRequest { get; set; } = null!;
}
