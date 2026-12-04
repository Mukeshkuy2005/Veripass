
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using VeriPass.Application.Common.Exceptions;
using VeriPass.Application.Common.Interfaces;
using VeriPass.Domain.Common;
using VeriPass.Domain.Entities;
using VeriPass.Domain.Enums;

namespace VeriPass.Application.Auth;

internal static class VerificationChallengeHelper
{
    public const string PurposePhoneOtp = "PHONE_OTP";
    public const string PurposeEmailVerify = "EMAIL_VERIFY";
    public const string PurposePasswordReset = "PASSWORD_RESET";
    public const string PurposeMfaLogin = "MFA_LOGIN";
    public const string PurposeMfaEnroll = "MFA_ENROLL";

    public static string GenerateNumericOtp() =>
        RandomNumberGenerator.GetInt32(100000, 1000000).ToString("D6");

    public static string GenerateSecureToken(int byteLength = 32)
    {
        var bytes = RandomNumberGenerator.GetBytes(byteLength);
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    public static string HashSecret(string secret)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(secret));
        return Convert.ToHexString(hash);
    }

    public static bool VerifySecretHash(string providedSecret, string storedHexHash)
    {
        if (string.IsNullOrEmpty(providedSecret) || string.IsNullOrEmpty(storedHexHash))
            return false;

        var computed = Encoding.UTF8.GetBytes(HashSecret(providedSecret));
        var expected = Encoding.UTF8.GetBytes(storedHexHash);
        return computed.Length == expected.Length && CryptographicOperations.FixedTimeEquals(computed, expected);
    }

    public static string NormalizePhone(string phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return string.Empty;
        var trimmed = phone.Trim();
        var sb = new StringBuilder(trimmed.Length);
        for (var i = 0; i < trimmed.Length; i++)
        {
            var ch = trimmed[i];
            if (char.IsDigit(ch) || (ch == '+' && sb.Length == 0))
                sb.Append(ch);
        }
        return sb.ToString();
    }

    public static async Task<string?> CheckCooldownAsync(
        IApplicationDbContext context,
        string identifier,
        string purpose,
        TimeSpan cooldown,
        int maxInWindow,
        TimeSpan window,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var windowStart = now - window;

        var recent = await context.VerificationTokens
            .Where(t => t.Identifier == identifier && t.Purpose == purpose && t.CreatedAt >= windowStart)
            .OrderByDescending(t => t.CreatedAt)
            .ToListAsync(cancellationToken);

        if (recent.Count > 0 && now - recent[0].CreatedAt < cooldown)
            return "Please wait before requesting another verification code.";

        if (recent.Count >= maxInWindow)
            return "Too many verification requests. Please try again later.";

        return null;
    }

    public static async Task<VerificationToken> IssueChallengeAsync(
        IApplicationDbContext context,
        Guid? userId,
        string identifier,
        string purpose,
        string rawSecret,
        TimeSpan lifetime,
        int maxAttempts,
        string? sessionTicketHash,
        string? clientIp,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var existingActive = await context.VerificationTokens
            .Where(t => t.Identifier == identifier && t.Purpose == purpose && t.ConsumedAt == null)
            .ToListAsync(cancellationToken);

        foreach (var old in existingActive)
        {
            old.ConsumedAt = now;
        }

        var entity = new VerificationToken
        {
            UserId = userId,
            Identifier = identifier,
            Purpose = purpose,
            TokenHash = HashSecret(rawSecret),
            SessionTicketHash = sessionTicketHash,
            ExpiresAt = now.Add(lifetime),
            AttemptCount = 0,
            MaxAttempts = maxAttempts,
            CreatedByIp = clientIp,
            CreatedAt = now
        };

        context.VerificationTokens.Add(entity);
        return entity;
    }

    public static async Task<(bool IsValid, string? Error, VerificationToken? Token)> VerifyChallengeAsync(
        IApplicationDbContext context,
        string identifier,
        string purpose,
        string providedSecret,
        string? providedTicket,
        bool consumeOnSuccess,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var token = await context.VerificationTokens
            .Where(t => t.Identifier == identifier && t.Purpose == purpose && t.ConsumedAt == null)
            .OrderByDescending(t => t.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (token == null || now >= token.ExpiresAt)
            return (false, "Invalid or expired verification code or token.", token);

        if (token.AttemptCount >= token.MaxAttempts)
            return (false, "Maximum verification attempts exceeded. Please request a new code.", token);

        if (providedTicket != null && (string.IsNullOrEmpty(token.SessionTicketHash) || !VerifySecretHash(providedTicket, token.SessionTicketHash)))
        {
            token.AttemptCount++;
            if (token.AttemptCount >= token.MaxAttempts) token.ConsumedAt = now;
            await context.SaveChangesAsync(cancellationToken);
            return (false, "Invalid or expired verification session.", token);
        }

        if (!VerifySecretHash(providedSecret.Trim(), token.TokenHash))
        {
            token.AttemptCount++;
            if (token.AttemptCount >= token.MaxAttempts) token.ConsumedAt = now;
            await context.SaveChangesAsync(cancellationToken);
            return (false, "Invalid or expired verification code or token.", token);
        }

        if (consumeOnSuccess)
        {
            token.ConsumedAt = now;
        }

        return (true, null, token);
    }

    public static string BuildSecurityCodeEmailHtml(string firstName, string subtitle, string introText, string code, string validityText) =>
        $@"
<div style=""font-family: 'Segoe UI', Arial, sans-serif; max-width: 600px; margin: 0 auto; background: #0B132B; color: #FFFFFF; border-radius: 12px; overflow: hidden; border: 1px solid #1E293B;"">
  <div style=""padding: 24px 32px; background: linear-gradient(135deg, #1D4ED8 0%, #1E40AF 100%);"">
    <h2 style=""margin: 0; font-size: 20px; font-weight: 700; letter-spacing: 0.05em;"">VERIPASS &bull; SOVEREIGN IDENTITY</h2>
    <p style=""margin: 6px 0 0 0; font-size: 13px; color: #BFDBFE;"">{subtitle}</p>
  </div>
  <div style=""padding: 32px;"">
    <p style=""font-size: 15px; color: #E2E8F0; margin-top: 0;"">Hello <strong>{firstName}</strong>,</p>
    <p style=""font-size: 14px; color: #94A3B8; line-height: 1.6;"">{introText}</p>
    <div style=""background: #1E293B; border: 1.5px dashed #3B82F6; border-radius: 8px; text-align: center; padding: 20px; margin: 28px 0;"">
      <span style=""font-size: 28px; font-weight: 800; letter-spacing: 4px; color: #60A5FA; font-family: monospace; word-break: break-all;"">{code}</span>
    </div>
    <p style=""font-size: 13px; color: #94A3B8; line-height: 1.5;"">
      This credential expires in <strong>{validityText}</strong>. Never share it with anyone.
    </p>
  </div>
</div>";
}

internal static class TokenLifecycleHelper
{
    public static RefreshToken CreateRefreshTokenEntity(
        ITokenService tokenService,
        Guid userId,
        string refreshTokenString,
        string? clientIp)
    {
        var expiryDays = tokenService.GetRefreshTokenExpiryDays();
        if (expiryDays <= 0) expiryDays = 7;

        return new RefreshToken
        {
            UserId = userId,
            TokenHash = tokenService.HashToken(refreshTokenString),
            ExpiresAt = DateTime.UtcNow.AddDays(expiryDays),
            CreatedByIp = clientIp
        };
    }

    public static async Task<int> RevokeActiveRefreshTokensAsync(
        IApplicationDbContext context,
        Guid userId,
        DateTime revokedAtUtc,
        CancellationToken cancellationToken)
    {
        var activeTokens = await context.RefreshTokens
            .Where(t => t.UserId == userId && !t.IsRevoked)
            .ToListAsync(cancellationToken);

        foreach (var token in activeTokens)
        {
            token.IsRevoked = true;
            token.RevokedAt = revokedAtUtc;
        }

        return activeTokens.Count;
    }
}

// DTOs
public record AuthResponseDto(
    string AccessToken,
    string RefreshToken,
    Guid UserId,
    string Email,
    string FullName,
    Guid? OrganizationId,
    string? OrganizationName,
    string Role,
    List<string> Permissions,
    bool MustChangePassword = false,
    bool RequiresMfa = false,
    string? MfaMethod = null,
    string? MfaTicket = null);

public record UserDto(
    Guid Id,
    string Email,
    string FirstName,
    string LastName,
    string? Phone,
    Guid? CurrentOrganizationId,
    string? Role,
    List<string> Permissions,
    bool MustChangePassword = false);

// 1. Register Command
public record RegisterCommand(
    string Email,
    string Password,
    string FirstName,
    string LastName,
    string OrganizationName,
    OrganizationType OrganizationType,
    string? Phone) : IRequest<Result<AuthResponseDto>>;

public class RegisterCommandValidator : AbstractValidator<RegisterCommand>
{
    public RegisterCommandValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress();
        RuleFor(x => x.Password).NotEmpty().MinimumLength(6);
        RuleFor(x => x.FirstName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.LastName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.OrganizationName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.OrganizationType).Must(t => t == OrganizationType.SUPPLIER || t == OrganizationType.BUYER)
            .WithMessage("Public self-registration is restricted to SUPPLIER and BUYER roles only.");
    }
}

