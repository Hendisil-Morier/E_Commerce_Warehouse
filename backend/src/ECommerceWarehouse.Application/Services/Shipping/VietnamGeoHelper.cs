using System.Globalization;
using System.Text;

namespace ECommerceWarehouse.Application.Services;

public static class VietnamGeoHelper
{
    public sealed record ProvinceGeo(
        string CanonicalName,
        string Region, // North, Central, South
        double Latitude,
        double Longitude,
        string[] Keywords);

    private static readonly ProvinceGeo[] Provinces =
    [
        // North
        new("Hà Nội", "North", 21.0285, 105.8542, ["ha noi", "hanoi", "long bien", "cau giay", "dong da", "ba dinh", "hoang mai", "thanh xuan", "ha dong", "nam tu liem", "bac tu liem"]),
        new("Hải Phòng", "North", 20.8449, 106.6881, ["hai phong", "haiphong"]),
        new("Quảng Ninh", "North", 20.9712, 107.0448, ["quang ninh", "ha long"]),
        new("Bắc Ninh", "North", 21.1861, 106.0763, ["bac ninh"]),
        new("Bắc Giang", "North", 21.2731, 106.1946, ["bac giang"]),
        new("Hải Dương", "North", 20.9373, 106.3146, ["hai duong"]),
        new("Hưng Yên", "North", 20.6464, 106.0511, ["hung yen"]),
        new("Vĩnh Phúc", "North", 21.3089, 105.6049, ["vinh phuc"]),
        new("Thái Nguyên", "North", 21.5672, 105.8252, ["thai nguyen"]),
        new("Nam Định", "North", 20.4388, 106.1621, ["nam dinh"]),
        new("Ninh Bình", "North", 20.2506, 105.9745, ["ninh binh"]),
        new("Thái Bình", "North", 20.4463, 106.3366, ["thai binh"]),
        new("Phú Thọ", "North", 21.3227, 105.4020, ["phu tho", "viet tri"]),
        new("Lào Cai", "North", 22.4856, 103.9707, ["lao cai", "sapa"]),
        new("Lạng Sơn", "North", 21.8537, 106.7615, ["lang son"]),
        new("Hà Nam", "North", 20.5411, 105.9139, ["ha nam"]),
        new("Hòa Bình", "North", 20.8133, 105.3383, ["hoa binh"]),
        new("Yên Bái", "North", 21.7168, 104.8986, ["yen bai"]),
        new("Tuyên Quang", "North", 21.8233, 105.2180, ["tuyen quang"]),
        new("Sơn La", "North", 21.3256, 103.9188, ["son la"]),
        new("Điện Biên", "North", 21.3860, 103.0230, ["dien bien"]),
        new("Hà Giang", "North", 22.8233, 104.9836, ["ha giang"]),
        new("Cao Bằng", "North", 22.6657, 106.2579, ["cao bang"]),
        new("Bắc Kạn", "North", 22.1470, 105.8348, ["bac kan"]),
        new("Lai Châu", "North", 22.3964, 103.4582, ["lai chau"]),

        // Central
        new("Đà Nẵng", "Central", 16.0544, 108.2022, ["da nang", "danang", "hai chau", "thanh khe", "son tra"]),
        new("Thừa Thiên Huế", "Central", 16.4637, 107.5909, ["thua thien hue", "hue"]),
        new("Thanh Hóa", "Central", 19.8067, 105.7852, ["thanh hoa"]),
        new("Nghệ An", "Central", 18.6796, 105.6813, ["nghe an", "vinh"]),
        new("Hà Tĩnh", "Central", 18.3428, 105.9057, ["ha tinh"]),
        new("Quảng Bình", "Central", 17.4689, 106.6223, ["quang binh", "dong hoi"]),
        new("Quảng Trị", "Central", 16.7504, 107.2000, ["quang tri"]),
        new("Quảng Nam", "Central", 15.5736, 108.4740, ["quang nam", "tam ky", "hoi an"]),
        new("Quảng Ngãi", "Central", 15.1205, 108.7923, ["quang ngai"]),
        new("Bình Định", "Central", 13.7820, 109.2197, ["binh dinh", "quy nhon"]),
        new("Phú Yên", "Central", 13.0955, 109.3209, ["phu yen", "tuy hoa"]),
        new("Khánh Hòa", "Central", 12.2388, 109.1967, ["khanh hoa", "nha trang"]),
        new("Ninh Thuận", "Central", 11.5643, 108.9886, ["ninh thuan", "phan rang"]),
        new("Bình Thuận", "Central", 10.9289, 108.1021, ["binh thuan", "phan thiet"]),
        new("Lâm Đồng", "Central", 11.9404, 108.4583, ["lam dong", "da lat"]),
        new("Đắk Lắk", "Central", 12.6667, 108.0500, ["dak lak", "buon ma thuot"]),
        new("Gia Lai", "Central", 13.9833, 108.0000, ["gia lai", "pleiku"]),
        new("Kon Tum", "Central", 14.3497, 108.0005, ["kon tum"]),
        new("Đắk Nông", "Central", 12.0042, 107.6907, ["dak nong"]),

        // South
        new("TP. Hồ Chí Minh", "South", 10.7769, 106.7009, ["ho chi minh", "tphcm", "tp.hcm", "hcm", "sai gon", "thu duc", "binh thanh", "tan binh", "go vap", "quan 1", "quan 3", "quan 7"]),
        new("Bình Dương", "South", 10.9804, 106.6519, ["binh duong", "thu dau mot", "di an", "thuan an"]),
        new("Đồng Nai", "South", 10.9574, 106.8427, ["dong nai", "bien hoa"]),
        new("Bà Rịa - Vũng Tàu", "South", 10.4114, 107.1362, ["ba ria", "vung tau"]),
        new("Long An", "South", 10.5330, 106.4167, ["long an", "tan an"]),
        new("Cần Thơ", "South", 10.0452, 105.7469, ["can tho"]),
        new("Tiền Giang", "South", 10.3600, 106.3600, ["tien giang", "my tho"]),
        new("Bến Tre", "South", 10.2434, 106.3756, ["ben tre"]),
        new("Vĩnh Long", "South", 10.2537, 105.9722, ["vinh long"]),
        new("Trà Vinh", "South", 9.9347, 106.3453, ["tra vinh"]),
        new("Đồng Tháp", "South", 10.4563, 105.6329, ["dong thap", "cao lanh"]),
        new("An Giang", "South", 10.3864, 105.4352, ["an giang", "long xuyen"]),
        new("Kiên Giang", "South", 10.0125, 105.0809, ["kien giang", "rach gia", "phu quoc"]),
        new("Hậu Giang", "South", 9.7845, 105.4701, ["hau giang"]),
        new("Sóc Trăng", "South", 9.6025, 105.9739, ["soc trang"]),
        new("Bạc Liêu", "South", 9.2941, 105.7216, ["bac lieu"]),
        new("Cà Mau", "South", 9.1768, 105.1524, ["ca mau"]),
        new("Tây Ninh", "South", 11.3100, 106.0983, ["tay ninh"]),
        new("Bình Phước", "South", 11.5350, 106.8990, ["binh phuoc"]),
    ];

