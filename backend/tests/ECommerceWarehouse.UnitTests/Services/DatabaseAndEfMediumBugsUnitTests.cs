using System.Reflection;
using ECommerceWarehouse.Domain.Entities.Identity;
using ECommerceWarehouse.Domain.Entities.Review;
using ECommerceWarehouse.Domain.Entities.Seller;
using ECommerceWarehouse.Infrastructure.Data;
using ECommerceWarehouse.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;

namespace ECommerceWarehouse.UnitTests.Services;

/// <summary>
/// Kiểm thử đơn vị cho Nhóm M4:
/// - BUG-M09: ProductRepository.TryBuildFullTextBooleanQuery tận dụng FULLTEXT index an toàn cho tiếng Việt.
/// - BUG-M10: Đồng bộ EF Core Model với SQL DDL (FK_TrackingEvents_CreatedBy, DeleteBehavior.Restrict, datetime(3) trên SellerSettlements).
/// </summary>
public class DatabaseAndEfMediumBugsUnitTests
{
    private static ApplicationDbContext CreateModelOnlyDbContext()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseMySql(
                "Server=localhost;Database=ECommerceWarehouse;User=root;Password=dummy;",
                new MySqlServerVersion(new Version(8, 0, 16)))
            .Options;
        return new ApplicationDbContext(options);
    }

    // ==================== BUG-M09 ====================

    [Theory]
    [InlineData("bàn phím", "+bàn* +phím*")]
    [InlineData("  Keychron Q1Pro  ", "+Keychron* +Q1Pro*")]
    [InlineData("tai+nghe (bluetooth) -fake*", "+tai* +nghe* +bluetooth* +fake*")]
    public void ProductRepository_TryBuildFullTextBooleanQuery_BuildsSafeBooleanQueryForLongTokens(
        string input,
        string expected)
    {
        var method = typeof(ProductRepository).GetMethod(
            "TryBuildFullTextBooleanQuery",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.NotNull(method);

        var actual = (string?)method!.Invoke(null, [input]);
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("áo")]
    [InlineData("ốp lưng")]
    [InlineData("+++ ---")]
    public void ProductRepository_TryBuildFullTextBooleanQuery_ReturnsNullForShortOrEmptyTokens(string input)
    {
        var method = typeof(ProductRepository).GetMethod(
            "TryBuildFullTextBooleanQuery",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.NotNull(method);

        var actual = (string?)method!.Invoke(null, [input]);
        Assert.Null(actual);
    }

    // ==================== BUG-M10 ====================

    [Fact]
    public void EfCoreModel_MatchesSqlSchema_ForTrackingEventsAndSellerSettlements()
    {
        using var context = CreateModelOnlyDbContext();
        var model = context.Model;

        // 1. ShipmentTrackingEvents: FK_TrackingEvents_CreatedBy tồn tại và cả 2 FK đều Restrict
        var trackingEntity = model.FindEntityType(typeof(ShipmentTrackingEvent));
        Assert.NotNull(trackingEntity);

        var shipmentFk = trackingEntity!.GetForeignKeys()
            .SingleOrDefault(fk => fk.Properties.Any(p => p.Name == nameof(ShipmentTrackingEvent.ShipmentId)));
        Assert.NotNull(shipmentFk);
        Assert.Equal(DeleteBehavior.Restrict, shipmentFk!.DeleteBehavior);

        var createdByFk = trackingEntity.GetForeignKeys()
            .SingleOrDefault(fk => fk.Properties.Any(p => p.Name == nameof(ShipmentTrackingEvent.CreatedByUserId)));
        Assert.NotNull(createdByFk);
        Assert.Equal(typeof(User), createdByFk!.PrincipalEntityType.ClrType);
        Assert.Equal(DeleteBehavior.Restrict, createdByFk.DeleteBehavior);

        // 2. SellerSettlements: đủ 5 cột datetime(3)
        var settlementEntity = model.FindEntityType(typeof(SellerSettlement));
        Assert.NotNull(settlementEntity);

        foreach (var propName in new[]
        {
            nameof(SellerSettlement.PeriodStart),
            nameof(SellerSettlement.PeriodEnd),
            nameof(SellerSettlement.ApprovedAt),
            nameof(SellerSettlement.PaidAt),
            nameof(SellerSettlement.CreatedAt)
        })
        {
            var prop = settlementEntity!.FindProperty(propName);
            Assert.NotNull(prop);
            Assert.Equal("datetime(3)", prop!.GetColumnType());
        }

        // 3. SellerSettlementItems: FK_SellerSettlementItems_Settlements là Restrict
        var settlementItemEntity = model.FindEntityType(typeof(SellerSettlementItem));
        Assert.NotNull(settlementItemEntity);

        var settlementFk = settlementItemEntity!.GetForeignKeys()
            .SingleOrDefault(fk => fk.Properties.Any(p => p.Name == nameof(SellerSettlementItem.SettlementId)));
        Assert.NotNull(settlementFk);
        Assert.Equal(DeleteBehavior.Restrict, settlementFk!.DeleteBehavior);
    }
}