public class RegisterCommandHandler : IRequestHandler<RegisterCommand, Result<AuthResponseDto>>
{
    private readonly IApplicationDbContext _context;
    private readonly ITokenService _tokenService;
    private readonly IPasswordHasher _passwordHasher;
    private readonly ICurrentUserService? _currentUserService;
    private readonly IEmailService? _emailService;

    public RegisterCommandHandler(
        IApplicationDbContext context,
        ITokenService tokenService,
        IPasswordHasher passwordHasher,
        ICurrentUserService? currentUserService = null,
        IEmailService? emailService = null)
    {
        _context = context;
        _tokenService = tokenService;
        _passwordHasher = passwordHasher;
        _currentUserService = currentUserService;
        _emailService = emailService;
    }

    public async Task<Result<AuthResponseDto>> Handle(RegisterCommand request, CancellationToken cancellationToken)
    {
        if (request.OrganizationType != OrganizationType.SUPPLIER && request.OrganizationType != OrganizationType.BUYER)
        {
            return Result<AuthResponseDto>.Failure("Self-registration is only allowed for Suppliers and Buyers. Internal accounts must be provisioned by Platform Administrators.");
        }

        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        if (await _context.Users.AnyAsync(u => u.Email == normalizedEmail, cancellationToken))
            return Result<AuthResponseDto>.Failure("An account with this email address already exists.");

        // 1. Create User
        var user = new User
        {
            Email = normalizedEmail,
            PasswordHash = _passwordHasher.HashPassword(request.Password),
            FirstName = request.FirstName.Trim(),
            LastName = request.LastName.Trim(),
            Phone = request.Phone,
            Status = "ACTIVE",
            EmailVerified = false,
            MustChangePassword = false
        };
        _context.Users.Add(user);

        // 2. Create Organization
        var organization = new Organization
        {
            Name = request.OrganizationName.Trim(),
            Type = request.OrganizationType,
            Email = normalizedEmail,
            Phone = request.Phone,
            IsActive = true
        };
        _context.Organizations.Add(organization);

        // 3. Create Business Entity for Organization (Suppliers only)
        if (request.OrganizationType == OrganizationType.SUPPLIER)
        {
            var businessNumber = $"VP-IN-{DateTime.UtcNow.Year}-{Random.Shared.Next(10000, 99999)}";
            var business = new Business
            {
                OrganizationId = organization.Id,
                BusinessIdNumber = businessNumber,
                LegalName = request.OrganizationName.Trim(),
                VerificationStatus = VerificationStatus.UNVERIFIED
            };
            _context.Businesses.Add(business);
        }

        // 4. Assign Member Role
        var roleName = request.OrganizationType == OrganizationType.BUYER ? "BUYER" : "SUPPLIER";
        var role = await _context.Roles.FirstOrDefaultAsync(r => r.Name == roleName, cancellationToken)
                   ?? await _context.Roles.FirstAsync(cancellationToken);

        var member = new OrganizationMember
        {
            OrganizationId = organization.Id,
            UserId = user.Id,
            RoleId = role.Id,
            Status = "ACTIVE"
        };
        _context.OrganizationMembers.Add(member);

        // 5. Generate Refresh Token
        var refreshTokenString = _tokenService.GenerateRefreshToken();
        var refreshToken = TokenLifecycleHelper.CreateRefreshTokenEntity(
            _tokenService,
            user.Id,
            refreshTokenString,
            _currentUserService?.ClientIpAddress);
        _context.RefreshTokens.Add(refreshToken);

        // 6. Audit Log
        _context.AuditLogs.Add(new AuditLog
        {
            UserId = user.Id,
            OrganizationId = organization.Id,
            Action = "USER_REGISTERED",
            ResourceType = "User",
            ResourceId = user.Id.ToString()
        });

        string? emailVerifyToken = null;
        if (_emailService != null)
        {
            emailVerifyToken = VerificationChallengeHelper.GenerateSecureToken();
            await VerificationChallengeHelper.IssueChallengeAsync(
                _context,
                user.Id,
                normalizedEmail,
                VerificationChallengeHelper.PurposeEmailVerify,
                emailVerifyToken,
                TimeSpan.FromHours(24),
                5,
                null,
                _currentUserService?.ClientIpAddress,
                cancellationToken);
        }

        await _context.SaveChangesAsync(cancellationToken);

        if (_emailService != null && emailVerifyToken != null)
        {
            try
            {
                var body = VerificationChallengeHelper.BuildSecurityCodeEmailHtml(
                    user.FirstName,
                    "Email Verification",
                    "Welcome to VERIPASS. Use the verification token below to confirm your email address:",
                    emailVerifyToken,
                    "24 hours");
                await _emailService.SendEmailAsync(user.Email, "VERIPASS - Verify Your Email Address", body, cancellationToken);
            }
            catch { }
        }

        var permissions = await _context.RolePermissions
            .Where(rp => rp.RoleId == role.Id)
            .Select(rp => rp.Permission.Code)
            .ToListAsync(cancellationToken);

        var accessToken = _tokenService.GenerateAccessToken(user, organization, role, permissions);

        return Result<AuthResponseDto>.Success(new AuthResponseDto(
            accessToken,
            refreshTokenString,
            user.Id,
            user.Email,
            $"{user.FirstName} {user.LastName}",
            organization.Id,
            organization.Name,
            role.Name,
            permissions,
            user.MustChangePassword
        ));
    }
}

// 2. Login Command
public record LoginCommand(string Email, string Password) : IRequest<Result<AuthResponseDto>>;

