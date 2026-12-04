using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using VeriPass.Application.Common.Interfaces;

namespace VeriPass.Infrastructure.Notifications;

public class SmsNotificationService : ISmsNotificationService
{
    private readonly ILogger<SmsNotificationService> _logger;
    private readonly IConfiguration _configuration;
    private static readonly HttpClient SharedHttpClient = new() { Timeout = TimeSpan.FromSeconds(10) };

    public SmsNotificationService(ILogger<SmsNotificationService> logger, IConfiguration configuration)
    {
        _logger = logger;
        _configuration = configuration;
    }

    public async Task SendSmsAsync(string phoneNumber, string message, string dltTemplateId, CancellationToken cancellationToken = default)
    {
        var gatewayUrl = _configuration["Sms:GatewayUrl"] ?? Environment.GetEnvironmentVariable("SMS_GATEWAY_URL");
        var apiKey = _configuration["Sms:ApiKey"] ?? Environment.GetEnvironmentVariable("SMS_API_KEY");

        if (!string.IsNullOrWhiteSpace(gatewayUrl))
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, gatewayUrl)
            {
                Content = JsonContent.Create(new
                {
                    to = phoneNumber,
                    message,
                    templateId = dltTemplateId
                })
            };

            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                req.Headers.TryAddWithoutValidation("X-Api-Key", apiKey);
            }

            var response = await SharedHttpClient.SendAsync(req, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("SMS gateway responded with status {StatusCode} for template {TemplateId}", response.StatusCode, dltTemplateId);
            }
            return;
        }

        _logger.LogInformation("SMS gateway not configured; logged dispatch for DLT template {TemplateId} to {Phone}.", dltTemplateId, phoneNumber);
    }
}
