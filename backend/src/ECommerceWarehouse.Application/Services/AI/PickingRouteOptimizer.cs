using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.DTOs.AI;

namespace ECommerceWarehouse.Application.Services.AI;

/// <summary>
/// Thuật toán tối ưu lộ trình soạn hàng 2D (0-token):
/// - Khoảng cách Lối đi Kho (Aisle-Aware Manhattan Distance: vòng đầu dãy y=0 hoặc cuối dãy y=L ngắn hơn).
/// - Nearest Neighbor từ trạm PACK (0,0) + 2-Opt Local Search gỡ chéo đường.
/// - Sinh chuỗi waypoints dọc lối đi để FE vẽ bản đồ SVG không cắt xuyên kệ.
/// </summary>
public static class PickingRouteOptimizer
{
    private const double AisleSpacing = 2.0;

    public static PickingRoute2DDto Optimize(IssuePickingSourceProjection source)
    {
        var startPoint = new GridPoint2DDto(0, 0);

        if (source.Lines.Count == 0)
        {
            return new PickingRoute2DDto
            {
                IssueId = source.IssueId,
                WarehouseId = source.WarehouseId,
                GridCols = 1,
                GridRows = 1,
                StartPoint = startPoint,
                OriginalDistance = 0,
                OptimizedDistance = 0,
                SavedDistance = 0,
                SavedPercent = 0,
                Stops = new(),
                PathWaypoints = [startPoint]
            };
        }

        var coords = LocationCoordinateMapper.MapLocations(
            source.Lines.Select(l => (l.LocationId, l.LocationCode)));

        // Gom nhóm các dòng cùng LocationId thành 1 điểm dừng (giữ thứ tự xuất hiện ban đầu làm baseline)
        var rawStops = source.Lines
            .GroupBy(l => l.LocationId)
            .Select(g =>
            {
                var first = g.First();
                var coord = coords[first.LocationId];
                return new StopNode(
                    LocationId: first.LocationId,
                    LocationCode: first.LocationCode,
                    StorageType: first.StorageType,
                    X: coord.X,
                    Y: coord.Y,
                    IsUnmapped: coord.IsUnmapped,
                    Items: g.Select(line => new PickingStopItemDto
                    {
                        IssueDetailId = line.IssueDetailId,
                        VariantId = line.VariantId,
                        Sku = line.Sku,
                        Barcode = line.Barcode,
                        ProductName = line.ProductName,
                        Quantity = line.Quantity,
                        PickedQuantity = line.PickedQuantity
                    }).ToList());
            })
            .ToList();

        var maxCol = Math.Max(1, rawStops.Max(s => s.X));
        var maxRow = Math.Max(1, rawStops.Max(s => s.Y));
        var backCrossY = maxRow + 1;

        var originalDist = ComputeTourDistance(rawStops, backCrossY);
        var optimizedOrder = rawStops.Count <= 1
            ? rawStops
            : ImproveWithTwoOpt(BuildNearestNeighborTour(rawStops, backCrossY), backCrossY);

        var optimizedDist = ComputeTourDistance(optimizedOrder, backCrossY);

        // Nếu thứ tự gốc vô tình đã tốt hơn hoặc bằng, giữ nguyên để không bao giờ xấu đi
        if (optimizedDist > originalDist + 1e-6)
        {
            optimizedOrder = rawStops;
            optimizedDist = originalDist;
        }

        var savedDist = Math.Max(0, originalDist - optimizedDist);
        var savedPct = originalDist > 0 ? Math.Round(savedDist / originalDist * 100.0, 1) : 0.0;

        var orderedStops = optimizedOrder
            .Select((node, idx) => new PickingRouteStopDto
            {
                StepOrder = idx + 1,
                LocationId = node.LocationId,
                LocationCode = node.LocationCode,
                StorageType = node.StorageType,
                X = node.X,
                Y = node.Y,
                IsUnmapped = node.IsUnmapped,
                Items = node.Items
            })
            .ToList();

        var waypoints = BuildAisleWaypoints(optimizedOrder, backCrossY);

        return new PickingRoute2DDto
        {
            IssueId = source.IssueId,
            WarehouseId = source.WarehouseId,
            GridCols = maxCol,
            GridRows = maxRow,
            StartPoint = startPoint,
            OriginalDistance = Math.Round(originalDist, 1),
            OptimizedDistance = Math.Round(optimizedDist, 1),
            SavedDistance = Math.Round(savedDist, 1),
            SavedPercent = savedPct,
            Stops = orderedStops,
            PathWaypoints = waypoints
        };
    }