public class LoginCommandHandler : IRequestHandler<LoginCommand, Result<AuthResponseDto>>
{
    private readonly IApplicationDbContext _context;
    private readonly ITokenService _tokenService;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IEmailService? _emailService;
    private readonly ICurrentUserService? _currentUserService;

    public LoginCommandHandler(
        IApplicationDbContext context,
        ITokenService tokenService,
        IPasswordHasher passwordHasher,
        IEmailService? emailService = null,
        ICurrentUserService? currentUserService = null)
    {
        _context = context;
        _tokenService = tokenService;
        _passwordHasher = passwordHasher;
        _emailService = emailService;
        _currentUserService = currentUserService;
    }

    public async Task<Result<AuthResponseDto>> Handle(LoginCommand request, CancellationToken cancellationToken)
    {
        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var user = await _context.Users
            .Include(u => u.Memberships)
                .ThenInclude(m => m.Organization)
            .Include(u => u.Memberships)
                .ThenInclude(m => m.Role)
            .FirstOrDefaultAsync(u => u.Email == normalizedEmail, cancellationToken);

        if (user == null || !_passwordHasher.VerifyPassword(request.Password, user.PasswordHash))
            return Result<AuthResponseDto>.Failure("Invalid email or password.");

        if (user.IsDeleted)
            return Result<AuthResponseDto>.Failure("This account has been deactivated or deleted. Please contact platform administration.");

        if (string.Equals(user.Status, "SUSPENDED", StringComparison.OrdinalIgnoreCase))
            return Result<AuthResponseDto>.Failure("Your account has been suspended. Please contact platform administration.");

        if (!string.Equals(user.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase))
            return Result<AuthResponseDto>.Failure("Your account is currently inactive. Please contact platform administration.");

        var currentMembership = user.Memberships.FirstOrDefault(m => m.Status == "ACTIVE");
        var organization = currentMembership?.Organization;
        var role = currentMembership?.Role;

        // --- MFA CHALLENGE ENFORCEMENT ---
        if (user.MfaEnabled)
        {
            var otpCode = VerificationChallengeHelper.GenerateNumericOtp();
            var ticket = VerificationChallengeHelper.GenerateSecureToken(32);

            await VerificationChallengeHelper.IssueChallengeAsync(
                _context,
                user.Id,
                normalizedEmail,
                VerificationChallengeHelper.PurposeMfaLogin,
                otpCode,
                TimeSpan.FromMinutes(10),
                5,
                VerificationChallengeHelper.HashSecret(ticket),
                _currentUserService?.ClientIpAddress,
                cancellationToken);

            await _context.SaveChangesAsync(cancellationToken);

            var emailBody = VerificationChallengeHelper.BuildSecurityCodeEmailHtml(
                user.FirstName,
                "Multi-Factor Authentication Security Challenge",
                "A sign-in attempt was detected for your account on the VERIPASS Network. To complete authentication, enter the verification code below:",
                otpCode,
                "10 minutes");

            try
            {
                if (_emailService != null)
                {
                    await _emailService.SendEmailAsync(user.Email, "VERIPASS Multi-Factor Verification Code", emailBody, cancellationToken);
                }
            }
            catch { }

            return Result<AuthResponseDto>.Success(new AuthResponseDto(
                "",
                "",
                user.Id,
                user.Email,
                $"{user.FirstName} {user.LastName}",
                organization?.Id,
                organization?.Name,
                role?.Name ?? "USER",
                new List<string>(),
                false,
                RequiresMfa: true,
                MfaMethod: "EMAIL",
                MfaTicket: ticket
            ));
        }

        user.LastLoginAt = DateTime.UtcNow;

        var permissions = role != null
            ? await _context.RolePermissions
                .Where(rp => rp.RoleId == role.Id)
                .Select(rp => rp.Permission.Code)
                .ToListAsync(cancellationToken)
            : new List<string>();

        var refreshTokenString = _tokenService.GenerateRefreshToken();
        _context.RefreshTokens.Add(TokenLifecycleHelper.CreateRefreshTokenEntity(
            _tokenService,
            user.Id,
            refreshTokenString,
            _currentUserService?.ClientIpAddress));

        _context.AuditLogs.Add(new AuditLog
        {
            UserId = user.Id,
            OrganizationId = organization?.Id,
            Action = "USER_LOGIN",
            ResourceType = "User",
            ResourceId = user.Id.ToString()
        });

        await _context.SaveChangesAsync(cancellationToken);

        var accessToken = _tokenService.GenerateAccessToken(user, organization, role, permissions);

        return Result<AuthResponseDto>.Success(new AuthResponseDto(
            accessToken,
            refreshTokenString,
            user.Id,
            user.Email,
            $"{user.FirstName} {user.LastName}",
            organization?.Id,
            organization?.Name,
            role?.Name ?? "USER",
            permissions,
            user.MustChangePassword
        ));
    }
}

// 3. Refresh Token Command
public record RefreshTokenCommand(string RefreshToken) : IRequest<Result<AuthResponseDto>>;

public class RefreshTokenCommandValidator : AbstractValidator<RefreshTokenCommand>
{
    public RefreshTokenCommandValidator()
    {
        RuleFor(x => x.RefreshToken)
            .NotEmpty()
            .WithMessage("Refresh token is required.");
    }
}

public class RefreshTokenCommandHandler : IRequestHandler<RefreshTokenCommand, Result<AuthResponseDto>>
{
    private static readonly SemaphoreSlim[] LockStripes = Enumerable
        .Range(0, 64)
        .Select(_ => new SemaphoreSlim(1, 1))
        .ToArray();

    private readonly IApplicationDbContext _context;
    private readonly ITokenService _tokenService;
    private readonly ICurrentUserService? _currentUserService;

    public RefreshTokenCommandHandler(
        IApplicationDbContext context,
        ITokenService tokenService,
        ICurrentUserService? currentUserService = null)
    {
        _context = context;
        _tokenService = tokenService;
        _currentUserService = currentUserService;
    }

