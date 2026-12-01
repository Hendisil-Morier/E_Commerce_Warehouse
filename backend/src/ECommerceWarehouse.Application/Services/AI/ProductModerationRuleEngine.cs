using System.Text.RegularExpressions;
using ECommerceWarehouse.Application.DTOs.AI;
using ECommerceWarehouse.Domain.Entities.Catalog;

namespace ECommerceWarehouse.Application.Services.AI;

/// <summary>
/// Tầng 1 kiểm duyệt 0-token (Deterministic Rule Engine) cho màn A3:
/// bắt chính xác các vi phạm cấu trúc, giá bất thường, từ khóa cấm và thông tin liên hệ lách sàn.
/// </summary>
public static partial class ProductModerationRuleEngine
{
    private static readonly string[] ProhibitedKeywords =
    [
        "súng đạn", "vũ khí", "pháo nổ", "ma túy", "cần sa", "thuốc lắc",
        "hàng fake", "siêu cấp rep 1:1", "rep 1:1", "giả mạo thương hiệu",
        "kích dục", "chất cấm", "tiền giả", "cờ bạc", "cá độ"
    ];

    public static List<ModerationFindingDto> Evaluate(Product product)
    {
        var findings = new List<ModerationFindingDto>();
        var productName = (product.ProductName ?? string.Empty).Trim();
        var description = (product.Description ?? string.Empty).Trim();
        var combinedText = $"{productName}\n{description}";

        // 1. Kiểm tra hình ảnh
        if (product.Images is null || product.Images.Count == 0)
        {
            findings.Add(new ModerationFindingDto
            {
                Code = "MISSING_IMAGES",
                Severity = "Critical",
                Detector = "Rule",
                Message = "Sản phẩm chưa có hình ảnh minh họa nào."
            });
        }

        // 2. Kiểm tra biến thể & giá bán
        var activeVariants = (product.Variants ?? Array.Empty<ProductVariant>())
            .Where(v => v.IsActive)
            .ToList();

        if (activeVariants.Count == 0)
        {
            findings.Add(new ModerationFindingDto
            {
                Code = "MISSING_ACTIVE_VARIANT",
                Severity = "Critical",
                Detector = "Rule",
                Message = "Sản phẩm không có biến thể đang hoạt động để bán."
            });
        }
        else
        {
            var invalidPrice = activeVariants.FirstOrDefault(v => v.Price <= 0);
            if (invalidPrice is not null)
            {
                findings.Add(new ModerationFindingDto
                {
                    Code = "PRICE_ANOMALY",
                    Severity = "Critical",
                    Detector = "Rule",
                    Message = $"Biến thể '{invalidPrice.VariantName}' có giá bán không hợp lệ ({invalidPrice.Price:0}đ).",
                    Evidence = $"{invalidPrice.SKU}: {invalidPrice.Price:0}đ"
                });
            }
            else
            {
                var minPrice = activeVariants.Min(v => v.Price);
                var maxPrice = activeVariants.Max(v => v.Price);
                if (minPrice > 0 && maxPrice / minPrice >= 20m)
                {
                    findings.Add(new ModerationFindingDto
                    {
                        Code = "PRICE_ANOMALY",
                        Severity = "Warning",
                        Detector = "Rule",
                        Message = "Khoảng giá giữa các biến thể chênh lệch quá lớn (>= 20 lần), nghi ngờ đặt biến thể ảo để câu lượt xem.",
                        Evidence = $"Thấp nhất {minPrice:N0}đ — Cao nhất {maxPrice:N0}đ"
                    });
                }
            }
        }

        // 3. Kiểm tra từ khóa cấm tuyệt đối
        foreach (var keyword in ProhibitedKeywords)
        {
            if (combinedText.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                findings.Add(new ModerationFindingDto
                {
                    Code = "PROHIBITED_ITEM",
                    Severity = "Critical",
                    Detector = "Rule",
                    Message = $"Phát hiện từ khóa thuộc nhóm hàng cấm hoặc hàng giả/nhái: \"{keyword}\".",
                    Evidence = keyword
                });
                break;
            }
        }

        // 4. Kiểm tra SĐT / Link lách sàn giao dịch ngoài
        var phoneMatch = VietnamPhoneRegex().Match(combinedText);
        if (phoneMatch.Success)
        {
            findings.Add(new ModerationFindingDto
            {
                Code = "OFF_PLATFORM_CONTACT",
                Severity = "Critical",
                Detector = "Rule",
                Message = "Nội dung sản phẩm chứa số điện thoại cá nhân, có dấu hiệu lôi kéo giao dịch ngoài sàn.",
                Evidence = phoneMatch.Value
            });
        }

        var externalLinkMatch = ExternalLinkRegex().Match(combinedText);
        if (externalLinkMatch.Success)
        {
            findings.Add(new ModerationFindingDto
            {
                Code = "OFF_PLATFORM_CONTACT",
                Severity = "Critical",
                Detector = "Rule",
                Message = "Nội dung sản phẩm chứa liên kết hoặc kênh liên hệ ngoài sàn (Zalo/Facebook/Telegram/URL).",
                Evidence = externalLinkMatch.Value
            });
        }

        // 5. Kiểm tra chất lượng nội dung cơ bản
        if (description.Length < 20)
        {
            findings.Add(new ModerationFindingDto
            {
                Code = "LOW_QUALITY_CONTENT",
                Severity = "Warning",
                Detector = "Rule",
                Message = "Mô tả sản phẩm quá ngắn (< 20 ký tự), thiếu thông tin cơ bản cho người mua.",
                Evidence = string.IsNullOrEmpty(description) ? "(Mô tả trống)" : description
            });
        }

        var letters = productName.Where(char.IsLetter).ToList();
        if (letters.Count >= 12 && letters.All(char.IsUpper))
        {
            findings.Add(new ModerationFindingDto
            {
                Code = "LOW_QUALITY_CONTENT",
                Severity = "Info",
                Detector = "Rule",
                Message = "Tên sản phẩm viết IN HOA toàn bộ, nên chuẩn hóa định dạng hiển thị.",
                Evidence = productName
            });
        }

        return findings;
    }

    public static bool HasCriticalFinding(IEnumerable<ModerationFindingDto> findings)
        => findings.Any(f => string.Equals(f.Severity, "Critical", StringComparison.OrdinalIgnoreCase));

    public static string BuildSuggestedRejectReason(IEnumerable<ModerationFindingDto> findings)
    {
        var actionable = findings
            .Where(f => !string.Equals(f.Severity, "Info", StringComparison.OrdinalIgnoreCase))
            .Select(f => $"- {f.Message}")
            .Distinct()
            .Take(5)
            .ToList();

        if (actionable.Count == 0)
        {
            return "Vui lòng rà soát lại thông tin sản phẩm cho phù hợp quy định sàn trước khi gửi duyệt lại.";
        }

        return "Sản phẩm chưa đáp ứng điều kiện hiển thị sàn do các điểm sau:\n"
            + string.Join("\n", actionable)
            + "\nVui lòng chỉnh sửa và gửi duyệt lại.";
    }

    [GeneratedRegex(@"(?<!\d)(?:0|\+84)(?:3|5|7|8|9)(?:[\s.\-]?\d){8}(?!\d)", RegexOptions.Compiled)]
    private static partial Regex VietnamPhoneRegex();

    [GeneratedRegex(@"(?:https?://|www\.|zalo\.me|fb\.com|facebook\.com|t\.me/|shopee\.vn|lazada\.vn)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ExternalLinkRegex();
}