    /// <summary>
    /// Khoảng cách thực tế trong kho có dãy kệ chắn ngang (Aisle-Aware Manhattan Distance).
    /// </summary>
    public static double DistanceBetween(int x1, int y1, int x2, int y2, int backCrossY)
    {
        if (x1 == x2)
        {
            return Math.Abs(y1 - y2);
        }

        var horizontal = Math.Abs(x1 - x2) * AisleSpacing;

        // Nếu 1 trong 2 điểm là điểm xuất phát PACK (0,0) nằm ở đường ngang trước (y=0)
        if (y1 == 0 || y2 == 0)
        {
            return horizontal + Math.Abs(y1 - y2);
        }

        var viaFront = y1 + y2;
        var viaBack = (backCrossY - y1) + (backCrossY - y2);
        return horizontal + Math.Min(viaFront, viaBack);
    }

    private static double ComputeTourDistance(IReadOnlyList<StopNode> tour, int backCrossY)
    {
        if (tour.Count == 0) return 0;

        var total = DistanceBetween(0, 0, tour[0].X, tour[0].Y, backCrossY);
        for (var i = 0; i < tour.Count - 1; i++)
        {
            total += DistanceBetween(tour[i].X, tour[i].Y, tour[i + 1].X, tour[i + 1].Y, backCrossY);
        }
        total += DistanceBetween(tour[^1].X, tour[^1].Y, 0, 0, backCrossY);
        return total;
    }

    private static List<StopNode> BuildNearestNeighborTour(IReadOnlyList<StopNode> stops, int backCrossY)
    {
        var remaining = new List<StopNode>(stops);
        var tour = new List<StopNode>(stops.Count);

        var curX = 0;
        var curY = 0;

        while (remaining.Count > 0)
        {
            var bestIdx = 0;
            var bestDist = double.MaxValue;

            for (var i = 0; i < remaining.Count; i++)
            {
                var d = DistanceBetween(curX, curY, remaining[i].X, remaining[i].Y, backCrossY);
                if (d < bestDist - 1e-6 ||
                    (Math.Abs(d - bestDist) <= 1e-6 &&
                     string.CompareOrdinal(remaining[i].LocationCode, remaining[bestIdx].LocationCode) < 0))
                {
                    bestDist = d;
                    bestIdx = i;
                }
            }

            var chosen = remaining[bestIdx];
            tour.Add(chosen);
            curX = chosen.X;
            curY = chosen.Y;
            remaining.RemoveAt(bestIdx);
        }

        return tour;
    }

    private static List<StopNode> ImproveWithTwoOpt(List<StopNode> tour, int backCrossY)
    {
        if (tour.Count < 3) return tour;

        var best = new List<StopNode>(tour);
        var bestDist = ComputeTourDistance(best, backCrossY);
        var improved = true;
        var maxIterations = 50;

        while (improved && maxIterations-- > 0)
        {
            improved = false;
            for (var i = 0; i < best.Count - 1; i++)
            {
                for (var j = i + 1; j < best.Count; j++)
                {
                    var candidate = new List<StopNode>(best);
                    candidate.Reverse(i, j - i + 1);
                    var candDist = ComputeTourDistance(candidate, backCrossY);
                    if (candDist + 1e-6 < bestDist)
                    {
                        best = candidate;
                        bestDist = candDist;
                        improved = true;
                    }
                }
            }
        }

        return best;
    }

    private static List<GridPoint2DDto> BuildAisleWaypoints(IReadOnlyList<StopNode> tour, int backCrossY)
    {
        var points = new List<GridPoint2DDto> { new(0, 0) };

        static void AppendLeg(List<GridPoint2DDto> list, int x1, int y1, int x2, int y2, int backY)
        {
            if (x1 == x2)
            {
                AddIfChanged(list, x2, y2);
                return;
            }

            if (y1 == 0)
            {
                AddIfChanged(list, x2, 0);
                AddIfChanged(list, x2, y2);
                return;
            }

            if (y2 == 0)
            {
                AddIfChanged(list, x1, 0);
                AddIfChanged(list, x2, 0);
                return;
            }

            var viaFront = y1 + y2;
            var viaBack = (backY - y1) + (backY - y2);
            var crossY = viaFront <= viaBack ? 0 : backY;

            AddIfChanged(list, x1, crossY);
            AddIfChanged(list, x2, crossY);
            AddIfChanged(list, x2, y2);
        }

        var prevX = 0;
        var prevY = 0;
        foreach (var stop in tour)
        {
            AppendLeg(points, prevX, prevY, stop.X, stop.Y, backCrossY);
            prevX = stop.X;
            prevY = stop.Y;
        }

        AppendLeg(points, prevX, prevY, 0, 0, backCrossY);
        return points;
    }

    private static void AddIfChanged(List<GridPoint2DDto> list, int x, int y)
    {
        var last = list[^1];
        if (last.X != x || last.Y != y)
        {
            list.Add(new GridPoint2DDto(x, y));
        }
    }

    private sealed record StopNode(
        long LocationId,
        string LocationCode,
        string StorageType,
        int X,
        int Y,
        bool IsUnmapped,
        List<PickingStopItemDto> Items);
}