    public async Task<Result<AuthResponseDto>> Handle(RefreshTokenCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
            return Result<AuthResponseDto>.Failure("Refresh token is required.");

        var hashed = _tokenService.HashToken(request.RefreshToken);
        var stripeIndex = (hashed.GetHashCode(StringComparison.Ordinal) & 0x7FFFFFFF) % LockStripes.Length;
        var stripe = LockStripes[stripeIndex];

        await stripe.WaitAsync(cancellationToken);
        try
        {
            var existingToken = await _context.RefreshTokens
                .Include(t => t.User)
                    .ThenInclude(u => u.Memberships)
                        .ThenInclude(m => m.Organization)
                .Include(t => t.User)
                    .ThenInclude(u => u.Memberships)
                        .ThenInclude(m => m.Role)
                .FirstOrDefaultAsync(t => t.TokenHash == hashed, cancellationToken);

            if (existingToken == null)
                return Result<AuthResponseDto>.Failure("Invalid or expired refresh token.");

            var now = DateTime.UtcNow;

            // Reuse detection: if a rotated/revoked refresh token is presented again, revoke all active sessions for the user
            if (existingToken.IsRevoked)
            {
                await TokenLifecycleHelper.RevokeActiveRefreshTokensAsync(_context, existingToken.UserId, now, cancellationToken);
                _context.AuditLogs.Add(new AuditLog
                {
                    UserId = existingToken.UserId,
                    Action = "REFRESH_TOKEN_REUSE_DETECTED",
                    Category = "SECURITY",
                    ResourceType = "RefreshToken",
                    ResourceId = existingToken.Id.ToString(),
                    Result = "DENIED",
                    IpAddress = _currentUserService?.ClientIpAddress
                });

                try
                {
                    await _context.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateConcurrencyException)
                {
                    // Another concurrent request already revoked tokens
                }

                return Result<AuthResponseDto>.Failure("Refresh token has already been used or revoked.");
            }

            if (now >= existingToken.ExpiresAt)
                return Result<AuthResponseDto>.Failure("Invalid or expired refresh token.");

            var user = existingToken.User;
            if (user.IsDeleted || !string.Equals(user.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase))
            {
                existingToken.IsRevoked = true;
                existingToken.RevokedAt = now;
                await _context.SaveChangesAsync(cancellationToken);
                return Result<AuthResponseDto>.Failure("Account is not active or has been suspended.");
            }

            var currentMembership = user.Memberships.FirstOrDefault(m => string.Equals(m.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase));
            var organization = currentMembership?.Organization;
            var role = currentMembership?.Role;

            var permissions = role != null
                ? await _context.RolePermissions
                    .Where(rp => rp.RoleId == role.Id)
                    .Select(rp => rp.Permission.Code)
                    .ToListAsync(cancellationToken)
                : new List<string>();

            var newRefreshTokenString = _tokenService.GenerateRefreshToken();
            var newRefreshTokenEntity = TokenLifecycleHelper.CreateRefreshTokenEntity(
                _tokenService,
                user.Id,
                newRefreshTokenString,
                _currentUserService?.ClientIpAddress);

            existingToken.IsRevoked = true;
            existingToken.RevokedAt = now;
            existingToken.ReplacedByToken = newRefreshTokenEntity.TokenHash;

            _context.RefreshTokens.Add(newRefreshTokenEntity);

            try
            {
                await _context.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                return Result<AuthResponseDto>.Failure("Invalid or expired refresh token.");
            }

            var newAccessToken = _tokenService.GenerateAccessToken(user, organization, role, permissions);

            return Result<AuthResponseDto>.Success(new AuthResponseDto(
                newAccessToken,
                newRefreshTokenString,
                user.Id,
                user.Email,
                $"{user.FirstName} {user.LastName}",
                organization?.Id,
                organization?.Name,
                role?.Name ?? "USER",
                permissions,
                user.MustChangePassword
            ));
        }
        finally
        {
            stripe.Release();
        }
    }
}

// 4. Get Current User Query
public record GetCurrentUserQuery : IRequest<Result<UserDto>>;

public class GetCurrentUserQueryHandler : IRequestHandler<GetCurrentUserQuery, Result<UserDto>>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUserService;

    public GetCurrentUserQueryHandler(IApplicationDbContext context, ICurrentUserService currentUserService)
    {
        _context = context;
        _currentUserService = currentUserService;
    }

    public async Task<Result<UserDto>> Handle(GetCurrentUserQuery request, CancellationToken cancellationToken)
    {
        if (!_currentUserService.UserId.HasValue)
            return Result<UserDto>.Failure("Authentication required.");

        var user = await _context.Users
            .Include(u => u.Memberships)
                .ThenInclude(m => m.Role)
            .FirstOrDefaultAsync(u => u.Id == _currentUserService.UserId.Value && !u.IsDeleted, cancellationToken);

        if (user == null)
            return Result<UserDto>.Failure("User not found.");

        var role = user.Memberships.FirstOrDefault(m => string.Equals(m.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase))?.Role?.Name
            ?? user.Memberships.FirstOrDefault()?.Role?.Name;
        var permissions = _currentUserService.Permissions.ToList();

        return Result<UserDto>.Success(new UserDto(
            user.Id,
            user.Email,
            user.FirstName,
            user.LastName,
            user.Phone,
            _currentUserService.OrganizationId,
            role,
            permissions,
            user.MustChangePassword
        ));
    }
}

// 5. Logout Command
public record LogoutCommand(string? RefreshToken) : IRequest<Result<bool>>;

public class LogoutCommandHandler : IRequestHandler<LogoutCommand, Result<bool>>
{
    private readonly IApplicationDbContext _context;
    private readonly ITokenService _tokenService;
    private readonly ICurrentUserService? _currentUserService;

    public LogoutCommandHandler(
        IApplicationDbContext context,
        ITokenService tokenService,
        ICurrentUserService? currentUserService = null)
    {
        _context = context;
        _tokenService = tokenService;
        _currentUserService = currentUserService;
    }

    public async Task<Result<bool>> Handle(LogoutCommand request, CancellationToken cancellationToken)
    {
        var currentUserId = _currentUserService?.UserId;
        if (!currentUserId.HasValue)
            return Result<bool>.Failure("Authentication required.");

        var now = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            var hash = _tokenService.HashToken(request.RefreshToken);
            var token = await _context.RefreshTokens
                .FirstOrDefaultAsync(t => t.TokenHash == hash && t.UserId == currentUserId.Value, cancellationToken);

            if (token != null && !token.IsRevoked)
            {
                token.IsRevoked = true;
                token.RevokedAt = now;
            }
        }
        else
        {
            await TokenLifecycleHelper.RevokeActiveRefreshTokensAsync(_context, currentUserId.Value, now, cancellationToken);
        }

        _context.AuditLogs.Add(new AuditLog
        {
            UserId = currentUserId.Value,
            OrganizationId = _currentUserService?.OrganizationId,
            Action = "USER_LOGOUT",
            Category = "SECURITY",
            ResourceType = "User",
            ResourceId = currentUserId.Value.ToString(),
            IpAddress = _currentUserService?.ClientIpAddress
        });

        await _context.SaveChangesAsync(cancellationToken);
        return Result<bool>.Success(true);
    }
}

// 6. Forgot Password Command
public record ForgotPasswordCommand(string Email) : IRequest<Result<bool>>;

public class ForgotPasswordCommandValidator : AbstractValidator<ForgotPasswordCommand>
{
    public ForgotPasswordCommandValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress();
    }
}

public class ForgotPasswordCommandHandler : IRequestHandler<ForgotPasswordCommand, Result<bool>>
{
    private readonly IApplicationDbContext _context;
    private readonly IEmailService _emailService;
    private readonly ICurrentUserService? _currentUserService;

    public ForgotPasswordCommandHandler(
        IApplicationDbContext context,
        IEmailService emailService,
        ICurrentUserService? currentUserService = null)
    {
        _context = context;
        _emailService = emailService;
        _currentUserService = currentUserService;
    }

    public async Task<Result<bool>> Handle(ForgotPasswordCommand request, CancellationToken cancellationToken)
    {
        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var user = await _context.Users
            .FirstOrDefaultAsync(u => u.Email == normalizedEmail && !u.IsDeleted, cancellationToken);

        // Always return success even if user does not exist to prevent account enumeration
        if (user == null || !string.Equals(user.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase))
            return Result<bool>.Success(true);

        var cooldownError = await VerificationChallengeHelper.CheckCooldownAsync(
            _context,
            normalizedEmail,
            VerificationChallengeHelper.PurposePasswordReset,
            TimeSpan.FromSeconds(60),
            5,
            TimeSpan.FromMinutes(15),
            cancellationToken);

        if (cooldownError != null)
            return Result<bool>.Success(true);

        var resetToken = VerificationChallengeHelper.GenerateSecureToken(32);
        await VerificationChallengeHelper.IssueChallengeAsync(
            _context,
            user.Id,
            normalizedEmail,
            VerificationChallengeHelper.PurposePasswordReset,
            resetToken,
            TimeSpan.FromMinutes(15),
            5,
            null,
            _currentUserService?.ClientIpAddress,
            cancellationToken);

        _context.AuditLogs.Add(new AuditLog
        {
            UserId = user.Id,
            Action = "PASSWORD_RESET_REQUESTED",
            Category = "SECURITY",
            ResourceType = "User",
            ResourceId = user.Id.ToString(),
            IpAddress = _currentUserService?.ClientIpAddress
        });

        await _context.SaveChangesAsync(cancellationToken);

        var emailBody = VerificationChallengeHelper.BuildSecurityCodeEmailHtml(
            user.FirstName,
            "Password Reset Request",
            "A password reset was requested for your VERIPASS account. Use this single-use reset token to set a new password:",
            resetToken,
            "15 minutes");

        try
        {
            await _emailService.SendEmailAsync(user.Email, "VERIPASS - Password Reset Request", emailBody, cancellationToken);
        }
        catch { }

        return Result<bool>.Success(true);
    }
}

