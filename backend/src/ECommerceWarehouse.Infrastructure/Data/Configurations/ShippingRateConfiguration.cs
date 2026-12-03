using ECommerceWarehouse.Domain.Entities.Review;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECommerceWarehouse.Infrastructure.Data.Configurations;

public class ShippingRateConfiguration : IEntityTypeConfiguration<ShippingRate>
{
    public void Configure(EntityTypeBuilder<ShippingRate> builder)
    {
        builder.ToTable("ShippingRates");
        builder.HasKey(x => x.ShippingRateId);
        builder.Property(x => x.ZoneType).HasMaxLength(30).IsRequired();
        builder.HasIndex(x => x.ZoneType).IsUnique();
        builder.Property(x => x.ZoneName).HasMaxLength(100).IsRequired();
        builder.Property(x => x.BaseFee).HasPrecision(18, 2);
        builder.Property(x => x.ExtraFeePerKg).HasPrecision(18, 2);
        builder.Property(x => x.FreeShipThreshold).HasPrecision(18, 2);
        builder.Property(x => x.UpdatedAt).HasColumnType("datetime(3)");
    }
}
