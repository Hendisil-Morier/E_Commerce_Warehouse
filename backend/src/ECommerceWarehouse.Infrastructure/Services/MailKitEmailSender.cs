using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using ECommerceWarehouse.Application.Contracts.Services;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace ECommerceWarehouse.Infrastructure.Services;

public class EmailSettings
{
    public const string SectionName = "EmailSettings";

    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    public string User { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string FromName { get; set; } = "KHO SÀN+";
    public string FromAddress { get; set; } = string.Empty;

    /// <summary>
    /// API Key của Brevo Transactional Email (HTTPS port 443 - khuyên dùng trên Render Free vì Render chặn cổng SMTP 25/465/587).
    /// </summary>
    public string BrevoApiKey { get; set; } = string.Empty;

    /// <summary>
    /// API Key của Resend Email API (HTTPS port 443 - phương án thay thế nếu đã có custom domain xác thực).
    /// </summary>
    public string ResendApiKey { get; set; } = string.Empty;

    public int TimeoutSeconds { get; set; } = 15;
    public bool IsDevelopment { get; set; }

    public bool HasBrevoApi =>
        !string.IsNullOrWhiteSpace(BrevoApiKey) &&
        !string.IsNullOrWhiteSpace(FromAddress);

    public bool HasResendApi =>
        !string.IsNullOrWhiteSpace(ResendApiKey) &&
        !string.IsNullOrWhiteSpace(FromAddress);

    public bool HasSmtp =>
        !string.IsNullOrWhiteSpace(Host) &&
        !string.IsNullOrWhiteSpace(User) &&
        !string.IsNullOrWhiteSpace(Password) &&
        !string.IsNullOrWhiteSpace(FromAddress);

    public bool IsConfigured => HasBrevoApi || HasResendApi || HasSmtp;
}

public class MailKitEmailSender : IEmailSender
{
    public const string BrevoEndpoint = "https://api.brevo.com/v3/smtp/email";
    public const string ResendEndpoint = "https://api.resend.com/emails";

