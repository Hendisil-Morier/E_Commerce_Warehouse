namespace ECommerceWarehouse.Domain.Entities.Review;

public class ShippingRate
{
    public int ShippingRateId { get; set; }
    public string ZoneType { get; set; } = null!; // IntraProvince, IntraRegion, InterRegion
    public string ZoneName { get; set; } = null!;
    public decimal BaseFee { get; set; }
    public int BaseWeightGrams { get; set; } = 1000;
    public decimal ExtraFeePerKg { get; set; } = 5000m;
    public decimal? FreeShipThreshold { get; set; }
    public int EstimatedDaysMin { get; set; } = 1;
    public int EstimatedDaysMax { get; set; } = 3;
    public bool IsActive { get; set; } = true;
    public DateTime? UpdatedAt { get; set; }
}
