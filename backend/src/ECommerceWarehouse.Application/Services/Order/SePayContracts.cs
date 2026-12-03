using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ECommerceWarehouse.Application.Services;

public sealed class SePayOptions
{
    public const string SectionName = "SePay";

    /// <summary>
    /// Mã ngân hàng theo chuẩn SePay/VietQR (VD: MB, VCB, TCB, ACB, BIDV, VPB, TPB, ICB).
    /// </summary>
    public string BankCode { get; set; } = string.Empty;

    /// <summary>
    /// Số tài khoản ngân hàng nhận tiền thật (tài khoản cá nhân hoặc doanh nghiệp đã liên kết SePay).
    /// </summary>
    public string AccountNumber { get; set; } = string.Empty;

    /// <summary>
    /// Tên chủ tài khoản hiển thị trên giao diện thanh toán để khách đối chiếu.
    /// </summary>
    public string AccountName { get; set; } = string.Empty;

    /// <summary>
    /// API Key bảo mật cấu hình tại SePay Dashboard (gửi qua header Authorization: Apikey &lt;key&gt;).
    /// </summary>
    public string WebhookApiKey { get; set; } = string.Empty;

    /// <summary>
    /// URL tạo ảnh VietQR động (mặc định của SePay: https://qr.sepay.vn/img).
    /// </summary>
    public string QrBaseUrl { get; set; } = "https://qr.sepay.vn/img";

    /// <summary>
    /// Mẫu hiển thị VietQR (compact, compact2, qr_only, print).
    /// </summary>
    public string QrTemplate { get; set; } = "compact";
}

public sealed class SePayQrInfoResponseDto
{
    public long OrderId { get; set; }
    public string OrderCode { get; set; } = null!;
    public decimal Amount { get; set; }
    public string BankCode { get; set; } = null!;
    public string AccountNumber { get; set; } = null!;
    public string AccountName { get; set; } = string.Empty;
    public string TransferContent { get; set; } = null!;
    public string QrImageUrl { get; set; } = null!;
    public string PaymentStatus { get; set; } = null!;
    public string OrderStatus { get; set; } = null!;
    public bool IsPaid { get; set; }
    public DateTime? ExpiresAt { get; set; }
}

/// <summary>
/// Payload chính thức do SePay gửi đến Webhook khi phát sinh biến động số dư ngân hàng.
/// </summary>
public sealed class SePayWebhookPayloadDto
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("gateway")]
    public string? Gateway { get; set; }

    [JsonPropertyName("transactionDate")]
    public string? TransactionDate { get; set; }

    [JsonPropertyName("accountNumber")]
    public string? AccountNumber { get; set; }

    [JsonPropertyName("subAccount")]
    public string? SubAccount { get; set; }

    [JsonPropertyName("code")]
    public string? Code { get; set; }

    [JsonPropertyName("content")]
    public string? Content { get; set; }

    [JsonPropertyName("transferType")]
    public string? TransferType { get; set; }

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [JsonPropertyName("transferAmount")]
    public decimal TransferAmount { get; set; }

    [JsonPropertyName("accumulated")]
    public decimal? Accumulated { get; set; }

    [JsonPropertyName("referenceCode")]
    public string? ReferenceCode { get; set; }
}

public sealed class SePayWebhookResponseDto
{
    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;

    [JsonPropertyName("orderId")]
    public long? OrderId { get; set; }

    [JsonPropertyName("orderCode")]
    public string? OrderCode { get; set; }
}

