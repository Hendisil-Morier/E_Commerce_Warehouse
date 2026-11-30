using System.Reflection;
using System.Text.RegularExpressions;
using ECommerceWarehouse.WebAPI.Controllers;
using ECommerceWarehouse.WebAPI.Controllers.Warehouse;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace ECommerceWarehouse.UnitTests.Services;

/// <summary>
/// Kiểm thử đơn vị cho Nhóm L2:
/// - BUG-L04: HealthController hỗ trợ cả api/health và api/v1/health kèm ProducesResponseType(200);
///            StockCountsController và StockTransfersController khai báo đầy đủ 401/403 ProducesResponseType.
/// - BUG-L08: Đồng bộ comment số bảng (42 bảng) trong 02_CreateTables.sql và chú thích seed user trong 06_SeedData.sql.
/// </summary>
public class LowSeverityGroup2UnitTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "database", "scripts")) &&
                Directory.Exists(Path.Combine(dir.FullName, "backend")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new InvalidOperationException("Không tìm thấy thư mục gốc repository.");
    }

    // ==================== BUG-L04 ====================

    [Fact]
    public void HealthController_ExposesBothLegacyAndV1Routes_WithProducesResponseType200()
    {
        var routeTemplates = typeof(HealthController)
            .GetCustomAttributes<RouteAttribute>()
            .Select(r => r.Template)
            .ToList();

        Assert.Contains("api/health", routeTemplates);
        Assert.Contains("api/v1/health", routeTemplates);

        var method = typeof(HealthController).GetMethod(nameof(HealthController.GetHealth));
        Assert.NotNull(method);

        var responseTypes = method!.GetCustomAttributes<ProducesResponseTypeAttribute>().ToList();
        Assert.Contains(responseTypes, a => a.StatusCode == StatusCodes.Status200OK);
    }

    [Theory]
    [InlineData(typeof(StockCountsController))]
    [InlineData(typeof(StockTransfersController))]
    public void WarehouseDocumentControllers_Declare401And403ProducesResponseTypes(Type controllerType)
    {
        var classAttrs = controllerType.GetCustomAttributes<ProducesResponseTypeAttribute>().ToList();
        Assert.Contains(classAttrs, a => a.StatusCode == StatusCodes.Status401Unauthorized);
        Assert.Contains(classAttrs, a => a.StatusCode == StatusCodes.Status403Forbidden);
    }

    // ==================== BUG-L08 ====================

    [Fact]
    public void SqlSchemaAndSeedHeaders_MatchActualTableCountAndSeedContent()
    {
        var root = FindRepoRoot();

        var createTablesSql = File.ReadAllText(Path.Combine(root, "database", "scripts", "02_CreateTables.sql"));
        var actualTableCount = Regex.Matches(createTablesSql, @"^\s*CREATE TABLE\s+", RegexOptions.Multiline | RegexOptions.IgnoreCase).Count;
        Assert.Equal(42, actualTableCount);
        Assert.Contains($"{actualTableCount} bảng", createTablesSql);

        var seedSql = File.ReadAllText(Path.Combine(root, "database", "scripts", "06_SeedData.sql"));
        Assert.DoesNotContain("KHÔNG seed tài khoản người dùng ở đây", seedSql);
    }
}
