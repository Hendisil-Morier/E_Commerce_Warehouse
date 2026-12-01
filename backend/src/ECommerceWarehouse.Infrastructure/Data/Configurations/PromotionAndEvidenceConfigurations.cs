using ECommerceWarehouse.Domain.Entities.Promotion;
using ECommerceWarehouse.Domain.Entities.Review;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECommerceWarehouse.Infrastructure.Data.Configurations;

public class VoucherConfiguration : IEntityTypeConfiguration<Voucher>
{
    public void Configure(EntityTypeBuilder<Voucher> builder)
    {
        builder.ToTable("Vouchers");
        builder.HasKey(x => x.VoucherId);
        builder.Property(x => x.Code).HasMaxLength(40).IsRequired();
        builder.HasIndex(x => x.Code).IsUnique();
        builder.Property(x => x.Title).HasMaxLength(200).IsRequired();
        builder.Property(x => x.Scope).HasMaxLength(20).HasDefaultValue("Platform");
        builder.Property(x => x.DiscountType).HasMaxLength(20).HasDefaultValue("FixedAmount");
        builder.Property(x => x.DiscountValue).HasPrecision(18, 2);
        builder.Property(x => x.MaxDiscountAmount).HasPrecision(18, 2);
        builder.Property(x => x.MinOrderAmount).HasPrecision(18, 2);
        builder.Property(x => x.StartTime).HasColumnType("datetime(3)");
        builder.Property(x => x.EndTime).HasColumnType("datetime(3)");
        builder.Property(x => x.CreatedAt).HasColumnType("datetime(3)");
        builder.Property(x => x.RowVersion).HasColumnType("timestamp(6)").IsRowVersion().ValueGeneratedOnAddOrUpdate();

        builder.HasOne(x => x.Shop).WithMany().HasForeignKey(x => x.ShopId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.CreatedByUser).WithMany().HasForeignKey(x => x.CreatedBy).OnDelete(DeleteBehavior.Restrict);
    }
}

public class VoucherUsageConfiguration : IEntityTypeConfiguration<VoucherUsage>
{
    public void Configure(EntityTypeBuilder<VoucherUsage> builder)
    {
        builder.ToTable("VoucherUsages");
        builder.HasKey(x => x.VoucherUsageId);
        builder.Property(x => x.DiscountAmount).HasPrecision(18, 2);
        builder.Property(x => x.UsedAt).HasColumnType("datetime(3)");

        builder.HasOne(x => x.Voucher).WithMany(v => v.Usages).HasForeignKey(x => x.VoucherId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.Order).WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.SellerOrder).WithMany().HasForeignKey(x => x.SellerOrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class FlashSaleConfiguration : IEntityTypeConfiguration<FlashSale>
{
    public void Configure(EntityTypeBuilder<FlashSale> builder)
    {
        builder.ToTable("FlashSales");
        builder.HasKey(x => x.FlashSaleId);
        builder.Property(x => x.Title).HasMaxLength(200).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(1000);
        builder.Property(x => x.StartTime).HasColumnType("datetime(3)");
        builder.Property(x => x.EndTime).HasColumnType("datetime(3)");
        builder.Property(x => x.CreatedAt).HasColumnType("datetime(3)");

        builder.HasOne(x => x.CreatedByUser).WithMany().HasForeignKey(x => x.CreatedBy).OnDelete(DeleteBehavior.Restrict);
    }
}

public class FlashSaleItemConfiguration : IEntityTypeConfiguration<FlashSaleItem>
{
    public void Configure(EntityTypeBuilder<FlashSaleItem> builder)
    {
        builder.ToTable("FlashSaleItems");
        builder.HasKey(x => x.FlashSaleItemId);
        builder.HasIndex(x => new { x.FlashSaleId, x.VariantId }).IsUnique();
        builder.Property(x => x.SalePrice).HasPrecision(18, 2);
        builder.Property(x => x.RowVersion).HasColumnType("timestamp(6)").IsRowVersion().ValueGeneratedOnAddOrUpdate();

        builder.HasOne(x => x.FlashSale).WithMany(f => f.Items).HasForeignKey(x => x.FlashSaleId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(x => x.Variant).WithMany().HasForeignKey(x => x.VariantId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class ReviewImageConfiguration : IEntityTypeConfiguration<ReviewImage>
{
    public void Configure(EntityTypeBuilder<ReviewImage> builder)
    {
        builder.ToTable("ReviewImages");
        builder.HasKey(x => x.ReviewImageId);
        builder.Property(x => x.ImageUrl).HasMaxLength(1000).IsRequired();
        builder.HasOne(x => x.Review).WithMany(r => r.Images).HasForeignKey(x => x.ReviewId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class ReturnRequestImageConfiguration : IEntityTypeConfiguration<ReturnRequestImage>
{
    public void Configure(EntityTypeBuilder<ReturnRequestImage> builder)
    {
        builder.ToTable("ReturnRequestImages");
        builder.HasKey(x => x.ReturnImageId);
        builder.Property(x => x.ImageUrl).HasMaxLength(1000).IsRequired();
        builder.HasOne(x => x.ReturnRequest).WithMany(r => r.Images).HasForeignKey(x => x.ReturnRequestId).OnDelete(DeleteBehavior.Cascade);
    }
}