// 7. Reset Password Command
public record ResetPasswordCommand(string Email, string Token, string NewPassword) : IRequest<Result<bool>>;

public class ResetPasswordCommandValidator : AbstractValidator<ResetPasswordCommand>
{
    public ResetPasswordCommandValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress();
        RuleFor(x => x.Token).NotEmpty().WithMessage("Reset token is required.");
        RuleFor(x => x.NewPassword).NotEmpty().MinimumLength(8)
            .WithMessage("New password must be at least 8 characters long.");
    }
}

public class ResetPasswordCommandHandler : IRequestHandler<ResetPasswordCommand, Result<bool>>
{
    private readonly IApplicationDbContext _context;
    private readonly IPasswordHasher _passwordHasher;
    private readonly ICurrentUserService? _currentUserService;

    public ResetPasswordCommandHandler(
        IApplicationDbContext context,
        IPasswordHasher passwordHasher,
        ICurrentUserService? currentUserService = null)
    {
        _context = context;
        _passwordHasher = passwordHasher;
        _currentUserService = currentUserService;
    }

    public async Task<Result<bool>> Handle(ResetPasswordCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Token) || string.IsNullOrWhiteSpace(request.NewPassword))
            return Result<bool>.Failure("Invalid or expired password reset token.");

        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var user = await _context.Users
            .FirstOrDefaultAsync(u => u.Email == normalizedEmail && !u.IsDeleted, cancellationToken);

        if (user == null || !string.Equals(user.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase))
            return Result<bool>.Failure("Invalid or expired password reset token.");

        var (isValid, _, _) = await VerificationChallengeHelper.VerifyChallengeAsync(
            _context,
            normalizedEmail,
            VerificationChallengeHelper.PurposePasswordReset,
            request.Token,
            null,
            consumeOnSuccess: true,
            cancellationToken);

        if (!isValid)
            return Result<bool>.Failure("Invalid or expired password reset token.");

        var now = DateTime.UtcNow;
        user.PasswordHash = _passwordHasher.HashPassword(request.NewPassword);
        user.MustChangePassword = false;
        user.UpdatedAt = now;

        await TokenLifecycleHelper.RevokeActiveRefreshTokensAsync(_context, user.Id, now, cancellationToken);

        _context.AuditLogs.Add(new AuditLog
        {
            UserId = user.Id,
            Action = "PASSWORD_RESET_COMPLETED",
            Category = "SECURITY",
            ResourceType = "User",
            ResourceId = user.Id.ToString(),
            IpAddress = _currentUserService?.ClientIpAddress
        });

        await _context.SaveChangesAsync(cancellationToken);
        return Result<bool>.Success(true);
    }
}

// 8. Verify Email Command
public record VerifyEmailCommand(string Email, string Token) : IRequest<Result<bool>>;

public class VerifyEmailCommandValidator : AbstractValidator<VerifyEmailCommand>
{
    public VerifyEmailCommandValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress();
        RuleFor(x => x.Token).NotEmpty().WithMessage("Verification token is required.");
    }
}

public class VerifyEmailCommandHandler : IRequestHandler<VerifyEmailCommand, Result<bool>>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService? _currentUserService;

    public VerifyEmailCommandHandler(
        IApplicationDbContext context,
        ICurrentUserService? currentUserService = null)
    {
        _context = context;
        _currentUserService = currentUserService;
    }

    public async Task<Result<bool>> Handle(VerifyEmailCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Token))
            return Result<bool>.Failure("Invalid or expired email verification token.");

        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var user = await _context.Users
            .FirstOrDefaultAsync(u => u.Email == normalizedEmail && !u.IsDeleted, cancellationToken);

        if (user == null)
            return Result<bool>.Failure("Invalid or expired email verification token.");

        var (isValid, _, _) = await VerificationChallengeHelper.VerifyChallengeAsync(
            _context,
            normalizedEmail,
            VerificationChallengeHelper.PurposeEmailVerify,
            request.Token,
            null,
            consumeOnSuccess: true,
            cancellationToken);

        if (!isValid)
            return Result<bool>.Failure("Invalid or expired email verification token.");

        user.EmailVerified = true;
        user.UpdatedAt = DateTime.UtcNow;

        _context.AuditLogs.Add(new AuditLog
        {
            UserId = user.Id,
            Action = "EMAIL_VERIFIED",
            Category = "SECURITY",
            ResourceType = "User",
            ResourceId = user.Id.ToString(),
            IpAddress = _currentUserService?.ClientIpAddress
        });

        await _context.SaveChangesAsync(cancellationToken);
        return Result<bool>.Success(true);
    }
}

// 9. Send OTP Command
public record SendOtpCommand(string Phone) : IRequest<Result<bool>>;

public class SendOtpCommandValidator : AbstractValidator<SendOtpCommand>
{
    public SendOtpCommandValidator()
    {
        RuleFor(x => x.Phone)
            .NotEmpty()
            .Must(p => VerificationChallengeHelper.NormalizePhone(p).TrimStart('+').Length >= 10)
            .WithMessage("Valid phone number is required.");
    }
}

public class SendOtpCommandHandler : IRequestHandler<SendOtpCommand, Result<bool>>
{
    private readonly IApplicationDbContext _context;
    private readonly ISmsNotificationService _smsService;
    private readonly ICurrentUserService? _currentUserService;

    public SendOtpCommandHandler(
        IApplicationDbContext context,
        ISmsNotificationService smsService,
        ICurrentUserService? currentUserService = null)
    {
        _context = context;
        _smsService = smsService;
        _currentUserService = currentUserService;
    }

    public async Task<Result<bool>> Handle(SendOtpCommand request, CancellationToken cancellationToken)
    {
        var normalizedPhone = VerificationChallengeHelper.NormalizePhone(request.Phone);
        if (normalizedPhone.TrimStart('+').Length < 10)
            return Result<bool>.Failure("Valid phone number is required.");

        var cooldownError = await VerificationChallengeHelper.CheckCooldownAsync(
            _context,
            normalizedPhone,
            VerificationChallengeHelper.PurposePhoneOtp,
            TimeSpan.FromSeconds(60),
            5,
            TimeSpan.FromMinutes(15),
            cancellationToken);

        if (cooldownError != null)
            return Result<bool>.Failure(cooldownError);

        Guid? userId = _currentUserService?.UserId;
        if (!userId.HasValue)
        {
            userId = await _context.Users
                .Where(u => u.Phone == request.Phone.Trim() || u.Phone == normalizedPhone)
                .Select(u => (Guid?)u.Id)
                .FirstOrDefaultAsync(cancellationToken);
        }

        var otp = VerificationChallengeHelper.GenerateNumericOtp();
        await VerificationChallengeHelper.IssueChallengeAsync(
            _context,
            userId,
            normalizedPhone,
            VerificationChallengeHelper.PurposePhoneOtp,
            otp,
            TimeSpan.FromMinutes(5),
            5,
            null,
            _currentUserService?.ClientIpAddress,
            cancellationToken);

        await _context.SaveChangesAsync(cancellationToken);

        await _smsService.SendSmsAsync(
            normalizedPhone,
            $"Your VERIPASS verification code is {otp}. It is valid for 5 minutes.",
            "VERIPASS_PHONE_OTP",
            cancellationToken);

        return Result<bool>.Success(true);
    }
}

