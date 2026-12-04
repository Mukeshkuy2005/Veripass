namespace VeriPass.Application.Common.Interfaces;

public interface ISmsNotificationService
{
    Task SendSmsAsync(string phoneNumber, string message, string dltTemplateId, CancellationToken cancellationToken = default);
}

