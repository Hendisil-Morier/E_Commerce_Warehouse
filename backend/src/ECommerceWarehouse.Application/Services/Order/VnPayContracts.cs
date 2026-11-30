using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace ECommerceWarehouse.Application.Services;

public sealed class VnPayOptions
{
    public const string SectionName = "VnPay";
    public string TmnCode { get; set; } = string.Empty;
    public string HashSecret { get; set; } = string.Empty;
    public string BaseUrl { get; set; } = "https://sandbox.vnpayment.vn/paymentv2/vpcpay.html";
    public string ReturnUrl { get; set; } = "http://localhost:5173/payment/vnpay-return";
    public string Version { get; set; } = "2.1.0";
    public string Command { get; set; } = "pay";
    public string CurrCode { get; set; } = "VND";
    public string Locale { get; set; } = "vn";
}

public sealed class VnPayCreateUrlResponseDto
{
    public long OrderId { get; set; }
    public string OrderCode { get; set; } = null!;
    public decimal Amount { get; set; }
    public string PaymentUrl { get; set; } = null!;
}

public sealed class VnPayIpnResponseDto
{
    public string RspCode { get; set; } = null!;
    public string Message { get; set; } = null!;
}

public sealed class VnPayReturnResultDto
{
    public bool Success { get; set; }
    public bool SignatureValid { get; set; }
    public string ResponseCode { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public long? OrderId { get; set; }
    public string? OrderCode { get; set; }
    public string? TransactionNo { get; set; }
    public decimal Amount { get; set; }
}

public interface IVnPayService
{
    Task<VnPayCreateUrlResponseDto> CreatePaymentUrlAsync(long orderId, string clientIp, CancellationToken cancellationToken = default);
    Task<VnPayIpnResponseDto> HandleIpnAsync(IDictionary<string, string> queryParams, CancellationToken cancellationToken = default);
    Task<VnPayReturnResultDto> HandleReturnAsync(IDictionary<string, string> queryParams, CancellationToken cancellationToken = default);
}

/// <summary>
/// Chuẩn tạo URL và xác thực chữ ký HMAC-SHA512 theo đặc tả VNPay v2.1.0.
/// </summary>
public static class VnPayCryptoHelper
{
    public static string ComputeHmacSha512(string secretKey, string rawData)
    {
        var keyBytes = Encoding.UTF8.GetBytes(secretKey);
        var dataBytes = Encoding.UTF8.GetBytes(rawData);
        using var hmac = new HMACSHA512(keyBytes);
        var hashBytes = hmac.ComputeHash(dataBytes);
        return Convert.ToHexString(hashBytes).ToLowerInvariant();
    }

    public static string BuildSignedQuery(IDictionary<string, string> parameters, string hashSecret)
    {
        var sorted = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var kv in parameters)
        {
            if (!string.IsNullOrEmpty(kv.Key) &&
                !string.IsNullOrEmpty(kv.Value) &&
                !string.Equals(kv.Key, "vnp_SecureHash", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(kv.Key, "vnp_SecureHashType", StringComparison.OrdinalIgnoreCase))
            {
                sorted[kv.Key] = kv.Value;
            }
        }

        var sb = new StringBuilder();
        foreach (var kv in sorted)
        {
            if (sb.Length > 0) sb.Append('&');
            sb.Append(WebUtility.UrlEncode(kv.Key));
            sb.Append('=');
            sb.Append(WebUtility.UrlEncode(kv.Value));
        }

        var signData = sb.ToString();
        var secureHash = ComputeHmacSha512(hashSecret, signData);
        return $"{signData}&vnp_SecureHash={secureHash}";
    }

    public static bool VerifySignature(IDictionary<string, string> queryParams, string hashSecret)
    {
        if (string.IsNullOrWhiteSpace(hashSecret)) return false;

        var incomingHash = queryParams
            .FirstOrDefault(kv => string.Equals(kv.Key, "vnp_SecureHash", StringComparison.OrdinalIgnoreCase))
            .Value;

        if (string.IsNullOrWhiteSpace(incomingHash)) return false;

        var sorted = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var kv in queryParams)
        {
            if (string.IsNullOrEmpty(kv.Key) || string.IsNullOrEmpty(kv.Value)) continue;
            if (!kv.Key.StartsWith("vnp_", StringComparison.OrdinalIgnoreCase)) continue;
            if (string.Equals(kv.Key, "vnp_SecureHash", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(kv.Key, "vnp_SecureHashType", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            sorted[kv.Key] = kv.Value;
        }

        var sb = new StringBuilder();
        foreach (var kv in sorted)
        {
            if (sb.Length > 0) sb.Append('&');
            sb.Append(WebUtility.UrlEncode(kv.Key));
            sb.Append('=');
            sb.Append(WebUtility.UrlEncode(kv.Value));
        }

        var expected = ComputeHmacSha512(hashSecret, sb.ToString());
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        var actualBytes = Encoding.UTF8.GetBytes(incomingHash.Trim().ToLowerInvariant());

        return expectedBytes.Length == actualBytes.Length &&
               CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);
    }
}