// 10. Verify OTP Command
public record VerifyOtpCommand(string Phone, string Otp) : IRequest<Result<bool>>;

public class VerifyOtpCommandValidator : AbstractValidator<VerifyOtpCommand>
{
    public VerifyOtpCommandValidator()
    {
        RuleFor(x => x.Phone).NotEmpty();
        RuleFor(x => x.Otp).NotEmpty().Length(6).Matches(@"^\d{6}$")
            .WithMessage("A valid 6-digit OTP code is required.");
    }
}

public class VerifyOtpCommandHandler : IRequestHandler<VerifyOtpCommand, Result<bool>>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService? _currentUserService;

    public VerifyOtpCommandHandler(
        IApplicationDbContext context,
        ICurrentUserService? currentUserService = null)
    {
        _context = context;
        _currentUserService = currentUserService;
    }

    public async Task<Result<bool>> Handle(VerifyOtpCommand request, CancellationToken cancellationToken)
    {
        var normalizedPhone = VerificationChallengeHelper.NormalizePhone(request.Phone);
        if (string.IsNullOrWhiteSpace(normalizedPhone) || string.IsNullOrWhiteSpace(request.Otp))
            return Result<bool>.Failure("Invalid or expired OTP.");

        var (isValid, error, token) = await VerificationChallengeHelper.VerifyChallengeAsync(
            _context,
            normalizedPhone,
            VerificationChallengeHelper.PurposePhoneOtp,
            request.Otp,
            null,
            consumeOnSuccess: true,
            cancellationToken);

        if (!isValid)
            return Result<bool>.Failure(error ?? "Invalid or expired OTP.");

        var targetUserId = token?.UserId ?? _currentUserService?.UserId;
        if (targetUserId.HasValue)
        {
            var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == targetUserId.Value, cancellationToken);
            if (user != null)
            {
                user.PhoneVerified = true;
                user.UpdatedAt = DateTime.UtcNow;
            }
        }

        _context.AuditLogs.Add(new AuditLog
        {
            UserId = targetUserId,
            Action = "PHONE_OTP_VERIFIED",
            Category = "SECURITY",
            ResourceType = "Phone",
            ResourceId = normalizedPhone,
            IpAddress = _currentUserService?.ClientIpAddress
        });

        await _context.SaveChangesAsync(cancellationToken);
        return Result<bool>.Success(true);
    }
}

// 11. Change Password Command
public record ChangePasswordCommand(string? CurrentPassword, string NewPassword) : IRequest<Result<bool>>;

public class ChangePasswordCommandValidator : AbstractValidator<ChangePasswordCommand>
{
    public ChangePasswordCommandValidator()
    {
        RuleFor(x => x.NewPassword).NotEmpty().MinimumLength(8)
            .WithMessage("New password must be at least 8 characters long.");
    }
}

public class ChangePasswordCommandHandler : IRequestHandler<ChangePasswordCommand, Result<bool>>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUserService;
    private readonly IPasswordHasher _passwordHasher;

    public ChangePasswordCommandHandler(IApplicationDbContext context, ICurrentUserService currentUserService, IPasswordHasher passwordHasher)
    {
        _context = context;
        _currentUserService = currentUserService;
        _passwordHasher = passwordHasher;
    }

    public async Task<Result<bool>> Handle(ChangePasswordCommand request, CancellationToken cancellationToken)
    {
        User? user = null;
        if (_currentUserService.UserId.HasValue)
        {
            user = await _context.Users.FirstOrDefaultAsync(u => u.Id == _currentUserService.UserId.Value, cancellationToken);
        }

        if (user == null && !string.IsNullOrWhiteSpace(_currentUserService.UserEmail))
        {
            var claimEmail = _currentUserService.UserEmail.Trim().ToLowerInvariant();
            user = await _context.Users.FirstOrDefaultAsync(u => u.Email == claimEmail, cancellationToken);
        }

        if (user == null || user.IsDeleted || !string.Equals(user.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase))
            return Result<bool>.Failure("User account is not accessible or not active.");

        // If user is not required to change password, verify current password
        if (!user.MustChangePassword)
        {
            if (string.IsNullOrEmpty(request.CurrentPassword) || !_passwordHasher.VerifyPassword(request.CurrentPassword, user.PasswordHash))
                return Result<bool>.Failure("Current password is incorrect.");
        }
        else if (!string.IsNullOrEmpty(request.CurrentPassword))
        {
            if (!_passwordHasher.VerifyPassword(request.CurrentPassword, user.PasswordHash))
                return Result<bool>.Failure("Current password is incorrect.");
        }

        user.PasswordHash = _passwordHasher.HashPassword(request.NewPassword);
        user.MustChangePassword = false;
        user.UpdatedAt = DateTime.UtcNow;

        await TokenLifecycleHelper.RevokeActiveRefreshTokensAsync(_context, user.Id, DateTime.UtcNow, cancellationToken);

        _context.AuditLogs.Add(new AuditLog
        {
            UserId = user.Id,
            OrganizationId = user.Memberships.FirstOrDefault()?.OrganizationId ?? _currentUserService.OrganizationId,
            Action = "PASSWORD_CHANGED",
            ResourceType = "User",
            ResourceId = user.Id.ToString()
        });

        await _context.SaveChangesAsync(cancellationToken);
        return Result<bool>.Success(true);
    }
}

// 11b. Toggle MFA Command
public record ToggleMfaCommand(bool Enable, string? Method, string? VerificationCode) : IRequest<Result<MfaStatusDto>>;
public record MfaStatusDto(bool MfaEnabled, string Method, string Message);