    public static ProvinceGeo? ResolveProvince(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var norm = Normalize(text);
        foreach (var p in Provinces)
        {
            if (p.Keywords.Any(kw => norm.Contains(kw, StringComparison.Ordinal)))
            {
                return p;
            }
        }
        return null;
    }

    public static string ResolveZoneType(
        string? originProvince,
        string? originAddress,
        string? destinationProvince)
    {
        var origin = ResolveProvince(originProvince) ?? ResolveProvince(originAddress);
        var dest = ResolveProvince(destinationProvince);

        if (origin == null || dest == null)
        {
            if (!string.IsNullOrWhiteSpace(originProvince) &&
                !string.IsNullOrWhiteSpace(destinationProvince) &&
                string.Equals(Normalize(originProvince), Normalize(destinationProvince), StringComparison.Ordinal))
            {
                return "IntraProvince";
            }
            return "InterRegion";
        }

        if (string.Equals(origin.CanonicalName, dest.CanonicalName, StringComparison.OrdinalIgnoreCase))
        {
            return "IntraProvince";
        }

        return string.Equals(origin.Region, dest.Region, StringComparison.OrdinalIgnoreCase)
            ? "IntraRegion"
            : "InterRegion";
    }

    public static double EstimateDistanceKm(
        decimal? originLat,
        decimal? originLng,
        string? originProvince,
        string? originAddress,
        string? destinationProvince)
    {
        var dest = ResolveProvince(destinationProvince);
        if (dest == null) return 9999d;

        double lat1;
        double lng1;
        if (originLat.HasValue && originLng.HasValue)
        {
            lat1 = (double)originLat.Value;
            lng1 = (double)originLng.Value;
        }
        else
        {
            var origin = ResolveProvince(originProvince) ?? ResolveProvince(originAddress);
            if (origin == null) return 5000d;
            lat1 = origin.Latitude;
            lng1 = origin.Longitude;
        }

        return Math.Round(HaversineKm(lat1, lng1, dest.Latitude, dest.Longitude), 1);
    }

    private static double HaversineKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double R = 6371.0;
        var dLat = ToRad(lat2 - lat1);
        var dLon = ToRad(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(ToRad(lat1)) * Math.Cos(ToRad(lat2)) *
                Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        var c = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        return R * c;
    }

    private static double ToRad(double deg) => deg * Math.PI / 180.0;

    private static string Normalize(string input)
    {
        var replaced = input.Replace('đ', 'd').Replace('Đ', 'D').ToLowerInvariant();
        var formD = replaced.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(formD.Length);
        foreach (var ch in formD)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(ch);
            }
        }
        return sb.ToString().Normalize(NormalizationForm.FormC).Trim();
    }
}
