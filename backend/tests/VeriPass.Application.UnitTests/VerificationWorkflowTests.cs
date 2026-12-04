using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Moq;
using VeriPass.Application.Auth;
using VeriPass.Application.Common.Interfaces;
using VeriPass.Domain.Entities;
using VeriPass.Domain.Enums;
using VeriPass.Infrastructure.Identity;
using VeriPass.Infrastructure.Persistence;

namespace VeriPass.Application.UnitTests;

public class VerificationWorkflowTests
{
    private const string TestSecret = "VERIPASS_UNIT_TEST_JWT_SECRET_KEY_AT_LEAST_32_CHARS_LONG_2026!";

    private static ApplicationDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new ApplicationDbContext(options);
    }

    private static ITokenService CreateRealTokenService()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Secret"] = TestSecret,
                ["Jwt:Issuer"] = "VeriPass",
                ["Jwt:Audience"] = "VeriPassClients",
                ["Jwt:ExpiryMinutes"] = "15",
                ["Jwt:RefreshTokenExpiryDays"] = "7"
            })
            .Build();
        return new JwtTokenService(config);
    }

    private static async Task<User> SeedUserAsync(ApplicationDbContext context, bool mfaEnabled = false)
    {
        var role = new Role { Id = Guid.NewGuid(), Name = "SUPPLIER", Description = "Supplier Role" };
        var org = new Organization { Id = Guid.NewGuid(), Name = "Bharat Precision Ltd", Type = OrganizationType.SUPPLIER, IsActive = true };
        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = "security@bharatprecision.in",
            PasswordHash = "hashed_OldPass@123",
            FirstName = "Kiran",
            LastName = "Rao",
            Phone = "+919876543210",
            Status = "ACTIVE",
            MfaEnabled = mfaEnabled
        };
        user.Memberships.Add(new OrganizationMember
        {
            OrganizationId = org.Id,
            Organization = org,
            UserId = user.Id,
            User = user,
            RoleId = role.Id,
            Role = role,
            Status = "ACTIVE"
        });

        context.Roles.Add(role);
        context.Organizations.Add(org);
        context.Users.Add(user);
        await context.SaveChangesAsync();
        return user;
    }

    [Fact]
    public async Task ForgotAndResetPassword_ShouldValidateSingleUseHashedToken_RevokeRefreshTokens_AndNotEnumerateUsers()
    {
        using var context = CreateDbContext();
        var user = await SeedUserAsync(context);
        context.RefreshTokens.Add(new RefreshToken
        {
            UserId = user.Id,
            TokenHash = "existing-active-refresh-hash",
            ExpiresAt = DateTime.UtcNow.AddDays(7)
        });
        await context.SaveChangesAsync();

        string? capturedEmailBody = null;
        var emailMock = new Mock<IEmailService>();
        emailMock.Setup(e => e.SendEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, string, CancellationToken>((_, _, body, _) => capturedEmailBody = body)
            .Returns(Task.CompletedTask);

        var hasherMock = new Mock<IPasswordHasher>();
        hasherMock.Setup(h => h.HashPassword(It.IsAny<string>())).Returns<string>(p => "hashed_" + p);

        var forgotHandler = new ForgotPasswordCommandHandler(context, emailMock.Object);

        // Unknown email still returns Success (prevents account enumeration) and sends no email
        var unknownResult = await forgotHandler.Handle(new ForgotPasswordCommand("nobody@example.com"), CancellationToken.None);
        unknownResult.IsSuccess.Should().BeTrue();
        emailMock.Verify(e => e.SendEmailAsync("nobody@example.com", It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);

        // Valid user generates hashed reset token and sends email
        var validRequest = await forgotHandler.Handle(new ForgotPasswordCommand(user.Email), CancellationToken.None);
        validRequest.IsSuccess.Should().BeTrue();
        capturedEmailBody.Should().NotBeNullOrWhiteSpace();

        var match = Regex.Match(capturedEmailBody!, @"word-break: break-all;"">([^<]+)</span>");
        match.Success.Should().BeTrue();
        var rawResetToken = match.Groups[1].Value.Trim();

        var storedChallenge = await context.VerificationTokens.FirstAsync(t => t.Identifier == user.Email && t.Purpose == "PASSWORD_RESET");
        storedChallenge.TokenHash.Should().NotBe(rawResetToken);
        storedChallenge.ConsumedAt.Should().BeNull();

        var resetHandler = new ResetPasswordCommandHandler(context, hasherMock.Object);

        // Wrong token fails without changing password
        var wrongRes = await resetHandler.Handle(new ResetPasswordCommand(user.Email, "wrong-token", "NewPass@123"), CancellationToken.None);
        wrongRes.IsSuccess.Should().BeFalse();

        // Unknown email fails with generic message (no "User not found" enumeration)
        var missingRes = await resetHandler.Handle(new ResetPasswordCommand("nobody@example.com", rawResetToken, "NewPass@123"), CancellationToken.None);
        missingRes.IsSuccess.Should().BeFalse();
        missingRes.Error.Should().NotContain("User not found");

        // Valid single-use token succeeds, updates hash, revokes refresh tokens, and prevents replay
        var okRes = await resetHandler.Handle(new ResetPasswordCommand(user.Email, rawResetToken, "NewPass@123"), CancellationToken.None);
        okRes.IsSuccess.Should().BeTrue();

        var updatedUser = await context.Users.FirstAsync(u => u.Id == user.Id);
        updatedUser.PasswordHash.Should().Be("hashed_NewPass@123");
        (await context.RefreshTokens.FirstAsync(t => t.UserId == user.Id)).IsRevoked.Should().BeTrue();

        var replayRes = await resetHandler.Handle(new ResetPasswordCommand(user.Email, rawResetToken, "AnotherPass@123"), CancellationToken.None);
        replayRes.IsSuccess.Should().BeFalse();
    }

    [Fact]
    public async Task SendAndVerifyOtp_ShouldReject123456_EnforceCooldownAndLockout_AndPreventReplay()
    {
        using var context = CreateDbContext();
        var user = await SeedUserAsync(context);

        string? capturedSms = null;
        var smsMock = new Mock<ISmsNotificationService>();
        smsMock.Setup(s => s.SendSmsAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, string, CancellationToken>((_, msg, _, _) => capturedSms = msg)
            .Returns(Task.CompletedTask);

        var sendHandler = new SendOtpCommandHandler(context, smsMock.Object);
        var verifyHandler = new VerifyOtpCommandHandler(context);

        var sendRes = await sendHandler.Handle(new SendOtpCommand("+91 98765 43210"), CancellationToken.None);
        sendRes.IsSuccess.Should().BeTrue();
        capturedSms.Should().NotBeNull();

        // Cooldown prevents immediate resend flooding
        var resendRes = await sendHandler.Handle(new SendOtpCommand("+919876543210"), CancellationToken.None);
        resendRes.IsSuccess.Should().BeFalse();
        resendRes.Error.Should().Contain("wait");

        var codeMatch = Regex.Match(capturedSms!, @"\b(\d{6})\b");
        codeMatch.Success.Should().BeTrue();
        var realOtp = codeMatch.Groups[1].Value;

        // Hardcoded 123456 must fail (unless by 1-in-900000 chance it equaled generated OTP; ensure test checks mismatch)
        var wrongOtp = realOtp == "123456" ? "654321" : "123456";
        var wrongVerify = await verifyHandler.Handle(new VerifyOtpCommand("+919876543210", wrongOtp), CancellationToken.None);
        wrongVerify.IsSuccess.Should().BeFalse();

        // Valid OTP verifies once and updates PhoneVerified
        var okVerify = await verifyHandler.Handle(new VerifyOtpCommand("+919876543210", realOtp), CancellationToken.None);
        okVerify.IsSuccess.Should().BeTrue();
        (await context.Users.FirstAsync(u => u.Id == user.Id)).PhoneVerified.Should().BeTrue();

        // Replay of consumed OTP fails
        var replayVerify = await verifyHandler.Handle(new VerifyOtpCommand("+919876543210", realOtp), CancellationToken.None);
        replayVerify.IsSuccess.Should().BeFalse();
    }

    [Fact]
    public async Task VerifyOtp_WhenMaxAttemptsExceeded_ShouldLockOutChallenge()
    {
        using var context = CreateDbContext();
        var smsMock = new Mock<ISmsNotificationService>();
        smsMock.Setup(s => s.SendSmsAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var sendHandler = new SendOtpCommandHandler(context, smsMock.Object);
        await sendHandler.Handle(new SendOtpCommand("9876500000"), CancellationToken.None);

        var verifyHandler = new VerifyOtpCommandHandler(context);
        for (var i = 0; i < 5; i++)
        {
            var res = await verifyHandler.Handle(new VerifyOtpCommand("9876500000", "000000"), CancellationToken.None);
            res.IsSuccess.Should().BeFalse();
        }

        var token = await context.VerificationTokens.FirstAsync(t => t.Identifier == "9876500000" && t.Purpose == "PHONE_OTP");
        token.AttemptCount.Should().Be(5);
        token.ConsumedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task MfaLoginFlow_ShouldReject123456AndWrongTicket_AndIssueRealTokensOnValidCode()
    {
        using var context = CreateDbContext();
        var user = await SeedUserAsync(context, mfaEnabled: true);
        var tokenService = CreateRealTokenService();

        var hasherMock = new Mock<IPasswordHasher>();
        hasherMock.Setup(h => h.VerifyPassword("CorrectPass@123", user.PasswordHash)).Returns(true);

        string? capturedEmailBody = null;
        var emailMock = new Mock<IEmailService>();
        emailMock.Setup(e => e.SendEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, string, CancellationToken>((_, _, body, _) => capturedEmailBody = body)
            .Returns(Task.CompletedTask);

        var loginHandler = new LoginCommandHandler(context, tokenService, hasherMock.Object, emailMock.Object);
        var loginRes = await loginHandler.Handle(new LoginCommand(user.Email, "CorrectPass@123"), CancellationToken.None);

        loginRes.IsSuccess.Should().BeTrue();
        loginRes.Value.RequiresMfa.Should().BeTrue();
        loginRes.Value.AccessToken.Should().BeEmpty();
        loginRes.Value.RefreshToken.Should().BeEmpty();
        loginRes.Value.MfaTicket.Should().NotBeNullOrWhiteSpace();

        var codeMatch = Regex.Match(capturedEmailBody!, @"break-all;"">(\d{6})</span>");
        codeMatch.Success.Should().BeTrue();
        var realCode = codeMatch.Groups[1].Value;

        var mfaVerifyHandler = new VerifyMfaLoginCommandHandler(context, tokenService);

        // Wrong ticket fails even with valid code
        var badTicketRes = await mfaVerifyHandler.Handle(new VerifyMfaLoginCommand(user.Email, realCode, "forged-ticket"), CancellationToken.None);
        badTicketRes.IsSuccess.Should().BeFalse();

        // Wrong OTP ("123456" bypass removed) fails
        var bypassCode = realCode == "123456" ? "654321" : "123456";
        var badCodeRes = await mfaVerifyHandler.Handle(new VerifyMfaLoginCommand(user.Email, bypassCode, loginRes.Value.MfaTicket), CancellationToken.None);
        badCodeRes.IsSuccess.Should().BeFalse();

        // Correct OTP + matching MfaTicket succeeds and issues real JWT & RefreshToken
        var okRes = await mfaVerifyHandler.Handle(new VerifyMfaLoginCommand(user.Email, realCode, loginRes.Value.MfaTicket), CancellationToken.None);
        okRes.IsSuccess.Should().BeTrue();
        okRes.Value.AccessToken.Should().NotBeNullOrWhiteSpace();
        okRes.Value.RefreshToken.Should().NotBeNullOrWhiteSpace();
        (await context.RefreshTokens.CountAsync(rt => rt.UserId == user.Id && !rt.IsRevoked)).Should().Be(1);

        // Replay must fail
        var replayRes = await mfaVerifyHandler.Handle(new VerifyMfaLoginCommand(user.Email, realCode, loginRes.Value.MfaTicket), CancellationToken.None);
        replayRes.IsSuccess.Should().BeFalse();
    }

    [Fact]
    public async Task ToggleMfa_ShouldRequireValidEnrollmentCode()
    {
        using var context = CreateDbContext();
        var user = await SeedUserAsync(context, mfaEnabled: false);

        var currentUserMock = new Mock<ICurrentUserService>();
        currentUserMock.Setup(c => c.UserId).Returns(user.Id);

        string? capturedBody = null;
        var emailMock = new Mock<IEmailService>();
        emailMock.Setup(e => e.SendEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, string, CancellationToken>((_, _, body, _) => capturedBody = body)
            .Returns(Task.CompletedTask);

        var toggleHandler = new ToggleMfaCommandHandler(context, currentUserMock.Object);

        // Enabling MFA without verification code fails
        var missingCodeRes = await toggleHandler.Handle(new ToggleMfaCommand(true, "EMAIL", null), CancellationToken.None);
        missingCodeRes.IsSuccess.Should().BeFalse();

        // Send MFA enrollment code
        var sendHandler = new SendMfaOtpCommandHandler(context, currentUserMock.Object, emailMock.Object);
        var sendRes = await sendHandler.Handle(new SendMfaOtpCommand(null), CancellationToken.None);
        sendRes.IsSuccess.Should().BeTrue();

        var code = Regex.Match(capturedBody!, @"break-all;"">(\d{6})</span>").Groups[1].Value;

        // Wrong code fails
        var wrongToggle = await toggleHandler.Handle(new ToggleMfaCommand(true, "EMAIL", code == "123456" ? "654321" : "123456"), CancellationToken.None);
        wrongToggle.IsSuccess.Should().BeFalse();

        // Real code enables MFA
        var okToggle = await toggleHandler.Handle(new ToggleMfaCommand(true, "EMAIL", code), CancellationToken.None);
        okToggle.IsSuccess.Should().BeTrue();
        okToggle.Value.MfaEnabled.Should().BeTrue();
        (await context.Users.FirstAsync(u => u.Id == user.Id)).MfaEnabled.Should().BeTrue();
    }
}