public class ToggleMfaCommandHandler : IRequestHandler<ToggleMfaCommand, Result<MfaStatusDto>>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUserService;

    public ToggleMfaCommandHandler(IApplicationDbContext context, ICurrentUserService currentUserService)
    {
        _context = context;
        _currentUserService = currentUserService;
    }

    public async Task<Result<MfaStatusDto>> Handle(ToggleMfaCommand request, CancellationToken cancellationToken)
    {
        if (!_currentUserService.UserId.HasValue)
            return Result<MfaStatusDto>.Failure("Authentication required.");

        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == _currentUserService.UserId.Value && !u.IsDeleted, cancellationToken);
        if (user == null || !string.Equals(user.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase))
            return Result<MfaStatusDto>.Failure("User account is not active.");

        if (request.Enable)
        {
            if (string.IsNullOrWhiteSpace(request.VerificationCode))
                return Result<MfaStatusDto>.Failure("Verification code is required to enable Multi-Factor Authentication.");

            var (isValid, error, _) = await VerificationChallengeHelper.VerifyChallengeAsync(
                _context,
                user.Email,
                VerificationChallengeHelper.PurposeMfaEnroll,
                request.VerificationCode,
                null,
                consumeOnSuccess: true,
                cancellationToken);

            if (!isValid)
                return Result<MfaStatusDto>.Failure(error ?? "Invalid or expired verification code.");
        }

        user.MfaEnabled = request.Enable;
        user.MfaPreferredMethod = "EMAIL";
        user.MfaOtpCode = null;
        user.MfaOtpExpiresAt = null;
        user.UpdatedAt = DateTime.UtcNow;

        _context.AuditLogs.Add(new AuditLog
        {
            UserId = user.Id,
            Action = request.Enable ? "MFA_ENABLED" : "MFA_DISABLED",
            Category = "SECURITY",
            ResourceType = "User",
            ResourceId = user.Id.ToString(),
            NewValuesJson = $"{{\"mfaEnabled\":{request.Enable.ToString().ToLower()},\"method\":\"EMAIL\"}}",
            IpAddress = _currentUserService.ClientIpAddress
        });

        await _context.SaveChangesAsync(cancellationToken);

        var msg = request.Enable
            ? "Multi-Factor Authentication enabled successfully. Two-factor challenge will be required on next login."
            : "Multi-Factor Authentication has been disabled.";

        return Result<MfaStatusDto>.Success(new MfaStatusDto(user.MfaEnabled, "EMAIL", msg));
    }
}

// 11d. Send MFA OTP Command (To Registered Email)
public record SendMfaOtpCommand(string? Email, string? Ticket = null) : IRequest<Result<bool>>;

public class SendMfaOtpCommandHandler : IRequestHandler<SendMfaOtpCommand, Result<bool>>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUserService;
    private readonly IEmailService _emailService;

    public SendMfaOtpCommandHandler(IApplicationDbContext context, ICurrentUserService currentUserService, IEmailService emailService)
    {
        _context = context;
        _currentUserService = currentUserService;
        _emailService = emailService;
    }

    public async Task<Result<bool>> Handle(SendMfaOtpCommand request, CancellationToken cancellationToken)
    {
        User? user = null;
        string purpose;
        string? ticketHash = null;

        if (_currentUserService.UserId.HasValue)
        {
            user = await _context.Users
                .FirstOrDefaultAsync(u => u.Id == _currentUserService.UserId.Value && !u.IsDeleted, cancellationToken);
            purpose = VerificationChallengeHelper.PurposeMfaEnroll;
        }
        else
        {
            if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Ticket))
                return Result<bool>.Failure("Authentication or a valid MFA login ticket is required.");

            var normalized = request.Email.Trim().ToLowerInvariant();
            user = await _context.Users
                .FirstOrDefaultAsync(u => u.Email == normalized && !u.IsDeleted, cancellationToken);

            if (user == null || !user.MfaEnabled)
                return Result<bool>.Failure("Invalid MFA verification request.");

            var now = DateTime.UtcNow;
            var activeChallenge = await _context.VerificationTokens
                .Where(t => t.Identifier == normalized
                    && t.Purpose == VerificationChallengeHelper.PurposeMfaLogin
                    && t.ConsumedAt == null
                    && t.ExpiresAt > now)
                .OrderByDescending(t => t.CreatedAt)
                .FirstOrDefaultAsync(cancellationToken);

            if (activeChallenge == null
                || string.IsNullOrEmpty(activeChallenge.SessionTicketHash)
                || !VerificationChallengeHelper.VerifySecretHash(request.Ticket.Trim(), activeChallenge.SessionTicketHash))
            {
                return Result<bool>.Failure("MFA login session has expired. Please sign in again.");
            }

            purpose = VerificationChallengeHelper.PurposeMfaLogin;
            ticketHash = activeChallenge.SessionTicketHash;
        }

        if (user == null || !string.Equals(user.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase))
            return Result<bool>.Failure("User account is not active.");

        var cooldownError = await VerificationChallengeHelper.CheckCooldownAsync(
            _context,
            user.Email,
            purpose,
            TimeSpan.FromSeconds(60),
            5,
            TimeSpan.FromMinutes(15),
            cancellationToken);

        if (cooldownError != null)
            return Result<bool>.Failure(cooldownError);

        var otpCode = VerificationChallengeHelper.GenerateNumericOtp();
        await VerificationChallengeHelper.IssueChallengeAsync(
            _context,
            user.Id,
            user.Email,
            purpose,
            otpCode,
            TimeSpan.FromMinutes(10),
            5,
            ticketHash,
            _currentUserService.ClientIpAddress,
            cancellationToken);

        await _context.SaveChangesAsync(cancellationToken);

        var emailBody = VerificationChallengeHelper.BuildSecurityCodeEmailHtml(
            user.FirstName,
            "Multi-Factor Verification Code",
            "Use the 6-digit security verification code below for your VERIPASS account:",
            otpCode,
            "10 minutes");

        try
        {
            await _emailService.SendEmailAsync(user.Email, "VERIPASS Security Verification Code", emailBody, cancellationToken);
        }
        catch { }

        return Result<bool>.Success(true);
    }
}

// 11e. Verify MFA Login Command
public record VerifyMfaLoginCommand(string Email, string Code, string? Ticket) : IRequest<Result<AuthResponseDto>>;

public class VerifyMfaLoginCommandValidator : AbstractValidator<VerifyMfaLoginCommand>
{
    public VerifyMfaLoginCommandValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress();
        RuleFor(x => x.Code).NotEmpty().Length(6).Matches(@"^\d{6}$")
            .WithMessage("A valid 6-digit verification code is required.");
        RuleFor(x => x.Ticket).NotEmpty().WithMessage("MFA session ticket is required.");
    }
}

public class VerifyMfaLoginCommandHandler : IRequestHandler<VerifyMfaLoginCommand, Result<AuthResponseDto>>
{
    private readonly IApplicationDbContext _context;
    private readonly ITokenService _tokenService;
    private readonly ICurrentUserService? _currentUserService;

    public VerifyMfaLoginCommandHandler(
        IApplicationDbContext context,
        ITokenService tokenService,
        ICurrentUserService? currentUserService = null)
    {
        _context = context;
        _tokenService = tokenService;
        _currentUserService = currentUserService;
    }

