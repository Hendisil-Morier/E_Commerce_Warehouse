using System.Net;
using System.Text;
using System.Text.Json;
using ECommerceWarehouse.Infrastructure.Services;
using MailKit.Security;

namespace ECommerceWarehouse.UnitTests.Services;

public class MailKitEmailSenderTests
{
    private sealed class CapturingHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            LastBody = request.Content != null ? await request.Content.ReadAsStringAsync(cancellationToken) : null;
            return responder(request);
        }
    }

    [Fact]
    public async Task SendEmailAsync_WhenBrevoApiKeyConfigured_SendsViaBrevoHttpsApi()
    {
        var handler = new CapturingHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Created)
        {
            Content = new StringContent("""{"messageId":"<msg-1>"}""", Encoding.UTF8, "application/json")
        });
        using var httpClient = new HttpClient(handler);

        var settings = new EmailSettings
        {
            BrevoApiKey = "xkeysib-test-secret",
            FromName = "KHO SÀN+",
            FromAddress = "sender@gmail.com",
            // Even when SMTP is also set, Brevo HTTPS API takes priority for Render Free compatibility
            Host = "smtp.gmail.com",
            Port = 587,
            User = "sender@gmail.com",
            Password = "app-password"
        };

        var sender = new MailKitEmailSender(settings, httpClient);
        await sender.SendEmailAsync("user@example.com", "OTP Test", "<b>123456</b>", "123456");

        Assert.NotNull(handler.LastRequest);
        Assert.Equal(HttpMethod.Post, handler.LastRequest!.Method);
        Assert.Equal(MailKitEmailSender.BrevoEndpoint, handler.LastRequest.RequestUri!.ToString());
        Assert.True(handler.LastRequest.Headers.TryGetValues("api-key", out var apiKeyValues));
        Assert.Equal("xkeysib-test-secret", Assert.Single(apiKeyValues));

        using var doc = JsonDocument.Parse(handler.LastBody!);
        Assert.Equal("sender@gmail.com", doc.RootElement.GetProperty("sender").GetProperty("email").GetString());
        Assert.Equal("user@example.com", doc.RootElement.GetProperty("to")[0].GetProperty("email").GetString());
        Assert.Equal("OTP Test", doc.RootElement.GetProperty("subject").GetString());
        Assert.Equal("<b>123456</b>", doc.RootElement.GetProperty("htmlContent").GetString());
        Assert.Equal("123456", doc.RootElement.GetProperty("textContent").GetString());
    }

    [Fact]
    public async Task SendEmailAsync_WhenResendApiKeyConfigured_SendsViaResendHttpsApi()
    {
        var handler = new CapturingHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"id":"re_123"}""", Encoding.UTF8, "application/json")
        });
        using var httpClient = new HttpClient(handler);

        var settings = new EmailSettings
        {
            ResendApiKey = "re_test_secret",
            FromName = "KHO SÀN+",
            FromAddress = "noreply@yourdomain.com"
        };

        var sender = new MailKitEmailSender(settings, httpClient);
        await sender.SendEmailAsync("user@example.com", "OTP Resend", "<b>654321</b>", "654321");

        Assert.NotNull(handler.LastRequest);
        Assert.Equal(MailKitEmailSender.ResendEndpoint, handler.LastRequest!.RequestUri!.ToString());
        Assert.Equal("Bearer", handler.LastRequest.Headers.Authorization?.Scheme);
        Assert.Equal("re_test_secret", handler.LastRequest.Headers.Authorization?.Parameter);

        using var doc = JsonDocument.Parse(handler.LastBody!);
        Assert.Equal("KHO SÀN+ <noreply@yourdomain.com>", doc.RootElement.GetProperty("from").GetString());
        Assert.Equal("user@example.com", doc.RootElement.GetProperty("to")[0].GetString());
        Assert.Equal("<b>654321</b>", doc.RootElement.GetProperty("html").GetString());
    }

    [Fact]
    public async Task SendEmailAsync_WhenBrevoReturnsError_ThrowsDetailedException()
    {
        var handler = new CapturingHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized)
        {
            Content = new StringContent("""{"code":"unauthorized","message":"Key not found"}""", Encoding.UTF8, "application/json")
        });
        using var httpClient = new HttpClient(handler);

        var settings = new EmailSettings
        {
            BrevoApiKey = "bad-key",
            FromAddress = "sender@gmail.com"
        };

        var sender = new MailKitEmailSender(settings, httpClient);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sender.SendEmailAsync("user@example.com", "OTP", "<b>123456</b>"));

        Assert.Contains("401", ex.Message);
        Assert.Contains("Brevo", ex.Message);
    }

    [Fact]
    public async Task SendEmailAsync_ProductionWithNoProviderConfigured_ThrowsInvalidOperationException()
    {
        var sender = new MailKitEmailSender(new EmailSettings { IsDevelopment = false });
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sender.SendEmailAsync("user@example.com", "OTP", "<b>123456</b>"));
    }

    [Theory]
    [InlineData(465, SecureSocketOptions.SslOnConnect)]
    [InlineData(587, SecureSocketOptions.StartTls)]
    [InlineData(2525, SecureSocketOptions.StartTls)]
    [InlineData(25, SecureSocketOptions.Auto)]
    public void ResolveSecureSocketOptions_MapsPortsCorrectly(int port, SecureSocketOptions expected)
    {
        Assert.Equal(expected, MailKitEmailSender.ResolveSecureSocketOptions(port));
    }
}
