using ECommerceWarehouse.Domain.Entities.Customer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECommerceWarehouse.Infrastructure.Data.Configurations;

public class UserBehaviorEventConfiguration : IEntityTypeConfiguration<UserBehaviorEvent>
{
    public void Configure(EntityTypeBuilder<UserBehaviorEvent> builder)
    {
        builder.ToTable("UserBehaviorEvents");
        builder.HasKey(x => x.EventId);

        builder.Property(x => x.SessionId)
            .IsRequired()
            .HasMaxLength(64);

        builder.Property(x => x.EventType)
            .IsRequired()
            .HasMaxLength(40);

        builder.Property(x => x.SearchQuery)
            .HasMaxLength(200);

        builder.Property(x => x.RecommendationSource)
            .HasMaxLength(50);

        builder.Property(x => x.MetadataJson)
            .HasMaxLength(500);

        builder.Property(x => x.CreatedAt)
            .HasColumnType("datetime(3)")
            .IsRequired();

        builder.HasOne(x => x.User)
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(x => x.Product)
            .WithMany()
            .HasForeignKey(x => x.ProductId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(x => x.Category)
            .WithMany()
            .HasForeignKey(x => x.CategoryId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(x => new { x.UserId, x.CreatedAt })
            .HasDatabaseName("IX_UserBehaviorEvents_User_CreatedAt");

        builder.HasIndex(x => new { x.SessionId, x.CreatedAt })
            .HasDatabaseName("IX_UserBehaviorEvents_Session_CreatedAt");

        builder.HasIndex(x => new { x.EventType, x.CreatedAt })
            .HasDatabaseName("IX_UserBehaviorEvents_Type_CreatedAt");

        builder.HasIndex(x => new { x.ProductId, x.CreatedAt })
            .HasDatabaseName("IX_UserBehaviorEvents_Product_CreatedAt");
    }
}
