using System.Text.RegularExpressions;

namespace ECommerceWarehouse.Application.Services.AI;

/// <summary>
/// Ánh xạ động LocationCode (theo chuẩn seed &lt;Zone&gt;-&lt;Aisle&gt;-&lt;Slot&gt;, VD: A-01-01, C-01-01, F-01-01)
/// sang tọa độ lưới kho 2D (X = chỉ số dãy kệ, Y = vị trí ô dọc lối đi) mà không cần thay đổi schema DB.
/// </summary>
public static partial class LocationCoordinateMapper
{
    public sealed record MappedCoordinate(int X, int Y, bool IsUnmapped);

    [GeneratedRegex(@"^([A-Z]+)-(\d+)-(\d+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex StandardLocationCodeRegex();

    public static IReadOnlyDictionary<long, MappedCoordinate> MapLocations(
        IEnumerable<(long LocationId, string LocationCode)> locations)
    {
        var distinct = locations
            .GroupBy(x => x.LocationId)
            .Select(g => g.First())
            .ToList();

        var parsed = new List<(long LocationId, string Zone, int Aisle, int Slot)>();
        var unmapped = new List<(long LocationId, string Code)>();

        foreach (var (locationId, code) in distinct)
        {
            var match = StandardLocationCodeRegex().Match((code ?? string.Empty).Trim());
            if (match.Success &&
                int.TryParse(match.Groups[2].Value, out var aisle) &&
                int.TryParse(match.Groups[3].Value, out var slot))
            {
                parsed.Add((locationId, match.Groups[1].Value.ToUpperInvariant(), Math.Max(1, aisle), Math.Max(1, slot)));
            }
            else
            {
                unmapped.Add((locationId, code ?? string.Empty));
            }
        }

        // Gán chỉ số cột X tuần tự (1..M) cho từng cặp (Zone, Aisle) theo thứ tự tự nhiên
        var aisleGroups = parsed
            .Select(p => (p.Zone, p.Aisle))
            .Distinct()
            .OrderBy(k => k.Zone, StringComparer.Ordinal)
            .ThenBy(k => k.Aisle)
            .Select((key, idx) => (Key: key, ColX: idx + 1))
            .ToDictionary(x => x.Key, x => x.ColX);

        var result = new Dictionary<long, MappedCoordinate>(distinct.Count);

        foreach (var item in parsed)
        {
            var colX = aisleGroups[(item.Zone, item.Aisle)];
            result[item.LocationId] = new MappedCoordinate(colX, item.Slot, IsUnmapped: false);
        }

        // Các mã kệ không theo chuẩn (VD: INBOUND-01) đặt vào cột dự phòng ngoài cùng bên phải
        var fallbackCol = aisleGroups.Count + 1;
        var fallbackRow = 1;
        foreach (var item in unmapped.OrderBy(u => u.Code, StringComparer.OrdinalIgnoreCase))
        {
            result[item.LocationId] = new MappedCoordinate(fallbackCol, fallbackRow++, IsUnmapped: true);
        }

        return result;
    }
}
