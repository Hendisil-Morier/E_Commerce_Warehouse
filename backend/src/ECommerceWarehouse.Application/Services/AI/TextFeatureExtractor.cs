using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ECommerceWarehouse.Application.Services.AI;

/// <summary>
/// Bộ trích xuất đặc trưng văn bản & thông số kỹ thuật tiếng Việt/Anh 0-token.
/// Tận dụng dữ liệu thực tế từ ProductName, Description, ProductVariants.VariantName để trích xuất:
/// - Từ khóa chuẩn hóa (không dấu, lọc stop-words).
/// - Thương hiệu (Brand) phổ biến trong thương mại điện tử.
/// - Thuộc tính kỹ thuật (RAM, SSD, GB, TB, Hz, inch, W, mAh, màu sắc, kích cỡ, Bluetooth, ANC, 5G...).
/// </summary>
public static partial class TextFeatureExtractor
{
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "cua", "cho", "va", "voi", "cac", "nhung", "mot", "cai", "bo", "san", "pham",
        "cao", "cap", "chinh", "hang", "moi", "dep", "gia", "re", "tot", "loai", "mau", "size",
        "nhap", "khau", "sieu", "ben", "tien", "loi", "da", "nang", "phien", "ban", "banh", "the",
        "he", "full", "box", "bao", "hanh", "thang", "nam", "giam", "sale", "hot", "trend",
        "mua", "tim", "giup", "minh", "shop", "xem", "con", "duoi", "tren", "khoang", "tu", "den"
    };

    private static readonly HashSet<string> KnownBrands = new(StringComparer.OrdinalIgnoreCase)
    {
        "apple", "iphone", "ipad", "macbook", "airpods", "samsung", "galaxy", "xiaomi", "redmi", "poco",
        "oppo", "vivo", "realme", "nokia", "sony", "asus", "rog", "zenbook", "vivobook", "acer", "nitro",
        "dell", "xps", "inspiron", "hp", "pavilion", "lenovo", "thinkpad", "ideapad", "msi", "gigabyte",
        "lg", "logitech", "keychron", "razer", "corsair", "steelseries", "anker", "baseus", "ugreen",
        "jbl", "bose", "sennheiser", "marshall", "edifier", "huawei", "garmin", "casio", "seiko",
        "nike", "adidas", "puma", "converse", "vans", "uniqlo", "zara", "hm", "gucci", "levi", "levis",
        "locknlock", "philips", "panasonic", "sunhouse", "elmich", "xiaomi", "dyson", "tefal", "sharp",
        "loreal", "laroche", "cerave", "innisfree", "laneige", "shiseido", "bioderma", "senka",
        "modu", "coolmate", "yody", "bitis", "vinamilk", "trungnguyen", "highlands", "nestle"
    };

    private static readonly HashSet<string> AttributeKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "gaming", "vanphong", "office", "ultrabook", "wireless", "bluetooth", "khongday", "co", "mechanical",
        "anc", "chongon", "oled", "amoled", "ips", "4k", "2k", "fhd", "rgb", "typec", "usbc", "magsafe",
        "nhanh", "fastcharge", "waterproof", "chongnuoc", "inox", "cotton", "da", "nhung", "len", "lua",
        "den", "trang", "xam", "bac", "xanh", "do", "hong", "vang", "tim", "nau", "kem", "beige",
        "5g", "wifi6", "ssd", "hdd", "nvme", "ram", "ddr4", "ddr5", "rtx", "gtx", "i3", "i5", "i7", "i9",
        "ryzen", "m1", "m2", "m3", "m4", "pro", "max", "ultra", "plus", "mini", "lite", "air", "se"
    };

    public static string NormalizeText(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var replaced = input.Replace('đ', 'd').Replace('Đ', 'D');
        var normalized = replaced.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        foreach (var ch in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
        }

        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    public static HashSet<string> Tokenize(string? text)
    {
        var normalized = NormalizeText(text);
        if (normalized.Length == 0)
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        var sb = new StringBuilder(normalized.Length);
        foreach (var ch in normalized)
        {
            sb.Append(char.IsLetterOrDigit(ch) ? ch : ' ');
        }

        return sb.ToString()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length >= 2 && !StopWords.Contains(t))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public static ExtractedProductFeatures ExtractProductFeatures(
        string productName,
        string? description,
        IEnumerable<string>? variantNames = null,
        string? categoryName = null)
    {
        var nameTokens = Tokenize(productName);
        var descTokens = Tokenize(description is { Length: > 400 } ? description[..400] : description);
        var variantTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (variantNames is not null)
        {
            foreach (var v in variantNames)
            {
                foreach (var token in Tokenize(v))
                {
                    variantTokens.Add(token);
                }
            }
        }

        var combinedRaw = string.Join(" ",
            new[] { productName, description is { Length: > 400 } ? description[..400] : description ?? "", string.Join(" ", variantNames ?? Array.Empty<string>()) });
        var normalizedCombined = NormalizeText(combinedRaw);

        var brands = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var token in nameTokens.Concat(variantTokens).Concat(descTokens))
        {
            if (KnownBrands.Contains(token))
            {
                brands.Add(NormalizeBrandAlias(token));
            }
        }

        var attributes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in TechnicalSpecRegex().Matches(normalizedCombined))
        {
            attributes.Add(match.Value.Replace(" ", "", StringComparison.Ordinal));
        }

        foreach (var token in nameTokens.Concat(variantTokens).Concat(descTokens))
        {
            if (AttributeKeywords.Contains(token))
            {
                attributes.Add(token);
            }
        }

        if (normalizedCombined.Contains("van phong", StringComparison.Ordinal))
            attributes.Add("vanphong");
        if (normalizedCombined.Contains("khong day", StringComparison.Ordinal))
            attributes.Add("wireless");
        if (normalizedCombined.Contains("chong on", StringComparison.Ordinal))
            attributes.Add("anc");
        if (normalizedCombined.Contains("sac nhanh", StringComparison.Ordinal))
            attributes.Add("fastcharge");

        var allKeywords = new HashSet<string>(nameTokens, StringComparer.OrdinalIgnoreCase);
        foreach (var t in variantTokens) allKeywords.Add(t);
        foreach (var t in descTokens.Take(20)) allKeywords.Add(t);
        foreach (var t in Tokenize(categoryName)) allKeywords.Add(t);

        return new ExtractedProductFeatures(
            NameTokens: nameTokens,
            AllKeywords: allKeywords,
            Brands: brands,
            Attributes: attributes);
    }

    public static double ComputeJaccard(IReadOnlySet<string> a, IReadOnlySet<string> b)
    {
        if (a.Count == 0 || b.Count == 0) return 0.0;
        var intersection = 0;
        foreach (var item in a)
        {
            if (b.Contains(item)) intersection++;
        }

        var union = a.Count + b.Count - intersection;
        return union > 0 ? (double)intersection / union : 0.0;
    }

    public static double ComputeWeightedOverlap(
        IReadOnlySet<string> candidateTokens,
        IReadOnlyDictionary<string, double> userTokenWeights)
    {
        if (candidateTokens.Count == 0 || userTokenWeights.Count == 0)
        {
            return 0.0;
        }

        var maxUserWeight = userTokenWeights.Values.Max();
        if (maxUserWeight <= 0) return 0.0;

        var matchedSum = 0.0;
        var matchedCount = 0;
        foreach (var token in candidateTokens)
        {
            if (userTokenWeights.TryGetValue(token, out var w) && w > 0)
            {
                matchedSum += w / maxUserWeight;
                matchedCount++;
            }
        }

        if (matchedCount == 0) return 0.0;
        // Bão hòa mượt tại ~3 token khớp mạnh để sản phẩm ngắn không bị thiệt
        return Math.Clamp(matchedSum / 2.5, 0.0, 1.0);
    }

    private static string NormalizeBrandAlias(string token) => token.ToLowerInvariant() switch
    {
        "iphone" or "ipad" or "macbook" or "airpods" => "apple",
        "galaxy" => "samsung",
        "redmi" or "poco" => "xiaomi",
        "rog" or "zenbook" or "vivobook" => "asus",
        "nitro" => "acer",
        "xps" or "inspiron" => "dell",
        "pavilion" => "hp",
        "thinkpad" or "ideapad" => "lenovo",
        "levis" => "levi",
        _ => token.ToLowerInvariant()
    };

    [GeneratedRegex(@"\b(\d+\s?(gb|tb|mb|mah|hz|inch|w|ml|kg|cm|mm)|size\s?(xs|s|m|l|xl|xxl|\d{2}))\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex TechnicalSpecRegex();
}

public sealed record ExtractedProductFeatures(
    HashSet<string> NameTokens,
    HashSet<string> AllKeywords,
    HashSet<string> Brands,
    HashSet<string> Attributes);