    public async Task<Result<AuthResponseDto>> Handle(VerifyMfaLoginCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Code) || string.IsNullOrWhiteSpace(request.Ticket))
            return Result<AuthResponseDto>.Failure("Invalid or expired verification challenge.");

        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var user = await _context.Users
            .Include(u => u.Memberships).ThenInclude(m => m.Organization)
            .Include(u => u.Memberships).ThenInclude(m => m.Role)
            .FirstOrDefaultAsync(u => u.Email == normalizedEmail && !u.IsDeleted, cancellationToken);

        if (user == null || !string.Equals(user.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase))
            return Result<AuthResponseDto>.Failure("Invalid or expired verification code.");

        var (isValid, error, _) = await VerificationChallengeHelper.VerifyChallengeAsync(
            _context,
            normalizedEmail,
            VerificationChallengeHelper.PurposeMfaLogin,
            request.Code,
            request.Ticket.Trim(),
            consumeOnSuccess: true,
            cancellationToken);

        if (!isValid)
        {
            _context.AuditLogs.Add(new AuditLog
            {
                UserId = user.Id,
                Action = "USER_LOGIN_MFA_FAILED",
                Category = "SECURITY",
                ResourceType = "User",
                ResourceId = user.Id.ToString(),
                Result = "DENIED",
                IpAddress = _currentUserService?.ClientIpAddress
            });
            await _context.SaveChangesAsync(cancellationToken);
            return Result<AuthResponseDto>.Failure(error ?? "Invalid or expired verification code.");
        }

        user.MfaOtpCode = null;
        user.MfaOtpExpiresAt = null;
        user.LastLoginAt = DateTime.UtcNow;

        var currentMembership = user.Memberships.FirstOrDefault(m => m.Status == "ACTIVE");
        var organization = currentMembership?.Organization;
        var role = currentMembership?.Role;

        var permissions = role != null
            ? await _context.RolePermissions
                .Where(rp => rp.RoleId == role.Id)
                .Select(rp => rp.Permission.Code)
                .ToListAsync(cancellationToken)
            : new List<string>();

        var refreshTokenString = _tokenService.GenerateRefreshToken();
        _context.RefreshTokens.Add(TokenLifecycleHelper.CreateRefreshTokenEntity(
            _tokenService,
            user.Id,
            refreshTokenString,
            _currentUserService?.ClientIpAddress));

        _context.AuditLogs.Add(new AuditLog
        {
            UserId = user.Id,
            OrganizationId = organization?.Id,
            Action = "USER_LOGIN_MFA_VERIFIED",
            ResourceType = "User",
            ResourceId = user.Id.ToString()
        });

        await _context.SaveChangesAsync(cancellationToken);

        var accessToken = _tokenService.GenerateAccessToken(user, organization, role, permissions);

        return Result<AuthResponseDto>.Success(new AuthResponseDto(
            accessToken,
            refreshTokenString,
            user.Id,
            user.Email,
            $"{user.FirstName} {user.LastName}",
            organization?.Id,
            organization?.Name,
            role?.Name ?? "USER",
            permissions,
            user.MustChangePassword
        ));
    }
}

// 11c. Revoke Session Command
public record RevokeSessionCommand(string SessionId) : IRequest<Result<bool>>;

public class RevokeSessionCommandHandler : IRequestHandler<RevokeSessionCommand, Result<bool>>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUserService;

    public RevokeSessionCommandHandler(IApplicationDbContext context, ICurrentUserService currentUserService)
    {
        _context = context;
        _currentUserService = currentUserService;
    }

    public async Task<Result<bool>> Handle(RevokeSessionCommand request, CancellationToken cancellationToken)
    {
        if (!_currentUserService.UserId.HasValue)
            return Result<bool>.Failure("Authentication required.");

        var userId = _currentUserService.UserId.Value;
        var now = DateTime.UtcNow;

        if (string.Equals(request.SessionId, "all", StringComparison.OrdinalIgnoreCase))
        {
            await TokenLifecycleHelper.RevokeActiveRefreshTokensAsync(_context, userId, now, cancellationToken);
        }
        else if (Guid.TryParse(request.SessionId, out var sessionGuid))
        {
            var token = await _context.RefreshTokens
                .FirstOrDefaultAsync(rt => rt.Id == sessionGuid && rt.UserId == userId, cancellationToken);
            if (token != null && !token.IsRevoked)
            {
                token.IsRevoked = true;
                token.RevokedAt = now;
            }
        }
        else
        {
            return Result<bool>.Failure("Invalid session identifier.");
        }

        _context.AuditLogs.Add(new AuditLog
        {
            UserId = userId,
            Action = "SESSION_REVOKED",
            Category = "SECURITY",
            ResourceType = "Session",
            ResourceId = request.SessionId,
            IpAddress = _currentUserService.ClientIpAddress
        });

        await _context.SaveChangesAsync(cancellationToken);
        return Result<bool>.Success(true);
    }
}

// 12. Update Current User Profile Command
public record UpdateCurrentUserProfileCommand(
    string FullName,
    string Email,
    string? Phone) : IRequest<Result<UserDto>>;

public class UpdateCurrentUserProfileCommandHandler : IRequestHandler<UpdateCurrentUserProfileCommand, Result<UserDto>>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUserService;

    public UpdateCurrentUserProfileCommandHandler(IApplicationDbContext context, ICurrentUserService currentUserService)
    {
        _context = context;
        _currentUserService = currentUserService;
    }

    public async Task<Result<UserDto>> Handle(UpdateCurrentUserProfileCommand request, CancellationToken cancellationToken)
    {
        User? user = null;
        if (_currentUserService.UserId.HasValue)
        {
            user = await _context.Users
                .Include(u => u.Memberships).ThenInclude(m => m.Role)
                .Include(u => u.Memberships).ThenInclude(m => m.Organization)
                .FirstOrDefaultAsync(u => u.Id == _currentUserService.UserId.Value, cancellationToken);
        }

        if (user == null && !string.IsNullOrWhiteSpace(_currentUserService.UserEmail))
        {
            var claimEmail = _currentUserService.UserEmail.Trim().ToLowerInvariant();
            user = await _context.Users
                .Include(u => u.Memberships).ThenInclude(m => m.Role)
                .Include(u => u.Memberships).ThenInclude(m => m.Organization)
                .FirstOrDefaultAsync(u => u.Email == claimEmail, cancellationToken);
        }

        if (user == null)
            return Result<UserDto>.Failure("User not found.");

        var cleanName = (request.FullName ?? "").Trim();
        if (!string.IsNullOrWhiteSpace(cleanName))
        {
            var parts = cleanName.Split(' ', 2);
            user.FirstName = parts[0];
            user.LastName = parts.Length > 1 ? parts[1] : "";
        }

        if (!string.IsNullOrWhiteSpace(request.Email))
        {
            var normalizedEmail = request.Email.Trim().ToLowerInvariant();
            if (await _context.Users.AnyAsync(u => u.Email == normalizedEmail && u.Id != user.Id, cancellationToken))
            {
                return Result<UserDto>.Failure("An account with this email address already exists.");
            }
            user.Email = normalizedEmail;
        }

        if (!string.IsNullOrWhiteSpace(request.Phone))
            user.Phone = request.Phone.Trim();

        user.UpdatedAt = DateTime.UtcNow;

        var orgId = _currentUserService.OrganizationId ?? user.Memberships.FirstOrDefault()?.OrganizationId;
        if (orgId.HasValue)
        {
            var org = await _context.Organizations.FirstOrDefaultAsync(o => o.Id == orgId.Value, cancellationToken);
            if (org != null)
            {
                if (!string.IsNullOrWhiteSpace(request.Email)) org.Email = request.Email.Trim().ToLowerInvariant();
                if (!string.IsNullOrWhiteSpace(request.Phone)) org.Phone = request.Phone.Trim();
            }
        }

        _context.AuditLogs.Add(new AuditLog
        {
            UserId = user.Id,
            OrganizationId = orgId,
            Action = "CONTACT_PROFILE_UPDATED",
            ResourceType = "User",
            ResourceId = user.Id.ToString(),
            NewValuesJson = $"{{\"fullName\":\"{cleanName}\",\"email\":\"{request.Email}\",\"phone\":\"{request.Phone}\"}}"
        });

        await _context.SaveChangesAsync(cancellationToken);

        var role = user.Memberships.FirstOrDefault()?.Role?.Name ?? "SUPPLIER";
        var permissions = _currentUserService.Permissions?.ToList() ?? new List<string> { "*" };

        return Result<UserDto>.Success(new UserDto(
            user.Id,
            user.Email,
            user.FirstName,
            user.LastName,
            user.Phone,
            orgId,
            role,
            permissions,
            user.MustChangePassword
        ));
    }
}


