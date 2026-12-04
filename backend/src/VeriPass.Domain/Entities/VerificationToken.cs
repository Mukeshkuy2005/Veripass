using VeriPass.Domain.Common;

namespace VeriPass.Domain.Entities;

public class VerificationToken : BaseEntity
{
    public Guid? UserId { get; set; }
    public User? User { get; set; }

    public string Identifier { get; set; } = string.Empty;
    public string Purpose { get; set; } = string.Empty;
    public string TokenHash { get; set; } = string.Empty;
    public string? SessionTicketHash { get; set; }
    public DateTime ExpiresAt { get; set; }
    public int AttemptCount { get; set; } = 0;
    public int MaxAttempts { get; set; } = 5;
    public DateTime? ConsumedAt { get; set; }
    public string? CreatedByIp { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public bool IsConsumed => ConsumedAt.HasValue;
    public bool IsActive => !IsConsumed && DateTime.UtcNow < ExpiresAt && AttemptCount < MaxAttempts;
}

