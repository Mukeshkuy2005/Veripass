using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using VeriPass.Application.Auth;
using VeriPass.Domain.Enums;

namespace VeriPass.API.FunctionalTests;

public class VerificationSecurityFunctionalTests : IClassFixture<VeriPassApiFactory>
{
    private readonly HttpClient _client;

    public VerificationSecurityFunctionalTests(VeriPassApiFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task VerifyOtp_WithHardcoded123456_ShouldReturn400BadRequest()
    {
        var phone = $"+9198{Random.Shared.Next(10000000, 99999999)}";
        var response = await _client.PostAsJsonAsync("/api/v1/auth/verify-otp", new { phone, otp = "123456" });
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task MfaVerifyLogin_WithHardcoded123456_ShouldBeRejected()
    {
        var email = $"mfa-sec-{Guid.NewGuid():N}@veripass.in";
        await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterCommand(
            email,
            "Password@123",
            "Mfa",
            "Tester",
            $"Security Org {Guid.NewGuid():N}",
            OrganizationType.SUPPLIER,
            "9876543210"));

        var response = await _client.PostAsJsonAsync("/api/v1/auth/mfa/verify-login", new
        {
            email,
            code = "123456",
            ticket = "forged-ticket"
        });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ResetPassword_WithArbitraryToken_ShouldFail()
    {
        var email = $"reset-sec-{Guid.NewGuid():N}@veripass.in";
        await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterCommand(
            email,
            "Password@123",
            "Reset",
            "Tester",
            $"Reset Org {Guid.NewGuid():N}",
            OrganizationType.BUYER,
            "9876543211"));

        var response = await _client.PostAsJsonAsync("/api/v1/auth/reset-password", new
        {
            email,
            token = "arbitrary-unissued-token",
            newPassword = "HackedPassword@123"
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Original password must still succeed
        var loginResp = await _client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = "Password@123" });
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ForgotPassword_UnknownEmail_ShouldReturn200WithoutEnumeration()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/auth/forgot-password", new
        {
            email = $"unknown-{Guid.NewGuid():N}@veripass.in"
        });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("GET", "/api/v1/verifier/profile")]
    [InlineData("POST", "/api/v1/verifier/profile/mfa/toggle")]
    [InlineData("GET", "/api/v1/notifications/preferences")]
    public async Task PreviouslyAnonymousProfileAndNotificationEndpoints_WithoutJwt_ShouldReturn401(string method, string endpoint)
    {
        using var req = new HttpRequestMessage(new HttpMethod(method), endpoint);
        if (method == "POST")
        {
            req.Content = JsonContent.Create(new { enable = true });
        }

        var response = await _client.SendAsync(req);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}