public interface ISePayService
{
    Task<SePayQrInfoResponseDto> GetOrderQrInfoAsync(long orderId, CancellationToken cancellationToken = default);
    Task<SePayWebhookResponseDto> HandleWebhookAsync(
        string? authorizationHeader,
        SePayWebhookPayloadDto payload,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Các hàm thuần túy hỗ trợ xác thực SePay API Key, tạo mã QR VietQR và trích xuất mã đơn hàng từ nội dung chuyển khoản.
/// </summary>
public static class SePayHelper
{
    // Khớp định dạng chuẩn OrderService: ORD-yyyyMMddHHmmss-XXXXXX (có hoặc không có dấu gạch ngang)
    private static readonly Regex StandardOrderRegex = new(
        @"ORD-?\d{14}-?[A-Za-z0-9]{6}",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Dự phòng cho các mã đơn tùy biến / seed (VD: ORD-1001, ORD-TEST-01, ORD20260001)
    private static readonly Regex FallbackOrderRegex = new(
        @"\bORD(?:-[A-Za-z0-9]{2,}){1,3}\b|\bORD[A-Za-z0-9]{4,30}\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Xác thực header "Authorization: Apikey &lt;key&gt;" theo cơ chế constant-time chống timing attack.
    /// </summary>
    public static bool VerifyApiKey(string? authorizationHeader, string? expectedApiKey)
    {
        if (string.IsNullOrWhiteSpace(authorizationHeader) || string.IsNullOrWhiteSpace(expectedApiKey))
        {
            return false;
        }

        var trimmedHeader = authorizationHeader.Trim();
        const string prefix = "Apikey ";
        if (!trimmedHeader.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var providedKey = trimmedHeader[prefix.Length..].Trim();
        var expectedKey = expectedApiKey.Trim();
        if (providedKey.Length == 0 || expectedKey.Length == 0)
        {
            return false;
        }

        var providedBytes = Encoding.UTF8.GetBytes(providedKey);
        var expectedBytes = Encoding.UTF8.GetBytes(expectedKey);
        return CryptographicOperations.FixedTimeEquals(providedBytes, expectedBytes);
    }

    /// <summary>
    /// Chuẩn hóa mã đơn thành nội dung chuyển khoản ngân hàng không dấu gạch ngang (tương thích 100% NAPAS 24/7 &amp; SePay).
    /// </summary>
    public static string BuildTransferContent(string orderCode)
    {
        if (string.IsNullOrWhiteSpace(orderCode)) return string.Empty;
        return orderCode.Replace("-", string.Empty).Replace(" ", string.Empty).Trim().ToUpperInvariant();
    }

    /// <summary>
    /// Tạo URL ảnh VietQR động qua SePay QR service (khách quét bằng mọi app ngân hàng Việt Nam).
    /// </summary>
    public static string BuildQrImageUrl(SePayOptions options, decimal amount, string transferContent)
    {
        var baseUrl = string.IsNullOrWhiteSpace(options.QrBaseUrl)
            ? "https://qr.sepay.vn/img"
            : options.QrBaseUrl.Trim().TrimEnd('?');

        var roundedAmount = Convert.ToInt64(Math.Round(amount, 0, MidpointRounding.AwayFromZero));
        var template = string.IsNullOrWhiteSpace(options.QrTemplate) ? "compact" : options.QrTemplate.Trim();

        return $"{baseUrl}?acc={Uri.EscapeDataString(options.AccountNumber.Trim())}" +
               $"&bank={Uri.EscapeDataString(options.BankCode.Trim())}" +
               $"&amount={roundedAmount}" +
               $"&des={Uri.EscapeDataString(transferContent.Trim())}" +
               $"&template={Uri.EscapeDataString(template)}";
    }

    /// <summary>
    /// Trích xuất mã đơn chuẩn hóa (không dấu gạch ngang, in hoa) từ trường code hoặc content của SePay Webhook.
    /// </summary>
    public static string? ExtractNormalizedOrderToken(string? code, string? content)
    {
        if (!string.IsNullOrWhiteSpace(code))
        {
            var normalizedCode = BuildTransferContent(code);
            if (normalizedCode.StartsWith("ORD", StringComparison.Ordinal) && normalizedCode.Length >= 7)
            {
                return normalizedCode;
            }
        }

        if (string.IsNullOrWhiteSpace(content))
        {
            return null;
        }

        var standardMatch = StandardOrderRegex.Match(content);
        if (standardMatch.Success)
        {
            return BuildTransferContent(standardMatch.Value);
        }

        var fallbackMatch = FallbackOrderRegex.Match(content);
        if (fallbackMatch.Success)
        {
            return BuildTransferContent(fallbackMatch.Value);
        }

        return null;
    }

    public static string NormalizeAccountNumber(string? accountNumber)
        => string.IsNullOrWhiteSpace(accountNumber)
            ? string.Empty
            : new string(accountNumber.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
}