    private static readonly HttpClient SharedHttpClient = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    })
    {
        Timeout = TimeSpan.FromSeconds(30)
    };

    private readonly EmailSettings _settings;
    private readonly HttpClient _httpClient;

    public MailKitEmailSender(EmailSettings settings, HttpClient? httpClient = null)
    {
        _settings = settings;
        _httpClient = httpClient ?? SharedHttpClient;
    }

    public bool IsSmtpConfigured => _settings.IsConfigured;

    public static SecureSocketOptions ResolveSecureSocketOptions(int port) => port switch
    {
        465 => SecureSocketOptions.SslOnConnect,
        587 or 2525 => SecureSocketOptions.StartTls,
        _ => SecureSocketOptions.Auto
    };

    public async Task SendEmailAsync(
        string toEmail,
        string subject,
        string htmlBody,
        string? plainTextBody = null,
        CancellationToken cancellationToken = default)
    {
        if (!_settings.IsConfigured)
        {
            if (_settings.IsDevelopment)
            {
                Console.WriteLine("========== [DEV EMAIL FALLBACK - EMAIL NOT CONFIGURED] ==========");
                Console.WriteLine($"To: {toEmail}");
                Console.WriteLine($"Subject: {subject}");
                Console.WriteLine(plainTextBody ?? htmlBody);
                Console.WriteLine("=================================================================");
                return;
            }

            throw new InvalidOperationException(
                "EmailSettings chưa được cấu hình (cần BrevoApiKey/ResendApiKey + FromAddress cho HTTPS API, hoặc Host/User/Password/FromAddress cho SMTP).");
        }

        // Ưu tiên HTTPS API (port 443) để hoạt động ổn định trên Render Free (vốn chặn outbound SMTP port 25/465/587)
        if (_settings.HasBrevoApi)
        {
            await SendViaBrevoApiAsync(toEmail, subject, htmlBody, plainTextBody, cancellationToken);
            return;
        }

        if (_settings.HasResendApi)
        {
            await SendViaResendApiAsync(toEmail, subject, htmlBody, plainTextBody, cancellationToken);
            return;
        }

        await SendViaSmtpAsync(toEmail, subject, htmlBody, plainTextBody, cancellationToken);
    }

    private async Task SendViaBrevoApiAsync(
        string toEmail,
        string subject,
        string htmlBody,
        string? plainTextBody,
        CancellationToken cancellationToken)
    {
        using var cts = CreateTimeoutCts(cancellationToken);
        using var req = new HttpRequestMessage(HttpMethod.Post, BrevoEndpoint);
        req.Headers.Add("api-key", _settings.BrevoApiKey.Trim());
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        req.Content = JsonContent.Create(new BrevoEmailPayload(
            new BrevoEmailAddress(_settings.FromName, _settings.FromAddress),
            [new BrevoEmailAddress(null, toEmail)],
            subject,
            htmlBody,
            plainTextBody));

        using var res = await _httpClient.SendAsync(req, cts.Token);
        if (!res.IsSuccessStatusCode)
        {
            var body = await res.Content.ReadAsStringAsync(cts.Token);
            throw new InvalidOperationException(
                $"Brevo HTTPS API gửi email thất bại (HTTP {(int)res.StatusCode}): {Truncate(body, 400)}");
        }
    }

    private async Task SendViaResendApiAsync(
        string toEmail,
        string subject,
        string htmlBody,
        string? plainTextBody,
        CancellationToken cancellationToken)
    {
        using var cts = CreateTimeoutCts(cancellationToken);
        using var req = new HttpRequestMessage(HttpMethod.Post, ResendEndpoint);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.ResendApiKey.Trim());
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        var fromHeader = string.IsNullOrWhiteSpace(_settings.FromName)
            ? _settings.FromAddress
            : $"{_settings.FromName} <{_settings.FromAddress}>";

        req.Content = JsonContent.Create(new ResendEmailPayload(
            fromHeader,
            [toEmail],
            subject,
            htmlBody,
            plainTextBody));

        using var res = await _httpClient.SendAsync(req, cts.Token);
        if (!res.IsSuccessStatusCode)
        {
            var body = await res.Content.ReadAsStringAsync(cts.Token);
            throw new InvalidOperationException(
                $"Resend HTTPS API gửi email thất bại (HTTP {(int)res.StatusCode}): {Truncate(body, 400)}");
        }
    }

    private async Task SendViaSmtpAsync(
        string toEmail,
        string subject,
        string htmlBody,
        string? plainTextBody,
        CancellationToken cancellationToken)
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(_settings.FromName, _settings.FromAddress));
        message.To.Add(MailboxAddress.Parse(toEmail));
        message.Subject = subject;

        var builder = new BodyBuilder
        {
            HtmlBody = htmlBody,
            TextBody = plainTextBody
        };
        message.Body = builder.ToMessageBody();

        var timeoutMs = Math.Clamp(_settings.TimeoutSeconds, 5, 60) * 1000;
        using var client = new SmtpClient { Timeout = timeoutMs };
        var socketOptions = ResolveSecureSocketOptions(_settings.Port);
        await client.ConnectAsync(_settings.Host, _settings.Port, socketOptions, cancellationToken);
        await client.AuthenticateAsync(_settings.User, _settings.Password, cancellationToken);
        await client.SendAsync(new SendRequest(message), cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
    }

    private CancellationTokenSource CreateTimeoutCts(CancellationToken outerToken)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(outerToken);
        cts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(_settings.TimeoutSeconds, 5, 60)));
        return cts;
    }

    private static string Truncate(string? text, int maxLen)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return text.Length <= maxLen ? text : text[..maxLen] + "...";
    }

    private sealed record BrevoEmailAddress(
        [property: JsonPropertyName("name"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name,
        [property: JsonPropertyName("email")] string Email);

    private sealed record BrevoEmailPayload(
        [property: JsonPropertyName("sender")] BrevoEmailAddress Sender,
        [property: JsonPropertyName("to")] BrevoEmailAddress[] To,
        [property: JsonPropertyName("subject")] string Subject,
        [property: JsonPropertyName("htmlContent")] string HtmlContent,
        [property: JsonPropertyName("textContent"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TextContent);

    private sealed record ResendEmailPayload(
        [property: JsonPropertyName("from")] string From,
        [property: JsonPropertyName("to")] string[] To,
        [property: JsonPropertyName("subject")] string Subject,
        [property: JsonPropertyName("html")] string Html,
        [property: JsonPropertyName("text"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Text);
}
